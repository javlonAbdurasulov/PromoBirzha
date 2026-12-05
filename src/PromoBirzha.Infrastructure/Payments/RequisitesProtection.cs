using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using PromoBirzha.Application.Payments;

namespace PromoBirzha.Infrastructure.Payments;

/// <summary>Реквизиты выплат шифруются в базе ключами Data Protection, как секреты 2FA.</summary>
public sealed class RequisitesProtection(IDataProtectionProvider provider)
{
    private readonly IDataProtector _protector = provider.CreateProtector("PromoBirzha.Payments.Requisites.v1");

    public string Protect(PayoutRequisites requisites) => _protector.Protect(JsonSerializer.Serialize(requisites));

    public PayoutRequisites Unprotect(string protectedValue) =>
        JsonSerializer.Deserialize<PayoutRequisites>(_protector.Unprotect(protectedValue))
        ?? throw new InvalidOperationException("Реквизиты не расшифровались.");

    /// <summary>«Счёт •••• 4821, Kapitalbank» — для списков и писем.</summary>
    public static string Mask(PayoutRequisites requisites) =>
        $"Счёт •••• {requisites.AccountNumber[^4..]}, {requisites.BankName}";
}
