using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using PromoBirzha.Infrastructure.Files;
using static PromoBirzha.Api.IntegrationTests.MoneyTestKit;
using static PromoBirzha.Api.IntegrationTests.ProfileTestKit;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>
/// Файлы настоящим путём: ссылка → PUT прямо в MinIO → «готово» → проверка из очереди → показ по короткой ссылке.
/// Нужен Docker (PostgreSQL, RabbitMQ, MinIO); антивирус — FakeVirusScanner.
/// </summary>
[Collection(MessagingCollection.Name)]
[Trait("Category", "Docker")]
public sealed class FilesTests(MessagingFixture messaging)
{
    /// <summary>Маленький JPEG с EXIF (координаты в APP1): данные изображения не важны — мы их не декодируем.</summary>
    internal static byte[] JpegWithExif()
    {
        var exif = Encoding.ASCII.GetBytes("Exif\0\0GPSLatitude=41.311081;GPSLongitude=69.240562;Model=iPhone");
        var bytes = new List<byte> { 0xFF, 0xD8, 0xFF, 0xE1, 0, (byte)(exif.Length + 2) };
        bytes.AddRange(exif);
        bytes.AddRange([0xFF, 0xDB, 0x00, 0x04, 0x00, 0x01]);
        bytes.AddRange([0xFF, 0xDA, 0x00, 0x04, 0x01, 0x00, 0x12, 0x34, 0x56, 0x78, 0xFF, 0xD9]);
        return bytes.ToArray();
    }

    /// <summary>Минимальный MP4: ftyp + moov/mvhd (версия 0) с длиной в секундах + mdat.</summary>
    internal static byte[] Mp4(int seconds)
    {
        static byte[] Box(string type, byte[] body)
        {
            var box = new byte[8 + body.Length];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
            Encoding.ASCII.GetBytes(type).CopyTo(box, 4);
            body.CopyTo(box, 8);
            return box;
        }

        var mvhd = new byte[100];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(mvhd.AsSpan(12), 1000);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(mvhd.AsSpan(16), (uint)(seconds * 1000));
        return [.. Box("ftyp", Encoding.ASCII.GetBytes("isom\0\0\0\0isommp41")), .. Box("moov", Box("mvhd", mvhd)), .. Box("mdat", new byte[256])];
    }

    internal static byte[] Pdf(string body = "Макет поста, версия 2") =>
        Encoding.UTF8.GetBytes($"%PDF-1.4\n% {body}\n%%EOF\n");

    private static readonly HttpClient Storage = new();

