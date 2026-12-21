using PromoBirzha.Domain.Abstractions;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Profiles;

/// <summary>
/// Профиль блогера — витрина и прайс-лист. Агрегат: площадки, цены и календарь меняются только через него,
/// поэтому правила (не больше N площадок, форматы площадки, даты без пересечений) проверяются в одном месте.
/// </summary>
public sealed class BloggerProfile : Entity
{
    public const int MaxChannels = 10;
    public const int MaxIntervals = 200;
    public const int AvailabilityHorizonDays = 365;

    /// <summary>Сколько дней с особым числом «реклам в день» можно держать на все площадки и форматы.</summary>
    public const int MaxDayLimits = 1000;
    public const int DisplayNameMaxLength = 80;
    public const int NicheMaxLength = 60;
    public const int CityMaxLength = 80;
    public const int AboutMaxLength = 1000;

    /// <summary>Сколько тематик из общего списка может выбрать блогер (ADR 0026).</summary>
    public const int MaxTopics = 3;

    /// <summary>Сколько скриншотов аккаунта в галерее профиля (ADR 0030).</summary>
    public const int MaxGallery = 5;

    /// <summary>Блоки «О себе» (ADR 0029): аудитория и как работаю — подробнее, бренды и запреты — коротко.</summary>
    public const int StoryLongMaxLength = 500;
    public const int StoryShortMaxLength = 300;

    /// <summary>Имя удалённого аккаунта — в профиле, отзывах и новых упоминаниях.</summary>
    public const string DeletedName = "Аккаунт удалён";

    private readonly List<BloggerChannel> _channels = [];
    private readonly List<AvailabilityInterval> _availability = [];
    private readonly List<DayLimit> _dayLimits = [];

    private BloggerProfile()
    {
    }

