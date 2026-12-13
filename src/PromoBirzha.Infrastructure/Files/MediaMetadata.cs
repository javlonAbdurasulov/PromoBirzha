using System.Buffers.Binary;

namespace PromoBirzha.Infrastructure.Files;

/// <summary>
/// Метаданные видео MP4. Координаты съёмки (©xyz, com.apple.quicktime.location), модель телефона, имя автора,
/// XMP лежат в коробках udta и meta (на верхнем уровне, в moov и в каждой дорожке) и в uuid верхнего уровня.
/// Такие коробки не вырезаем, а превращаем на месте в free и забиваем нулями: длина файла и смещения
/// в таблицах кадров (stco/co64) не меняются, видео не перекодируется и играет как раньше.
/// </summary>
internal static class Mp4Metadata
{
    private const int MaxDepth = 2;

    /// <summary>Очистить файл на месте. false — структура коробок не читается (файл повреждён).</summary>
    public static async Task<bool> StripAsync(Stream file, CancellationToken cancellationToken)
    {
        if (!file.CanSeek || !file.CanWrite)
        {
            return true;
        }

        var result = await WalkAsync(file, 0, file.Length, depth: 0, cancellationToken);
        file.Position = file.Length;
        return result;
    }

    /// <summary>
    /// Длительность ролика в секундах из коробки moov/mvhd (timescale и duration). null — коробки нет
    /// или она не читается. Читает только заголовки, ролик целиком не разбирает.
    /// </summary>
    public static async Task<double?> DurationSecondsAsync(Stream file, CancellationToken cancellationToken)
    {
        if (!file.CanSeek)
        {
            return null;
        }

        var moov = await FindBoxAsync(file, 0, file.Length, "moov"u8.ToArray(), cancellationToken);
        if (moov is not { } box)
        {
            return null;
        }

        var mvhd = await FindBoxAsync(file, box.Start, box.End, "mvhd"u8.ToArray(), cancellationToken);
        if (mvhd is not { } header || header.End - header.Start < 32)
        {
            return null;
        }

        var data = new byte[32];
        file.Position = header.Start;
        await file.ReadExactlyAsync(data, cancellationToken);
        var version = data[0];
        uint timescale;
        ulong duration;
        if (version == 1)
        {
            // версия и флаги 4, создание 8, изменение 8, timescale 4, duration 8
            timescale = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(20, 4));
            duration = BinaryPrimitives.ReadUInt64BigEndian(data.AsSpan(24, 8));
        }
        else
        {
            // версия и флаги 4, создание 4, изменение 4, timescale 4, duration 4
            timescale = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(12, 4));
            duration = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(16, 4));
        }

        return timescale == 0 ? null : (double)duration / timescale;
    }

    /// <summary>Содержимое (без заголовка) первой коробки нужного типа на одном уровне.</summary>
    private static async Task<(long Start, long End)?> FindBoxAsync(Stream file, long start, long end, byte[] wanted, CancellationToken cancellationToken)
    {
        var header = new byte[16];
        var position = start;
        while (end - position >= 8)
        {
            file.Position = position;
            await file.ReadExactlyAsync(header.AsMemory(0, 8), cancellationToken);
            long size = BinaryPrimitives.ReadUInt32BigEndian(header);
            var headerSize = 8;
            if (size == 1)
            {
                if (end - position < 16)
                {
                    return null;
                }

                await file.ReadExactlyAsync(header.AsMemory(8, 8), cancellationToken);
                var large = BinaryPrimitives.ReadUInt64BigEndian(header.AsSpan(8));
                if (large > long.MaxValue)
                {
                    return null;
                }

                size = (long)large;
                headerSize = 16;
            }
            else if (size == 0)
            {
                size = end - position;
            }

            if (size < headerSize || size > end - position)
            {
                return null;
            }

            if (header.AsSpan(4, 4).SequenceEqual(wanted))
            {
                return (position + headerSize, position + size);
            }

            position += size;
        }

        return null;
    }

    private static async Task<bool> WalkAsync(Stream file, long start, long end, int depth, CancellationToken cancellationToken)
    {
        var header = new byte[16];
        var position = start;
        while (end - position >= 8)
        {
            file.Position = position;
            await file.ReadExactlyAsync(header.AsMemory(0, 8), cancellationToken);
            long size = BinaryPrimitives.ReadUInt32BigEndian(header);
            var headerSize = 8;
            if (size == 1)
            {
                if (end - position < 16)
                {
                    return false;
                }

                await file.ReadExactlyAsync(header.AsMemory(8, 8), cancellationToken);
                var large = BinaryPrimitives.ReadUInt64BigEndian(header.AsSpan(8));
                if (large > long.MaxValue)
                {
                    return false;
                }

                size = (long)large;
                headerSize = 16;
            }
            else if (size == 0)
            {
                // «До конца файла» — так пишут последнюю коробку (обычно mdat).
                size = end - position;
            }

            if (size < headerSize || size > end - position)
            {
                return false;
            }

            var type = header.AsSpan(4, 4);
            if (type.SequenceEqual("udta"u8) || type.SequenceEqual("meta"u8) || (depth == 0 && type.SequenceEqual("uuid"u8)))
            {
                await BlankAsync(file, position, size, headerSize, cancellationToken);
            }
            else if (depth < MaxDepth && (type.SequenceEqual("moov"u8) || type.SequenceEqual("trak"u8)))
            {
                if (!await WalkAsync(file, position + headerSize, position + size, depth + 1, cancellationToken))
                {
                    return false;
                }
            }

            position += size;
        }

        // Хвост короче заголовка коробки внутри контейнера — ошибка; в конце файла встречается и безвреден.
        return depth == 0 || position == end;
    }

    private static async Task BlankAsync(Stream file, long position, long size, int headerSize, CancellationToken cancellationToken)
    {
        file.Position = position + 4;
        await file.WriteAsync("free"u8.ToArray(), cancellationToken);

        file.Position = position + headerSize;
        var zeros = new byte[64 * 1024];
        var left = size - headerSize;
        while (left > 0)
        {
            var chunk = (int)Math.Min(zeros.Length, left);
            await file.WriteAsync(zeros.AsMemory(0, chunk), cancellationToken);
            left -= chunk;
        }
    }
}

