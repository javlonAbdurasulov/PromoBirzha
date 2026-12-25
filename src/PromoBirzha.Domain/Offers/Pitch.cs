using PromoBirzha.Domain.Abstractions;
using PromoBirzha.Domain.Orders;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Offers;

/// <summary>Хранится строкой — не переименовывать. «Срок вышел» не хранится: видно по <see cref="Pitch.RespondBy"/>.</summary>
public enum PitchStatus
{
    Open = 1,

    /// <summary>Стороны согласились, создан заказ.</summary>
    Accepted = 2,

    /// <summary>Одна из сторон отказалась, см. <see cref="Pitch.ClosedBy"/>.</summary>
    Declined = 3,
}

/// <summary>
/// Блогер предлагает компании рекламу со своей ценой и днём (ADR 0040). Стороны по очереди называют условия; кто согласился
/// на последние — создаёт заказ. Назвать условия значит согласиться на них: второго подтверждения нет.
/// День можно оставить «договоримся» (ADR 0041), но согласиться можно только на условия с днём.
/// </summary>
public sealed class Pitch : Entity
{
    public const int TitleMinLength = 5;
    public const int TitleMaxLength = 120;
    public const int TextMinLength = 20;
    public const int TextMaxLength = 2000;
    public const int MessageMaxLength = 300;
    public const int MaxKeepDays = 365;
    public const int HorizonDays = 90;

    /// <summary>Сколько дней у стороны на ответ, если день выхода не раньше.</summary>
    public const int RespondDays = 7;

    /// <summary>После отказа или молчания одной компании — не чаще.</summary>
    public const int RepeatDays = 30;

    /// <summary>Сколько раз можно назвать условия, считая первый: дальше проще созвониться.</summary>
    public const int MaxRounds = 10;

    private readonly List<PitchTerms> _history = [];

    private Pitch()
    {
    }

    private Pitch(PitchDraft draft, DateTimeOffset now, DateTimeOffset respondBy)
    {
        RequestId = draft.RequestId;
        BloggerUserId = draft.BloggerUserId;
        BloggerProfileId = draft.BloggerProfileId;
        CompanyUserId = draft.CompanyUserId;
        CompanyProfileId = draft.CompanyProfileId;
        ChannelId = draft.ChannelId;
        Platform = draft.Platform;
        Handle = draft.Handle;
        Format = draft.Format;
        Title = draft.Title;
        Text = draft.Text;
        KeepDays = draft.KeepDays;
        Currency = draft.Price.Currency.Code;
        OfferId = draft.OfferId;
        Status = PitchStatus.Open;
        CreatedAt = now;
        Name(OrderSide.Blogger, draft.Price.MinorUnits, draft.PublishOn, draft.Message, now, respondBy);
    }

    public Guid RequestId { get; private set; }

    public Guid BloggerUserId { get; private set; }

    public Guid BloggerProfileId { get; private set; }

    public Guid CompanyUserId { get; private set; }

    public Guid CompanyProfileId { get; private set; }

    /// <summary>Предложение компании, на которое блогер ответил своей ценой (ADR 0041); null — написал первым.</summary>
    public Guid? OfferId { get; private set; }

    public Guid ChannelId { get; private set; }

    public Platform Platform { get; private set; }

    public string Handle { get; private set; } = string.Empty;

    public AdFormat Format { get; private set; }

    /// <summary>Коротко, что предлагает блогер. Уходит в заказ как тематика.</summary>
    public string Title { get; private set; } = string.Empty;

    /// <summary>Уходит в заказ как задача.</summary>
    public string Text { get; private set; } = string.Empty;

