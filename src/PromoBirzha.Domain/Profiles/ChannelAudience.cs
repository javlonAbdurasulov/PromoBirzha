using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Profiles;

/// <summary>Город аудитории и его доля, %.</summary>
public sealed record AudienceCity(string Name, int Percent);

/// <summary>
/// Аудитория аккаунта (ADR 0030): доля женщин, возрастные группы и до трёх городов — как в статистике площадки.
/// Со слов блогера, пока модератор не сверит со скриншотами в заявке на проверку статистики.
/// </summary>
public sealed record ChannelAudience(int FemalePercent, IReadOnlyList<int> Ages, IReadOnlyList<AudienceCity> Cities)
{
    /// <summary>Возрастные группы — в том же порядке, что и <see cref="Ages"/>.</summary>
    public static readonly IReadOnlyList<string> AgeGroups = ["13–17", "18–24", "25–34", "35–44", "45+"];

    public const int MaxCities = 3;
    public const int CityMaxLength = 60;

    /// <summary>
    /// Возрасты — либо пусто (не указаны), либо ровно пять долей с суммой 95–105 %: площадки округляют.
    /// Города — до трёх, без повторов, доли 1–100 и в сумме не больше 100 %.
    /// </summary>
    public static Result<ChannelAudience> Create(int femalePercent, IReadOnlyList<int>? ages, IReadOnlyList<AudienceCity>? cities)
    {
        var ageList = ages ?? [];
        var cityList = (cities ?? []).Select(c => new AudienceCity((c.Name ?? string.Empty).Trim(), c.Percent)).ToList();

        var agesOk = ageList.Count == 0
            || (ageList.Count == AgeGroups.Count && ageList.All(a => a is >= 0 and <= 100) && ageList.Sum() is >= 95 and <= 105);
        var citiesOk = cityList.Count <= MaxCities
            && cityList.All(c => c.Name.Length is >= 2 and <= CityMaxLength && c.Percent is >= 1 and <= 100)
            && cityList.Select(c => c.Name.ToUpperInvariant()).Distinct().Count() == cityList.Count
            && cityList.Sum(c => c.Percent) <= 100;

        return femalePercent is < 0 or > 100 || !agesOk || !citiesOk
            ? Result.Failure<ChannelAudience>(ProfileErrors.AudienceInvalid)
            : Result.Success(new ChannelAudience(femalePercent, ageList.ToArray(), cityList));
    }
}
