using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using PromoBirzha.Application.Catalog;
using PromoBirzha.Application.Common;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Catalog;

/// <summary>Проверенные фильтры каталога. Создаётся только через <see cref="Parse"/>.</summary>
internal sealed record CatalogFilter(
    Platform Platform,
    AdFormat Format,
    string? Search,
    BloggerTopic? Topic,
    string? City,
    long? MinViews,
    long? MinSubscribers,
    long? MaxPriceMinor,
    DateOnly? FreeFrom,
    DateOnly? FreeTo,
    bool VerifiedOnly,
    CatalogSort Sort,
    int Page,
    int PageSize,
    ContentLanguage? Language = null)
{
    public const int DefaultPageSize = 20;

    /// <summary>Больше 20 на странице не отдаём: человек выбирает 5, 10, 15 или 20 (ADR 0027).</summary>
    public const int MaxPageSize = 20;

    /// <summary>
    /// Дальше первой тысячи строк не листаем: такие запросы дороги, а людям нужнее фильтры.
    /// По 20 на странице — 50 страниц, по 5 — 200.
    /// </summary>
    public const int MaxRows = 1000;

    public const int SearchMaxLength = 60;

    /// <summary>Сколько дней вперёд можно искать свободную дату — как горизонт календаря блогера.</summary>
    public const int FreeDateHorizonDays = BloggerProfile.AvailabilityHorizonDays;

    public int Offset => (Page - 1) * PageSize;

    public static Result<CatalogFilter> Parse(CatalogQuery query, DateOnly today)
    {
        var errors = new FieldErrors();

        var platform = ParsePlatform(query.Platform, errors);
        var format = ParseFormat(query.Format, platform, errors);

        var search = Clean(query.Q);
        if (search is { Length: > SearchMaxLength })
        {
            errors.Add("q", $"Не длиннее {SearchMaxLength} символов.");
        }

        var topic = ParseTopic(query.Topic, errors);
        var language = ParseLanguage(query.Language, errors);

        var city = Clean(query.City);
        if (city is { Length: > BloggerProfile.CityMaxLength })
        {
            errors.Add("city", $"Не длиннее {BloggerProfile.CityMaxLength} символов.");
        }

        var minViews = ParseCount(query.MinViews, "minViews", errors);
        var minSubscribers = ParseCount(query.MinSubscribers, "minSubscribers", errors);
        var maxPrice = ParseCount(query.MaxPrice, "maxPrice", errors);

        var freeFrom = ParseDate(query.FreeFrom, "freeFrom", errors);
        var freeTo = ParseDate(query.FreeTo, "freeTo", errors);
        (freeFrom, freeTo) = NormalizeDates(freeFrom, freeTo, today, errors);

        var verifiedOnly = false;
        if (Clean(query.VerifiedOnly) is { } verified && !bool.TryParse(verified, out verifiedOnly))
        {
            errors.Add("verifiedOnly", "true или false.");
        }

        var sort = ParseSort(query.Sort, errors);
        var pageSize = ParseInt(query.PageSize, "pageSize", DefaultPageSize, 1, MaxPageSize, errors);
        var page = ParseInt(query.Page, "page", 1, 1, MaxRows / pageSize, errors);

        if (errors.HasErrors)
        {
            return Result.Failure<CatalogFilter>(errors.ToError());
        }

        return Result.Success(new CatalogFilter(
            platform, format, search, topic, city, minViews, minSubscribers, maxPrice, freeFrom, freeTo, verifiedOnly, sort, page, pageSize, language));
    }

    /// <summary>
    /// Ключ кэша: все применённые фильтры и «сегодня» (от него зависят ближайшие свободные даты).
    /// Поиск и город — без учёта регистра, как и в SQL. Хэш, чтобы ключ был коротким и не содержал ввода человека.
    /// </summary>
    public string CacheKey(DateOnly today)
    {
        var raw = string.Join(
            '|',
            Platform,
            Format,
            Search?.ToLowerInvariant(),
            Topic,
            Language,
            City?.ToLowerInvariant(),
            MinViews,
            MinSubscribers,
            MaxPriceMinor,
            FreeFrom?.ToString("O", CultureInfo.InvariantCulture),
            FreeTo?.ToString("O", CultureInfo.InvariantCulture),
            VerifiedOnly,
            Sort,
            Page,
            PageSize,
            today.ToString("O", CultureInfo.InvariantCulture));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }

    public static Platform ParsePlatform(string? value, FieldErrors errors)
    {
        var text = Clean(value);
        if (text is null)
        {
            return Platform.Telegram;
        }

        if (Enum.TryParse<Platform>(text, ignoreCase: true, out var platform) && Enum.IsDefined(platform) && IsName(text))
        {
            return platform;
        }

        errors.Add("platform", "Площадка: telegram, instagram, tikTok или youTube.");
        return Platform.Telegram;
    }

    /// <summary>Язык контента — uzbek, russian, english (ADR 0029); регистр не важен.</summary>
    private static ContentLanguage? ParseLanguage(string? value, FieldErrors errors)
    {
        var text = Clean(value);
        if (text is null)
        {
            return null;
        }

        if (Enum.TryParse<ContentLanguage>(text, ignoreCase: true, out var language) && Enum.IsDefined(language) && IsName(text))
        {
            return language;
        }

        errors.Add("language", "Такого языка нет в списке.");
        return null;
    }

    /// <summary>Тематика — имя из общего списка (camelCase, как в контракте); регистр не важен.</summary>
    private static BloggerTopic? ParseTopic(string? value, FieldErrors errors)
    {
        var text = Clean(value);
        if (text is null)
        {
            return null;
        }

        if (Enum.TryParse<BloggerTopic>(text, ignoreCase: true, out var topic) && Enum.IsDefined(topic) && IsName(text))
        {
            return topic;
        }

        errors.Add("topic", "Такой тематики нет в списке.");
        return null;
    }

    private static AdFormat ParseFormat(string? value, Platform platform, FieldErrors errors)
    {
        var formats = PlatformRules.FormatsFor(platform);
        var text = Clean(value);
        if (text is null)
        {
            return formats[0];
        }

        if (Enum.TryParse<AdFormat>(text, ignoreCase: true, out var format) && Enum.IsDefined(format) && IsName(text))
        {
            if (formats.Contains(format))
            {
                return format;
            }

            errors.Add("format", "У этой площадки нет такого формата.");
            return formats[0];
        }

        errors.Add("format", "Формат: post, story или video.");
        return formats[0];
    }

    private static CatalogSort ParseSort(string? value, FieldErrors errors)
    {
        var text = Clean(value);
        if (text is null)
        {
            return CatalogSort.Recommended;
        }

        if (Enum.TryParse<CatalogSort>(text, ignoreCase: true, out var sort) && Enum.IsDefined(sort) && IsName(text))
        {
            return sort;
        }

        errors.Add("sort", "Сортировка: recommended, priceAsc, viewsDesc или subscribersDesc.");
        return CatalogSort.Recommended;
    }

    private static long? ParseCount(string? value, string field, FieldErrors errors)
    {
        var text = Clean(value);
        if (text is null)
        {
            return null;
        }

        if (long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number <= ChannelStats.MaxAudience * 100)
        {
            return number;
        }

        errors.Add(field, "Целое число без пробелов, не меньше нуля.");
        return null;
    }

    private static int ParseInt(string? value, string field, int fallback, int min, int max, FieldErrors errors)
    {
        var text = Clean(value);
        if (text is null)
        {
            return fallback;
        }

        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= min && number <= max)
        {
            return number;
        }

        errors.Add(field, $"Число от {min} до {max}.");
        return fallback;
    }

    private static DateOnly? ParseDate(string? value, string field, FieldErrors errors)
    {
        var text = Clean(value);
        if (text is null)
        {
            return null;
        }

        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return date;
        }

        errors.Add(field, "Дата в формате ГГГГ-ММ-ДД.");
        return null;
    }

    /// <summary>
    /// Одна дата — один день. Прошлое отрезаем: свободные даты бывают только с сегодняшнего дня.
    /// Период целиком в прошлом или дальше горизонта календаря — ошибка, а не пустой список.
    /// </summary>
    private static (DateOnly? From, DateOnly? To) NormalizeDates(DateOnly? from, DateOnly? to, DateOnly today, FieldErrors errors)
    {
        if (from is null && to is null)
        {
            return (null, null);
        }

        var start = from ?? to!.Value;
        var end = to ?? from!.Value;
        var horizon = today.AddDays(FreeDateHorizonDays);

        if (end < start)
        {
            errors.Add("freeTo", "Конец периода раньше начала.");
            return (null, null);
        }

        if (end < today)
        {
            errors.Add(to is null ? "freeFrom" : "freeTo", "Период уже прошёл.");
            return (null, null);
        }

        if (start > horizon)
        {
            errors.Add("freeFrom", $"Блогеры отмечают даты не дальше чем на {FreeDateHorizonDays} дней вперёд.");
            return (null, null);
        }

        return (start < today ? today : start, end > horizon ? horizon : end);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Только буквы: Enum.TryParse принимает и «1», и «instagram,tikTok» (сложение флагов).</summary>
    private static bool IsName(string text) => text.All(char.IsAsciiLetter);
}
