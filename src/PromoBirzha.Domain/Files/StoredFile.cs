using PromoBirzha.Domain.Abstractions;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Files;

/// <summary>Для чего загружают файл: от этого зависят допустимые типы, размер и кто его видит. Хранится строкой.</summary>
public enum FilePurpose
{
    /// <summary>Фото профиля блогера. Видно всем.</summary>
    Avatar = 1,

    /// <summary>Обложка профиля блогера. Видна всем.</summary>
    Cover = 2,

    /// <summary>Логотип компании. Виден всем.</summary>
    CompanyLogo = 3,

    /// <summary>Скриншот или запись экрана статистики площадки. Видят владелец и сотрудники.</summary>
    StatsProof = 4,

    /// <summary>Вложение в переписке заказа. Видят стороны заказа и сотрудники.</summary>
    ChatAttachment = 5,

    /// <summary>Обложка работы в портфолио блогера (ADR 0029). Видна всем.</summary>
    PortfolioCover = 6,

    /// <summary>Скриншот аккаунта в галерее профиля (ADR 0030). Виден всем.</summary>
    Gallery = 7,

    /// <summary>Видео-визитка блогера до минуты (ADR 0030, 0034). Видна всем.</summary>
    IntroVideo = 8,

    /// <summary>Скриншот счётчика в отчёте по рекламе (ADR 0038). Видят стороны заказа и сотрудники.</summary>
    ReportProof = 9,
}

/// <summary>Путь файла: ждём загрузку → проверяем → готов к показу или отклонён.</summary>
public enum FileStatus
{
    /// <summary>Ссылка на загрузку выдана, файла в хранилище ещё нет.</summary>
    AwaitingUpload = 1,

    /// <summary>Файл загружен и ждёт проверки: тип по содержимому, метаданные, антивирус.</summary>
    Scanning = 2,

    /// <summary>Проверен и очищен — можно показывать.</summary>
    Ready = 3,

    /// <summary>Не прошёл проверку; сам файл из хранилища удалён.</summary>
    Rejected = 4,
}

/// <summary>Типы файлов, которые принимаем. Определяется по первым байтам, а не по имени и не по словам браузера.</summary>
public static class FileTypes
{
    public const string Jpeg = "image/jpeg";
    public const string Png = "image/png";
    public const string Webp = "image/webp";
    public const string Mp4 = "video/mp4";
    public const string Pdf = "application/pdf";

    public static bool IsImage(string contentType) => contentType is Jpeg or Png or Webp;

    public static string Extension(string contentType) => contentType switch
    {
        Jpeg => ".jpg",
        Png => ".png",
        Webp => ".webp",
        Mp4 => ".mp4",
        Pdf => ".pdf",
        _ => string.Empty,
    };
}

/// <summary>Что и какого размера можно загрузить для каждой цели.</summary>
public static class FilePolicy
{
    public const long Megabyte = 1024 * 1024;

    private static readonly IReadOnlyDictionary<string, long> Images = new Dictionary<string, long>
    {
        [FileTypes.Jpeg] = 10 * Megabyte,
        [FileTypes.Png] = 10 * Megabyte,
        [FileTypes.Webp] = 10 * Megabyte,
    };

    /// <summary>Допустимые типы и предел размера для каждого.</summary>
    public static IReadOnlyDictionary<string, long> Allowed(FilePurpose purpose) => purpose switch
    {
        FilePurpose.Avatar or FilePurpose.CompanyLogo or FilePurpose.PortfolioCover => Images.ToDictionary(p => p.Key, _ => 5 * Megabyte),
        FilePurpose.Cover or FilePurpose.Gallery => Images.ToDictionary(p => p.Key, _ => 8 * Megabyte),
        FilePurpose.ReportProof => Images,
        FilePurpose.IntroVideo => new Dictionary<string, long> { [FileTypes.Mp4] = StoredFile.IntroVideoMaxMegabytes * Megabyte },
        FilePurpose.StatsProof => new Dictionary<string, long>(Images) { [FileTypes.Mp4] = 100 * Megabyte },
        FilePurpose.ChatAttachment => new Dictionary<string, long>(Images) { [FileTypes.Pdf] = 20 * Megabyte },
        _ => new Dictionary<string, long>(),
    };

    public static long MaxSize(FilePurpose purpose, string contentType) =>
        Allowed(purpose).TryGetValue(contentType, out var max) ? max : 0;

    /// <summary>Аватар, обложка, логотип и обложки работ видны всем без входа.</summary>
    public static bool IsPublic(FilePurpose purpose) =>
        purpose is FilePurpose.Avatar or FilePurpose.Cover or FilePurpose.CompanyLogo or FilePurpose.PortfolioCover
            or FilePurpose.Gallery or FilePurpose.IntroVideo;
}

