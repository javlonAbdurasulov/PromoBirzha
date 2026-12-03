using System.ComponentModel.DataAnnotations;

namespace PromoBirzha.Infrastructure.Email;

/// <summary>
/// SMTP. Локально — Mailpit из docker-compose (письма видны на http://localhost:8025, наружу не уходят).
/// В проде — почтовый провайдер, пароль через переменную окружения <c>Email__Password</c>.
/// </summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";

    [Required]
    public string SmtpHost { get; set; } = "localhost";

    [Range(1, 65535)]
    public int SmtpPort { get; set; } = 1025;

    public bool EnableSsl { get; set; }

    public string? UserName { get; set; }

    public string? Password { get; set; }

    [Required]
    [EmailAddress]
    public string FromAddress { get; set; } = "no-reply@promobirzha.local";

    [Required]
    public string FromName { get; set; } = "ПромоБиржа";
}
