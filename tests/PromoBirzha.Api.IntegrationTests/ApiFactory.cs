using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PromoBirzha.Application.Abstractions;
using PromoBirzha.Infrastructure.Files;
using PromoBirzha.Infrastructure.Identity;
using PromoBirzha.Infrastructure.Payments.Providers;
using PromoBirzha.Infrastructure.Telegram;
using Serilog.Core;
using Serilog.Events;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>
/// API в окружении Testing. По умолчанию все зависимости указывают на закрытый порт,
/// чтобы тесты, которым инфраструктура не нужна, не требовали Docker.
/// Перед первым обращением к фабрике можно поменять <see cref="Settings"/>.
/// Письма не уходят по SMTP, а складываются в <see cref="Emails"/> (сразу, без очереди)
/// или — при <see cref="CaptureOutbox"/> = false — проходят outbox и RabbitMQ и попадают в <see cref="Sent"/>.
/// Telegram подменён на <see cref="Telegram"/>. Очередь по умолчанию выключена (Messaging:Enabled = false).
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public CollectingSink Logs { get; } = new();

    public CapturingEmailOutbox Emails { get; } = new();

    public CapturingEmailSender Sent { get; } = new();

    public FakeTelegramBot Telegram { get; } = new();

    public FakeVirusScanner Antivirus { get; } = new();

    /// <summary>Click Merchant API без сети: принимает чеки и отдаёт ссылку на них.</summary>
    public FakeClickMerchantApi ClickApi { get; } = new();

    /// <summary>База утечек без сети: «утёк» только <see cref="FakeBreachedPasswords.Leaked"/>.</summary>
    public FakeBreachedPasswords Breaches { get; } = new();

    /// <summary>Google без сети: код из адреса возврата — это ключ к <see cref="FakeGoogle.People"/>.</summary>
    public FakeGoogle Google { get; } = new();

    /// <summary>true — письма перехватываются до outbox; false — идут настоящим путём через очередь.</summary>
    public bool CaptureOutbox { get; set; } = true;

    public Dictionary<string, string?> Settings { get; } = new()
    {
        ["ConnectionStrings:Postgres"] = "Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x;Timeout=2",
        ["ConnectionStrings:Redis"] = "127.0.0.1:1",
        ["Infrastructure:RabbitMqUri"] = "amqp://x:x@127.0.0.1:1/",
        ["Infrastructure:MinioEndpoint"] = "http://127.0.0.1:1",

        // Сроки заказов тесты проверяют сами (IOrderService.SweepAsync), фоновая задача не мешает.
        ["Orders:BackgroundSweep"] = "false",

        // Статистика считается по запросу и каждый раз заново: тест сразу видит свои сделки (ADR 0028).
        ["Stats:BackgroundRefresh"] = "false",
        ["Stats:RefreshMinutes"] = "0",

        // Без брокера: события копятся в outbox. Тесты очереди включают её сами (MessagingFixture).
        ["Messaging:Enabled"] = "false",

        // Хранилище — MinIO из MessagingFixture; антивирус подменён на FakeVirusScanner.
        ["Storage:AccessKey"] = "promobirzha",
        ["Storage:SecretKey"] = "promobirzha_test",
        ["Antivirus:Mode"] = "Off",

        // Все способы оплаты: по умолчанию пополнение — Sandbox (первый), Payme и Click — с тестовыми ключами.
        // Сверку тесты запускают сами (POST /api/admin/payments/reconciliation).
        ["Payments:Methods:0"] = "Sandbox",
        ["Payments:Methods:1"] = "Payme",
        ["Payments:Methods:2"] = "Click",
        ["Payments:ReconcileHour"] = "-1",
        ["Payme:MerchantId"] = TestPayme.MerchantId,
        ["Payme:Key"] = TestPayme.Key,
        ["Payme:Test"] = "true",
        ["Click:ServiceId"] = "41000",
        ["Click:MerchantId"] = "27000",
        ["Click:MerchantUserId"] = "51000",
        ["Click:SecretKey"] = TestClick.SecretKey,
        ["Google:ClientId"] = "test-client.apps.googleusercontent.com",
        ["Google:ClientSecret"] = "test-google-secret-not-real",
        ["Fiscal:Enabled"] = "true",
        ["Fiscal:Ikpu"] = "10305008002000000",
        ["Fiscal:PackageCode"] = "1545643",
        ["Fiscal:Units"] = "241092",
        ["Fiscal:Tin"] = "309876543",
    };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(Settings));
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<ILogEventSink>(Logs);
            if (CaptureOutbox)
            {
                services.RemoveAll<IEmailOutbox>();
                services.AddSingleton<IEmailOutbox>(Emails);
            }

            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Sent);
            services.RemoveAll<ITelegramBot>();
            services.AddSingleton<ITelegramBot>(Telegram);
            services.RemoveAll<IVirusScanner>();
            services.AddSingleton<IVirusScanner>(Antivirus);
            services.RemoveAll<IClickMerchantApi>();
            services.AddSingleton<IClickMerchantApi>(ClickApi);
            services.RemoveAll<IGoogleTokens>();
            services.AddSingleton<IGoogleTokens>(Google);
            services.RemoveAll<IBreachedPasswords>();
            services.AddSingleton<IBreachedPasswords>(Breaches);
        });
    }
}