public static class FileErrors
{
    public static readonly Error NotFound = Error.NotFound("file.not_found", "Файл не найден.");

    public static readonly Error PurposeInvalid = Error.Validation("file.purpose_invalid", "Неизвестно, для чего этот файл.");

    public static readonly Error PurposeForbidden = Error.Forbidden("file.purpose_forbidden", "Такой файл может загрузить только владелец профиля нужного типа.");

    public static readonly Error NotUploaded = Error.Conflict("file.not_uploaded", "Файл ещё не загружен. Загрузите его по выданной ссылке и повторите.");

    public static readonly Error NotAwaitingUpload = Error.Conflict("file.already_completed", "Загрузка этого файла уже завершена.");

    public static readonly Error NotReady = Error.Conflict("file.not_ready", "Файл ещё проверяется или не прошёл проверку.");

    public static readonly Error WrongPurpose = Error.Validation("file.wrong_purpose", "Этот файл загружен для другого места.");

    public static readonly Error AlreadyUsed = Error.Conflict("file.already_used", "Этот файл уже прикреплён в другом месте. Загрузите его заново.");

    public static readonly Error TooManyPending = Error.TooManyRequests("file.too_many_pending", "Слишком много незавершённых загрузок. Завершите их или подождите час.", TimeSpan.FromHours(1));

    public static Error TypeNotAllowed(FilePurpose purpose) => Error.Validation(
        "file.type_not_allowed",
        purpose switch
        {
            FilePurpose.StatsProof => "Подходят фото JPG, PNG, WebP или видео MP4.",
            FilePurpose.ChatAttachment => "Подходят фото JPG, PNG, WebP или PDF.",
            _ => "Подходят фото JPG, PNG или WebP.",
        });

    public static Error TooLarge(long maxBytes) => Error.Validation(
        "file.too_large",
        $"Файл больше {maxBytes / FilePolicy.Megabyte} МБ. Уменьшите его и загрузите снова.");
}

/// <summary>Почему файл отклонён после загрузки. Код уходит на фронт — не переименовывать.</summary>
public static class FileRejection
{
    public const string TypeMismatch = "file.type_mismatch";
    public const string TooLarge = "file.too_large";
    public const string SizeMismatch = "file.size_mismatch";
    public const string Corrupt = "file.corrupt";
    public const string Infected = "file.infected";
    public const string TooLong = "file.too_long";

    public static string Explain(string code) => code switch
    {
        TypeMismatch => "Содержимое файла не совпадает с его типом. Загрузите настоящее фото, видео или PDF.",
        TooLarge => "Файл оказался больше допустимого размера.",
        SizeMismatch => "Размер загруженного файла не совпал с заявленным. Загрузите его заново.",
        Corrupt => "Файл повреждён или его не удалось прочитать.",
        Infected => "Антивирус нашёл в файле угрозу. Такой файл принять нельзя.",
        TooLong => $"Видео длиннее {StoredFile.IntroVideoMaxSeconds} секунд. Обрежьте его и загрузите снова.",
        _ => "Файл не прошёл проверку.",
    };
}

/// <summary>
/// Загруженный файл. Браузер кладёт его в хранилище напрямую по короткой ссылке, мимо API;
/// показывать его можно только после проверки (<see cref="FileStatus.Ready"/>). Пока файл никуда не прикреплён,
/// уборщик удаляет его через сутки.
/// </summary>
public sealed class StoredFile : Entity
{
    /// <summary>
    /// Видео-визитка — до минуты и 150 МБ (ADR 0034): минута ролика 1080p с телефона — 60–130 МБ, так снятое видео
    /// загружается без пережатия. Пределы прокси файлов и антивируса — 160 МБ (deploy/files-proxy, deploy/clamav).
    /// </summary>
    public const int IntroVideoMaxSeconds = 60;

    public const int IntroVideoMaxMegabytes = 150;

    public const int FileNameMaxLength = 120;
    public const int ContentTypeMaxLength = 64;

    private StoredFile()
    {
    }

    private StoredFile(Guid ownerUserId, FilePurpose purpose, string fileName, string contentType, long size, DateTimeOffset now)
    {
        OwnerUserId = ownerUserId;
        Purpose = purpose;
        FileName = fileName;
        ContentType = contentType;
        DeclaredSize = size;
        Status = FileStatus.AwaitingUpload;
        CreatedAt = now;
    }

    public Guid OwnerUserId { get; private set; }

    public FilePurpose Purpose { get; private set; }

    /// <summary>Имя для скачивания: очищено от путей и управляющих символов.</summary>
    public string FileName { get; private set; } = string.Empty;

