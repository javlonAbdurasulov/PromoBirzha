using PromoBirzha.Application.Common;

namespace PromoBirzha.Infrastructure.Profiles;

/// <summary>Проверка текстовых полей анкет: обрезка пробелов, длина, обязательность.</summary>
internal static class ProfileValidation
{
    public static string? Text(FieldErrors errors, string field, string? value, int maxLength, bool required, int minLength = 1)
    {
        var text = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (text is null)
        {
            if (required)
            {
                errors.Add(field, "Заполните поле.");
            }

            return null;
        }

        if (text.Length < minLength || text.Length > maxLength)
        {
            errors.Add(field, minLength > 1 ? $"От {minLength} до {maxLength} символов." : $"Не длиннее {maxLength} символов.");
        }

        return text;
    }

    /// <summary>Сайт: только http(s) и только адрес, без javascript: и прочего, что может оказаться ссылкой на странице.</summary>
    public static string? Website(FieldErrors errors, string field, string? value, int maxLength)
    {
        var text = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (text is null)
        {
            return null;
        }

        if (!text.Contains("://", StringComparison.Ordinal))
        {
            text = "https://" + text;
        }

        if (text.Length > maxLength
            || !Uri.TryCreate(text, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")
            || !uri.Host.Contains('.', StringComparison.Ordinal))
        {
            errors.Add(field, "Укажите адрес сайта, например example.uz.");
            return null;
        }

        return uri.ToString();
    }

    /// <summary>
    /// Телефон Узбекистана: «+998 90 123 45 67», «998901234567» или «90 123 45 67» → «+998901234567». Пусто — null.
    /// </summary>
    public static string? UzPhone(FieldErrors errors, string field, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var digits = new string(value.Where(char.IsAsciiDigit).ToArray());
        if (digits.Length == 9)
        {
            digits = "998" + digits;
        }

        var allowed = value.All(c => char.IsAsciiDigit(c) || c is '+' or ' ' or '-' or '(' or ')');
        if (!allowed || digits.Length != 12 || !digits.StartsWith("998", StringComparison.Ordinal))
        {
            errors.Add(field, "Телефон в Узбекистане: +998 и 9 цифр, например +998 90 123 45 67.");
            return null;
        }

        return "+" + digits;
    }

    public static DateOnly Today(string timeZoneId, DateTimeOffset now)
    {
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var found) ? found : TimeZoneInfo.Utc;
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
    }
}
