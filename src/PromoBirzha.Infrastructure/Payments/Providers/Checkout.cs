using System.Globalization;
using System.Text;
using PromoBirzha.Domain.Payments;

namespace PromoBirzha.Infrastructure.Payments.Providers;

/// <summary>Адреса страниц оплаты. Суммы: у Payme — тийины целым числом, у Click — сумы с двумя знаками.</summary>
internal static class Checkout
{
    /// <summary>
    /// Payme, отправка чека методом GET: base64 от «m=касса;ac.поле=id;a=тийины;c=куда вернуть;l=язык».
    /// Значения не должны содержать «;» — у нас это id, сумма и наш адрес.
    /// </summary>
    public static string PaymeUrl(PaymeOptions options, TopUp topUp, string returnUrl)
    {
        var parameters = string.Join(
            ';',
            $"m={options.MerchantId}",
            $"ac.{options.AccountField}={topUp.Id}",
            $"a={topUp.AmountMinor.ToString(CultureInfo.InvariantCulture)}",
            $"c={returnUrl.Replace(";", "%3B", StringComparison.Ordinal)}",
            $"l={options.Language}");
        return options.CheckoutUrl.TrimEnd('/') + "/" + Convert.ToBase64String(Encoding.UTF8.GetBytes(parameters));
    }

    /// <summary>Click, кнопка оплаты: transaction_param — id пополнения (в SHOP API он придёт как merchant_trans_id).</summary>
    public static string ClickUrl(ClickOptions options, TopUp topUp, string returnUrl) =>
        options.PayUrl
        + "?service_id=" + options.ServiceId.ToString(CultureInfo.InvariantCulture)
        + "&merchant_id=" + options.MerchantId.ToString(CultureInfo.InvariantCulture)
        + "&amount=" + Sums(topUp.AmountMinor)
        + "&transaction_param=" + Uri.EscapeDataString(topUp.Id.ToString())
        + "&return_url=" + Uri.EscapeDataString(returnUrl);

    /// <summary>Тийины → «150000.00».</summary>
    public static string Sums(long minor) => (minor / 100m).ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>
    /// Сумма от Click («150000», «150000.0», «150000.00») → тийины. null — не число, отрицательная или с долями тийина.
    /// </summary>
    public static long? ParseSums(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)
            || !decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var sums)
            || sums <= 0)
        {
            return null;
        }

        var minor = sums * 100m;
        return minor == decimal.Truncate(minor) && minor <= long.MaxValue ? (long)minor : null;
    }
}
