using System.ComponentModel.DataAnnotations;

namespace PromoBirzha.Infrastructure;

/// <summary>
/// Адреса внешних сервисов. Секреты (пароли в строках подключения) в git не попадают:
/// локально — appsettings.Development.json с dev-паролями docker-compose или user-secrets,
/// в проде — переменные окружения (например, <c>Infrastructure__RabbitMqUri</c>).
/// Строки подключения PostgreSQL и Redis лежат в стандартной секции ConnectionStrings.
/// </summary>
public sealed class InfrastructureOptions
{
    public const string SectionName = "Infrastructure";

    [Required]
    public string RabbitMqUri { get; set; } = string.Empty;

    [Required]
    [Url]
    public string MinioEndpoint { get; set; } = string.Empty;
}
