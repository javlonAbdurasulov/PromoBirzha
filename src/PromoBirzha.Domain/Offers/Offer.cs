using PromoBirzha.Domain.Abstractions;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Offers;

/// <summary>Что предлагают. Хранится строкой — не переименовывать.</summary>
public enum OfferKind
{
    /// <summary>Амбассадорство: блогер представляет бренд несколько месяцев.</summary>
    Ambassador = 1,

    /// <summary>Интеграция в видео блогера.</summary>
    VideoIntegration = 2,

    /// <summary>Баннер: в шапке, закрепе или описании аккаунта.</summary>
    Banner = 3,

    /// <summary>Обычная реклама: пост, сторис или ролик — когда компания хочет свою цену или ждёт её от блогера, а не из прайса (ADR 0043).</summary>
    Post = 4,
}

/// <summary>Хранится строкой — не переименовывать. «Срок вышел» не хранится: видно по <see cref="Offer.RespondBy"/>.</summary>
public enum OfferStatus
{
    Sent = 1,

    /// <summary>Блогеру интересно: открыты контакты и переписка.</summary>
    Interested = 2,

    Declined = 3,

    /// <summary>Компания забрала до ответа.</summary>
    Withdrawn = 4,

    /// <summary>Разговор завершила одна из сторон.</summary>
    Closed = 5,
}

/// <summary>
/// Предложение компании блогеру (ADR 0039): без дня и обязательной суммы. Денег и мест в календаре не касается.
/// До ответа «Интересно» стороны не видят телефонов и не переписываются.
/// </summary>
public sealed class Offer : Entity
{
    public const int TitleMinLength = 5;
    public const int TitleMaxLength = 120;
    public const int TextMinLength = 20;
    public const int TextMaxLength = 2000;
    public const int ReasonMaxLength = 300;

    /// <summary>Сколько дней у блогера на ответ.</summary>
    public const int RespondDays = 14;

    /// <summary>Одному блогеру — не чаще: отказ или молчание тоже ответ.</summary>
    public const int RepeatDays = 30;

    private Offer()
    {
    }

    private Offer(OfferDraft draft, DateTimeOffset now)
    {
        RequestId = draft.RequestId;
        CompanyUserId = draft.CompanyUserId;
        CompanyProfileId = draft.CompanyProfileId;
        BloggerUserId = draft.BloggerUserId;
        BloggerProfileId = draft.BloggerProfileId;
        Kind = draft.Kind;
        Title = draft.Title;
        Text = draft.Text;
        BudgetMinor = draft.Budget?.MinorUnits;
        Currency = draft.Budget?.Currency.Code;
        Status = OfferStatus.Sent;
        CreatedAt = now;
        RespondBy = now.AddDays(RespondDays);
        CompanyReadAt = now;
    }

    public Guid RequestId { get; private set; }

    public Guid CompanyUserId { get; private set; }

    public Guid CompanyProfileId { get; private set; }

    public Guid BloggerUserId { get; private set; }

    public Guid BloggerProfileId { get; private set; }

    public OfferKind Kind { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public string Text { get; private set; } = string.Empty;

    /// <summary>Бюджет — по желанию компании, ориентир. Ничего не замораживает.</summary>
    public long? BudgetMinor { get; private set; }

    public string? Currency { get; private set; }

    public OfferStatus Status { get; private set; }

    public string? DeclineReason { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset RespondBy { get; private set; }

    public DateTimeOffset? AnsweredAt { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    /// <summary>До какого момента сторона прочитала переписку; у блогера null — предложение ещё не открывал.</summary>
    public DateTimeOffset? CompanyReadAt { get; private set; }

    public DateTimeOffset? BloggerReadAt { get; private set; }

    public uint Version { get; private set; }

    public Money? Budget => BudgetMinor is { } minor && Currency is { } code ? Money.Create(minor, SharedKernel.Currency.FromCode(code).Value) : null;

    public static Offer Create(OfferDraft draft, DateTimeOffset now) => new(draft, now);

    public bool AwaitsAnswer(DateTimeOffset now) => Status == OfferStatus.Sent && now < RespondBy;

    public bool IsParty(Guid userId) => CompanyUserId == userId || BloggerUserId == userId;

    public Result MarkInterested(DateTimeOffset now) => Answer(OfferStatus.Interested, now);

    public Result Decline(string? reason, DateTimeOffset now)
    {
        var answered = Answer(OfferStatus.Declined, now);
        if (answered.IsSuccess)
        {
            DeclineReason = reason;
        }

        return answered;
    }

    public Result Withdraw(DateTimeOffset now)
    {
        if (!AwaitsAnswer(now))
        {
            return Result.Failure(OfferErrors.Changed);
        }

        Status = OfferStatus.Withdrawn;
        ClosedAt = now;
        return Result.Success();
    }

    public Result Close(DateTimeOffset now)
    {
        if (Status != OfferStatus.Interested)
        {
            return Result.Failure(OfferErrors.Changed);
        }

        Status = OfferStatus.Closed;
        ClosedAt = now;
        return Result.Success();
    }

    public void MarkRead(Guid userId, DateTimeOffset now)
    {
        if (userId == CompanyUserId)
        {
            CompanyReadAt = now;
        }
        else if (userId == BloggerUserId)
        {
            BloggerReadAt = now;
        }
    }

    private Result Answer(OfferStatus status, DateTimeOffset now)
    {
        if (!AwaitsAnswer(now))
        {
            return Result.Failure(OfferErrors.Changed);
        }

        Status = status;
        AnsweredAt = now;
        return Result.Success();
    }
}

/// <summary>Проверенные сервисом данные нового предложения.</summary>
public sealed record OfferDraft(
    Guid RequestId,
    Guid CompanyUserId,
    Guid CompanyProfileId,
    Guid BloggerUserId,
    Guid BloggerProfileId,
    OfferKind Kind,
    string Title,
    string Text,
    Money? Budget);

/// <summary>Сообщение в переписке по предложению. <see cref="ClientId"/> — повтор отправки не создаёт дубль.</summary>
public sealed class OfferMessage : Entity
{
    public const int MaxLength = 2000;

    private OfferMessage()
    {
    }

    public OfferMessage(Guid offerId, Guid authorUserId, string text, Guid clientId, DateTimeOffset now)
    {
        OfferId = offerId;
        AuthorUserId = authorUserId;
        Text = text;
        ClientId = clientId;
        CreatedAt = now;
    }

    public Guid OfferId { get; private set; }

    public Guid AuthorUserId { get; private set; }

    public string Text { get; private set; } = string.Empty;

    public Guid ClientId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}

/// <summary>Коды ошибок предложений. Фронт показывает текст по коду — коды не переименовываем.</summary>
public static class OfferErrors
{
    public static readonly Error NotFound = Error.NotFound("offer.not_found", "Предложение не найдено.");

    public static readonly Error Changed = Error.Conflict("offer.changed", "Предложение уже изменилось — на странице показано, что с ним сейчас.");

    public static readonly Error ChatClosed = Error.Conflict("offer.chat_closed", "Писать можно, когда блогер ответил «Интересно» и разговор не завершён.");

    public static readonly Error TooSoon = Error.Conflict(
        "offer.too_soon", $"Этому блогеру вы уже писали. Новое предложение можно отправить через {Offer.RepeatDays} дней после прошлого.");

    public static Error DailyLimit(int limit) =>
        Error.Conflict("offer.daily_limit", $"Сегодня вы уже отправили {limit} предложений. Новые можно отправить завтра.");
}
