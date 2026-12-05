using System.ComponentModel.DataAnnotations;

namespace PromoBirzha.Infrastructure.Catalog;

public sealed class CatalogOptions
{
    public const string SectionName = "Catalog";

    /// <summary>
    /// Сколько секунд страница каталога живёт в Redis. Любое изменение профилей сбрасывает кэш сразу,
    /// поэтому срок нужен только для «сегодня» в ближайших датах и как страховка.
    /// </summary>
    [Range(0, 3600)]
    public int CacheSeconds { get; set; } = 120;

    /// <summary>Сколько городов и тематик отдавать в подсказках фильтров.</summary>
    [Range(1, 100)]
    public int FacetLimit { get; set; } = 20;
}
