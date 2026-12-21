using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Domain.Users;
using PromoBirzha.Infrastructure.Identity;
using PromoBirzha.Infrastructure.Profiles;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Persistence;

/// <summary>
/// Демо-блогеры для локальной разработки каталога: 36 профилей с площадками, ценами и датами.
/// Включается только в Development настройкой DemoData:Seed=true. Повторный запуск ничего не добавляет.
/// Под демо-аккаунты нельзя войти: пароль случайный и нигде не сохраняется.
/// </summary>
public sealed partial class DemoDataSeeder(
    AppDbContext db,
    PasswordHashing hashing,
    IOptions<MarketOptions> market,
    TimeProvider time,
    ILogger<DemoDataSeeder> logger)
{
    public const string EmailDomain = "demo.promobirzha.local";

    private static readonly Guid DemoModerator = Guid.Parse("0190f7a4-0000-7000-8000-00000000dead");

    private static readonly string[] Names =
    [
        "Дилноза Каримова", "Азиз Рахимов", "Шахзод Юсупов", "Мадина Алиева", "Жасур Турсунов", "Нигора Саидова",
        "Отабек Хамидов", "Гульноза Эргашева", "Санжар Мирзаев", "Камола Исмоилова", "Бехзод Назаров", "Севара Убайдуллаева",
        "Фаррух Абдуллаев", "Лола Ахмедова", "Улугбек Холматов", "Зарина Каюмова", "Достон Рашидов", "Малика Усманова",
        "Шерзод Каримов", "Нодира Юлдашева", "Тимур Ашуров", "Феруза Набиева", "Акмал Собиров", "Дильшода Норматова",
        "Ислом Бахромов", "Мохира Шарипова", "Рустам Хасанов", "Ширин Мухаммадиева", "Элёр Тошпулатов", "Хилола Азимова",
        "Бобур Жураев", "Наргиза Валиева", "Сардор Ибрагимов", "Юлдуз Олимова", "Жахонгир Каримов", "Гулчехра Пулатова",
    ];

    /// <summary>Заголовок профиля и тематика из общего списка (ADR 0026).</summary>
    private static readonly (string Title, BloggerTopic Topic)[] Niches =
    [
        ("Еда и рестораны", BloggerTopic.Food), ("IT и гаджеты", BloggerTopic.Tech), ("Мода и стиль", BloggerTopic.Fashion),
        ("Красота и уход", BloggerTopic.Beauty), ("Путешествия", BloggerTopic.Travel), ("Спорт и здоровье", BloggerTopic.Fitness),
        ("Авто", BloggerTopic.Auto), ("Финансы и бизнес", BloggerTopic.Business), ("Образование", BloggerTopic.Education),
        ("Юмор", BloggerTopic.Humor), ("Мама и дети", BloggerTopic.Family), ("Недвижимость", BloggerTopic.RealEstate),
    ];

    private static readonly string[] Cities = ["Ташкент", "Ташкент", "Ташкент", "Самарканд", "Бухара", "Наманган", "Андижан", "Фергана", "Нукус"];

    private static readonly string[] Latin =
    [
        "dilnoza", "aziz", "shahzod", "madina", "jasur", "nigora", "otabek", "gulnoza", "sanjar", "kamola", "behzod", "sevara",
        "farrukh", "lola", "ulugbek", "zarina", "doston", "malika", "sherzod", "nodira", "timur", "feruza", "akmal", "dilshoda",
        "islom", "mohira", "rustam", "shirin", "elyor", "hilola", "bobur", "nargiza", "sardor", "yulduz", "jahongir", "gulchehra",
    ];

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        if (await db.Users.AnyAsync(u => u.Email.EndsWith("@" + EmailDomain), cancellationToken))
        {
            LogAlreadySeeded(logger);
            return;
        }

        var now = time.GetUtcNow();
        var today = ProfileValidation.Today(market.Value.DefaultTimeZone, now);
        var currency = market.Value.GetCurrency();

        // Фиксированное зерно: у всех разработчиков одинаковые демо-данные.
        var random = new Random(20261205);

        for (var i = 0; i < Names.Length; i++)
        {
            var user = User.Register(
                $"blogger{i + 1:00}@{EmailDomain}",
                hashing.Hash(Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24))),
                UserRole.Blogger,
                now);
            user.ConfirmEmail(now);
            db.Users.Add(user);

            var (niche, topic) = Niches[random.Next(Niches.Length)];
            var profile = BloggerProfile.Create(user.Id, now);
            profile.UpdateDetails(
                Names[i],
                niche,
                random.Next(10) == 0 ? null : Cities[random.Next(Cities.Length)],
                $"Демо-профиль для разработки. Тематика: {niche.ToLowerInvariant()}.",
                now);
            profile.SetTopics(random.Next(3) == 0 ? [topic, BloggerTopic.Lifestyle] : [topic], now);

            // Языки, «О себе» блоками и портфолио (ADR 0029) — чтобы профиль в разработке выглядел живым.
            profile.SetLanguages(random.Next(3) switch
            {
                0 => [ContentLanguage.Uzbek],
                1 => [ContentLanguage.Russian],
                _ => [ContentLanguage.Uzbek, ContentLanguage.Russian],
            }, now);
            if (random.Next(2) == 0)
            {
                profile.UpdateStory(
                    "Подписчики — в основном Ташкент, 18–35 лет.",
                    random.Next(2) == 0 ? "Evos, Korzinka, Uzum" : null,
                    "Не рекламирую ставки и алкоголь.",
                    "Текст согласую заранее, одна правка бесплатно.",
                    now);
            }

            var works = random.Next(0, 4);
            for (var work = 0; work < works; work++)
            {
                var item = PortfolioItem.Create(
                    profile.Id,
                    $"https://t.me/{Latin[i]}_telegram/{100 + work}",
                    work == 0 ? "Обзор нового места" : "Реклама для местного бренда",
                    random.Next(3_000, 60_000),
                    now);
                db.PortfolioItems.Add(item.Value);
            }

            AddChannels(profile, Latin[i], random, currency, now);

            // Даты у каждой площадки свои (ADR 0033): где-то блогер свободен, а где-то уже нет.
            foreach (var channel in profile.Channels)
            {
                profile.ReplaceAvailability([channel.Id], RandomRanges(random, today), today, now);
            }

            db.BloggerProfiles.Add(profile);
        }

        await db.SaveChangesAsync(cancellationToken);
        LogSeeded(logger, Names.Length);
    }

    private void AddChannels(BloggerProfile profile, string latin, Random random, Currency currency, DateTimeOffset now)
    {
        // У каждого Telegram; у половины ещё Instagram, у трети — TikTok, у некоторых YouTube.
        var platforms = new List<Platform> { Platform.Telegram };
        if (random.Next(2) == 0)
        {
            platforms.Add(Platform.Instagram);
        }

        if (random.Next(3) == 0)
        {
            platforms.Add(Platform.TikTok);
        }

        if (random.Next(6) == 0)
        {
            platforms.Add(Platform.YouTube);
        }

        foreach (var platform in platforms)
        {
            var subscribers = (long)Math.Round(Math.Pow(10, 3.3 + (random.NextDouble() * 2.4)));
            var views = random.Next(8) == 0 ? (long?)null : (long)(subscribers * (0.08 + (random.NextDouble() * 0.35)));
            var stats = ChannelStats.Create(subscribers, views, views is null ? null : 30, views is null ? null : random.Next(8, 40)).Value;

            var handle = platform == Platform.YouTube ? $"{latin}vlog" : $"{latin}_{platform.ToString().ToLowerInvariant()}";
            var channel = profile.AddChannel(platform, handle, stats, "PB-DEMO" + random.Next(10, 99), now).Value;

            // Аудитория со слов блогера (ADR 0030, 0033) — у половины аккаунтов, как показывает статистика площадки:
            // у Telegram — языки подписчиков, у остальных — пол, возраст группами площадки и города.
            if (random.Next(2) == 0)
            {
                var uzbek = random.Next(40, 80);
                var audience = platform == Platform.Telegram
                    ? ChannelAudience.Create(
                        platform,
                        null,
                        null,
                        null,
                        [new AudienceLanguageShare(AudienceLanguage.Uzbek, uzbek), new AudienceLanguageShare(AudienceLanguage.Russian, 100 - uzbek)])
                    : ChannelAudience.Create(
                        platform,
                        random.Next(30, 80),
                        platform == Platform.TikTok ? [34, 38, 16, 8, 4] : [3, 30, 38, 16, 7, 4, 2],
                        [new AudienceCity("Ташкент", random.Next(40, 70))]);
                channel.SetAudience(audience.Value, now);
            }

            if (random.Next(10) < 6)
            {
                profile.RequestOwnershipCheck(channel.Id, now);
                channel.ApproveOwnership(DemoModerator, now);
            }

            var drafts = PlatformRules.FormatsFor(platform)
                .Where(_ => random.Next(5) > 0)
                .Select(format => new PriceDraft(
                    format,
                    Money.Create(PriceInSums(platform, format, subscribers) * 100, currency),
                    format == AdFormat.Story ? null : (int?)(random.Next(2) == 0 ? 24 : 0),
                    format == AdFormat.Story ? null : 7,
                    null))
                .ToList();
            if (drafts.Count == 0)
            {
                drafts.Add(new PriceDraft(PlatformRules.FormatsFor(platform)[0], Money.Create(PriceInSums(platform, PlatformRules.FormatsFor(platform)[0], subscribers) * 100, currency), null, 7, null));
            }

            profile.ReplacePrices(channel.Id, drafts, currency, market.Value.AdsAllowed, now);
        }
    }

    /// <summary>Цена растёт с аудиторией; округляем до 50 000 сумов, как пишут в прайсах.</summary>
    private static long PriceInSums(Platform platform, AdFormat format, long subscribers)
    {
        var perThousand = (platform, format) switch
        {
            (Platform.YouTube, _) => 60_000,
            (_, AdFormat.Video) => 35_000,
            (_, AdFormat.Story) => 12_000,
            _ => 25_000,
        };
        var raw = Math.Max(150_000, subscribers / 1000 * perThousand);
        return Math.Max(50_000, raw / 50_000 * 50_000);
    }

    private static List<DateRange> RandomRanges(Random random, DateOnly today)
    {
        var ranges = new List<DateRange>();
        var day = today.AddDays(random.Next(0, 6));
        while (day < today.AddDays(60) && ranges.Count < 8)
        {
            var length = random.Next(1, 5);
            ranges.Add(new DateRange(day, day.AddDays(length - 1)));
            day = day.AddDays(length + random.Next(2, 9));
        }

        return ranges;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Демо-данные уже есть, пропускаем.")]
    private static partial void LogAlreadySeeded(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Добавлено демо-блогеров: {Count}.")]
    private static partial void LogSeeded(ILogger logger, int count);
}
