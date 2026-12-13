using PromoBirzha.Domain.Abstractions;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Profiles;

/// <summary>
/// Работа в портфолио блогера (ADR 0029): ссылка на пост, рилс или видео одной из площадок, подпись и обложка.
/// Работа из сделки на сайте (<see cref="OrderId"/>) отмечается «подтверждено сделкой»: ссылку на пост
/// приняла компания, а не только блогер написал. Отдельный агрегат: профиль не тянет портфолио при каждой загрузке.
/// </summary>
public sealed class PortfolioItem : Entity
{
    public const int MaxItems = 9;
    public const int CaptionMinLength = 2;
    public const int CaptionMaxLength = 150;
    public const int UrlMaxLength = 300;
    public const long MaxViews = 10_000_000_000;

    private PortfolioItem()
    {
    }

    private PortfolioItem(Guid profileId, string url, Platform platform, string caption, long? views, Guid? orderId, DateOnly? dealOn, DateTimeOffset now)
    {
        ProfileId = profileId;
        Url = url;
        Platform = platform;
        Caption = caption;
        Views = views;
        OrderId = orderId;
        DealOn = dealOn;
        CreatedAt = now;
    }

    public Guid ProfileId { get; private set; }

    public string Url { get; private set; } = string.Empty;

    public Platform Platform { get; private set; }

    public string Caption { get; private set; } = string.Empty;

    /// <summary>Просмотры этой публикации со слов блогера; null — не указаны.</summary>
    public long? Views { get; private set; }

    /// <summary>Обложка — проверенный файл; null — показываем значок площадки.</summary>
    public Guid? CoverFileId { get; private set; }

    /// <summary>Заказ на сайте, из которого взята работа; null — блогер добавил сам.</summary>
    public Guid? OrderId { get; private set; }

    /// <summary>День завершения сделки (по Ташкенту) — для подписи «сделка через сайт, декабрь 2026».</summary>
    public DateOnly? DealOn { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public bool FromDeal => OrderId is not null;

    /// <summary>Своя работа: ссылка на публикацию одной из площадок.</summary>
    public static Result<PortfolioItem> Create(Guid profileId, string? url, string? caption, long? views, DateTimeOffset now)
    {
        var platform = ValidateUrl(url);
        if (platform.IsFailure)
        {
            return Result.Failure<PortfolioItem>(platform.Error);
        }

        var details = ValidateDetails(caption, views);
        return details.IsFailure
            ? Result.Failure<PortfolioItem>(details.Error)
            : Result.Success(new PortfolioItem(profileId, url!.Trim(), platform.Value, details.Value.Caption, details.Value.Views, null, null, now));
    }

    /// <summary>Работа из завершённой сделки: ссылку и площадку берём из заказа. Что заказ свой и завершён — проверяет вызывающий код.</summary>
    public static Result<PortfolioItem> FromOrder(Guid profileId, Guid orderId, string publicationUrl, Platform platform, DateOnly dealOn, string? caption, DateTimeOffset now)
    {
        var details = ValidateDetails(string.IsNullOrWhiteSpace(caption) ? "Реклама через сайт" : caption, null);
        return details.IsFailure
            ? Result.Failure<PortfolioItem>(details.Error)
            : Result.Success(new PortfolioItem(profileId, publicationUrl, platform, details.Value.Caption, null, orderId, dealOn, now));
    }

    /// <summary>Подпись и просмотры можно менять; ссылку — нет (у работы из сделки она подтверждена).</summary>
    public Result Update(string? caption, long? views)
    {
        var details = ValidateDetails(caption, views);
        if (details.IsFailure)
        {
            return details;
        }

        Caption = details.Value.Caption;
        Views = details.Value.Views;
        return Result.Success();
    }

    /// <summary>Сменить обложку. Что файл свой и проверенный — проверяет вызывающий код.</summary>
    public void SetCover(Guid? fileId) => CoverFileId = fileId;

    private static Result<Platform> ValidateUrl(string? url)
    {
        var trimmed = url?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > UrlMaxLength)
        {
            return Result.Failure<Platform>(ProfileErrors.PortfolioUrlInvalid);
        }

        return PlatformRules.PlatformOfPublication(trimmed) is { } platform
            ? Result.Success(platform)
            : Result.Failure<Platform>(ProfileErrors.PortfolioUrlInvalid);
    }

    private static Result<(string Caption, long? Views)> ValidateDetails(string? caption, long? views)
    {
        var text = caption?.Trim() ?? string.Empty;
        if (text.Length is < CaptionMinLength or > CaptionMaxLength)
        {
            return Result.Failure<(string, long?)>(ProfileErrors.PortfolioCaptionInvalid);
        }

        if (views is < 0 or > MaxViews)
        {
            return Result.Failure<(string, long?)>(ProfileErrors.PortfolioViewsInvalid);
        }

        return Result.Success<(string, long?)>((text, views));
    }
}
