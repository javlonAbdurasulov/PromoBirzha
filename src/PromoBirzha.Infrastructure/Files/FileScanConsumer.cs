using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PromoBirzha.Domain.Files;
using PromoBirzha.Infrastructure.Messaging;
using PromoBirzha.Infrastructure.Persistence;

namespace PromoBirzha.Infrastructure.Files;

/// <summary>
/// Проверка загруженного файла: размер → тип по содержимому → очистка метаданных → антивирус → в постоянное место.
/// Пока проверка не прошла, файл никому не отдаётся. Отказ — окончательный (файл удаляется), сбой хранилища
/// или антивируса — исключение: событие вернётся из очереди позже.
/// </summary>
internal sealed class FileScanConsumer(
    IServiceScopeFactory scopes,
    RabbitMqConnection rabbit,
    IOptions<MessagingOptions> options,
    ILogger<FileScanConsumer> logger) : QueueConsumer(scopes, rabbit, options, logger)
{
    protected override string Queue => Topology.FileScanQueue;

    /// <summary>Проверка тяжёлая (до 100 МБ на файл) — по два за раз на экземпляр API.</summary>
    protected override ushort Prefetch => 2;

    protected override async Task HandleAsync(IServiceProvider services, Guid messageId, string body, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<FileUploadedPayload>(body, MessageJson.Options)
            ?? throw new InvalidOperationException("Пустое событие загрузки файла.");
        var db = services.GetRequiredService<AppDbContext>();
        var file = await db.StoredFiles.FirstOrDefaultAsync(f => f.Id == payload.FileId, cancellationToken);
        if (file is null || file.Status != FileStatus.Scanning)
        {
            // Уже проверен (повтор доставки) или удалён уборщиком.
            return;
        }

        await services.GetRequiredService<FileScanner>().ScanAsync(file, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        // Входящую копию удаляем только после сохранения решения: упадём раньше — повтор найдёт её на месте.
        await services.GetRequiredService<IObjectStorage>().DeleteAsync(file.IncomingKey, cancellationToken);
    }
}

/// <summary>
/// Сама проверка — отдельно от очереди, чтобы её можно было вызвать и проверить в тестах напрямую.
/// Меняет только состояние файла и кладёт очищенную копию; входящую удаляет вызывающий после сохранения.
/// </summary>
internal sealed class FileScanner(IObjectStorage storage, IVirusScanner antivirus, TimeProvider time, ILogger<FileScanner> logger)
{
    public async Task ScanAsync(StoredFile file, CancellationToken cancellationToken)
    {
        var max = FilePolicy.MaxSize(file.Purpose, file.ContentType);
        await using var original = TempFile();
        await using (var incoming = await storage.OpenReadAsync(file.IncomingKey, cancellationToken))
        {
            await CopyLimitedAsync(incoming, original, max + 1, cancellationToken);
        }

        var reason = original.Length > max ? FileRejection.TooLarge
            : original.Length != file.DeclaredSize ? FileRejection.SizeMismatch
            : null;

        await using var cleaned = TempFile();
        if (reason is null)
        {
            original.Position = 0;
            var inspection = await FileInspector.InspectAsync(original, file.ContentType, cleaned, cancellationToken);
            reason = inspection.RejectCode;
        }

        // Видео-визитка — не длиннее минуты (ADR 0034); секунда запаса на округление в редакторах.
        if (reason is null && file.Purpose == FilePurpose.IntroVideo)
        {
            cleaned.Position = 0;
            var seconds = await Mp4Metadata.DurationSecondsAsync(cleaned, cancellationToken);
            reason = seconds is null ? FileRejection.Corrupt : seconds > StoredFile.IntroVideoMaxSeconds + 1 ? FileRejection.TooLong : null;
        }

        if (reason is null)
        {
            cleaned.Position = 0;
            var scan = await antivirus.ScanAsync(cleaned, cancellationToken);
            if (scan.Infected)
            {
                logger.LogWarning("Антивирус: файл {FileId} заражён ({Signature}), отклонён", file.Id, scan.Signature);
                reason = FileRejection.Infected;
            }
        }

        if (reason is not null)
        {
            file.Reject(reason);
            logger.LogInformation("Файл {FileId} отклонён: {Reason}", file.Id, reason);
            return;
        }

        cleaned.Position = 0;
        var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(cleaned, cancellationToken));
        cleaned.Position = 0;
        await storage.PutAsync(file.StorageKey, cleaned, file.ContentType, cancellationToken);
        file.MarkReady(cleaned.Length, hash, time.GetUtcNow());
    }

    /// <summary>Временный файл на диске, удаляется при закрытии: видео до 100 МБ в памяти не держим.</summary>
    private static FileStream TempFile() => new(
        Path.Combine(Path.GetTempPath(), $"pb-{Guid.NewGuid():N}.tmp"),
        FileMode.CreateNew,
        FileAccess.ReadWrite,
        FileShare.None,
        bufferSize: 81920,
        FileOptions.DeleteOnClose | FileOptions.Asynchronous);

    private static async Task CopyLimitedAsync(Stream source, Stream destination, long limit, CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
        {
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            if (destination.Length >= limit)
            {
                return;
            }
        }
    }
}

/// <summary>
/// Уборщик: раз в час удаляет файлы, которые так и не загрузили или никуда не прикрепили за
/// <see cref="StorageOptions.OrphanHours"/> часов, — из хранилища и из базы.
/// </summary>
public sealed class FilesJanitor(
    IServiceScopeFactory scopes,
    IOptions<StorageOptions> options,
    TimeProvider time,
    ILogger<FilesJanitor> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await SweepAsync(scope.ServiceProvider, options.Value, time.GetUtcNow(), stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Уборка файлов не удалась, повторим через час");
            }

            await Task.Delay(TimeSpan.FromHours(1), time, stoppingToken);
        }
    }

    public static async Task<int> SweepAsync(IServiceProvider services, StorageOptions options, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var storage = services.GetRequiredService<IObjectStorage>();
        var cutoff = now.AddHours(-options.OrphanHours);
        var orphans = await db.StoredFiles
            .Where(f => f.AttachedAt == null && f.CreatedAt < cutoff && f.Status != FileStatus.Scanning)
            .OrderBy(f => f.CreatedAt)
            .Take(500)
            .ToListAsync(cancellationToken);
        foreach (var file in orphans)
        {
            await storage.DeleteAsync(file.IncomingKey, cancellationToken);
            if (file.Status == FileStatus.Ready)
            {
                await storage.DeleteAsync(file.StorageKey, cancellationToken);
            }

            db.StoredFiles.Remove(file);
        }

        await db.SaveChangesAsync(cancellationToken);
        return orphans.Count;
    }
}
