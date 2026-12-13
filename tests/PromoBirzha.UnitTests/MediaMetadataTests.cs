using System.Buffers.Binary;
using System.Text;
using PromoBirzha.Domain.Files;
using PromoBirzha.Infrastructure.Files;

namespace PromoBirzha.UnitTests;

public sealed class MediaMetadataTests
{
    private static byte[] Box(string type, params byte[][] children)
    {
        var body = children.SelectMany(c => c).ToArray();
        var box = new byte[8 + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(box, 4);
        body.CopyTo(box, 8);
        return box;
    }

    private static byte[] Raw(string text) => Encoding.UTF8.GetBytes(text);

    private static byte[] Video() =>
    [
        .. Box("ftyp", Raw("isom\0\0\0\0isommp41")),
        .. Box("moov",
            Box("mvhd", new byte[100]),
            Box("udta", Box("©xyz", Raw("+41.3111+069.2797/"))),
            Box("trak", Box("tkhd", new byte[84]), Box("meta", Raw("com.apple.quicktime.make Apple iPhone 15")))),
        .. Box("mdat", Raw("frames-frames-frames")),
    ];

    /// <summary>mvhd версии 0: timescale и duration — 4 байта на позициях 12 и 16 содержимого.</summary>
    private static byte[] Movie(uint timescale, uint duration)
    {
        var mvhd = new byte[100];
        BinaryPrimitives.WriteUInt32BigEndian(mvhd.AsSpan(12), timescale);
        BinaryPrimitives.WriteUInt32BigEndian(mvhd.AsSpan(16), duration);
        return [.. Box("ftyp", Raw("isom\0\0\0\0isommp41")), .. Box("moov", Box("mvhd", mvhd)), .. Box("mdat", Raw("frames"))];
    }

    [Theory]
    [InlineData(1000u, 25_000u, 25.0)]
    [InlineData(600u, 18_600u, 31.0)]
    public async Task Mp4_duration_is_read_from_mvhd(uint timescale, uint duration, double seconds) =>
        Assert.Equal(seconds, await Mp4Metadata.DurationSecondsAsync(new MemoryStream(Movie(timescale, duration)), CancellationToken.None));

    [Fact]
    public async Task Mp4_without_moov_has_no_duration() =>
        Assert.Null(await Mp4Metadata.DurationSecondsAsync(new MemoryStream(Box("ftyp", Raw("isom"))), CancellationToken.None));

    [Fact]
    public async Task Mp4_location_and_phone_model_are_zeroed_without_changing_length()
    {
        var original = Video();
        using var output = new MemoryStream();

        var result = await FileInspector.InspectAsync(new MemoryStream(original), FileTypes.Mp4, output, CancellationToken.None);

        Assert.True(result.Accepted);
        var cleaned = output.ToArray();
        Assert.Equal(original.Length, cleaned.Length);
        var text = Encoding.Latin1.GetString(cleaned);
        Assert.DoesNotContain("+41.3111", text, StringComparison.Ordinal);
        Assert.DoesNotContain("iPhone", text, StringComparison.Ordinal);
        Assert.DoesNotContain("udta", text, StringComparison.Ordinal);
        Assert.Contains("free", text, StringComparison.Ordinal);
        Assert.Contains("mvhd", text, StringComparison.Ordinal);
        Assert.EndsWith("frames-frames-frames", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mp4_with_a_box_longer_than_the_file_is_rejected_as_corrupt()
    {
        var broken = Video();
        BinaryPrimitives.WriteUInt32BigEndian(broken.AsSpan(Box("ftyp", Raw("isom\0\0\0\0isommp41")).Length), 100_000);
        using var output = new MemoryStream();

        var result = await FileInspector.InspectAsync(new MemoryStream(broken), FileTypes.Mp4, output, CancellationToken.None);

        Assert.Equal(FileRejection.Corrupt, result.RejectCode);
    }

    [Fact]
    public async Task Pdf_author_producer_and_xmp_are_blanked_but_streams_and_offsets_stay()
    {
        var pdf = Raw("""
            %PDF-1.7
            1 0 obj << /Author (Иван \(Петров\)) /Producer <4D6963726F736F6674> /Title (Макет) >> endobj
            2 0 obj << /Type /Metadata /Length 90 >> stream
            <x:xmpmeta xmlns:x="adobe:ns:meta/"><dc:creator>Иван Петров</dc:creator></x:xmpmeta>
            endstream endobj
            3 0 obj << /Length 20 >> stream
            /Author (в потоке)
            endstream endobj
            %%EOF
            """);
        using var output = new MemoryStream();

        Assert.True((await FileInspector.InspectAsync(new MemoryStream(pdf), FileTypes.Pdf, output, CancellationToken.None)).Accepted);

        var cleaned = output.ToArray();
        Assert.Equal(pdf.Length, cleaned.Length);
        var text = Encoding.UTF8.GetString(cleaned);
        Assert.DoesNotContain("Иван", text, StringComparison.Ordinal);
        Assert.DoesNotContain("4D6963", text, StringComparison.Ordinal);
        Assert.Contains("/Author (", text, StringComparison.Ordinal);
        Assert.Contains("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">", text, StringComparison.Ordinal);
        Assert.Contains("/Title (Макет)", text, StringComparison.Ordinal);
        Assert.Contains("/Author (в потоке)", text, StringComparison.Ordinal);
    }
}