    private BloggerProfile(Guid userId, DateTimeOffset now)
    {
        UserId = userId;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid UserId { get; private set; }

    public string DisplayName { get; private set; } = string.Empty;

    /// <summary>Заголовок профиля своими словами («Обзоры ресторанов Ташкента»). До ADR 0026 — «тематика».</summary>
    public string Niche { get; private set; } = string.Empty;

    /// <summary>Тематики из общего списка, 1–<see cref="MaxTopics"/>, в порядке выбора. Пусто — анкета заполнена до ADR 0026.</summary>
    public BloggerTopic[] Topics { get; private set; } = [];

    public string? City { get; private set; }

    /// <summary>«Кто я»: о себе и о контенте своими словами.</summary>
    public string? About { get; private set; }

    /// <summary>«Моя аудитория» своими словами: кто смотрит, откуда, чем интересуется.</summary>
    public string? Audience { get; private set; }

    /// <summary>«С кем работал»: бренды и компании.</summary>
    public string? Brands { get; private set; }

    /// <summary>«Что не рекламирую»: ставки, алкоголь и т. п.</summary>
    public string? NotAdvertising { get; private set; }

    /// <summary>«Как работаю»: сроки, правки, согласование текста.</summary>
    public string? WorkStyle { get; private set; }

    /// <summary>Языки контента, 0–3, без повторов (ADR 0029). Пусто — блогер не указал.</summary>
    public ContentLanguage[] Languages { get; private set; } = [];

    /// <summary>Телефон для связи (+998XXXXXXXXX): нужен, когда блогер сам заказывает рекламу у других (ADR 0023).</summary>
    public string? Phone { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Версия строки для оптимистической блокировки (в PostgreSQL — системный столбец xmin).</summary>
    public uint Version { get; private set; }

    /// <summary>Фото профиля — проверенный файл (<see cref="Files.StoredFile"/>); null — без фото.</summary>
    public Guid? AvatarFileId { get; private set; }

    /// <summary>Обложка профиля — проверенный файл; null — без обложки.</summary>
    public Guid? CoverFileId { get; private set; }

    /// <summary>Галерея аккаунта: до <see cref="MaxGallery"/> скриншотов, в порядке показа (ADR 0030).</summary>
    public Guid[] GalleryFileIds { get; private set; } = [];

    /// <summary>Видео-визитка до 30 секунд — проверенный файл; null — без видео (ADR 0030).</summary>
    public Guid? IntroVideoFileId { get; private set; }

    public IReadOnlyList<BloggerChannel> Channels => _channels;

    /// <summary>Основной аккаунт, который блогер выбрал сам; null — не выбирал.</summary>
    public Guid? PrimaryChannelId { get; private set; }

    /// <summary>
    /// Под каким аккаунтом блогера показывать в шапке, переписке и отзывах: выбранный, иначе подтверждённый
    /// с наибольшей аудиторией, иначе самый старый. Без площадок — null (тогда показываем имя).
    /// </summary>
    public BloggerChannel? MainChannel =>
        (PrimaryChannelId is { } id ? FindChannel(id) : null)
        ?? _channels
            .OrderByDescending(c => c.IsOwnershipVerified)
            .ThenByDescending(c => c.Subscribers)
            .ThenBy(c => c.CreatedAt)
            .FirstOrDefault();

    public Result SetPrimaryChannel(Guid channelId, DateTimeOffset now)
    {
        if (FindChannel(channelId) is null)
        {
            return Result.Failure(ProfileErrors.ChannelNotFound);
        }

        PrimaryChannelId = channelId;
        Touch(now);
        return Result.Success();
    }

    public IReadOnlyList<AvailabilityInterval> Availability => _availability;

    /// <summary>Дни, где «реклам в день» у формата площадки не такое, как в прайсе.</summary>
    public IReadOnlyList<DayLimit> DayLimits => _dayLimits;

    /// <summary>Хотя бы один аккаунт подтверждён модератором. Без этого профиль не поднимается в каталоге.</summary>
    public bool HasVerifiedChannel => _channels.Exists(c => c.IsOwnershipVerified);

    public static BloggerProfile Create(Guid userId, DateTimeOffset now) => new(userId, now);

    /// <summary>Сменить фото профиля. Что файл свой и проверенный — проверяет вызывающий код.</summary>
    public void SetAvatar(Guid? fileId, DateTimeOffset now)
    {
        AvatarFileId = fileId;
        UpdatedAt = now;
    }

    /// <summary>Галерея целиком: порядок — как передан. Что файлы свои и проверенные — проверяет вызывающий код.</summary>
    public Result SetGallery(IReadOnlyList<Guid> fileIds, DateTimeOffset now)
    {
        if (fileIds.Count > MaxGallery || fileIds.Distinct().Count() != fileIds.Count)
        {
            return Result.Failure(ProfileErrors.GalleryInvalid);
        }

        GalleryFileIds = fileIds.ToArray();
        UpdatedAt = now;
        return Result.Success();
    }

    public void SetIntroVideo(Guid? fileId, DateTimeOffset now)
    {
        IntroVideoFileId = fileId;
        UpdatedAt = now;
    }

    public void SetCover(Guid? fileId, DateTimeOffset now)
    {
        CoverFileId = fileId;
        UpdatedAt = now;
    }

    public void UpdateDetails(string displayName, string niche, string? city, string? about, DateTimeOffset now, string? phone = null)
    {
        DisplayName = displayName;
        Phone = phone;
        Niche = niche;
        City = city;
        About = about;
        Touch(now);
    }

    /// <summary>Блоки «О себе» кроме «Кто я» (он — в <see cref="UpdateDetails"/>). Длину проверяет вызывающий код.</summary>
    public void UpdateStory(string? audience, string? brands, string? notAdvertising, string? workStyle, DateTimeOffset now)
    {
        Audience = audience;
        Brands = brands;
        NotAdvertising = notAdvertising;
        WorkStyle = workStyle;
        Touch(now);
    }

    /// <summary>Языки контента: только известные, без повторов. Пустой список — «не указано».</summary>
    public Result SetLanguages(IReadOnlyCollection<ContentLanguage> languages, DateTimeOffset now)
    {
        var distinct = languages.Distinct().ToArray();
        if (distinct.Length != languages.Count || !distinct.All(l => Enum.IsDefined(l)))
        {
            return Result.Failure(ProfileErrors.LanguagesInvalid);
        }

        Languages = distinct;
        Touch(now);
        return Result.Success();
    }

    /// <summary>Тематики из общего списка: без повторов, от одной до <see cref="MaxTopics"/>, только известные.</summary>
    public Result SetTopics(IReadOnlyCollection<BloggerTopic> topics, DateTimeOffset now)
    {
        var distinct = topics.Distinct().ToArray();
        if (distinct.Length is 0 or > MaxTopics || !distinct.All(t => Enum.IsDefined(t)))
        {
            return Result.Failure(ProfileErrors.TopicsInvalid);
        }

        Topics = distinct;
        Touch(now);
        return Result.Success();
    }

    /// <summary>
    /// Аккаунт удалён: имя, тематика, город, описание, фото и свободные даты стираются, цены снимаются —
    /// профиль пропадает из каталога. Площадки остаются: на них ссылаются прошлые сделки.
    /// </summary>
    public void Anonymize(DateTimeOffset now)
    {
        DisplayName = DeletedName;
        Niche = string.Empty;
        Topics = [];
        City = null;
        About = null;
        Audience = null;
        Brands = null;
        NotAdvertising = null;
        WorkStyle = null;
        Languages = [];
        Phone = null;
        AvatarFileId = null;
        CoverFileId = null;
        GalleryFileIds = [];
        IntroVideoFileId = null;
        PrimaryChannelId = null;
        _availability.Clear();
        foreach (var channel in _channels)
        {
            channel.ReplacePrices([]);
        }

        Touch(now);
    }

    public Result<BloggerChannel> AddChannel(Platform platform, string handle, ChannelStats stats, string ownershipCode, DateTimeOffset now)
    {
        if (_channels.Count >= MaxChannels)
        {
            return Result.Failure<BloggerChannel>(ProfileErrors.TooManyChannels);
        }

        if (_channels.Exists(c => c.Platform == platform && c.Handle == handle))
        {
            return Result.Failure<BloggerChannel>(ProfileErrors.DuplicateChannel);
        }

        var channel = new BloggerChannel(Id, platform, handle, stats, ownershipCode, now);
        _channels.Add(channel);
        Touch(now);
        return Result.Success(channel);
    }

    public Result UpdateChannel(Guid channelId, string handle, ChannelStats stats, string newOwnershipCode, DateTimeOffset now)
    {
        var channel = FindChannel(channelId);
        if (channel is null)
        {
            return Result.Failure(ProfileErrors.ChannelNotFound);
        }

        if (_channels.Exists(c => c.Id != channelId && c.Platform == channel.Platform && c.Handle == handle))
        {
            return Result.Failure(ProfileErrors.DuplicateChannel);
        }

        channel.Update(handle, stats, newOwnershipCode, now);
        Touch(now);
        return Result.Success();
    }

    public Result RemoveChannel(Guid channelId, DateTimeOffset now)
    {
        var channel = FindChannel(channelId);
        if (channel is null)
        {
            return Result.Failure(ProfileErrors.ChannelNotFound);
        }

        _channels.Remove(channel);
        _dayLimits.RemoveAll(l => l.ChannelId == channelId);
        _availability.RemoveAll(a => a.ChannelId == channelId);
        if (PrimaryChannelId == channelId)
        {
            PrimaryChannelId = null;
        }

        Touch(now);
        return Result.Success();
    }

    public Result ConfirmStatsActual(Guid channelId, DateTimeOffset now)
    {
        var channel = FindChannel(channelId);
        if (channel is null)
        {
            return Result.Failure(ProfileErrors.ChannelNotFound);
        }

        channel.ConfirmStatsActual(now);
        Touch(now);
        return Result.Success();
    }

    public Result RequestOwnershipCheck(Guid channelId, DateTimeOffset now)
    {
        var channel = FindChannel(channelId);
        if (channel is null)
        {
            return Result.Failure(ProfileErrors.ChannelNotFound);
        }

        var result = channel.RequestOwnershipCheck(now);
        if (result.IsSuccess)
        {
            Touch(now);
        }

        return result;
    }

    /// <summary>
    /// Прайс площадки целиком. Формат должен быть у площадки, реклама на площадке разрешена на рынке,
    /// валюта — валюта рынка, один формат — одна цена.
    /// </summary>
    public Result ReplacePrices(
        Guid channelId,
        IReadOnlyList<PriceDraft> drafts,
        Currency marketCurrency,
        Func<Platform, bool> adsAllowed,
        DateTimeOffset now)
    {
        var channel = FindChannel(channelId);
        if (channel is null)
        {
            return Result.Failure(ProfileErrors.ChannelNotFound);
        }

        if (drafts.Count > 0 && !adsAllowed(channel.Platform))
        {
            return Result.Failure(ProfileErrors.PlatformBlocked(channel.Platform));
        }

        if (drafts.Select(d => d.Format).Distinct().Count() != drafts.Count)
        {
            return Result.Failure(ProfileErrors.DuplicateFormat);
        }

        var prices = new List<ChannelPrice>(drafts.Count);
        foreach (var draft in drafts)
        {
            if (!PlatformRules.Supports(channel.Platform, draft.Format))
            {
                return Result.Failure(ProfileErrors.FormatNotSupported(channel.Platform, draft.Format));
            }

            if (draft.Price.Currency != marketCurrency)
            {
                return Result.Failure(ProfileErrors.WrongCurrency(marketCurrency.Code));
            }

            var price = ChannelPrice.Create(channel.Id, draft.Format, draft.Price, draft.PinHours, draft.KeepDays, draft.Note, draft.Cash, draft.DailyLimit ?? 1);
            if (price.IsFailure)
            {
                return Result.Failure(price.Error);
            }

            // Пример такого размещения (ADR 0030) — ссылка на публикацию на той же площадке.
            var example = string.IsNullOrWhiteSpace(draft.ExampleUrl) ? null : draft.ExampleUrl.Trim();
            if (example is not null && (example.Length > ChannelPrice.ExampleUrlMaxLength || !PlatformRules.IsPublicationUrl(channel.Platform, example)))
            {
                return Result.Failure(ProfileErrors.PriceExampleInvalid(channel.Platform));
            }

            price.Value.SetExample(example);

            prices.Add(price.Value);
        }

        channel.ReplacePrices(prices);

        // Формат убрали из прайса — его особые дни больше ни к чему. Особый день, совпавший с новым числом из прайса, — тоже.
        _dayLimits.RemoveAll(l => l.ChannelId == channelId && prices.Find(p => p.Format == l.Format)?.DailyLimit is var daily && (daily is null || daily == l.Limit));
        Touch(now);
        return Result.Success();
    }

    /// <summary>
    /// «Реклам в день» на выбранные дни для формата площадки. <paramref name="limit"/> = null или равно числу из прайса —
    /// дни возвращаются к прайсу. Уже принятые заказы не трогаются: если мест стало меньше, новых заявок просто не будет.
    /// Прошедшие особые дни заодно удаляются.
    /// </summary>
    public Result SetDayLimit(Guid channelId, AdFormat format, IReadOnlyCollection<DateOnly> days, int? limit, DateOnly today, DateTimeOffset now)
    {
        var channel = FindChannel(channelId);
        if (channel is null)
        {
            return Result.Failure(ProfileErrors.ChannelNotFound);
        }

        var price = channel.Prices.FirstOrDefault(p => p.Format == format);
        if (price is null)
        {
            return Result.Failure(ProfileErrors.DayLimitNoPrice);
        }

        if (limit is < 1 or > ChannelPrice.MaxDailyLimit)
        {
            return Result.Failure(ProfileErrors.DayLimitInvalid(ChannelPrice.MaxDailyLimit));
        }

        var horizon = today.AddDays(AvailabilityHorizonDays);
        if (days.Count is 0 or > AvailabilityHorizonDays + 1 || days.Any(d => d < today || d > horizon))
        {
            return Result.Failure(ProfileErrors.DayLimitDaysInvalid(AvailabilityHorizonDays, AvailabilityHorizonDays + 1));
        }

        var chosen = days.ToHashSet();
        bool Replaced(DayLimit l) => l.Day < today || (l.ChannelId == channelId && l.Format == format && chosen.Contains(l.Day));
        var special = limit is not null && limit != price.DailyLimit;
        if (special && _dayLimits.Count(l => !Replaced(l)) + chosen.Count > MaxDayLimits)
        {
            return Result.Failure(ProfileErrors.TooManyDayLimits(MaxDayLimits));
        }

        _dayLimits.RemoveAll(Replaced);
        if (special)
        {
            _dayLimits.AddRange(chosen.Order().Select(day => new DayLimit(Id, channelId, format, day, limit!.Value)));
        }

        Touch(now);
        return Result.Success();
    }

    /// <summary>Сколько реклам формата площадки блогер берёт в этот день: особое число на день, иначе из прайса; нет цены — 0.</summary>
    public int DailyLimitOn(Guid channelId, AdFormat format, DateOnly day)
    {
        var special = _dayLimits.Find(l => l.ChannelId == channelId && l.Format == format && l.Day == day);
        if (special is not null)
        {
            return special.Limit;
        }

        return FindChannel(channelId)?.Prices.FirstOrDefault(p => p.Format == format)?.DailyLimit ?? 0;
    }

    /// <summary>
    /// Свободные даты площадок с сегодняшнего дня заменяются целиком (ADR 0033): у каждой площадки свой календарь.
    /// <paramref name="channelIds"/> пусто — всем площадкам блогера сразу («применить ко всем»). Прошедшие периоды
    /// остаются как история. Пересечения — ошибка (поиск по свободным слотам на них ломается), соседние периоды склеиваются.
    /// </summary>
    public Result ReplaceAvailability(IReadOnlyCollection<Guid> channelIds, IReadOnlyList<DateRange> ranges, DateOnly today, DateTimeOffset now)
    {
        var normalized = NormalizeRanges(ranges, today);
        if (normalized.IsFailure)
        {
            return normalized;
        }

        var targets = channelIds.Count == 0 ? _channels.Select(c => c.Id).ToList() : channelIds.Distinct().ToList();
        if (targets.Exists(id => FindChannel(id) is null))
        {
            return Result.Failure(ProfileErrors.ChannelNotFound);
        }

        if (targets.Count == 0 && normalized.Value.Count > 0)
        {
            return Result.Failure(ProfileErrors.AvailabilityNeedsChannel);
        }

        foreach (var channelId in targets)
        {
            _availability.RemoveAll(a => a.ChannelId == channelId && a.To >= today);
            _availability.AddRange(normalized.Value.Select(r => new AvailabilityInterval(Id, channelId, r.From, r.To)));
        }

        Touch(now);
        return Result.Success();
    }

    /// <summary>Свободные периоды площадки, которые ещё не прошли, по порядку.</summary>
    public IReadOnlyList<AvailabilityInterval> UpcomingAvailability(Guid channelId, DateOnly today) =>
        _availability.Where(a => a.ChannelId == channelId && a.To >= today).OrderBy(a => a.From).ToList();

    /// <summary>
    /// Дни, когда свободна хоть одна площадка, — склеенными периодами: «ближайшая свободная дата» в профиле,
    /// заполненность анкеты и прежний ответ <c>availability</c> на уровне профиля.
    /// </summary>
    public IReadOnlyList<DateRange> UpcomingAvailabilityOfAnyChannel(DateOnly today)
    {
        var merged = new List<DateRange>();
        foreach (var interval in _availability.Where(a => a.To >= today).OrderBy(a => a.From))
        {
            var from = interval.From < today ? today : interval.From;
            if (merged.Count > 0 && from <= merged[^1].To.AddDays(1))
            {
                if (interval.To > merged[^1].To)
                {
                    merged[^1] = merged[^1] with { To = interval.To };
                }

                continue;
            }

            merged.Add(new DateRange(from, interval.To));
        }

        return merged;
    }

    public static Result<IReadOnlyList<DateRange>> NormalizeRanges(IReadOnlyList<DateRange> ranges, DateOnly today)
    {
        if (ranges.Count > MaxIntervals)
        {
            return Result.Failure<IReadOnlyList<DateRange>>(ProfileErrors.TooManyIntervals(MaxIntervals));
        }

        var horizon = today.AddDays(AvailabilityHorizonDays);
        foreach (var range in ranges)
        {
            if (range.To < range.From)
            {
                return Result.Failure<IReadOnlyList<DateRange>>(ProfileErrors.IntervalReversed);
            }

            if (range.From < today)
            {
                return Result.Failure<IReadOnlyList<DateRange>>(ProfileErrors.IntervalInPast);
            }

            if (range.To > horizon)
            {
                return Result.Failure<IReadOnlyList<DateRange>>(ProfileErrors.IntervalTooFar(AvailabilityHorizonDays));
            }
        }

        var sorted = ranges.OrderBy(r => r.From).ToList();
        var merged = new List<DateRange>(sorted.Count);
        foreach (var range in sorted)
        {
            if (merged.Count > 0)
            {
                var last = merged[^1];
                if (range.From <= last.To)
                {
                    return Result.Failure<IReadOnlyList<DateRange>>(ProfileErrors.IntervalsOverlap);
                }

                if (range.From == last.To.AddDays(1))
                {
                    merged[^1] = last with { To = range.To };
                    continue;
                }
            }

            merged.Add(range);
        }

        return Result.Success<IReadOnlyList<DateRange>>(merged);
    }

    public BloggerChannel? FindChannel(Guid channelId) => _channels.Find(c => c.Id == channelId);

    /// <summary>День отмечен свободным у этой площадки.</summary>
    public bool IsFreeOn(Guid channelId, DateOnly day) =>
        _availability.Exists(a => a.ChannelId == channelId && a.From <= day && day <= a.To);

    /// <summary>
    /// Заказ занял место в дне (ADR 0023). Свободные дни не меняются — меняется версия профиля, чтобы два одновременных
    /// принятия на последнее место не прошли оба: второе получит конфликт версий и пересчитает места.
    /// </summary>
    public void NoteBooking(DateTimeOffset now) => Touch(now);

    private void Touch(DateTimeOffset now) => UpdatedAt = now;
}

public readonly record struct DateRange(DateOnly From, DateOnly To);

/// <summary>Цена формата. <c>Cash</c> — сколько из полной цены блогер берёт наличными (null — всё через сайт).</summary>
public sealed record PriceDraft(AdFormat Format, Money Price, int? PinHours, int? KeepDays, string? Note, Money? Cash = null, int? DailyLimit = null, string? ExampleUrl = null);
