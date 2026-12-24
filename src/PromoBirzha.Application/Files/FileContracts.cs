using System.Text.Json.Serialization;
using PromoBirzha.Application.Common;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Application.Files;

/// <summary>Для чего файл: avatar, cover, companyLogo, statsProof, chatAttachment.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<FilePurposeCode>))]
public enum FilePurposeCode
{
    Avatar = 1,
    Cover = 2,
    CompanyLogo = 3,
    StatsProof = 4,
    ChatAttachment = 5,
    PortfolioCover = 6,
    Gallery = 7,
    IntroVideo = 8,
    ReportProof = 9,
}

/// <summary>awaitingUpload → scanning → ready или rejected.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<FileState>))]
public enum FileState
{
    AwaitingUpload = 1,
    Scanning = 2,
    Ready = 3,
    Rejected = 4,
}

/// <summary>Начать загрузку: что за файл и для чего. <c>size</c> — в байтах, точный.</summary>
public sealed record StartUploadRequest(FilePurposeCode Purpose, string FileName, string ContentType, long Size);

/// <summary>
/// Куда загружать: <c>PUT</c> на <c>uploadUrl</c> с телом-файлом и заголовками из <c>uploadHeaders</c>,
/// до <c>expiresAt</c>. Потом — <c>POST /api/files/{id}/complete</c>.
/// </summary>
public sealed record StartUploadResponse(
    Guid Id,
    string UploadUrl,
    IReadOnlyDictionary<string, string> UploadHeaders,
    DateTime ExpiresAt,
    long MaxSize);

/// <summary>
/// Файл. <c>url</c> — только у проверенного (<c>ready</c>); у отклонённого — <c>rejectReason</c> (код)
/// и <c>rejectMessage</c> (текст для человека).
/// </summary>
public sealed record FileResponse(
    Guid Id,
    FilePurposeCode Purpose,
    string FileName,
    string ContentType,
    long Size,
    FileState Status,
    string? RejectReason,
    string? RejectMessage,
    string? Url,
    DateTime CreatedAt);

/// <summary>Вложение в сообщении или заявке: открыть — по <c>url</c> (ссылка действует несколько минут после перехода).</summary>
public sealed record AttachmentResponse(Guid Id, string FileName, string ContentType, long Size, string Url);

/// <summary>Сменить фото профиля, обложку или логотип: id проверенного файла или null, чтобы убрать.</summary>
public sealed record SetMediaRequest(Guid? FileId);

/// <summary>Куда перенаправить за содержимым: короткая подписанная ссылка на хранилище.</summary>
public sealed record FileDownload(Uri Location, bool IsPublic, DateTimeOffset ExpiresAt);

/// <summary>
/// Короткая ссылка на содержимое закрытого файла (скриншоты статистики, вложения). Нужна браузеру:
/// картинка и видео не умеют передавать токен входа, поэтому фронт сначала получает ссылку, потом показывает файл.
/// </summary>
public sealed record FileLinkResponse(string Url, DateTime ExpiresAt);

public interface IFileService
{
    Task<Result<StartUploadResponse>> StartAsync(Guid userId, string role, StartUploadRequest request, CancellationToken cancellationToken);

    Task<Result<FileResponse>> CompleteAsync(Guid userId, Guid fileId, CancellationToken cancellationToken);

    Task<Result<FileResponse>> GetAsync(Guid userId, bool isStaff, Guid fileId, CancellationToken cancellationToken);

    /// <summary>userId null — аноним: доступны только аватары, обложки и логотипы.</summary>
    Task<Result<FileDownload>> DownloadAsync(Guid? userId, bool isStaff, Guid fileId, bool asAttachment, CancellationToken cancellationToken);
}

/// <summary>Адрес содержимого файла в API: перенаправляет на короткую ссылку хранилища после проверки доступа.</summary>
public static class FileUrls
{
    public static string Content(Guid fileId) => $"/api/files/{fileId}/content";
}