public sealed class CollectingSink : ILogEventSink
{
    private readonly ConcurrentQueue<LogEvent> _events = new();

    public IReadOnlyCollection<LogEvent> Events => _events.ToArray();

    public void Emit(LogEvent logEvent) => _events.Enqueue(logEvent);
}

public sealed class CapturingEmailOutbox : IEmailOutbox
{
    private readonly ConcurrentQueue<EmailMessage> _messages = new();

    public IReadOnlyCollection<EmailMessage> Messages => _messages.ToArray();

    public void Enqueue(EmailMessage message) => _messages.Enqueue(message);

    public IReadOnlyList<EmailMessage> To(string email) =>
        Messages.Where(m => string.Equals(m.To, email, StringComparison.OrdinalIgnoreCase)).ToList();
}

/// <summary>Письма, которые дошли до отправки через очередь.</summary>
public sealed class CapturingEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<EmailMessage> _messages = new();

    public IReadOnlyCollection<EmailMessage> Messages => _messages.ToArray();

    private int _failuresLeft;

    /// <summary>Следующие <paramref name="times"/> отправок упадут — для проверки повторов.</summary>
    public void FailNext(int times) => Volatile.Write(ref _failuresLeft, times);

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        if (Interlocked.Decrement(ref _failuresLeft) >= 0)
        {
            throw new InvalidOperationException("SMTP недоступен (тест)");
        }

        _messages.Enqueue(message);
        return Task.CompletedTask;
    }

    public IReadOnlyList<EmailMessage> To(string email) =>
        Messages.Where(m => string.Equals(m.To, email, StringComparison.OrdinalIgnoreCase)).ToList();
}

/// <summary>Бот без сети: запоминает, что отправлено, и может «быть заблокирован» в чате.</summary>
public sealed class FakeTelegramBot : ITelegramBot
{
    private readonly ConcurrentQueue<(long ChatId, string Text)> _sent = new();

    public ConcurrentDictionary<long, bool> BlockedChats { get; } = new();

    public IReadOnlyCollection<(long ChatId, string Text)> Sent => _sent.ToArray();

    public bool Enabled => true;

    public Task<TelegramSendResult> SendMessageAsync(long chatId, string text, CancellationToken cancellationToken)
    {
        if (BlockedChats.ContainsKey(chatId))
        {
            return Task.FromResult(TelegramSendResult.Blocked);
        }

        _sent.Enqueue((chatId, text));
        return Task.FromResult(TelegramSendResult.Sent);
    }