/// <summary>
/// Метаданные PDF: автор, программа, ключевые слова в словаре Info и XMP-пакет. Значения заменяются
/// пробелами той же длины — таблица xref со смещениями объектов остаётся верной, страницы не трогаем.
/// Сжатые потоки (FlateDecode, объектные потоки PDF 1.5+) не распаковываем: что спрятано в них, остаётся —
/// честное ограничение, см. ADR 0018.
/// </summary>
internal static class PdfMetadata
{
    private static readonly byte[][] InfoKeys =
    [
        "/Author"u8.ToArray(),
        "/Creator"u8.ToArray(),
        "/Producer"u8.ToArray(),
        "/Subject"u8.ToArray(),
        "/Keywords"u8.ToArray(),
    ];

    /// <summary>Очистить файл на месте. PDF до 20 МБ — читаем целиком.</summary>
    public static async Task StripAsync(Stream file, CancellationToken cancellationToken)
    {
        if (!file.CanSeek || !file.CanWrite || file.Length > int.MaxValue)
        {
            return;
        }

        var data = new byte[file.Length];
        file.Position = 0;
        await file.ReadExactlyAsync(data, cancellationToken);
        if (Strip(data))
        {
            file.Position = 0;
            await file.WriteAsync(data, cancellationToken);
        }

        file.Position = file.Length;
    }

    /// <summary>true — что-то стёрли.</summary>
    internal static bool Strip(Span<byte> data) => BlankXmp(data) | BlankInfo(data);

