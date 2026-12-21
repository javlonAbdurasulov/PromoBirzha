using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Profiles;

/// <summary>Город (или страна) аудитории и его доля, %.</summary>
public sealed record AudienceCity(string Name, int Percent);

/// <summary>Язык подписчиков в статистике Telegram-канала (раздел «Языки»). Остальные языки — одной строкой «другие».</summary>
public enum AudienceLanguage
{
    Uzbek = 1,
    Russian = 2,
    English = 3,
    Other = 4,
}

/// <summary>Язык подписчиков и его доля, %.</summary>
public sealed record AudienceLanguageShare(AudienceLanguage Language, int Percent);

/// <summary>
/// Аудитория аккаунта — ровно то, что показывает статистика площадки (ADR 0030, ADR 0033):
/// Instagram, TikTok и YouTube — пол (доля женщин, мужчины — остальное), возраст их группами и до трёх городов;
/// Telegram пол, возраст и города не показывает — только языки подписчиков. Со слов блогера, пока модератор не сверит
/// со скриншотами в заявке на проверку статистики.
/// </summary>
/// <param name="AgeGroups">Группы, к которым относятся <paramref name="Ages"/>: у каждой площадки свои. У записей до ADR 0033 — null.</param>
public sealed record ChannelAudience(
    int? FemalePercent,
    IReadOnlyList<int> Ages,
    IReadOnlyList<AudienceCity> Cities,
    IReadOnlyList<string>? AgeGroups = null,
    IReadOnlyList<AudienceLanguageShare>? Languages = null)
{
    /// <summary>Пять групп ADR 0030 — у аудиторий, сохранённых до ADR 0033.</summary>
    public static readonly IReadOnlyList<string> LegacyAgeGroups = ["13–17", "18–24", "25–34", "35–44", "45+"];

    private static readonly string[] InstagramAgeGroups = ["13–17", "18–24", "25–34", "35–44", "45–54", "55–64", "65+"];
    private static readonly string[] TikTokAgeGroups = ["18–24", "25–34", "35–44", "45–54", "55+"];

    public const int MaxCities = 3;
    public const int CityMaxLength = 60;

    /// <summary>Возрастные группы так, как их показывает статистика площадки: блогер переписывает цифры один в один.</summary>
    public static IReadOnlyList<string> AgeGroupsFor(Platform platform) => platform switch
    {
        Platform.Instagram or Platform.YouTube => InstagramAgeGroups,
        Platform.TikTok => TikTokAgeGroups,
        _ => [],
    };

    /// <summary>У Telegram-канала вместо пола, возраста и городов — языки подписчиков.</summary>
    public static bool UsesLanguages(Platform platform) => platform == Platform.Telegram;

    /// <summary>Подписи к <see cref="Ages"/>: записанные при сохранении, у старых записей — группы ADR 0030.</summary>
    public IReadOnlyList<string> AgeGroupLabels => AgeGroups ?? LegacyAgeGroups;

    public IReadOnlyList<AudienceLanguageShare> LanguageShares => Languages ?? [];

    /// <summary>
    /// Instagram, TikTok, YouTube: доля женщин 0–100 обязательна; возрасты — либо пусто, либо столько долей, сколько групп
    /// у площадки, в сумме 95–105 % (площадки округляют); города — до трёх, без повторов, доли 1–100 и в сумме не больше 100 %.
    /// Telegram: только языки — от одного до четырёх без повторов, доли 1–100, в сумме 95–105 %.
    /// </summary>
    public static Result<ChannelAudience> Create(
        Platform platform,
        int? femalePercent,
        IReadOnlyList<int>? ages,
        IReadOnlyList<AudienceCity>? cities,
        IReadOnlyList<AudienceLanguageShare>? languages = null)
    {
        var ageList = ages ?? [];
        var cityList = (cities ?? []).Select(c => new AudienceCity((c.Name ?? string.Empty).Trim(), c.Percent)).ToList();
        var languageList = languages ?? [];

        if (UsesLanguages(platform))
        {
            if (femalePercent is not null || ageList.Count > 0 || cityList.Count > 0)
            {
                return Result.Failure<ChannelAudience>(ProfileErrors.AudienceTelegramLanguagesOnly);
            }

            var languagesOk = languageList.Count is >= 1 and <= 4
                && languageList.All(l => Enum.IsDefined(l.Language) && l.Percent is >= 1 and <= 100)
                && languageList.Select(l => l.Language).Distinct().Count() == languageList.Count
                && languageList.Sum(l => l.Percent) is >= 95 and <= 105;
            return languagesOk
                ? Result.Success(new ChannelAudience(null, [], [], null, languageList.ToArray()))
                : Result.Failure<ChannelAudience>(ProfileErrors.AudienceLanguagesInvalid);
        }

        var groups = AgeGroupsFor(platform);
        var agesOk = ageList.Count == 0
            || (ageList.Count == groups.Count && ageList.All(a => a is >= 0 and <= 100) && ageList.Sum() is >= 95 and <= 105);
        var citiesOk = cityList.Count <= MaxCities
            && cityList.All(c => c.Name.Length is >= 2 and <= CityMaxLength && c.Percent is >= 1 and <= 100)
            && cityList.Select(c => c.Name.ToUpperInvariant()).Distinct().Count() == cityList.Count
            && cityList.Sum(c => c.Percent) <= 100;

        return femalePercent is null or < 0 or > 100 || languageList.Count > 0 || !agesOk || !citiesOk
            ? Result.Failure<ChannelAudience>(ProfileErrors.AudienceInvalid)
            : Result.Success(new ChannelAudience(femalePercent, ageList.ToArray(), cityList, ageList.Count == 0 ? null : groups, null));
    }
}