    /// <summary>Начать загрузку, положить байты в хранилище по ссылке и сказать «готово».</summary>
    internal static async Task<string> UploadAsync(ApiFactory api, AuthClient client, string token, string purpose, string fileName, string contentType, byte[] content)
    {
        await api.Services.GetRequiredService<IObjectStorage>().EnsureBucketAsync(CancellationToken.None);
        var start = await client.SendAsync(HttpMethod.Post, "/api/files", token, new { purpose, fileName, contentType, size = content.Length });
        Assert.Equal(HttpStatusCode.Created, start.StatusCode);
        var upload = await JsonAsync(start);
        var id = upload.GetProperty("id").GetString()!;

        using var put = new HttpRequestMessage(HttpMethod.Put, upload.GetProperty("uploadUrl").GetString()) { Content = new ByteArrayContent(content) };
        foreach (var header in upload.GetProperty("uploadHeaders").EnumerateObject())
        {
            put.Content.Headers.TryAddWithoutValidation(header.Name, header.Value.GetString());
        }

        var stored = await Storage.SendAsync(put);
        Assert.True(stored.IsSuccessStatusCode, $"MinIO ответил {(int)stored.StatusCode}: {await stored.Content.ReadAsStringAsync()}");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(HttpMethod.Post, $"/api/files/{id}/complete", token)).StatusCode);
        return id;
    }

    internal static Task<JsonElement> WaitCheckedAsync(AuthClient client, string token, string fileId) =>
        Eventually.WaitAsync(
            async () => await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/files/{fileId}", token)),
            file => file.GetProperty("status").GetString() is "ready" or "rejected",
            "проверка файла");

    /// <summary>Пройти по /content: 302 на хранилище и забрать байты оттуда.</summary>
    private static async Task<(HttpResponseMessage Redirect, byte[]? Body)> ContentAsync(ApiFactory api, string fileId, string? token)
    {
        using var noRedirect = api.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/files/{fileId}/content");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        var response = await noRedirect.SendAsync(request);
        if (response.StatusCode != HttpStatusCode.Redirect)
        {
            return (response, null);
        }

        return (response, await Storage.GetByteArrayAsync(response.Headers.Location));
    }

    [Fact]
    public async Task An_avatar_is_checked_cleaned_of_location_and_shown_to_everyone()
    {
        await using var api = messaging.CreateApi();
        var client = new AuthClient(api);
        var offer = await BloggerAsync(client, 500_000);
        var token = offer.Blogger.Token;

        var original = JpegWithExif();
        var fileId = await UploadAsync(api, client, token, "avatar", "../../me at cafe.JPG", "image/jpeg", original);
        var file = await WaitCheckedAsync(client, token, fileId);
        Assert.Equal("ready", file.GetProperty("status").GetString());
        Assert.Equal("me at cafe.jpg", file.GetProperty("fileName").GetString());
        Assert.True(api.Antivirus.Scans > 0);

        // Ещё не стоит на профиле — виден только владельцу.
        Assert.Equal(HttpStatusCode.NotFound, (await ContentAsync(api, fileId, null)).Redirect.StatusCode);

        var profile = await JsonAsync(await client.SendAsync(HttpMethod.Put, "/api/blogger/profile/avatar", token, new { fileId }));
        Assert.Equal($"/api/files/{fileId}/content", profile.GetProperty("avatarUrl").GetString());
        var publicProfile = await JsonAsync(await client.Http.GetAsync($"/api/bloggers/{offer.ProfileId}"));
        Assert.Equal($"/api/files/{fileId}/content", publicProfile.GetProperty("avatarUrl").GetString());

        var (redirect, body) = await ContentAsync(api, fileId, null);
        Assert.Equal(HttpStatusCode.Redirect, redirect.StatusCode);
        Assert.NotNull(body);
        Assert.DoesNotContain("GPSLatitude", Encoding.ASCII.GetString(body), StringComparison.Ordinal);
        Assert.True(body.Length < original.Length, "EXIF-блок должен быть вырезан");
        Assert.Equal(new byte[] { 0xFF, 0xD8 }, body[..2]);

        // Один файл — одно место: второй блогер не может поставить чужой файл.
        var other = await BloggerAsync(client, 500_000);
        var stolen = await client.SendAsync(HttpMethod.Put, "/api/blogger/profile/avatar", other.Blogger.Token, new { fileId });
        Assert.Equal(HttpStatusCode.NotFound, stolen.StatusCode);
    }

    [Fact]
    public async Task A_file_whose_content_lies_about_its_type_or_carries_a_virus_is_rejected()
    {
        await using var api = messaging.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);

        var fake = await UploadAsync(api, client, company.Token, "chatAttachment", "brief.png", "image/png", Pdf());
        var faked = await WaitCheckedAsync(client, company.Token, fake);
        Assert.Equal("rejected", faked.GetProperty("status").GetString());
        Assert.Equal("file.type_mismatch", faked.GetProperty("rejectReason").GetString());
        Assert.False(string.IsNullOrEmpty(faked.GetProperty("rejectMessage").GetString()));

        var infected = await UploadAsync(api, client, company.Token, "chatAttachment", "brief.pdf", "application/pdf",
            Pdf("X5O!P%@AP[4\\PZX54(P^)7CC)7}$EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*"));
        var checkedFile = await WaitCheckedAsync(client, company.Token, infected);
        Assert.Equal("file.infected", checkedFile.GetProperty("rejectReason").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await ContentAsync(api, infected, company.Token)).Redirect.StatusCode);

        // Отклонённый файл нельзя прикрепить к сообщению.
        var offer = await BloggerAsync(client, 300_000);
        await TopUpAsync(client, company, 1_000_000);
        var orderId = await PlaceOrderAsync(client, company, offer);
        var send = await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/messages", company.Token, new { clientId = Guid.NewGuid(), text = "", fileIds = new[] { infected } });
        Assert.Equal("file.not_ready", (await AuthClient.ReadProblemAsync(send)).Code);
    }

    [Fact]
    public async Task A_chat_attachment_is_seen_by_both_sides_of_the_order_and_nobody_else()
    {
        await using var api = messaging.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client, topUpSums: 1_000_000);
        var offer = await BloggerAsync(client, 300_000);
        var orderId = await PlaceOrderAsync(client, company, offer);

        var fileId = await UploadAsync(api, client, company.Token, "chatAttachment", "Макет поста.pdf", "application/pdf", Pdf());
        Assert.Equal("ready", (await WaitCheckedAsync(client, company.Token, fileId)).GetProperty("status").GetString());

        var sent = await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/messages", company.Token, new { clientId = Guid.NewGuid(), text = (string?)null, fileIds = new[] { fileId } });
        Assert.Equal(HttpStatusCode.Created, sent.StatusCode);
        var message = await JsonAsync(sent);
        Assert.Equal(string.Empty, message.GetProperty("text").GetString());
        var attachment = Assert.Single(message.GetProperty("attachments").EnumerateArray());
        Assert.Equal("Макет поста.pdf", attachment.GetProperty("fileName").GetString());

        var page = await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/orders/{orderId}/messages", offer.Blogger.Token));
        Assert.Single(page.GetProperty("items")[0].GetProperty("attachments").EnumerateArray());

        var (byBlogger, body) = await ContentAsync(api, fileId, offer.Blogger.Token);
        Assert.Equal(HttpStatusCode.Redirect, byBlogger.StatusCode);
        Assert.StartsWith("%PDF-", Encoding.UTF8.GetString(body!), StringComparison.Ordinal);
        // Порядок директив в заголовке не гарантирован — проверяем сами директивы.
        Assert.True(byBlogger.Headers.CacheControl is { Private: true, NoStore: true }, byBlogger.Headers.CacheControl?.ToString());

        var stranger = await BloggerAsync(client, 300_000);
        Assert.Equal(HttpStatusCode.NotFound, (await ContentAsync(api, fileId, stranger.Blogger.Token)).Redirect.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ContentAsync(api, fileId, null)).Redirect.StatusCode);

        // Ссылкой в JSON — для <img>/<video> на фронте: стороне заказа даём, чужому — 404, без входа — 401.
        var link = await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/files/{fileId}/link", company.Token));
        Assert.StartsWith("%PDF-", Encoding.UTF8.GetString(await Storage.GetByteArrayAsync(new Uri(link.GetProperty("url").GetString()!))), StringComparison.Ordinal);
        Assert.True(link.GetProperty("expiresAt").GetDateTime() > DateTime.UtcNow);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Get, $"/api/files/{fileId}/link", stranger.Blogger.Token)).StatusCode);
        using var anonymous = api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/files/{fileId}/link")).StatusCode);

        // Тот же файл во второе сообщение не прикрепить.
        var again = await client.SendAsync(HttpMethod.Post, $"/api/orders/{orderId}/messages", company.Token, new { clientId = Guid.NewGuid(), text = "ещё раз", fileIds = new[] { fileId } });
        Assert.Equal("file.already_used", (await AuthClient.ReadProblemAsync(again)).Code);
    }

    [Fact]
    public async Task Screenshots_of_statistics_raise_the_level_after_a_moderator_confirms_the_numbers()
    {
        await using var api = messaging.CreateApi();
        var client = new AuthClient(api);
        var admin = await AdminWithSecondFactorAsync(api, client);
        var offer = await BloggerAsync(client, 500_000);
        var token = offer.Blogger.Token;
        var shot = await UploadAsync(api, client, token, "statsProof", "stats.jpg", "image/jpeg", JpegWithExif());
        Assert.Equal("ready", (await WaitCheckedAsync(client, token, shot)).GetProperty("status").GetString());

        object Review(params string[] files) => new
        {
            subscribers = 51_200,
            averageViews = 14_800,
            statsPeriodDays = 30,
            statsPostsCount = 20,
            fileIds = files,
            note = "Скриншоты из TGStat и встроенной статистики канала.",
        };

        // Пока не подтверждено, что аккаунт свой, статистику не проверяют.
        var early = await client.SendAsync(HttpMethod.Post, $"/api/blogger/channels/{offer.ChannelId}/stats-reviews", token, Review(shot));
        Assert.Equal("stats_review.ownership_required", (await AuthClient.ReadProblemAsync(early)).Code);

        await client.SendAsync(HttpMethod.Post, $"/api/blogger/channels/{offer.ChannelId}/ownership-check", token);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(HttpMethod.Post, $"/api/moderation/ownership/{offer.ChannelId}/approve", admin)).StatusCode);

        Assert.Equal("stats_review.files_required", (await AuthClient.ReadProblemAsync(
            await client.SendAsync(HttpMethod.Post, $"/api/blogger/channels/{offer.ChannelId}/stats-reviews", token, Review()))).Code);

        var submitted = await client.SendAsync(HttpMethod.Post, $"/api/blogger/channels/{offer.ChannelId}/stats-reviews", token, Review(shot));
        Assert.Equal(HttpStatusCode.Created, submitted.StatusCode);
        var reviewId = (await JsonAsync(submitted)).GetProperty("id").GetString();
        var twice = await client.SendAsync(HttpMethod.Post, $"/api/blogger/channels/{offer.ChannelId}/stats-reviews", token, Review(shot));
        Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);

        var queue = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/moderation/stats-reviews", admin));
        var pending = queue.EnumerateArray().Single(r => r.GetProperty("id").GetString() == reviewId);
        Assert.Equal("declared", pending.GetProperty("current").GetProperty("statsLevel").GetString());
        var proof = Assert.Single(pending.GetProperty("review").GetProperty("files").EnumerateArray());
        Assert.Equal(HttpStatusCode.Redirect, (await ContentAsync(api, proof.GetProperty("id").GetString()!, admin)).Redirect.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(HttpMethod.Get, "/api/moderation/stats-reviews", token)).StatusCode);

        // Модератор подтверждает то, что видит на скриншоте, — просмотров чуть меньше, чем заявлено.
        var approve = await client.SendAsync(HttpMethod.Post, $"/api/moderation/stats-reviews/{reviewId}/approve", admin, new
        {
            subscribers = 51_200,
            averageViews = 14_100,
            statsPeriodDays = 30,
            statsPostsCount = 20,
        });
        Assert.Equal(HttpStatusCode.NoContent, approve.StatusCode);

        var publicProfile = await JsonAsync(await client.Http.GetAsync($"/api/bloggers/{offer.ProfileId}"));
        var stats = publicProfile.GetProperty("channels")[0].GetProperty("stats");
        Assert.Equal("screenshots", stats.GetProperty("statsLevel").GetString());
        Assert.Equal(14_100, stats.GetProperty("averageViews").GetInt64());

        var own = await JsonAsync(await client.SendAsync(HttpMethod.Get, "/api/blogger/profile", token));
        Assert.Equal("approved", own.GetProperty("channels")[0].GetProperty("latestStatsReview").GetProperty("status").GetString());

        var audit = await JsonAsync(await client.SendAsync(HttpMethod.Get, $"/api/admin/audit?action=stats.approved&targetId={offer.ChannelId}", admin));
        Assert.Single(audit.GetProperty("items").EnumerateArray());

        // Решённую заявку второй раз не решить.
        var late = await client.SendAsync(HttpMethod.Post, $"/api/moderation/stats-reviews/{reviewId}/reject", admin, new { reason = "Поздно." });
        Assert.Equal("stats_review.not_pending", (await AuthClient.ReadProblemAsync(late)).Code);
    }

    [Fact]
    public async Task Gallery_and_intro_video_are_shown_publicly_and_a_long_video_is_rejected()
    {
        await using var api = messaging.CreateApi();
        var client = new AuthClient(api);
        var offer = await BloggerAsync(client, 500_000);
        var token = offer.Blogger.Token;

        var first = await UploadAsync(api, client, token, "gallery", "feed.jpg", "image/jpeg", JpegWithExif());
        var second = await UploadAsync(api, client, token, "gallery", "story.jpg", "image/jpeg", JpegWithExif());
        await WaitCheckedAsync(client, token, first);
        await WaitCheckedAsync(client, token, second);

        var saved = await client.SendAsync(HttpMethod.Put, "/api/blogger/profile/gallery", token, new { fileIds = new[] { second, first } });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var publicProfile = await JsonAsync(await client.Http.GetAsync($"/api/bloggers/{offer.ProfileId}"));
        Assert.Equal(
            new[] { $"/api/files/{second}/content", $"/api/files/{first}/content" },
            publicProfile.GetProperty("gallery").EnumerateArray().Select(url => url.GetString()).ToArray());

        // Убрали из галереи — файл больше не виден посторонним.
        await client.SendAsync(HttpMethod.Put, "/api/blogger/profile/gallery", token, new { fileIds = new[] { second } });
        Assert.Equal(HttpStatusCode.NotFound, (await ContentAsync(api, first, null)).Redirect.StatusCode);

        var tooLong = await UploadAsync(api, client, token, "introVideo", "hello.mp4", "video/mp4", Mp4(45));
        Assert.Equal("file.too_long", (await WaitCheckedAsync(client, token, tooLong)).GetProperty("rejectReason").GetString());

        var intro = await UploadAsync(api, client, token, "introVideo", "hello.mp4", "video/mp4", Mp4(20));
        Assert.Equal("ready", (await WaitCheckedAsync(client, token, intro)).GetProperty("status").GetString());
        var withVideo = await JsonAsync(await client.SendAsync(HttpMethod.Put, "/api/blogger/profile/intro-video", token, new { fileId = intro }));
        Assert.Equal($"/api/files/{intro}/content", withVideo.GetProperty("introVideoUrl").GetString());
    }

    [Fact]
    public async Task Uploads_are_limited_by_purpose_type_size_and_role()
    {
        await using var api = messaging.CreateApi();
        var client = new AuthClient(api);
        var blogger = await BloggerWithProfileAsync(client);
        var company = await SignInAsync(client, "company");

        async Task<string?> StartAsync(string token, object body) =>
            (await AuthClient.ReadProblemAsync(await client.SendAsync(HttpMethod.Post, "/api/files", token, body))).Code;

        Assert.Equal("file.type_not_allowed", await StartAsync(blogger, new { purpose = "avatar", fileName = "a.gif", contentType = "image/gif", size = 1000 }));
        Assert.Equal("file.type_not_allowed", await StartAsync(blogger, new { purpose = "avatar", fileName = "a.mp4", contentType = "video/mp4", size = 1000 }));
        Assert.Equal("file.too_large", await StartAsync(blogger, new { purpose = "avatar", fileName = "a.jpg", contentType = "image/jpeg", size = 6 * 1024 * 1024 }));
        Assert.Equal("file.purpose_forbidden", await StartAsync(company, new { purpose = "avatar", fileName = "a.jpg", contentType = "image/jpeg", size = 1000 }));
        Assert.Equal("file.purpose_forbidden", await StartAsync(blogger, new { purpose = "companyLogo", fileName = "a.jpg", contentType = "image/jpeg", size = 1000 }));

        var started = await JsonAsync(await client.SendAsync(HttpMethod.Post, "/api/files", blogger, new { purpose = "statsProof", fileName = "screen.mp4", contentType = "video/mp4", size = 50L * 1024 * 1024 }));
        Assert.Equal(100L * 1024 * 1024, started.GetProperty("maxSize").GetInt64());
        var id = started.GetProperty("id").GetString();

        // «Готово» без загрузки — честная ошибка; чужой файл — 404.
        Assert.Equal("file.not_uploaded", (await AuthClient.ReadProblemAsync(await client.SendAsync(HttpMethod.Post, $"/api/files/{id}/complete", blogger))).Code);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Post, $"/api/files/{id}/complete", company)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Get, $"/api/files/{id}", company)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.Http.PostAsJsonAsync("/api/files", new { purpose = "avatar" })).StatusCode);
    }

    [Fact]
    public async Task The_janitor_removes_files_that_were_never_attached()
    {
        await using var api = messaging.CreateApi();
        var client = new AuthClient(api);
        var company = await CompanyAsync(client);
        var kept = await UploadAsync(api, client, company.Token, "companyLogo", "logo.jpg", "image/jpeg", JpegWithExif());
        var dropped = await UploadAsync(api, client, company.Token, "chatAttachment", "old.pdf", "application/pdf", Pdf());
        await WaitCheckedAsync(client, company.Token, kept);
        await WaitCheckedAsync(client, company.Token, dropped);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(HttpMethod.Put, "/api/company/profile/logo", company.Token, new { fileId = kept })).StatusCode);

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var swept = await FilesJanitor.SweepAsync(scope.ServiceProvider, new StorageOptions { OrphanHours = 1 }, DateTimeOffset.UtcNow.AddHours(2), CancellationToken.None);
            Assert.True(swept >= 1);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(HttpMethod.Get, $"/api/files/{dropped}", company.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(HttpMethod.Get, $"/api/files/{kept}", company.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await ContentAsync(api, kept, null)).Redirect.StatusCode);
    }
}
