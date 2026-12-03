using System.Text.RegularExpressions;
using Serilog.Core;
using Serilog.Events;

namespace PromoBirzha.Infrastructure.Logging;

/// <summary>
/// Вырезает из логов пароли, токены, заголовок Authorization, <c>access_token</c> из query, email и телефоны.
/// Работает по имени свойства (Password, RefreshToken, Email…) и по содержимому строк (JWT, Bearer, ?token=).
/// Подключается последним энричером, чтобы видеть все свойства события.
/// </summary>
public sealed partial class SensitiveDataMaskingEnricher : ILogEventEnricher
{
    private const string Mask = "***";

    private static readonly ScalarValue MaskedValue = new(Mask);

    private static readonly string[] SensitiveNameParts =
    [
        "password", "passwd", "secret", "token", "authorization", "cookie",
        "apikey", "cardnumber", "cvv", "phone", "email",
    ];

    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        foreach (var (name, value) in logEvent.Properties.ToArray())
        {
            var masked = MaskValue(name, value);
            if (!ReferenceEquals(masked, value))
            {
                logEvent.AddOrUpdateProperty(new LogEventProperty(name, masked));
            }
        }
    }

    internal static LogEventPropertyValue MaskValue(string name, LogEventPropertyValue value)
    {
        if (IsSensitiveName(name))
        {
            return MaskedValue;
        }

        switch (value)
        {
            case ScalarValue { Value: string text }:
                var maskedText = MaskText(text);
                return string.Equals(maskedText, text, StringComparison.Ordinal) ? value : new ScalarValue(maskedText);

            case StructureValue structure:
                return new StructureValue(
                    structure.Properties.Select(p => new LogEventProperty(p.Name, MaskValue(p.Name, p.Value))),
                    structure.TypeTag);

            case SequenceValue sequence:
                return new SequenceValue(sequence.Elements.Select(e => MaskValue(string.Empty, e)));

            case DictionaryValue dictionary:
                return new DictionaryValue(dictionary.Elements.Select(pair =>
                    new KeyValuePair<ScalarValue, LogEventPropertyValue>(
                        pair.Key,
                        MaskValue(pair.Key.Value?.ToString() ?? string.Empty, pair.Value))));

            default:
                return value;
        }
    }

    internal static string MaskText(string text)
    {
        try
        {
            var result = BearerRegex().Replace(text, "Bearer " + Mask);
            result = JwtRegex().Replace(result, Mask);
            result = QueryTokenRegex().Replace(result, "$1=" + Mask);
            result = EmailRegex().Replace(result, Mask + "@" + Mask);
            result = PhoneRegex().Replace(result, "+" + Mask);
            return result;
        }
        catch (RegexMatchTimeoutException)
        {
            // Если строка слишком тяжёлая для проверки, безопаснее не логировать её вовсе.
            return Mask;
        }
    }

    private static bool IsSensitiveName(string name)
    {
        if (name.Length == 0)
        {
            return false;
        }

        var normalized = name.Replace("_", string.Empty).Replace("-", string.Empty).ToLowerInvariant();
        foreach (var part in SensitiveNameParts)
        {
            if (normalized.Contains(part, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex(@"\bbearer\s+[A-Za-z0-9._~+/=-]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 200)]
    private static partial Regex BearerRegex();

    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]*", RegexOptions.CultureInvariant, 200)]
    private static partial Regex JwtRegex();

    [GeneratedRegex(@"\b(access_token|refresh_token|id_token|token|password|code)=[^&\s""]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 200)]
    private static partial Regex QueryTokenRegex();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant, 200)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"\+\d[\d\s()-]{7,}\d", RegexOptions.CultureInvariant, 200)]
    private static partial Regex PhoneRegex();
}
