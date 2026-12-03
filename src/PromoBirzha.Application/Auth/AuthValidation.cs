using System.Net.Mail;
using PromoBirzha.Application.Common;

namespace PromoBirzha.Application.Auth;

/// <summary>
/// Правила для почты и пароля. Пароль: от 10 до 128 символов, без требований «цифра + спецсимвол» —
/// длина защищает лучше, а сложные правила ведут к паролям на стикерах (NIST SP 800-63B).
/// </summary>
public static class AuthValidation
{
    public const int EmailMaxLength = 254;
    public const int PasswordMinLength = 10;
    public const int PasswordMaxLength = 128;

    public static string NormalizeEmail(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();

    public static bool IsValidEmail(string normalizedEmail)
    {
        if (normalizedEmail.Length is 0 or > EmailMaxLength)
        {
            return false;
        }

        var at = normalizedEmail.IndexOf('@', StringComparison.Ordinal);
        if (at <= 0 || at != normalizedEmail.LastIndexOf('@') || !normalizedEmail[(at + 1)..].Contains('.', StringComparison.Ordinal))
        {
            return false;
        }

        return MailAddress.TryCreate(normalizedEmail, out var address)
            && string.Equals(address.Address, normalizedEmail, StringComparison.Ordinal);
    }

    public static void ValidateEmail(FieldErrors errors, string field, string normalizedEmail)
    {
        if (!IsValidEmail(normalizedEmail))
        {
            errors.Add(field, "Введите почту в формате name@example.com.");
        }
    }

    public static void ValidateNewPassword(FieldErrors errors, string field, string? password, string? normalizedEmail)
    {
        if (string.IsNullOrEmpty(password) || password.Length < PasswordMinLength)
        {
            errors.Add(field, $"Пароль должен быть не короче {PasswordMinLength} символов.");
            return;
        }

        if (password.Length > PasswordMaxLength)
        {
            errors.Add(field, $"Пароль должен быть не длиннее {PasswordMaxLength} символов.");
            return;
        }

        if (string.IsNullOrWhiteSpace(password))
        {
            errors.Add(field, "Пароль не может состоять только из пробелов.");
            return;
        }

        if (normalizedEmail is { Length: > 0 } && string.Equals(password.Trim(), normalizedEmail, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add(field, "Пароль не должен совпадать с почтой.");
        }
    }
}
