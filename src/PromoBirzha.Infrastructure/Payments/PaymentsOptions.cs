using System.ComponentModel.DataAnnotations;

namespace PromoBirzha.Infrastructure.Payments;

public sealed class PaymentsOptions
{
    public const string SectionName = "Payments";

    public const string SandboxProvider = "Sandbox";

    /// <summary>
    /// Платёжный провайдер. Пока есть только Sandbox — пополнение без настоящих денег для разработки и тестов.
    /// В Production Sandbox запрещён (проверка при старте). Настоящий провайдер (Payme, Click) — BACKLOG.
    /// </summary>
    [Required]
    public string Provider { get; set; } = SandboxProvider;

    /// <summary>Комиссия платформы в сотых долях процента: 1000 = 10 %. Берётся из выплаты блогеру.</summary>
    [Range(0, 5000)]
    public int CommissionBasisPoints { get; set; } = 1000;

    [Range(1, long.MaxValue)]
    public long MinTopUpSums { get; set; } = 10_000;

    [Range(1, long.MaxValue)]
    public long MaxTopUpSums { get; set; } = 100_000_000;

    [Range(1, long.MaxValue)]
    public long MinPayoutSums { get; set; } = 50_000;

    public bool IsSandbox => string.Equals(Provider, SandboxProvider, StringComparison.Ordinal);
}