    public Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(long offset, int timeoutSeconds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<TelegramUpdate>>([]);

    public IReadOnlyList<string> To(long chatId) => Sent.Where(m => m.ChatId == chatId).Select(m => m.Text).ToList();
}

internal static class Eventually
{
    /// <summary>Ждать, пока условие станет истинным: очередь работает асинхронно.</summary>
    public static async Task<T> WaitAsync<T>(Func<Task<T>> probe, Func<T, bool> done, string what, int timeoutSeconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (true)
        {
            var value = await probe();
            if (done(value))
            {
                return value;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new Xunit.Sdk.XunitException($"Не дождались: {what}");
            }

            await Task.Delay(100);
        }
    }

    public static Task<T> WaitAsync<T>(Func<T> probe, Func<T, bool> done, string what, int timeoutSeconds = 20) =>
        WaitAsync(() => Task.FromResult(probe()), done, what, timeoutSeconds);
}

/// <summary>Антивирус без clamd: «находит» тестовую строку EICAR и считает проверки.</summary>
public sealed class FakeVirusScanner : IVirusScanner
{
    private int _scans;

    public int Scans => Volatile.Read(ref _scans);

    public async Task<ScanResult> ScanAsync(Stream content, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _scans);
        using var copy = new MemoryStream();
        await content.CopyToAsync(copy, cancellationToken);
        var text = System.Text.Encoding.ASCII.GetString(copy.ToArray());
        return text.Contains("EICAR-STANDARD-ANTIVIRUS-TEST-FILE", StringComparison.Ordinal)
            ? new ScanResult(true, "Eicar-Test-Signature")
            : ScanResult.Clean;
    }
}

/// <summary>Тестовые ключи — не настоящие, только для тестов.</summary>
public static class TestPayme
{
    public const string MerchantId = "65f0c0ffee0000000000beef";
    public const string Key = "test-payme-key-not-real";
}

public static class TestClick
{
    public const string SecretKey = "test-click-secret-not-real";
}

/// <summary>Click Merchant API без сети. <see cref="Reject"/> — отвечать ошибкой на отправку чека.</summary>
public sealed class FakeClickMerchantApi : IClickMerchantApi
{
    private readonly ConcurrentDictionary<long, IReadOnlyList<ClickFiscalItem>> _submitted = new();

    public bool Reject { get; set; }

    public IReadOnlyDictionary<long, IReadOnlyList<ClickFiscalItem>> Submitted => _submitted;

    public static string QrFor(long paymentId) => $"https://ofd.soliq.uz/check?t=TEST&r={paymentId}";

    public Task<ClickApiResult> SubmitItemsAsync(long paymentId, IReadOnlyList<ClickFiscalItem> items, long receivedCard, CancellationToken cancellationToken)
    {
        if (Reject)
        {
            return Task.FromResult(new ClickApiResult(-5002, "Неверный ИКПУ"));
        }

        _submitted[paymentId] = items;
        return Task.FromResult(new ClickApiResult(0, "Success"));
    }

    public Task<string?> GetQrCodeUrlAsync(long paymentId, CancellationToken cancellationToken) =>
        Task.FromResult(_submitted.ContainsKey(paymentId) ? QrFor(paymentId) : null);
}

/// <summary>Вместо обмена кода у Google: кто «вошёл» по этому коду. Неизвестный код — отказ.</summary>
public sealed class FakeGoogle : IGoogleTokens
{
    public ConcurrentDictionary<string, GoogleIdentity> People { get; } = new();

    public Task<GoogleIdentity?> ExchangeAsync(string code, GoogleState state, string redirectUri, CancellationToken cancellationToken) =>
        Task.FromResult(People.GetValueOrDefault(code));
}

/// <summary>Проверка по базе утечек без сети. <see cref="Unavailable"/> = true — сервис «не ответил».</summary>
public sealed class FakeBreachedPasswords : IBreachedPasswords
{
    public const string Leaked = "leaked-password-2024";

    public bool Unavailable { get; set; }

    public Task<bool?> IsBreachedAsync(string password, CancellationToken ct) =>
        Task.FromResult<bool?>(Unavailable ? null : password == Leaked);
}
