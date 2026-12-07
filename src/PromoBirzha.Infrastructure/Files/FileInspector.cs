using System.Buffers.Binary;
using PromoBirzha.Domain.Files;

namespace PromoBirzha.Infrastructure.Files;

public sealed record InspectionResult(bool Accepted, string? RejectCode)
{
    public static readonly InspectionResult Ok = new(true, null);

    public static InspectionResult Reject(string code) => new(false, code);
}

/// <summary>
/// Проверка содержимого и очистка. Тип определяется по первым байтам и должен совпасть с заявленным.
/// Из фото убираются метаданные (EXIF с координатами и моделью телефона, XMP, IPTC, текстовые блоки): сами пиксели
/// не перекодируются, поэтому качество не теряется. В MP4 и PDF метаданные стираются на месте, без изменения
/// длины файла (<see cref="Mp4Metadata"/>, <see cref="PdfMetadata"/>): для них <c>destination</c> должен
/// поддерживать перемотку и запись — как временный файл у сканера.
/// </summary>
public static class FileInspector
{
    /// <summary>Фото больше этого в память целиком не читаем — такие не пропускает и политика размеров.</summary>
    private const int MaxImageBytes = 16 * 1024 * 1024;

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Тип по первым байтам или null, если формат не из тех, что принимаем.</summary>
    public static string? Detect(ReadOnlySpan<byte> head)
    {
        if (head.Length >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF)
        {
            return FileTypes.Jpeg;
        }

        if (head.StartsWith(PngSignature))
        {
            return FileTypes.Png;
        }

        if (head.Length >= 12 && head[..4].SequenceEqual("RIFF"u8) && head[8..12].SequenceEqual("WEBP"u8))
        {
            return FileTypes.Webp;
        }

        if (head.Length >= 5 && head[..5].SequenceEqual("%PDF-"u8))
        {
            return FileTypes.Pdf;
        }

        if (head.Length >= 12 && head[4..8].SequenceEqual("ftyp"u8))
        {
            return FileTypes.Mp4;
        }

        return null;
    }

    /// <summary>Проверить <paramref name="source"/> и записать очищенную копию в <paramref name="destination"/>.</summary>
    public static async Task<InspectionResult> InspectAsync(Stream source, string declaredType, Stream destination, CancellationToken cancellationToken)
    {
        var head = new byte[16];
        var headLength = await source.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, cancellationToken);
        if (Detect(head.AsSpan(0, headLength)) is not { } detected)
        {
            return InspectionResult.Reject(FileRejection.TypeMismatch);
        }

        if (detected != declaredType)
        {
            return InspectionResult.Reject(FileRejection.TypeMismatch);
        }

        if (!FileTypes.IsImage(detected))
        {
            var start = destination.CanSeek ? destination.Position : 0;
            await destination.WriteAsync(head.AsMemory(0, headLength), cancellationToken);
            await source.CopyToAsync(destination, cancellationToken);
            if (start != 0)
            {
                // Очистка на месте считает файл с начала потока; сканер всегда пишет в пустой файл.
                return InspectionResult.Ok;
            }

            if (detected == FileTypes.Mp4)
            {
                return await Mp4Metadata.StripAsync(destination, cancellationToken)
                    ? InspectionResult.Ok
                    : InspectionResult.Reject(FileRejection.Corrupt);
            }

            await PdfMetadata.StripAsync(destination, cancellationToken);
            return InspectionResult.Ok;
        }

        using var buffer = new MemoryStream();
        await buffer.WriteAsync(head.AsMemory(0, headLength), cancellationToken);
        await CopyLimitedAsync(source, buffer, MaxImageBytes, cancellationToken);
        if (buffer.Length > MaxImageBytes)
        {
            return InspectionResult.Reject(FileRejection.TooLarge);
        }

