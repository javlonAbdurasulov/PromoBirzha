using PromoBirzha.Domain.Abstractions;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Profiles;

public enum OwnershipStatus
{
    /// <summary>Код выдан, блогер ещё не просил проверить.</summary>
    Unverified = 1,

    /// <summary>Блогер разместил код в описании аккаунта и ждёт проверки модератором.</summary>
    Pending = 2,

    Verified = 3,

    Rejected = 4,
}

/// <summary>Насколько можно доверять охватам (см. docs/blogger-info-principles.md).</summary>
public enum StatsVerification
{
    /// <summary>Вписал сам блогер.</summary>
    Declared = 1,

    /// <summary>Модератор сверил скриншоты статистики.</summary>
    Screenshots = 2,

    /// <summary>Цифры прочитаны платформой с площадки.</summary>
    Verified = 3,

    /// <summary>Подтверждено просмотрами рекламы, размещённой через ПромоБиржу.</summary>
    Deals = 4,
}

/// <summary>Охваты: среднее число просмотров одной публикации за период и по скольким публикациям посчитано.</summary>
public sealed record ChannelStats(long Subscribers, long? AverageViews, int? PeriodDays, int? PostsCount)
{
    public static readonly int[] AllowedPeriods = [7, 14, 30, 60, 90];

    public const long MaxAudience = 2_000_000_000;

    public static Result<ChannelStats> Create(long subscribers, long? averageViews, int? periodDays, int? postsCount)
    {
        if (subscribers is < 0 or > MaxAudience)
        {
            return Result.Failure<ChannelStats>(Error.Validation("channel.subscribers_invalid", "Число подписчиков указано неверно."));
        }

        if (averageViews is null)
        {
            return Result.Success(new ChannelStats(subscribers, null, null, null));
        }

        if (averageViews is < 0 or > MaxAudience)
        {
            return Result.Failure<ChannelStats>(Error.Validation("channel.views_invalid", "Средние просмотры указаны неверно."));
        }

        // Цифра без периода и числа публикаций бессмысленна: «12 тыс.» за неделю и за квартал — разные вещи.
        if (periodDays is null || !AllowedPeriods.Contains(periodDays.Value) || postsCount is null or < 1 or > 1000)
        {
            return Result.Failure<ChannelStats>(Error.Validation(
                "channel.stats_period_required",
                "Укажите период (7, 14, 30, 60 или 90 дней) и по скольким публикациям посчитаны средние просмотры."));
        }

        return Result.Success(new ChannelStats(subscribers, averageViews, periodDays, postsCount));
    }
}

/// <summary>Площадка блогера: аккаунт, охваты, цены по форматам и проверка, что аккаунт принадлежит ему.</summary>
public sealed class BloggerChannel : Entity
{
    public const int MaxRejectReasonLength = 300;

    private readonly List<ChannelPrice> _prices = [];

    private BloggerChannel()
    {
    }

    internal BloggerChannel(Guid profileId, Platform platform, string handle, ChannelStats stats, string ownershipCode, DateTimeOffset now)
    {
        ProfileId = profileId;
        Platform = platform;
        Handle = handle;
        OwnershipCode = ownershipCode;
        OwnershipStatus = OwnershipStatus.Unverified;
        CreatedAt = now;
        ApplyStats(stats, now);
    }

    public Guid ProfileId { get; private set; }

    public Platform Platform { get; private set; }

    /// <summary>Имя аккаунта в нижнем регистре, без @.</summary>
    public string Handle { get; private set; } = string.Empty;

    public long Subscribers { get; private set; }

    public long? AverageViews { get; private set; }

    public int? StatsPeriodDays { get; private set; }

    public int? StatsPostsCount { get; private set; }

    public DateTimeOffset StatsUpdatedAt { get; private set; }

    public StatsVerification StatsVerification { get; private set; } = StatsVerification.Declared;

    /// <summary>Код, который блогер вставляет в описание аккаунта: так модератор видит, что аккаунт его.</summary>
    public string OwnershipCode { get; private set; } = string.Empty;

    public OwnershipStatus OwnershipStatus { get; private set; }

    public DateTimeOffset? OwnershipRequestedAt { get; private set; }

    public DateTimeOffset? OwnershipReviewedAt { get; private set; }

    public Guid? OwnershipReviewedBy { get; private set; }

