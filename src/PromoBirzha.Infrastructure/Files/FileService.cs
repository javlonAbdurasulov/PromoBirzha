using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PromoBirzha.Application.Files;
using PromoBirzha.Domain.Files;
using PromoBirzha.Infrastructure.Identity;
using PromoBirzha.Infrastructure.Messaging;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Files;

/// <summary>
/// Загрузка мимо API: выдаём короткую ссылку в хранилище, браузер кладёт файл туда сам, потом говорит «готово» —
/// и файл уходит в очередь на проверку. Скачивание — тоже по короткой ссылке, только после проверки доступа.
/// </summary>
internal sealed class FileService(
    AppDbContext db,
    IObjectStorage storage,
    Outbox outbox,
    IOptions<StorageOptions> options,
    TimeProvider time) : IFileService
{
    private StorageOptions Options => options.Value;

    public async Task<Result<StartUploadResponse>> StartAsync(Guid userId, string role, StartUploadRequest request, CancellationToken cancellationToken)
    {
        var purpose = (FilePurpose)(int)request.Purpose;
        if (!Enum.IsDefined(purpose))
        {
            return Result.Failure<StartUploadResponse>(FileErrors.PurposeInvalid);
        }

        if (!MayUpload(role, purpose))
        {
            return Result.Failure<StartUploadResponse>(FileErrors.PurposeForbidden);
        }

        var now = time.GetUtcNow();
        var hourAgo = now.AddHours(-1);
        var pending = await db.StoredFiles.CountAsync(
            f => f.OwnerUserId == userId && f.Status == FileStatus.AwaitingUpload && f.CreatedAt > hourAgo,
            cancellationToken);
        if (pending >= Options.MaxPendingPerHour)
        {
            return Result.Failure<StartUploadResponse>(FileErrors.TooManyPending);
        }

        var created = StoredFile.Create(userId, purpose, request.FileName, request.ContentType, request.Size, now);
        if (created.IsFailure)
        {
            return Result.Failure<StartUploadResponse>(created.Error);
        }

        var file = created.Value;
        db.StoredFiles.Add(file);
        await db.SaveChangesAsync(cancellationToken);

        var lifetime = TimeSpan.FromMinutes(Options.UploadUrlMinutes);
        var url = await storage.UploadUrlAsync(file.IncomingKey, file.ContentType, lifetime, cancellationToken);
        return Result.Success(new StartUploadResponse(
            file.Id,
            url.ToString(),
            new Dictionary<string, string> { ["Content-Type"] = file.ContentType },
            now.Add(lifetime).UtcDateTime,
            FilePolicy.MaxSize(purpose, file.ContentType)));
    }

    public async Task<Result<FileResponse>> CompleteAsync(Guid userId, Guid fileId, CancellationToken cancellationToken)
    {
        var file = await db.StoredFiles.FirstOrDefaultAsync(f => f.Id == fileId && f.OwnerUserId == userId, cancellationToken);
        if (file is null)
        {
            return Result.Failure<FileResponse>(FileErrors.NotFound);
        }

        if (file.Status != FileStatus.AwaitingUpload)
        {
            // Повторное «готово» после обрыва связи — не ошибка: отдаём текущее состояние.
            return Result.Success(ToResponse(file));
        }

        var size = await storage.SizeAsync(file.IncomingKey, cancellationToken);
        if (size is null)
        {
            return Result.Failure<FileResponse>(FileErrors.NotUploaded);
        }

        file.MarkUploaded(time.GetUtcNow());
        outbox.Add(MessageTypes.FileUploaded, new FileUploadedPayload(file.Id));
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success(ToResponse(file));
    }

    public async Task<Result<FileResponse>> GetAsync(Guid userId, bool isStaff, Guid fileId, CancellationToken cancellationToken)
    {
        var file = await db.StoredFiles.AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == fileId && (isStaff || f.OwnerUserId == userId), cancellationToken);
        return file is null ? Result.Failure<FileResponse>(FileErrors.NotFound) : Result.Success(ToResponse(file));
    }

    public async Task<Result<FileDownload>> DownloadAsync(Guid? userId, bool isStaff, Guid fileId, bool asAttachment, CancellationToken cancellationToken)
    {
        var file = await db.StoredFiles.AsNoTracking().FirstOrDefaultAsync(f => f.Id == fileId, cancellationToken);
        if (file is null || file.Status != FileStatus.Ready || !await MayReadAsync(file, userId, isStaff, cancellationToken))
        {
            // Чужой файл выглядит как несуществующий.
            return Result.Failure<FileDownload>(FileErrors.NotFound);
        }

        var isPublic = FilePolicy.IsPublic(file.Purpose) && file.AttachedAt is not null;
        var lifetime = TimeSpan.FromMinutes(Options.DownloadUrlMinutes);
        var expiresAt = time.GetUtcNow() + lifetime;
        var url = await storage.DownloadUrlAsync(
            file.StorageKey,
            file.ContentType,
            file.FileName,
            asAttachment || file.ContentType == FileTypes.Pdf,
            lifetime,
            cancellationToken);
        return Result.Success(new FileDownload(url, isPublic, expiresAt));
    }

    internal static FileResponse ToResponse(StoredFile file) => new(
        file.Id,
        (FilePurposeCode)(int)file.Purpose,
        file.FileName,
        file.ContentType,
        file.Size ?? file.DeclaredSize,
        (FileState)(int)file.Status,
        file.RejectReason,
        file.RejectReason is { } code ? FileRejection.Explain(code) : null,
        file.Status == FileStatus.Ready ? FileUrls.Content(file.Id) : null,
        file.CreatedAt.UtcDateTime);

    internal static AttachmentResponse ToAttachment(StoredFile file) =>
        new(file.Id, file.FileName, file.ContentType, file.Size ?? file.DeclaredSize, FileUrls.Content(file.Id));

    /// <summary>Кто что загружает: фото профиля и статистику — блогер, логотип — компания, вложения — стороны заказа и сотрудники.</summary>
    private static bool MayUpload(string role, FilePurpose purpose) => purpose switch
    {
        FilePurpose.Avatar or FilePurpose.Cover or FilePurpose.StatsProof or FilePurpose.PortfolioCover
            or FilePurpose.Gallery or FilePurpose.IntroVideo or FilePurpose.ReportProof => role == Roles.Blogger,
        FilePurpose.CompanyLogo => role == Roles.Company,
        FilePurpose.ChatAttachment => true,
        _ => false,
    };

    private async Task<bool> MayReadAsync(StoredFile file, Guid? userId, bool isStaff, CancellationToken cancellationToken)
    {
        if (userId == file.OwnerUserId || isStaff)
        {
            return true;
        }

        if (FilePolicy.IsPublic(file.Purpose))
        {
            return file.AttachedAt is not null;
        }

        if (userId is not { } reader || file.AttachedTo is not { } target)
        {
            return false;
        }

        // Скриншот отчёта видят стороны заказа (ADR 0038).
        if (file.Purpose == FilePurpose.ReportProof)
        {
            return await db.AdReports.AsNoTracking()
                .Where(r => r.Id == target)
                .Join(db.Orders, r => r.OrderId, o => o.Id, (_, o) => o)
                .AnyAsync(o => o.CompanyUserId == reader || o.BloggerUserId == reader, cancellationToken);
        }

        if (file.Purpose != FilePurpose.ChatAttachment)
        {
            return false;
        }

        // Вложение видят стороны заказа, в переписке которого оно лежит.
        return await db.OrderMessages.AsNoTracking()
            .Where(m => m.Id == target)
            .Join(db.Orders, m => m.OrderId, o => o.Id, (_, o) => o)
            .AnyAsync(o => o.CompanyUserId == reader || o.BloggerUserId == reader, cancellationToken);
    }
}
