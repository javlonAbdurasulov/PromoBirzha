using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace PromoBirzha.Infrastructure.Files;

public sealed record ScanResult(bool Infected, string? Signature)
{
    public static readonly ScanResult Clean = new(false, null);
}

/// <summary>Антивирус. Недоступен — исключение: файл не становится доступным, проверка повторится из очереди.</summary>
public interface IVirusScanner
{
    Task<ScanResult> ScanAsync(Stream content, CancellationToken cancellationToken);
}

/// <summary>
/// clamd по TCP, команда INSTREAM: поток кусками «4 байта длины (big-endian) + данные», в конце — нулевая длина.
/// Ответ: <c>stream: OK</c> или <c>stream: &lt;сигнатура&gt; FOUND</c>. Предел размера задаёт StreamMaxLength в clamd.conf.
/// </summary>
internal sealed class ClamAvScanner(IOptions<AntivirusOptions> options) : IVirusScanner
{
    private const int ChunkSize = 64 * 1024;

    public async Task<ScanResult> ScanAsync(Stream content, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));

        using var client = new TcpClient();
        await client.ConnectAsync(settings.Host, settings.Port, timeout.Token);
        await using var stream = client.GetStream();
        return await ScanAsync(stream, content, timeout.Token);
    }

    /// <summary>Разговор с clamd по уже открытому соединению — отдельно, чтобы проверить протокол без настоящего clamd.</summary>
    internal static async Task<ScanResult> ScanAsync(Stream connection, Stream content, CancellationToken cancellationToken)
    {
        await connection.WriteAsync("zINSTREAM\0"u8.ToArray(), cancellationToken);
        var buffer = new byte[ChunkSize + 4];
        int read;
        while ((read = await content.ReadAsync(buffer.AsMemory(4, ChunkSize), cancellationToken)) > 0)
        {
            BinaryPrimitives.WriteInt32BigEndian(buffer, read);
            await connection.WriteAsync(buffer.AsMemory(0, read + 4), cancellationToken);
        }

        await connection.WriteAsync(new byte[4], cancellationToken);
        await connection.FlushAsync(cancellationToken);
        return Parse(await ReadReplyAsync(connection, cancellationToken));
    }

    internal static ScanResult Parse(string reply)
    {
        var text = reply.TrimEnd('\0', '\n', '\r', ' ');
        if (text.EndsWith(": OK", StringComparison.Ordinal))
        {
            return ScanResult.Clean;
        }

        if (text.EndsWith(" FOUND", StringComparison.Ordinal))
        {
            var start = text.IndexOf(": ", StringComparison.Ordinal);
            var signature = start < 0 ? text : text[(start + 2)..^" FOUND".Length];
            return new ScanResult(true, signature);
        }

        // «INSTREAM size limit exceeded», «... ERROR» — не решение о файле, а сбой проверки: повторим позже.
        throw new InvalidOperationException($"clamd не проверил файл: {text}");
    }

    private static async Task<string> ReadReplyAsync(Stream connection, CancellationToken cancellationToken)
    {
        var reply = new List<byte>();
        var buffer = new byte[256];
        int read;
        while (reply.Count < 4096 && (read = await connection.ReadAsync(buffer, cancellationToken)) > 0)
        {
            reply.AddRange(buffer.AsSpan(0, read));
            if (buffer.AsSpan(0, read).Contains((byte)0))
            {
                break;
            }
        }

        return Encoding.ASCII.GetString(reply.ToArray());
    }
}

/// <summary>Без антивируса: только для разработки и тестов (в проде запуск с Antivirus:Mode=Off запрещён).</summary>
internal sealed class NoVirusScanner(ILogger<NoVirusScanner> logger) : IVirusScanner
{
    public Task<ScanResult> ScanAsync(Stream content, CancellationToken cancellationToken)
    {
        logger.LogDebug("Антивирус выключен (Antivirus:Mode=Off): файл не проверялся на вирусы");
        return Task.FromResult(ScanResult.Clean);
    }
}
