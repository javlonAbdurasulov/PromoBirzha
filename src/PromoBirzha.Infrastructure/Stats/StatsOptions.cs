using System.ComponentModel.DataAnnotations;

namespace PromoBirzha.Infrastructure.Stats;

public sealed class StatsOptions
{
    public const string SectionName = "Stats";

    /// <summary>Раз во сколько минут пересчитывать подборки главной и значки. 0 — при каждом запросе (только для тестов).</summary>
    [Range(0, 1440)]
    public int RefreshMinutes { get; set; } = 60;

    /// <summary>Фоновый пересчёт и прогрев кэша каталога. В тестах выключен: снимок считается по запросу.</summary>
    public bool BackgroundRefresh { get; set; } = true;

    /// <summary>
    /// Раз во сколько секунд прогревать самые частые страницы каталога. Меньше Catalog:CacheSeconds,
    /// чтобы первая страница каждой площадки и блогеры на главной всегда были в кэше.
    /// </summary>
    [Range(10, 3600)]
    public int WarmSeconds { get; set; } = 100;

    /// <summary>За сколько дней показывать блогеру просмотры профиля и показы в поиске.</summary>
    [Range(1, 8)]
    public int PeriodDays { get; set; } = 7;
}