        var cleaned = detected switch
        {
            FileTypes.Jpeg => StripJpeg(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)),
            FileTypes.Png => StripPng(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)),
            _ => StripWebp(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)),
        };
        if (cleaned is null)
        {
            return InspectionResult.Reject(FileRejection.Corrupt);
        }

        await destination.WriteAsync(cleaned, cancellationToken);
        return InspectionResult.Ok;
    }

    /// <summary>
    /// JPEG: сегменты до начала данных изображения (SOS). Убираем APP1 (EXIF, XMP), APP13 (IPTC) и COM;
    /// APP2 с цветовым профилем оставляем — без него цвета поплывут. Всё после SOS копируем как есть.
    /// </summary>
    internal static byte[]? StripJpeg(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4 || data[0] != 0xFF || data[1] != 0xD8)
        {
            return null;
        }

        var output = new MemoryStream(data.Length);
        output.Write(data[..2]);
        var position = 2;
        while (position < data.Length)
        {
            if (data[position] != 0xFF)
            {
                return null;
            }

            // Заполняющие 0xFF перед маркером допустимы.
            while (position < data.Length && data[position] == 0xFF)
            {
                position++;
            }

            if (position >= data.Length)
            {
                return null;
            }

            var marker = data[position];
            position++;

            if (marker == 0xD9)
            {
                // Конец изображения раньше данных — пустой или битый файл.
                return null;
            }

            if (marker is 0x01 or (>= 0xD0 and <= 0xD7))
            {
                output.Write([0xFF, marker]);
                continue;
            }

            if (position + 2 > data.Length)
            {
                return null;
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(data[position..]);
            if (length < 2 || position + length > data.Length)
            {
                return null;
            }

            if (marker == 0xDA)
            {
                // Начало данных изображения: дальше метаданных нет.
                output.Write([0xFF, marker]);
                output.Write(data[position..]);
                return output.ToArray();
            }

            if (marker is not (0xE1 or 0xED or 0xFE))
            {
                output.Write([0xFF, marker]);
                output.Write(data.Slice(position, length));
            }

            position += length;
        }

        return null;
    }

    /// <summary>PNG: чанки «длина, тип, данные, CRC». Убираем eXIf, tEXt, zTXt, iTXt и tIME. До IEND, остальное — мусор.</summary>
    internal static byte[]? StripPng(ReadOnlySpan<byte> data)
    {
        if (!data.StartsWith(PngSignature))
        {
            return null;
        }

        var output = new MemoryStream(data.Length);
        output.Write(PngSignature);
        var position = PngSignature.Length;
        while (position + 12 <= data.Length)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(data[position..]);
            if (length > int.MaxValue || position + 12 + (long)length > data.Length)
            {
                return null;
            }

            var type = data.Slice(position + 4, 4);
            var total = 12 + (int)length;
            var drop = type.SequenceEqual("eXIf"u8) || type.SequenceEqual("tEXt"u8) || type.SequenceEqual("zTXt"u8)
                || type.SequenceEqual("iTXt"u8) || type.SequenceEqual("tIME"u8);
            if (!drop)
            {
                output.Write(data.Slice(position, total));
            }

            position += total;
            if (type.SequenceEqual("IEND"u8))
            {
                return output.ToArray();
            }
        }

        return null;
    }

    /// <summary>WebP (RIFF): убираем чанки EXIF и «XMP », снимаем их флаги в VP8X и пересчитываем размер RIFF.</summary>
    internal static byte[]? StripWebp(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12)
        {
            return null;
        }

        var riffSize = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
        var end = (long)riffSize + 8;
        if (riffSize < 4 || end > data.Length)
        {
            return null;
        }

        var chunks = new MemoryStream(data.Length);
        chunks.Write("WEBP"u8);
        var position = 12;
        while (position + 8 <= end)
        {
            var fourCc = data.Slice(position, 4);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(data[(position + 4)..]);
            var padded = (long)size + (size & 1);
            if (position + 8 + padded > end)
            {
                return null;
            }

            var chunk = data.Slice(position, 8 + (int)padded);
            if (fourCc.SequenceEqual("VP8X"u8) && size >= 1)
            {
                var copy = chunk.ToArray();
                copy[8] &= unchecked((byte)~(0x08 | 0x04));
                chunks.Write(copy);
            }
            else if (!fourCc.SequenceEqual("EXIF"u8) && !fourCc.SequenceEqual("XMP "u8))
            {
                chunks.Write(chunk);
            }

            position += 8 + (int)padded;
        }

        if (position != end)
        {
            return null;
        }

        var output = new byte[8 + chunks.Length];
        "RIFF"u8.CopyTo(output);
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(4), (uint)chunks.Length);
        chunks.ToArray().CopyTo(output, 8);
        return output;
    }

    private static async Task CopyLimitedAsync(Stream source, Stream destination, long limit, CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
        {
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            if (destination.Length > limit)
            {
                return;
            }
        }
    }
}
