using System.ComponentModel.DataAnnotations;
using PromoBirzha.Domain.Profiles;

namespace PromoBirzha.Infrastructure.Profiles;

/// <summary>
/// Рынок запуска. Сейчас Узбекистан: валюта UZS, реклама разрешена на всех площадках.
/// Для рынка с запретами (например, РФ: Instagram с 01.09.2025) площадка добавляется в BlockedPlatforms —
/// её форматы не продаются, а цены не показываются заказчикам.
/// </summary>
public sealed class MarketOptions
{
    public const string SectionName = "Market";

    [Required]
    public string Code { get; set; } = "UZ";

    [Required]
    public string Currency { get; set; } = "UZS";

    /// <summary>
    /// Время платформы: от него считаются «сегодня» в календарях, день выхода поста и сроки. Свой часовой пояс
    /// у пользователей не настраивается — все живут по Ташкенту (ADR 0020).
    /// </summary>
    [Required]
    public string DefaultTimeZone { get; set; } = "Asia/Tashkent";

    public List<Platform> BlockedPlatforms { get; set; } = [];

    public bool AdsAllowed(Platform platform) => !BlockedPlatforms.Contains(platform);

    public SharedKernel.Currency GetCurrency() => SharedKernel.Currency.FromCode(Currency).Value;
}
