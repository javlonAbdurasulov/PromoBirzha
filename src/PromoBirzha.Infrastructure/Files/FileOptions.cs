using System.ComponentModel.DataAnnotations;

namespace PromoBirzha.Infrastructure.Files;

/// <summary>
/// Хранилище файлов (S3-совместимое; локально MinIO). Ключи доступа — только из секретов окружения
/// (<c>Storage__AccessKey</c>, <c>Storage__SecretKey</c>). <see cref="PublicUrl"/> — адрес хранилища, который видит браузер:
/// на него подписываются ссылки загрузки и скачивания. Пусто — тот же, что <c>Infrastructure:MinioEndpoint</c>.
/// </summary>
public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    [Required]
    public string AccessKey { get; set; } = string.Empty;

    [Required]
    public string SecretKey { get; set; } = string.Empty;

    [Required]
    [RegularExpression("^[a-z0-9][a-z0-9.-]{1,61}[a-z0-9]$")]
    public string Bucket { get; set; } = "promobirzha";

    [Required]
    public string Region { get; set; } = "us-east-1";

    public string PublicUrl { get; set; } = string.Empty;

    /// <summary>Сколько действует ссылка на загрузку.</summary>
    [Range(1, 60)]
    public int UploadUrlMinutes { get; set; } = 15;

    /// <summary>Сколько действует ссылка на скачивание после проверки доступа.</summary>
    [Range(1, 60)]
    public int DownloadUrlMinutes { get; set; } = 5;

    /// <summary>Незавершённые и никуда не прикреплённые файлы удаляются через столько часов.</summary>
    [Range(1, 720)]
    public int OrphanHours { get; set; } = 24;

    /// <summary>Сколько незавершённых загрузок может быть у пользователя за час.</summary>
    [Range(1, 1000)]
    public int MaxPendingPerHour { get; set; } = 30;
}

public enum AntivirusMode
{
    /// <summary>Проверка clamd по TCP (INSTREAM). Обязательна вне разработки.</summary>
    ClamAv = 1,

    /// <summary>Без антивируса — только для локальной разработки и тестов.</summary>
    Off = 2,
}

public sealed class AntivirusOptions
{
    public const string SectionName = "Antivirus";

    public AntivirusMode Mode { get; set; } = AntivirusMode.ClamAv;

    public string Host { get; set; } = "127.0.0.1";

    [Range(1, 65535)]
    public int Port { get; set; } = 3310;

    [Range(5, 600)]
    public int TimeoutSeconds { get; set; } = 120;
}