    public string? OwnershipRejectReason { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public IReadOnlyList<ChannelPrice> Prices => _prices;

    public string Url => PlatformRules.ProfileUrl(Platform, Handle);

    public bool IsOwnershipVerified => OwnershipStatus == OwnershipStatus.Verified;

    /// <summary>Новое имя аккаунта — это другой аккаунт: подтверждение начинается заново с новым кодом.</summary>
    internal void Update(string handle, ChannelStats stats, string newOwnershipCode, DateTimeOffset now)
    {
        if (!string.Equals(handle, Handle, StringComparison.Ordinal))
        {
            Handle = handle;
            OwnershipCode = newOwnershipCode;
            OwnershipStatus = OwnershipStatus.Unverified;
            OwnershipRequestedAt = null;
            OwnershipReviewedAt = null;
            OwnershipReviewedBy = null;
            OwnershipRejectReason = null;
        }

        if (stats != CurrentStats)
        {
            ApplyStats(stats, now);
        }
    }

    /// <summary>
    /// Блогер подтвердил, что цифры прежние: меняется только дата «на какое число», уровень проверки остаётся —
    /// он относится к самим цифрам, а они не изменились.
    /// </summary>
    internal void ConfirmStatsActual(DateTimeOffset now) => StatsUpdatedAt = now;

    internal Result RequestOwnershipCheck(DateTimeOffset now)
    {
        if (OwnershipStatus == OwnershipStatus.Verified)
        {
            return Result.Failure(ProfileErrors.OwnershipAlreadyVerified);
        }

        OwnershipStatus = OwnershipStatus.Pending;
        OwnershipRequestedAt = now;
        OwnershipRejectReason = null;
        return Result.Success();
    }

    public Result ApproveOwnership(Guid moderatorId, DateTimeOffset now)
    {
        if (OwnershipStatus != OwnershipStatus.Pending)
        {
            return Result.Failure(ProfileErrors.OwnershipNotPending);
        }

        OwnershipStatus = OwnershipStatus.Verified;
        OwnershipReviewedAt = now;
        OwnershipReviewedBy = moderatorId;
        return Result.Success();
    }

    public Result RejectOwnership(Guid moderatorId, string reason, DateTimeOffset now)
    {
        if (OwnershipStatus != OwnershipStatus.Pending)
        {
            return Result.Failure(ProfileErrors.OwnershipNotPending);
        }

        var text = (reason ?? string.Empty).Trim();
        if (text.Length is 0 or > MaxRejectReasonLength)
        {
            return Result.Failure(Error.Validation("channel.reject_reason_required", "Напишите блогеру, что не так (до 300 символов)."));
        }

        OwnershipStatus = OwnershipStatus.Rejected;
        OwnershipReviewedAt = now;
        OwnershipReviewedBy = moderatorId;
        OwnershipRejectReason = text;
        return Result.Success();
    }

    /// <summary>
    /// Модератор сверил скриншоты статистики: цифры — те, что он подтвердил (мог поправить), уровень — «по скриншотам».
    /// Если блогер потом поменяет цифры сам, уровень снова станет «со слов блогера».
    /// </summary>
    public void ConfirmStatsByScreenshots(ChannelStats stats, DateTimeOffset now)
    {
        ApplyStats(stats, now);
        StatsVerification = StatsVerification.Screenshots;
    }

    /// <summary>Цены заменяются целиком: что пришло — то и прайс. Проверки формата и рынка — до вызова.</summary>
    internal void ReplacePrices(IEnumerable<ChannelPrice> prices)
    {
        _prices.Clear();
        _prices.AddRange(prices);
    }

    /// <summary>Аудитория аккаунта (ADR 0030); null — блогер не указал.</summary>
    public ChannelAudience? Audience { get; private set; }

    /// <summary>Насколько верить аудитории: со слов блогера или сверено модератором по скриншотам.</summary>
    public StatsVerification AudienceVerification { get; private set; } = StatsVerification.Declared;

    public DateTimeOffset? AudienceUpdatedAt { get; private set; }

    /// <summary>Блогер указал аудиторию сам — снова «со слов блогера». null — убрать.</summary>
    public void SetAudience(ChannelAudience? audience, DateTimeOffset now)
    {
        Audience = audience;
        AudienceVerification = StatsVerification.Declared;
        AudienceUpdatedAt = audience is null ? null : now;
    }

    /// <summary>Модератор сверил аудиторию со скриншотами в заявке на проверку статистики.</summary>
    internal void ConfirmAudienceByScreenshots(ChannelAudience audience, DateTimeOffset now)
    {
        Audience = audience;
        AudienceVerification = StatsVerification.Screenshots;
        AudienceUpdatedAt = now;
    }

    private ChannelStats CurrentStats => new(Subscribers, AverageViews, StatsPeriodDays, StatsPostsCount);

    /// <summary>Новые цифры от блогера — снова «со слов блогера», пока их не проверят.</summary>
    private void ApplyStats(ChannelStats stats, DateTimeOffset now)
    {
        Subscribers = stats.Subscribers;
        AverageViews = stats.AverageViews;
        StatsPeriodDays = stats.PeriodDays;
        StatsPostsCount = stats.PostsCount;
        StatsUpdatedAt = now;
        StatsVerification = StatsVerification.Declared;
    }
}

/// <summary>
/// Цена формата с условиями: закреп и срок, раньше которого пост не удаляют.
/// Блогер может брать часть цены наличными (ADR 0021): <see cref="Price"/> — полная цена, <see cref="CashMinor"/> — её наличная часть.
/// </summary>
public sealed class ChannelPrice : Entity
{
    public const int MaxNoteLength = 200;
    public const int MaxDailyLimit = 20;
    public const int ExampleUrlMaxLength = 300;