    /// <summary>Тип, заявленный при загрузке; после проверки — подтверждён по содержимому.</summary>
    public string ContentType { get; private set; } = string.Empty;

    public long DeclaredSize { get; private set; }

    /// <summary>Размер очищенного файла, который отдаём.</summary>
    public long? Size { get; private set; }

    /// <summary>SHA-256 очищенного файла, hex.</summary>
    public string? Sha256 { get; private set; }

    public FileStatus Status { get; private set; }

    public string? RejectReason { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? UploadedAt { get; private set; }

    public DateTimeOffset? ReadyAt { get; private set; }

    /// <summary>Когда файл прикрепили (к профилю, заявке, сообщению). Без этого уборщик его удалит.</summary>
    public DateTimeOffset? AttachedAt { get; private set; }

    /// <summary>К чему прикреплён: заказ для вложений, площадка для статистики, профиль для аватара.</summary>
    public Guid? AttachedTo { get; private set; }

    /// <summary>Куда браузер кладёт файл до проверки. Отсюда его никто не читает, кроме проверки.</summary>
    public string IncomingKey => $"incoming/{Id:N}";

    /// <summary>Где лежит проверенный файл.</summary>
    public string StorageKey => $"files/{Id:N}{FileTypes.Extension(ContentType)}";

    public static Result<StoredFile> Create(Guid ownerUserId, FilePurpose purpose, string? fileName, string? contentType, long size, DateTimeOffset now)
    {
        if (!Enum.IsDefined(purpose))
        {
            return Result.Failure<StoredFile>(FileErrors.PurposeInvalid);
        }

        var type = (contentType ?? string.Empty).Trim().ToLowerInvariant();
        var max = FilePolicy.MaxSize(purpose, type);
        if (max == 0)
        {
            return Result.Failure<StoredFile>(FileErrors.TypeNotAllowed(purpose));
        }

        if (size <= 0 || size > max)
        {
            return Result.Failure<StoredFile>(FileErrors.TooLarge(max));
        }

        return Result.Success(new StoredFile(ownerUserId, purpose, CleanName(fileName, type), type, size, now));
    }

    public Result MarkUploaded(DateTimeOffset now)
    {
        if (Status != FileStatus.AwaitingUpload)
        {
            return Result.Failure(FileErrors.NotAwaitingUpload);
        }

        Status = FileStatus.Scanning;
        UploadedAt = now;
        return Result.Success();
    }

    public void MarkReady(long size, string sha256, DateTimeOffset now)
    {
        if (Status != FileStatus.Scanning)
        {
            return;
        }

        Status = FileStatus.Ready;
        Size = size;
        Sha256 = sha256;
        ReadyAt = now;
    }

    public void Reject(string reason)
    {
        if (Status is FileStatus.Ready or FileStatus.Rejected)
        {
            return;
        }

        Status = FileStatus.Rejected;
        RejectReason = reason;
    }

    /// <summary>Прикрепить свой проверенный файл к месту, для которого он загружен. Один файл — одно место.</summary>
    public Result AttachTo(Guid ownerUserId, FilePurpose purpose, Guid target, DateTimeOffset now)
    {
        if (OwnerUserId != ownerUserId)
        {
            return Result.Failure(FileErrors.NotFound);
        }

        if (Purpose != purpose)
        {
            return Result.Failure(FileErrors.WrongPurpose);
        }

        if (Status != FileStatus.Ready)
        {
            return Result.Failure(FileErrors.NotReady);
        }

        if (AttachedTo is { } current && current != target)
        {
            return Result.Failure(FileErrors.AlreadyUsed);
        }

        AttachedTo = target;
        AttachedAt ??= now;
        return Result.Success();
    }

    /// <summary>Открепить (фото профиля заменили или убрали): уборщик удалит файл при следующем обходе.</summary>
    public void Detach()
    {
        AttachedTo = null;
        AttachedAt = null;
    }

    /// <summary>Имя без путей, управляющих символов и кавычек, не длиннее предела, с расширением по типу.</summary>
    public static string CleanName(string? fileName, string contentType)
    {
        var name = Path.GetFileNameWithoutExtension((fileName ?? string.Empty).Replace('\\', '/').Split('/').Last());
        var clean = new string(name.Where(c => !char.IsControl(c) && c is not ('"' or '\'' or '<' or '>' or ':' or '*' or '?' or '|')).ToArray()).Trim();
        var extension = FileTypes.Extension(contentType);
        if (clean.Length == 0)
        {
            clean = "file";
        }

        var limit = FileNameMaxLength - extension.Length;
        return (clean.Length > limit ? clean[..limit].TrimEnd() : clean) + extension;
    }
}
