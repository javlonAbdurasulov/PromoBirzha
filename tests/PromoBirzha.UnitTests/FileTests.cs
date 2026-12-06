using System.Buffers.Binary;
using System.Text;
using PromoBirzha.Domain.Files;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Infrastructure.Files;

namespace PromoBirzha.UnitTests;

public sealed class FileTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 9, 0, 0, TimeSpan.Zero);

    private static byte[] Jpeg(params byte[][] segments)
    {
        var bytes = new List<byte> { 0xFF, 0xD8 };
        foreach (var segment in segments)
        {
            bytes.AddRange(segment);
        }

        bytes.AddRange([0xFF, 0xDA, 0x00, 0x04, 0x01, 0x00, 0xAB, 0xCD, 0xFF, 0xD9]);
        return bytes.ToArray();
    }

    private static byte[] Segment(byte marker, string payload)
    {
        var data = Encoding.ASCII.GetBytes(payload);
        return [0xFF, marker, (byte)((data.Length + 2) >> 8), (byte)(data.Length + 2), .. data];
    }

    private static byte[] PngChunk(string type, string data)
    {
        var payload = Encoding.ASCII.GetBytes(data);
        var chunk = new byte[12 + payload.Length];
        BinaryPrimitives.WriteUInt32BigEndian(chunk, (uint)payload.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(chunk, 4);
        payload.CopyTo(chunk, 8);
        return chunk;
    }

    private static byte[] Png(params byte[][] chunks) =>
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. chunks.SelectMany(c => c), .. PngChunk("IEND", "")];

    private static byte[] WebpChunk(string fourCc, byte[] data) =>
        [.. Encoding.ASCII.GetBytes(fourCc), .. BitConverter.GetBytes((uint)data.Length), .. data, .. data.Length % 2 == 1 ? new byte[] { 0 } : []];

    private static byte[] Webp(params byte[][] chunks)
    {
        var body = chunks.SelectMany(c => c).ToArray();
        return [.. "RIFF"u8.ToArray(), .. BitConverter.GetBytes((uint)(4 + body.Length)), .. "WEBP"u8.ToArray(), .. body];
    }

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, FileTypes.Jpeg)]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, FileTypes.Png)]
    [InlineData(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31 }, FileTypes.Pdf)]
    [InlineData(new byte[] { 0, 0, 0, 0x20, 0x66, 0x74, 0x79, 0x70, 0x69, 0x73, 0x6F, 0x6D }, FileTypes.Mp4)]
    [InlineData(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 }, null)]
    [InlineData(new byte[] { 0x4D, 0x5A, 0x90, 0x00 }, null)]
    public void Type_is_read_from_the_first_bytes(byte[] head, string? expected) =>
        Assert.Equal(expected, FileInspector.Detect(head));

    [Fact]
    public void Webp_is_recognised_by_riff_and_webp_marks() =>
        Assert.Equal(FileTypes.Webp, FileInspector.Detect(Webp(WebpChunk("VP8 ", [1, 2, 3, 4]))));

    [Fact]
    public void Jpeg_loses_exif_xmp_iptc_and_comments_but_keeps_the_colour_profile_and_the_image()
    {
        var original = Jpeg(
            Segment(0xE0, "JFIF\0"),
            Segment(0xE1, "Exif\0\0GPS 41.31 69.24"),
            Segment(0xE1, "http://ns.adobe.com/xap/1.0/\0<xmp/>"),
            Segment(0xE2, "ICC_PROFILE\0sRGB"),
            Segment(0xED, "Photoshop 3.0\0IPTC"),
            Segment(0xFE, "shot on my phone"));

        var cleaned = FileInspector.StripJpeg(original)!;
        var text = Encoding.ASCII.GetString(cleaned);

        Assert.DoesNotContain("GPS", text, StringComparison.Ordinal);
        Assert.DoesNotContain("xap", text, StringComparison.Ordinal);
        Assert.DoesNotContain("IPTC", text, StringComparison.Ordinal);
        Assert.DoesNotContain("my phone", text, StringComparison.Ordinal);
        Assert.Contains("JFIF", text, StringComparison.Ordinal);
        Assert.Contains("ICC_PROFILE", text, StringComparison.Ordinal);
        Assert.Equal(original[^10..], cleaned[^10..]);
    }

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 })]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE1, 0x00, 0x40, 0x01 })]
    [InlineData(new byte[] { 0xFF, 0xD8, 0x00, 0x00 })]
    public void Broken_jpeg_is_not_accepted(byte[] data) => Assert.Null(FileInspector.StripJpeg(data));

    [Fact]
    public void Png_loses_text_time_and_exif_chunks()
    {
        var original = Png(PngChunk("IHDR", "header"), PngChunk("tEXt", "Author\0Dilnoza"), PngChunk("eXIf", "GPS"), PngChunk("tIME", "2026"), PngChunk("IDAT", "pixels"));
        var cleaned = Encoding.ASCII.GetString(FileInspector.StripPng(original)!);

        Assert.Contains("IHDR", cleaned, StringComparison.Ordinal);
        Assert.Contains("pixels", cleaned, StringComparison.Ordinal);
        Assert.Contains("IEND", cleaned, StringComparison.Ordinal);
        Assert.DoesNotContain("Dilnoza", cleaned, StringComparison.Ordinal);
        Assert.DoesNotContain("GPS", cleaned, StringComparison.Ordinal);
        Assert.DoesNotContain("tIME", cleaned, StringComparison.Ordinal);
    }

    [Fact]
    public void Png_without_an_end_is_not_accepted() =>
        Assert.Null(FileInspector.StripPng([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. PngChunk("IHDR", "header")]));

    [Fact]
    public void Webp_loses_exif_and_xmp_and_its_flags_and_keeps_a_valid_size()
    {
        var original = Webp(
            WebpChunk("VP8X", [0x2C, 0, 0, 0, 1, 0, 0, 1, 0, 0]),
            WebpChunk("VP8 ", [9, 9, 9]),
            WebpChunk("EXIF", Encoding.ASCII.GetBytes("GPS 41.31")),
            WebpChunk("XMP ", Encoding.ASCII.GetBytes("<x:xmpmeta/>")));

        var cleaned = FileInspector.StripWebp(original)!;

        Assert.DoesNotContain("GPS", Encoding.ASCII.GetString(cleaned), StringComparison.Ordinal);
        Assert.DoesNotContain("xmpmeta", Encoding.ASCII.GetString(cleaned), StringComparison.Ordinal);
        Assert.Equal((uint)(cleaned.Length - 8), BinaryPrimitives.ReadUInt32LittleEndian(cleaned.AsSpan(4)));
        Assert.Equal(0x20, cleaned[20]); // остался только флаг ICC
        Assert.Equal(FileTypes.Webp, FileInspector.Detect(cleaned));
    }

    [Fact]
    public async Task Declared_type_must_match_the_content()
    {
        using var output = new MemoryStream();
        var result = await FileInspector.InspectAsync(new MemoryStream(Jpeg()), FileTypes.Png, output, CancellationToken.None);
        Assert.Equal(FileRejection.TypeMismatch, result.RejectCode);

        var pdf = Encoding.ASCII.GetBytes("%PDF-1.7\nbody\n%%EOF");
        using var copy = new MemoryStream();
        Assert.True((await FileInspector.InspectAsync(new MemoryStream(pdf), FileTypes.Pdf, copy, CancellationToken.None)).Accepted);
        Assert.Equal(pdf, copy.ToArray());
    }

    [Fact]
    public void Policy_sets_types_and_sizes_per_purpose()
    {
        Assert.Equal(5 * FilePolicy.Megabyte, FilePolicy.MaxSize(FilePurpose.Avatar, FileTypes.Jpeg));
        Assert.Equal(0, FilePolicy.MaxSize(FilePurpose.Avatar, FileTypes.Pdf));
        Assert.Equal(100 * FilePolicy.Megabyte, FilePolicy.MaxSize(FilePurpose.StatsProof, FileTypes.Mp4));
        Assert.Equal(20 * FilePolicy.Megabyte, FilePolicy.MaxSize(FilePurpose.ChatAttachment, FileTypes.Pdf));
        Assert.Equal(0, FilePolicy.MaxSize(FilePurpose.ChatAttachment, FileTypes.Mp4));

        Assert.Equal("file.type_not_allowed", StoredFile.Create(Guid.NewGuid(), FilePurpose.Cover, "a.svg", "image/svg+xml", 10, Now).Error.Code);
        Assert.Equal("file.too_large", StoredFile.Create(Guid.NewGuid(), FilePurpose.Cover, "a.jpg", "IMAGE/JPEG", 0, Now).Error.Code);
        Assert.True(StoredFile.Create(Guid.NewGuid(), FilePurpose.Cover, "a.jpg", " IMAGE/JPEG ", 10, Now).IsSuccess);
    }

    [Theory]
    [InlineData("../../etc/passwd", "image/jpeg", "passwd.jpg")]
    [InlineData("C:\\Users\\me\\Скриншот 2026.PNG", "image/png", "Скриншот 2026.png")]
    [InlineData("evil\"name<script>.pdf", "application/pdf", "evilnamescript.pdf")]
    [InlineData("   ", "video/mp4", "file.mp4")]
    [InlineData(null, "image/webp", "file.webp")]
    public void File_names_are_cleaned(string? name, string type, string expected) =>
        Assert.Equal(expected, StoredFile.CleanName(name, type));

    [Fact]
    public void A_file_is_attached_once_only_by_its_owner_and_only_when_ready()
    {
        var owner = Guid.NewGuid();
        var file = StoredFile.Create(owner, FilePurpose.ChatAttachment, "a.pdf", FileTypes.Pdf, 100, Now).Value;
        Assert.Equal("file.not_ready", file.AttachTo(owner, FilePurpose.ChatAttachment, Guid.NewGuid(), Now).Error.Code);

        file.MarkUploaded(Now);
        file.MarkReady(100, "abc", Now);
        Assert.Equal("file.not_found", file.AttachTo(Guid.NewGuid(), FilePurpose.ChatAttachment, Guid.NewGuid(), Now).Error.Code);
        Assert.Equal("file.wrong_purpose", file.AttachTo(owner, FilePurpose.Avatar, Guid.NewGuid(), Now).Error.Code);

        var message = Guid.NewGuid();
        Assert.True(file.AttachTo(owner, FilePurpose.ChatAttachment, message, Now).IsSuccess);
        Assert.True(file.AttachTo(owner, FilePurpose.ChatAttachment, message, Now).IsSuccess);
        Assert.Equal("file.already_used", file.AttachTo(owner, FilePurpose.ChatAttachment, Guid.NewGuid(), Now).Error.Code);

        file.Reject(FileRejection.Infected);
        Assert.Equal(FileStatus.Ready, file.Status);
    }

    [Theory]
    [InlineData("stream: OK\0", false, null)]
    [InlineData("stream: Eicar-Signature FOUND\0", true, "Eicar-Signature")]
    public void Clamd_replies_are_understood(string reply, bool infected, string? signature)
    {
        var result = ClamAvScanner.Parse(reply);
        Assert.Equal(infected, result.Infected);
        Assert.Equal(signature, result.Signature);
    }

    [Fact]
    public void Clamd_errors_are_failures_not_verdicts() =>
        Assert.Throws<InvalidOperationException>(() => ClamAvScanner.Parse("INSTREAM size limit exceeded. ERROR\0"));

    [Fact]
    public async Task Clamd_instream_sends_length_prefixed_chunks_and_a_zero_terminator()
    {
        var connection = new ScriptedConnection("stream: OK\0");
        var result = await ClamAvScanner.ScanAsync(connection, new MemoryStream("hello"u8.ToArray()), CancellationToken.None);

        Assert.False(result.Infected);
        var sent = connection.Written.ToArray();
        Assert.Equal("zINSTREAM\0"u8.ToArray(), sent[..10]);
        Assert.Equal(5, BinaryPrimitives.ReadInt32BigEndian(sent.AsSpan(10)));
        Assert.Equal("hello"u8.ToArray(), sent[14..19]);
        Assert.Equal(new byte[4], sent[19..]);
    }

    [Fact]
    public void Download_names_are_safe_in_headers()
    {
        var header = S3ObjectStorage.ContentDisposition("Отчёт \"май\";\r\n.pdf", asAttachment: true);
        Assert.StartsWith("attachment; filename=\"", header, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", header, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", header, StringComparison.Ordinal);
        Assert.Contains("filename*=UTF-8''", header, StringComparison.Ordinal);
    }

    [Fact]
    public void Stats_are_confirmed_only_for_a_verified_channel_and_editing_them_drops_the_level()
    {
        var profile = BloggerProfile.Create(Guid.NewGuid(), Now);
        var stats = ChannelStats.Create(48_000, 12_000, 30, 18).Value;
        var channel = profile.AddChannel(Platform.Telegram, "dilnoza_eats", stats, "PB-ABCDEF", Now).Value;
        Assert.Equal("stats_review.ownership_required", StatsReview.Submit(channel, profile.UserId, stats, null, Now).Error.Code);

        profile.RequestOwnershipCheck(channel.Id, Now);
        channel.ApproveOwnership(Guid.NewGuid(), Now);
        var review = StatsReview.Submit(channel, profile.UserId, stats, "TGStat", Now).Value;
        var confirmed = ChannelStats.Create(48_000, 11_500, 30, 18).Value;
        Assert.True(review.Approve(channel, confirmed, Guid.NewGuid(), Now).IsSuccess);
        Assert.Equal(StatsVerification.Screenshots, channel.StatsVerification);
        Assert.Equal(11_500L, channel.AverageViews);
        Assert.Equal("stats_review.not_pending", review.Reject("поздно", Guid.NewGuid(), Now).Error.Code);

        profile.UpdateChannel(channel.Id, "dilnoza_eats", ChannelStats.Create(60_000, 20_000, 30, 18).Value, "PB-XYZXYZ", Now);
        Assert.Equal(StatsVerification.Declared, channel.StatsVerification);
    }

    /// <summary>Поток, который записывает всё отправленное и отвечает заранее заданным текстом.</summary>
    private sealed class ScriptedConnection(string reply) : Stream
    {
        private readonly MemoryStream _reply = new(Encoding.ASCII.GetBytes(reply));

        public MemoryStream Written { get; } = new();

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => _reply.Read(buffer, offset, count);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => Written.Write(buffer, offset, count);
    }
}
