using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Profiles;

/// <summary>Коды ошибок профилей. Фронт показывает текст по коду, поэтому коды не переименовываем.</summary>
public static class ProfileErrors
{
    public static readonly Error ProfileNotFound =
        Error.NotFound("profile.not_found", "Профиль ещё не заполнен.");

    public static readonly Error ChannelNotFound =
        Error.NotFound("channel.not_found", "Площадка не найдена.");

    public static readonly Error VersionConflict =
        Error.Conflict("profile.version_conflict", "Профиль изменили в другой вкладке. Обновите страницу и повторите.");

    public static Error PriceExampleInvalid(Platform platform) => Error.Validation(
        "price.example_invalid",
        $"Пример — ссылка https на вашу публикацию в {PlatformRules.PlatformName(platform)}.");

    public static readonly Error AudienceInvalid = Error.Validation(
        "audience.invalid",
        "Проверьте аудиторию: женщины и мужчины — 0–100 %, возрастные группы в сумме около 100 %, до 3 городов с долей 1–100 %.");

    public static readonly Error AudienceLanguagesInvalid = Error.Validation(
        "audience.languages_invalid",
        "Языки подписчиков: от 1 до 4 языков без повторов, доли 1–100 %, в сумме около 100 % — как в статистике канала.");

    public static readonly Error AudienceTelegramLanguagesOnly = Error.Validation(
        "audience.telegram_languages_only",
        "Telegram не показывает пол, возраст и города подписчиков — для канала укажите языки подписчиков из статистики.");

    public static readonly Error GalleryInvalid =
        Error.Validation("gallery.invalid", $"В галерее — до {BloggerProfile.MaxGallery} разных скриншотов.");

    public static readonly Error LanguagesInvalid =
        Error.Validation("profile.languages_invalid", "Выберите языки контента из списка, без повторов.");

    public static readonly Error PortfolioUrlInvalid = Error.Validation(
        "portfolio.url_invalid",
        "Нужна ссылка https на пост, рилс или видео в Telegram, Instagram, TikTok или YouTube.");

    public static readonly Error PortfolioCaptionInvalid = Error.Validation(
        "portfolio.caption_invalid",
        $"Подпись — от {PortfolioItem.CaptionMinLength} до {PortfolioItem.CaptionMaxLength} символов: что рекламировали или о чём ролик.");

    public static readonly Error PortfolioViewsInvalid =
        Error.Validation("portfolio.views_invalid", "Просмотры — целое число не меньше нуля.");

    public static readonly Error PortfolioFull =
        Error.Validation("portfolio.full", $"В портфолио — не больше {PortfolioItem.MaxItems} работ. Удалите одну, чтобы добавить новую.");

    public static readonly Error PortfolioItemNotFound = Error.NotFound("portfolio.not_found", "Работа не найдена.");

    public static readonly Error PortfolioOrderNotEligible = Error.Validation(
        "portfolio.order_not_eligible",
        "Добавить можно только свою завершённую сделку со ссылкой на пост.");

    public static readonly Error PortfolioOrderAlreadyAdded =
        Error.Conflict("portfolio.order_already_added", "Эта сделка уже есть в ваших работах.");

    public static readonly Error TopicsInvalid =
        Error.Validation("profile.topics_invalid", $"Выберите от 1 до {BloggerProfile.MaxTopics} тематик из списка.");

    public static readonly Error TooManyChannels =
        Error.Validation("channel.too_many", $"Можно добавить не больше {BloggerProfile.MaxChannels} площадок.");

    public static readonly Error DuplicateChannel =
        Error.Conflict("channel.duplicate", "Эта площадка уже есть в профиле.");

    public static readonly Error OwnershipAlreadyVerified =
        Error.Conflict("channel.ownership_already_verified", "Аккаунт уже подтверждён.");

    public static readonly Error OwnershipNotPending =
        Error.Conflict("channel.ownership_not_pending", "Заявка на проверку не найдена или уже рассмотрена.");

    public static readonly Error StatsNeedOwnership =
        Error.Conflict("stats_review.ownership_required", "Сначала подтвердите, что аккаунт ваш, — потом модератор проверит статистику.");

    public static readonly Error StatsReviewPending =
        Error.Conflict("stats_review.already_pending", "Статистика этой площадки уже на проверке. Дождитесь решения модератора.");

    public static readonly Error StatsReviewNotPending =
        Error.Conflict("stats_review.not_pending", "Заявка не найдена или уже рассмотрена.");

    public static readonly Error StatsReviewNotFound =
        Error.NotFound("stats_review.not_found", "Заявка на проверку статистики не найдена.");

    public static Error StatsFilesRequired(int max) =>
        Error.Validation("stats_review.files_required", $"Приложите от 1 до {max} скриншотов или записей экрана статистики.");

    public static readonly Error OwnershipTakenByAnother =
        Error.Conflict("channel.ownership_taken", "Этот аккаунт уже подтверждён у другого блогера.");

    public static Error FormatNotSupported(Platform platform, AdFormat format) =>
        Error.Validation("price.format_not_supported", $"На площадке {platform} нет формата {format}.");

    public static Error PlatformBlocked(Platform platform) =>
        Error.Validation("price.platform_blocked", $"Реклама на площадке {platform} на этом рынке запрещена.");

    public static readonly Error DuplicateFormat =
        Error.Validation("price.duplicate_format", "У каждого формата может быть только одна цена.");

    public static readonly Error PriceNotPositive =
        Error.Validation("price.not_positive", "Цена должна быть больше нуля.");

    public static readonly Error CashPartInvalid =
        Error.Validation("price.cash_part_invalid", "Наличными — меньше полной цены: часть должна идти через сайт.");

    public static Error WrongCurrency(string expected) =>
        Error.Validation("price.wrong_currency", $"Цены указываются в {expected}.");

    public static readonly Error IntervalReversed =
        Error.Validation("availability.reversed", "Дата окончания раньше даты начала.");

    public static readonly Error IntervalsOverlap =
        Error.Validation("availability.overlap", "Периоды свободных дат пересекаются. Объедините их или поправьте границы.");

    public static readonly Error IntervalInPast =
        Error.Validation("availability.in_past", "Свободные даты можно отмечать начиная с сегодняшнего дня.");

    public static Error IntervalTooFar(int horizonDays) =>
        Error.Validation("availability.too_far", $"Отмечать даты можно не дальше чем на {horizonDays} дней вперёд.");

    public static readonly Error AvailabilityNeedsChannel = Error.Validation(
        "availability.no_channels",
        "Сначала добавьте площадку: свободные даты задаются для каждой площадки отдельно.");

    public static Error TooManyIntervals(int max) =>
        Error.Validation("availability.too_many", $"Не больше {max} периодов.");

    public static readonly Error DayLimitNoPrice =
        Error.Validation("day_limit.no_price", "Сначала укажите цену этого формата в прайсе площадки.");

    public static Error DayLimitInvalid(int max) =>
        Error.Validation("day_limit.invalid", $"Реклам в день — от 1 до {max}.");

    public static Error DayLimitDaysInvalid(int horizonDays, int maxDays) =>
        Error.Validation(
            "day_limit.days_invalid",
            $"Выберите от 1 до {maxDays} дней, начиная с сегодняшнего и не дальше чем на {horizonDays} дней вперёд.");

    public static Error TooManyDayLimits(int max) =>
        Error.Validation("day_limit.too_many", $"Особых дней не больше {max}. Верните прошедшие или лишние дни к числу из прайса.");
}