    /// <summary>Содержимое &lt;x:xmpmeta&gt; → пробелы; сам тег остаётся, XML валиден.</summary>
    private static bool BlankXmp(Span<byte> data)
    {
        var changed = false;
        var from = 0;
        while (true)
        {
            var open = IndexOf(data, "<x:xmpmeta"u8, from);
            if (open < 0)
            {
                open = IndexOf(data, "<x:xapmeta"u8, from);
            }

            if (open < 0)
            {
                return changed;
            }

            var tagEnd = data[open..].IndexOf((byte)'>');
            var close = IndexOf(data, "</x:x"u8, open);
            if (tagEnd < 0 || close < 0 || open + tagEnd > close)
            {
                return changed;
            }

            data[(open + tagEnd + 1)..close].Fill((byte)' ');
            changed = true;
            from = close + 1;
        }
    }

    /// <summary>Значения ключей Info вне потоков: (строка) или &lt;hex&gt; → пробелы внутри скобок.</summary>
    private static bool BlankInfo(Span<byte> data)
    {
        var changed = false;
        var i = 0;
        while (i < data.Length)
        {
            if (IsStreamStart(data, i, out var bodyStart))
            {
                var end = IndexOf(data, "endstream"u8, bodyStart);
                i = end < 0 ? data.Length : end + "endstream".Length;
                continue;
            }

            if (data[i] == '/' && MatchKey(data, i) is { } keyLength)
            {
                var value = i + keyLength;
                while (value < data.Length && IsWhite(data[value]))
                {
                    value++;
                }

                var blankedTo = BlankValue(data, value);
                if (blankedTo > value)
                {
                    changed = true;
                    i = blankedTo;
                    continue;
                }
            }

            i++;
        }

        return changed;
    }

    private static int? MatchKey(ReadOnlySpan<byte> data, int at)
    {
        foreach (var key in InfoKeys)
        {
            var after = at + key.Length;
            if (data[at..].StartsWith(key) && after < data.Length && (IsWhite(data[after]) || data[after] is (byte)'(' or (byte)'<'))
            {
                return key.Length;
            }
        }

        return null;
    }

    /// <summary>Стереть строку, начинающуюся в <paramref name="at"/>; вернуть позицию после неё или at, если строки нет.</summary>
    private static int BlankValue(Span<byte> data, int at)
    {
        if (at >= data.Length)
        {
            return at;
        }

        if (data[at] == '(')
        {
            var depth = 1;
            var j = at + 1;
            while (j < data.Length && depth > 0)
            {
                switch (data[j])
                {
                    case (byte)'\\':
                        j += 2;
                        continue;
                    case (byte)'(':
                        depth++;
                        break;
                    case (byte)')':
                        depth--;
                        break;
                }

                j++;
            }

            if (depth != 0)
            {
                return at;
            }

            data[(at + 1)..(j - 1)].Fill((byte)' ');
            return j;
        }

        if (data[at] == '<' && at + 1 < data.Length && data[at + 1] != '<')
        {
            var close = data[at..].IndexOf((byte)'>');
            if (close < 0)
            {
                return at;
            }

            // Пробелы внутри шестнадцатеричной строки игнорируются: получится пустая строка.
            data[(at + 1)..(at + close)].Fill((byte)' ');
            return at + close + 1;
        }

        return at;
    }

    /// <summary>Ключевое слово stream (не хвост endstream) и перевод строки после него.</summary>
    private static bool IsStreamStart(ReadOnlySpan<byte> data, int at, out int bodyStart)
    {
        bodyStart = 0;
        if (data[at] != 's' || !data[at..].StartsWith("stream"u8) || (at > 0 && char.IsAsciiLetter((char)data[at - 1])))
        {
            return false;
        }

        var next = at + "stream".Length;
        if (next < data.Length && (data[next] == '\n' || data[next] == '\r'))
        {
            bodyStart = next;
            return true;
        }

        return false;
    }

    private static bool IsWhite(byte value) => value is (byte)' ' or (byte)'\n' or (byte)'\r' or (byte)'\t' or (byte)'\f' or 0;

    private static int IndexOf(ReadOnlySpan<byte> data, ReadOnlySpan<byte> value, int from)
    {
        if (from >= data.Length)
        {
            return -1;
        }

        var found = data[from..].IndexOf(value);
        return found < 0 ? -1 : from + found;
    }
}