    public int? KeepDays { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    /// <summary>Последние названные условия.</summary>
    public long PriceMinor { get; private set; }

    /// <summary>null — день ещё не выбрали.</summary>
    public DateOnly? PublishOn { get; private set; }

    /// <summary>Кто назвал последние условия. Отвечать — другой стороне.</summary>
    public OrderSide NamedBy { get; private set; }

    /// <summary>Номер последних условий: соглашаются и отвечают только на те, что видели.</summary>
    public int Round { get; private set; }

    public DateTimeOffset RespondBy { get; private set; }

    public PitchStatus Status { get; private set; }

    public OrderSide? ClosedBy { get; private set; }

    public string? DeclineReason { get; private set; }

    public Guid? OrderId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public uint Version { get; private set; }

    public IReadOnlyList<PitchTerms> History => _history;

    public Money Price => Money.Create(PriceMinor, SharedKernel.Currency.FromCode(Currency).Value);

    public static Pitch Create(PitchDraft draft, DateTimeOffset now, DateTimeOffset respondBy) => new(draft, now, respondBy);

    public bool IsOpen(DateTimeOffset now) => Status == PitchStatus.Open && now < RespondBy;

    public OrderSide? SideOf(Guid userId) =>
        userId == CompanyUserId ? OrderSide.Company : userId == BloggerUserId ? OrderSide.Blogger : null;

    /// <summary>Сейчас отвечает эта сторона и видит она последние условия.</summary>
    public Result CanAnswer(OrderSide side, int round, DateTimeOffset now) =>
        IsOpen(now) && NamedBy != side && Round == round ? Result.Success() : Result.Failure(PitchErrors.Changed);

    public Result Counter(OrderSide side, int round, long priceMinor, DateOnly? publishOn, string? message, DateTimeOffset now, DateTimeOffset respondBy)
    {
        var can = CanAnswer(side, round, now);
        if (can.IsFailure)
        {
            return can;
        }

        if (Round >= MaxRounds)
        {
            return Result.Failure(PitchErrors.TooManyRounds);
        }

        Name(side, priceMinor, publishOn, message, now, respondBy);
        return Result.Success();
    }

    public Result Accept(OrderSide side, int round, Guid orderId, DateTimeOffset now)
    {
        var can = CanAnswer(side, round, now);
        if (can.IsFailure)
        {
            return can;
        }

        if (PublishOn is null)
        {
            return Result.Failure(PitchErrors.DayRequired);
        }

        Status = PitchStatus.Accepted;
        OrderId = orderId;
        ClosedAt = now;
        return Result.Success();
    }

    /// <summary>Отказаться может любая сторона и не в свою очередь: иначе названную цену нельзя забрать, пока другая думает.</summary>
    public Result Decline(OrderSide side, string? reason, DateTimeOffset now)
    {
        if (!IsOpen(now))
        {
            return Result.Failure(PitchErrors.Changed);
        }

        Status = PitchStatus.Declined;
        ClosedBy = side;
        DeclineReason = reason;
        ClosedAt = now;
        return Result.Success();
    }

    private void Name(OrderSide side, long priceMinor, DateOnly? publishOn, string? message, DateTimeOffset now, DateTimeOffset respondBy)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(priceMinor);
        Round++;
        NamedBy = side;
        PriceMinor = priceMinor;
        PublishOn = publishOn;
        RespondBy = respondBy;
        _history.Add(new PitchTerms(Id, Round, side, priceMinor, publishOn, message, now));
    }
}

/// <summary>Условия, которые назвала сторона: торг виден целиком и не переписывается.</summary>
public sealed class PitchTerms
{
    private PitchTerms()
    {
    }

    internal PitchTerms(Guid pitchId, int round, OrderSide side, long priceMinor, DateOnly? publishOn, string? message, DateTimeOffset now)
    {
        PitchId = pitchId;
        Round = round;
        Side = side;
        PriceMinor = priceMinor;
        PublishOn = publishOn;
        Message = message;
        CreatedAt = now;
    }

    public Guid PitchId { get; private set; }

    public int Round { get; private set; }

    public OrderSide Side { get; private set; }

    public long PriceMinor { get; private set; }

    public DateOnly? PublishOn { get; private set; }

    public string? Message { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}

/// <summary>Проверенные сервисом данные предложения блогера.</summary>
public sealed record PitchDraft(
    Guid RequestId,
    Guid BloggerUserId,
    Guid BloggerProfileId,
    Guid CompanyUserId,
    Guid CompanyProfileId,
    Guid ChannelId,
    Platform Platform,
    string Handle,
    AdFormat Format,
    string Title,
    string Text,
    int? KeepDays,
    Money Price,
    DateOnly? PublishOn,
    string? Message = null,
    Guid? OfferId = null);

/// <summary>Коды ошибок. Фронт показывает текст по коду — коды не переименовываем.</summary>
public static class PitchErrors
{
    public static readonly Error NotFound = Error.NotFound("pitch.not_found", "Предложение не найдено.");

    public static readonly Error CompanyNotFound = Error.NotFound("pitch.company_not_found", "Компания не найдена.");

    public static readonly Error Changed = Error.Conflict("pitch.changed", "Условия уже изменились — проверьте, что на странице сейчас.");

    public static readonly Error DayRequired = Error.Conflict("pitch.day_required", "Сначала выберите день выхода: без него заказ не создать.");

    public static readonly Error OfferGone = Error.Conflict(
        "pitch.offer_gone", "На это предложение компании ответить уже нельзя — откройте его и посмотрите, что изменилось.");

    public static readonly Error TooManyRounds = Error.Conflict(
        "pitch.too_many_rounds", $"Условия уже называли {Pitch.MaxRounds} раз. Согласитесь на последние или откажитесь.");

    public static readonly Error AlreadyOpen = Error.Conflict("pitch.already_open", "Этой компании вы уже отправили предложение. Дождитесь ответа.");

    public static readonly Error TooSoon = Error.Conflict(
        "pitch.too_soon", $"Этой компании вы недавно писали. Новое предложение можно отправить через {Pitch.RepeatDays} дней после прошлого.");

    public static readonly Error ChannelNotVerified = Error.Conflict(
        "pitch.channel_not_verified", "Предлагать рекламу можно только на подтверждённой площадке. Подтвердите её в разделе «Площадки и цены».");

    public static readonly Error ChannelGone = Error.Conflict(
        "pitch.channel_gone", "Площадка удалена или больше не подтверждена, поэтому заказ создать нельзя.");

    public static readonly Error CompanyNotReady = Error.Conflict(
        "pitch.company_not_ready", "Компания убрала телефон из профиля, поэтому заказ пока создать нельзя. Попробуйте позже.");

    public static Error DailyLimit(int limit) =>
        Error.Conflict("pitch.daily_limit", $"Сегодня вы уже отправили {limit} предложений. Новые можно отправить завтра.");
}
