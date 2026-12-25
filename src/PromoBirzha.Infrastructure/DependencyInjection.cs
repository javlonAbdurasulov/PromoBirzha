using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using PromoBirzha.Application.Abstractions;
using PromoBirzha.Application.Audit;
using PromoBirzha.Application.Auth;
using PromoBirzha.Application.Catalog;
using PromoBirzha.Application.Files;
using PromoBirzha.Application.Notifications;
using PromoBirzha.Application.Orders;
using PromoBirzha.Application.Payments;
using PromoBirzha.Application.Reviews;
using PromoBirzha.Application.Stats;
using PromoBirzha.Application.Profiles;
using PromoBirzha.Infrastructure.Audit;
using PromoBirzha.Infrastructure.Caching;
using PromoBirzha.Infrastructure.Catalog;
using PromoBirzha.Infrastructure.Email;
using PromoBirzha.Infrastructure.Files;
using PromoBirzha.Infrastructure.HealthChecks;
using PromoBirzha.Infrastructure.Identity;
using PromoBirzha.Infrastructure.Messaging;
using PromoBirzha.Infrastructure.Notifications;
using PromoBirzha.Infrastructure.Orders;
using PromoBirzha.Infrastructure.Payments;
using PromoBirzha.Infrastructure.Payments.Providers;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.Infrastructure.Profiles;
using PromoBirzha.Infrastructure.Reviews;
using PromoBirzha.Infrastructure.Stats;
using PromoBirzha.Infrastructure.Telegram;