    private ChannelPrice()
    {
    }

    private ChannelPrice(Guid channelId, AdFormat format, Money price, long? cashMinor, int? pinHours, int? keepDays, string? note, int dailyLimit)
    {
        ChannelId = channelId;
        DailyLimit = dailyLimit;
        Format = format;
        AmountMinor = price.MinorUnits;
        CashMinor = cashMinor;
        CurrencyCode = price.Currency.Code;
        PinHours = pinHours;
        KeepDays = keepDays;
        Note = note;
    }

    public Guid ChannelId { get; private set; }

    public AdFormat Format { get; private set; }

    public long AmountMinor { get; private set; }

    public string CurrencyCode { get; private set; } = string.Empty;

    /// <summary>Сколько реклам этого формата блогер берёт в этом аккаунте за один день (слоты, ADR 0023).</summary>
    public int DailyLimit { get; private set; } = 1;

    /// <summary>Сколько из полной цены блогер берёт наличными, вне платформы; null — всё через сайт.</summary>
    public long? CashMinor { get; private set; }

    /// <summary>Сколько часов пост висит закреплённым (Telegram, Instagram).</summary>
    public int? PinHours { get; private set; }

    /// <summary>Не удалять публикацию раньше стольких дней; 0 — не удалять никогда, null — без условия.</summary>
    public int? KeepDays { get; private set; }

    public string? Note { get; private set; }

    /// <summary>Ссылка на пример такого размещения на этой площадке (ADR 0030); null — без примера.</summary>
    public string? ExampleUrl { get; private set; }

    /// <summary>Что ссылка ведёт на публикацию той же площадки — проверяет профиль.</summary>
    internal void SetExample(string? url) => ExampleUrl = url;

    public Money Price => Money.Create(AmountMinor, Currency.FromCode(CurrencyCode).Value);

    public Money? Cash => CashMinor is { } cash ? Money.Create(cash, Currency.FromCode(CurrencyCode).Value) : null;

    /// <summary>Часть цены, которая идёт через сайт и защищена эскроу.</summary>
    public long OnlineMinor => AmountMinor - (CashMinor ?? 0);

    public static Result<ChannelPrice> Create(
        Guid channelId, AdFormat format, Money price, int? pinHours, int? keepDays, string? note, Money? cash = null, int dailyLimit = 1)
    {
        if (dailyLimit is < 1 or > MaxDailyLimit)
        {
            return Result.Failure<ChannelPrice>(Error.Validation(
                "price.daily_limit_invalid", $"Реклам в день — от 1 до {MaxDailyLimit}."));
        }

        if (price.MinorUnits <= 0)
        {
            return Result.Failure<ChannelPrice>(ProfileErrors.PriceNotPositive);
        }

        // 0 наличными — то же, что без наличных.
        var cashMinor = cash is { MinorUnits: 0 } ? null : cash?.MinorUnits;
        if (cash is { } given && given.Currency != price.Currency)
        {
            return Result.Failure<ChannelPrice>(ProfileErrors.WrongCurrency(price.Currency.Code));
        }

        if (cashMinor is { } part && (part < 0 || part >= price.MinorUnits))
        {
            return Result.Failure<ChannelPrice>(ProfileErrors.CashPartInvalid);
        }

        // 0 часов закрепа — без закрепа; 0 дней — пост не удаляется никогда.
        if (pinHours is < 0 or > 720 || keepDays is < 0 or > 365)
        {
            return Result.Failure<ChannelPrice>(Error.Validation(
                "price.terms_invalid",
                "Закреп — от 0 до 720 часов, срок до удаления — от 0 (не удалять никогда) до 365 дней."));
        }

        var text = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (text is { Length: > MaxNoteLength })
        {
            return Result.Failure<ChannelPrice>(Error.Validation("price.note_too_long", $"Условия — не длиннее {MaxNoteLength} символов."));
        }

        return Result.Success(new ChannelPrice(channelId, format, price, cashMinor, pinHours, keepDays, text, dailyLimit));
    }
}