namespace PromoBirzha.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Тег проверок, которые входят в /health/ready.</summary>
    public const string ReadyTag = "ready";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        // Options pattern: конфигурация проверяется при старте, а не при первом запросе.
        services.AddOptions<InfrastructureOptions>()
            .BindConfiguration(InfrastructureOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);

        services.AddHttpClient(MinioHealthCheck.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(3));

        // Строки подключения читаются в момент проверки, а не при регистрации:
        // так их можно подменить в тестах и через переменные окружения.
        services.AddHealthChecks()
            .AddCheck<PostgresHealthCheck>("postgres", tags: [ReadyTag])
            .AddCheck<RedisHealthCheck>("redis", tags: [ReadyTag])
            .AddCheck<RabbitMqHealthCheck>("rabbitmq", tags: [ReadyTag])
            .AddCheck<MinioHealthCheck>("minio", tags: [ReadyTag]);

        services.AddSingleton<RedisConnection>();
        services.AddSingleton<ICatalogCache, RedisCatalogCache>();
        services.AddSingleton<CatalogInvalidationInterceptor>();
        services.AddSingleton<OutboxSignal>();
        services.AddSingleton<OutboxSignalInterceptor>();

        services.AddDbContext<AppDbContext>((provider, options) => options
            .UseNpgsql(provider.GetRequiredService<IConfiguration>().GetConnectionString("Postgres"))
            .AddInterceptors(
                provider.GetRequiredService<CatalogInvalidationInterceptor>(),
                provider.GetRequiredService<OutboxSignalInterceptor>()));

        services.AddAuthServices();
        services.AddMessaging();
        services.AddEmail();
        services.AddNotifications();
        services.AddAudit();
        services.AddFiles();
        services.AddProfiles();
        services.AddPaymentsAndOrders();

        return services;
    }

    private static void AddAuthServices(this IServiceCollection services)
    {
        services.AddOptions<AuthOptions>()
            .BindConfiguration(AuthOptions.SectionName)
            .PostConfigure<IHostEnvironment>((options, environment) =>
            {
                // Локально и в тестах ключ можно не задавать: создаём случайный на время жизни процесса.
                // В остальных окружениях пустой ключ — ошибка старта (см. Validate ниже).
                if (string.IsNullOrEmpty(options.SigningKey)
                    && (environment.IsDevelopment() || environment.IsEnvironment("Testing")))
                {
                    options.SigningKey = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(64));
                }
            })
            .ValidateDataAnnotations()
            .Validate(
                options => options.GetSigningKeyBytes().Length >= AuthOptions.MinSigningKeyBytes,
                $"Auth:SigningKey должен быть строкой base64 не короче {AuthOptions.MinSigningKeyBytes} байт. Задай его переменной окружения Auth__SigningKey.")
            .ValidateOnStart();

        services.AddOptions<LegalOptions>()
            .BindConfiguration(LegalOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // Ключи Data Protection шифруют секреты 2FA. Хранение ключей в проде — см. BACKLOG.
        services.AddDataProtection().SetApplicationName("PromoBirzha");

        services.AddSingleton<PasswordHashing>();
        services.AddSingleton<AccessTokenIssuer>();
        services.AddSingleton<TwoFactorProtection>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddSingleton<UnknownEmailLockout>();

        // Пароли из утечек (ADR 0018). Выключено настройкой — проверки нет, регистрация не зависит от внешнего сервиса.
        services.AddHttpClient<PwnedPasswords>(client =>
        {
            client.BaseAddress = new Uri(PwnedPasswords.BaseUrl);
            client.Timeout = TimeSpan.FromSeconds(3);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("PromoBirzha");
        });
        services.AddScoped<IBreachedPasswords>(provider =>
            provider.GetRequiredService<IOptions<AuthOptions>>().Value.CheckBreachedPasswords
                ? provider.GetRequiredService<PwnedPasswords>()
                : new NoBreachCheck());

        // Вход через Google (ADR 0042). Не настроен — кнопки нет, остальное работает.
        services.AddOptions<GoogleOptions>().BindConfiguration(GoogleOptions.SectionName);
        services.AddSingleton<GoogleStateProtector>();
        services.AddHttpClient<IGoogleTokens, GoogleTokens>(client => client.Timeout = TimeSpan.FromSeconds(10)).RemoveAllLoggers();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<AuthOptions>>((jwt, auth) =>
            {
                var settings = auth.Value;

                // Имена claim как в токене (sub, role), без переименования в длинные URI.
                jwt.MapInboundClaims = false;
                jwt.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = settings.Issuer,
                    ValidateAudience = true,
                    ValidAudience = settings.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(settings.GetSigningKeyBytes()),
                    // Только HS256: токен с alg=none или другим алгоритмом отклоняется.
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    RequireSignedTokens = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = AccessTokenIssuer.SubjectClaim,
                    RoleClaimType = AccessTokenIssuer.RoleClaim,
                };
                jwt.Events = new JwtBearerEvents
                {
                    OnTokenValidated = SessionValidation.OnTokenValidatedAsync,

                    // WebSocket не умеет заголовок Authorization: SignalR передаёт токен в строке запроса.
                    // Берём его только для /hubs, чтобы токен не начали принимать из адреса у обычных эндпоинтов.
                    OnMessageReceived = context =>
                    {
                        if (context.HttpContext.Request.Path.StartsWithSegments("/hubs")
                            && context.Request.Query["access_token"] is { Count: 1 } token)
                        {
                            context.Token = token.ToString();
                        }

                        return Task.CompletedTask;
                    },
                };
            });
    }

    private static void AddProfiles(this IServiceCollection services)
    {
        services.AddOptions<MarketOptions>()
            .BindConfiguration(MarketOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(options => SharedKernel.Currency.FromCode(options.Currency).IsSuccess, "Market:Currency — неизвестная валюта.")
            .Validate(options => TimeZoneInfo.TryFindSystemTimeZoneById(options.DefaultTimeZone, out _), "Market:DefaultTimeZone — неизвестный часовой пояс.")
            .ValidateOnStart();

        services.AddScoped<IBloggerProfileService, BloggerProfileService>();
        services.AddScoped<ICompanyProfileService, CompanyProfileService>();
        services.AddScoped<IModerationService, ModerationService>();
        services.AddScoped<IProfileMediaService, ProfileMediaService>();
        services.AddScoped<IPortfolioService, PortfolioService>();
        services.AddScoped<IStatsReviewService, StatsReviewService>();

        services.AddOptions<CatalogOptions>()
            .BindConfiguration(CatalogOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddScoped<ICatalogService, CatalogService>();
        services.AddScoped<DemoDataSeeder>();

        // Статистика и мотивация (ADR 0028): снимок раз в час, счётчики в Redis, прогрев кэша каталога.
        services.AddOptions<StatsOptions>()
            .BindConfiguration(StatsOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<StatsCounters>();
        services.AddSingleton<StatsSnapshotStore>();
        services.AddScoped<StatsCalculator>();
        services.AddScoped<IStatsService, StatsService>();
        services.AddHostedService<StatsWorker>();
    }

    private static void AddPaymentsAndOrders(this IServiceCollection services)
    {
        services.AddOptions<PaymentsOptions>()
            .BindConfiguration(PaymentsOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate<IHostEnvironment>(
                (options, environment) => !environment.IsProduction() || !options.SandboxEnabled,
                "Payments:Methods содержит Sandbox — он зачисляет деньги без оплаты, в Production так нельзя.")
            .Validate(options => options.MinTopUpSums <= options.MaxTopUpSums, "Payments:MinTopUpSums больше MaxTopUpSums.")
            .Validate<IOptions<PaymeOptions>>(
                (options, payme) => !options.IsEnabled(PaymentMethod.Payme) || payme.Value.IsConfigured,
                "Payments:Methods содержит Payme — нужны Payme:MerchantId и Payme:Key.")
            .Validate<IOptions<ClickOptions>>(
                (options, click) => !options.IsEnabled(PaymentMethod.Click) || click.Value.IsConfigured,
                "Payments:Methods содержит Click — нужны Click:ServiceId, MerchantId, MerchantUserId и SecretKey.")
            .Validate<IOptions<FiscalOptions>, IHostEnvironment>(
                (options, fiscal, environment) => !environment.IsProduction()
                    || !(options.IsEnabled(PaymentMethod.Payme) || options.IsEnabled(PaymentMethod.Click))
                    || (fiscal.Value.Enabled && fiscal.Value.IsComplete),
                "Настоящие способы оплаты в Production требуют фискальных чеков: Fiscal:Enabled=true, Ikpu и PackageCode от бухгалтера.")

            // Проверки, которым нужны и Payments, и Fiscal, — только здесь: если Fiscal тоже заглянет в Payments,
            // настройки читают друг друга по кругу и API не стартует.
            .Validate<IOptions<FiscalOptions>>(
                (options, fiscal) => !fiscal.Value.Enabled || !options.IsEnabled(PaymentMethod.Click)
                    || (fiscal.Value.Units is > 0 && fiscal.Value.Tin is { Length: 9 } tin && tin.All(char.IsAsciiDigit)),
                "Чеки Click требуют Fiscal:Units (код единицы) и Fiscal:Tin (ИНН, 9 цифр).")
            .ValidateOnStart();

        services.AddOptions<PaymeOptions>().BindConfiguration(PaymeOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<ClickOptions>().BindConfiguration(ClickOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<FiscalOptions>()
            .BindConfiguration(FiscalOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(options => !options.Enabled || options.IsComplete, "Fiscal:Enabled=true — нужны Fiscal:Ikpu и Fiscal:PackageCode.")
            .ValidateOnStart();

        services.AddOptions<OrdersOptions>()
            .BindConfiguration(OrdersOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<RequisitesProtection>();
        services.AddScoped<LedgerBook>();
        services.AddScoped<IWalletService, WalletService>();
        services.AddScoped<IPayoutAdminService, PayoutAdminService>();

        // Payme и Click (ADR 0016): уведомления, чеки, ежедневная сверка.
        services.AddScoped<TopUpSettlement>();
        services.AddScoped<PaymeMerchantApi>();
        services.AddScoped<ClickShopApi>();
        services.AddScoped<IPaymentCallbacks, PaymentCallbacks>();
        services.AddScoped<ClickFiscalizer>();
        services.AddScoped<IReconciliationService, PaymentReconciliation>();
        services.AddHttpClient<IClickMerchantApi, ClickMerchantApi>((provider, client) =>
        {
            client.BaseAddress = new Uri(provider.GetRequiredService<IOptions<ClickOptions>>().Value.ApiBaseUrl);
            client.Timeout = TimeSpan.FromSeconds(20);
        });
        services.AddHostedService<PaymentReconciliationWorker>();
        services.AddScoped<IOrderService, OrderService>();
        services.AddScoped<IPersonalPriceService, PersonalPriceService>();
        services.AddScoped<IAdReportService, AdReportService>();
        services.AddScoped<IOrderChatService, OrderChatService>();
        services.AddScoped<IReviewService, ReviewService>();
        services.AddScoped<Application.Saved.IMyBloggersService, Saved.MyBloggersService>();
        services.AddScoped<Application.Offers.IPitchService, Offers.PitchService>();
        services.AddScoped<Application.Offers.IOfferService, Offers.OfferService>();
        services.AddScoped<Application.Tasks.IAdTaskService, Tasks.AdTaskService>();

        // Веб-слой подменяет на SignalR; без него обновления в реальном времени просто не отправляются.
        services.TryAddSingleton<IOrderRealtime, NoOrderRealtime>();
        services.AddHostedService<OrderLifecycleWorker>();
    }

    /// <summary>Transactional outbox → RabbitMQ → обработчики очередей (ADR 0014).</summary>
    private static void AddMessaging(this IServiceCollection services)
    {
        services.AddOptions<MessagingOptions>()
            .BindConfiguration(MessagingOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<RabbitMqConnection>();
        services.AddScoped<Outbox>();
        services.AddSingleton<EmailSealing>();

        // Публикатор и обработчики живут в процессе API. Выключаются настройкой Messaging:Enabled=false.
        services.AddSingleton<IHostedService>(provider => Gate(provider, ActivatorUtilities.CreateInstance<OutboxPublisher>(provider)));
        services.AddSingleton<IHostedService>(provider => Gate(provider, ActivatorUtilities.CreateInstance<EmailConsumer>(provider)));
        services.AddSingleton<IHostedService>(provider => Gate(provider, ActivatorUtilities.CreateInstance<InAppNotificationConsumer>(provider)));
        services.AddSingleton<IHostedService>(provider => Gate(provider, ActivatorUtilities.CreateInstance<TelegramNotificationConsumer>(provider)));
        services.AddSingleton<IHostedService>(provider => Gate(provider, ActivatorUtilities.CreateInstance<ClickFiscalConsumer>(provider)));
    }

    private static void AddFiles(this IServiceCollection services)
    {
        services.AddOptions<StorageOptions>()
            .BindConfiguration(StorageOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(
                options => string.IsNullOrEmpty(options.PublicUrl) || Uri.TryCreate(options.PublicUrl, UriKind.Absolute, out _),
                "Storage:PublicUrl — полный адрес хранилища, который видит браузер (например, https://files.example.uz).")
            .ValidateOnStart();

        services.AddOptions<AntivirusOptions>()
            .BindConfiguration(AntivirusOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate<IHostEnvironment>(
                (options, environment) => options.Mode == AntivirusMode.ClamAv || environment.IsDevelopment() || environment.IsEnvironment("Testing"),
                "Antivirus:Mode=Off допустим только в разработке: файлы пользователей проверяются антивирусом всегда.")
            .ValidateOnStart();

        services.AddSingleton<IObjectStorage, S3ObjectStorage>();
        services.AddSingleton<IVirusScanner>(provider =>
            provider.GetRequiredService<IOptions<AntivirusOptions>>().Value.Mode == AntivirusMode.ClamAv
                ? ActivatorUtilities.CreateInstance<ClamAvScanner>(provider)
                : (IVirusScanner)ActivatorUtilities.CreateInstance<NoVirusScanner>(provider));
        services.AddScoped<IFileService, FileService>();
        services.AddScoped<FileScanner>();
        services.AddHostedService<StorageBootstrap>();
        services.AddSingleton<IHostedService>(provider => Gate(provider, ActivatorUtilities.CreateInstance<FileScanConsumer>(provider)));
        services.AddSingleton<IHostedService>(provider => Gate(provider, ActivatorUtilities.CreateInstance<FilesJanitor>(provider)));
    }

    private static IHostedService Gate(IServiceProvider provider, BackgroundService service) =>
        provider.GetRequiredService<IOptions<MessagingOptions>>().Value.Enabled ? service : new DisabledHostedService();

    private sealed class DisabledHostedService : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private static void AddEmail(this IServiceCollection services)
    {
        services.AddOptions<EmailOptions>()
            .BindConfiguration(EmailOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddScoped<IEmailOutbox, OutboxEmailWriter>();
        services.AddSingleton<IEmailSender, SmtpEmailSender>();
    }

    private static void AddNotifications(this IServiceCollection services)
    {
        services.AddOptions<TelegramOptions>()
            .BindConfiguration(TelegramOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(
                options => !options.Enabled || (!string.IsNullOrWhiteSpace(options.BotToken) && !string.IsNullOrWhiteSpace(options.BotUsername)),
                "Telegram: при Mode=Webhook или Polling нужны BotToken и BotUsername (Telegram__BotToken — из секретов, не из git).")
            .Validate(
                options => options.Mode != TelegramMode.Webhook || options.WebhookSecret is { Length: >= 32 },
                "Telegram:WebhookSecret — не короче 32 символов при Mode=Webhook.")
            .ValidateOnStart();

        // Токен бота — в адресе запроса, поэтому журнал HttpClient для Telegram выключен целиком.
        services.AddHttpClient<ITelegramBot, TelegramBot>((provider, client) =>
            {
                client.BaseAddress = new Uri(provider.GetRequiredService<IOptions<TelegramOptions>>().Value.ApiBaseUrl);
                client.Timeout = TimeSpan.FromSeconds(40);
            })
            .RemoveAllLoggers();

        services.AddScoped<Notifier>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<ITelegramLinkService, TelegramLinkService>();
        services.AddScoped<TelegramUpdateHandler>();
        services.AddHostedService<TelegramPollingWorker>();

        // Веб-слой подменяет на SignalR.
        services.TryAddSingleton<INotificationRealtime, NoNotificationRealtime>();
    }

    private static void AddAudit(this IServiceCollection services)
    {
        // Веб-слой подменяет на сотрудника из запроса; в фоновых задачах действует «система».
        services.TryAddScoped<IAuditActor, SystemAuditActor>();
        services.AddScoped<IAuditLog, AuditLog>();
        services.AddScoped<IAuditReader, AuditReader>();
    }
}
