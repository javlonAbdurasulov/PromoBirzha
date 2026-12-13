using System.Security.Claims;
using PromoBirzha.Api.Auth;
using PromoBirzha.Api.Http;
using PromoBirzha.Api.Security;
using PromoBirzha.Application.Files;
using PromoBirzha.Application.Profiles;
using PromoBirzha.Domain.Users;
using PromoBirzha.Infrastructure.Identity;

namespace PromoBirzha.Api.Files;

/// <summary>
/// Файлы. Загрузка в три шага: <c>POST /api/files</c> → <c>PUT</c> файла напрямую в хранилище по выданной ссылке →
/// <c>POST /api/files/{id}/complete</c>. Потом файл проверяется (тип, метаданные, антивирус) — статус виден в
/// <c>GET /api/files/{id}</c>. Содержимое — <c>GET /api/files/{id}/content</c>: проверка доступа и перенаправление
/// на короткую ссылку хранилища.
/// </summary>
public static class FileEndpoints
{
    public static IEndpointRouteBuilder MapFileEndpoints(this IEndpointRouteBuilder app)
    {
        var files = app.MapGroup("/api/files").WithTags("Files");

        files.MapPost("/", async (StartUploadRequest request, HttpContext http, IFileService service, CancellationToken ct) =>
            {
                var result = await service.StartAsync(http.User.GetUserId(), Role(http.User), request, ct);
                return result.IsSuccess
                    ? Results.Created($"/api/files/{result.Value.Id}", result.Value)
                    : ProblemResult.From(result.Error);
            })
            .RequireAuthorization(AuthorizationPolicies.Member)
            .RequireRateLimiting(AuthRateLimiting.Uploads)
            .WithName("StartUpload")
            .WithSummary("Начать загрузку: ссылка для PUT в хранилище (действует 15 минут), заголовки и предел размера.")
            .Produces<StartUploadResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        files.MapPost("/{fileId:guid}/complete", async (Guid fileId, HttpContext http, IFileService service, CancellationToken ct) =>
                (await service.CompleteAsync(http.User.GetUserId(), fileId, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Member)
            .WithName("CompleteUpload")
            .WithSummary("Файл загружен — отправить на проверку. Повторный вызов безопасен.")
            .Produces<FileResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        files.MapGet("/{fileId:guid}", async (Guid fileId, HttpContext http, IFileService service, CancellationToken ct) =>
                (await service.GetAsync(http.User.GetUserId(), IsStaff(http.User), fileId, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Member)
            .WithName("GetFile")
            .WithSummary("Состояние своего файла: проверяется, готов или отклонён (с причиной).")
            .Produces<FileResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        // Без обязательного входа: фото профиля и логотипы видны всем. Остальное проверяет сервис.
        files.MapGet("/{fileId:guid}/content", async (Guid fileId, bool? download, HttpContext http, IFileService service, CancellationToken ct) =>
            {
                Guid? userId = http.User.Identity?.IsAuthenticated == true ? http.User.GetUserId() : null;
                var result = await service.DownloadAsync(userId, IsStaff(http.User), fileId, download == true, ct);
                if (result.IsFailure)
                {
                    return ProblemResult.From(result.Error);
                }

                // Ссылка короткоживущая: кэшировать само перенаправление нельзя дольше, чем она действует.
                http.Response.Headers.CacheControl = result.Value.IsPublic ? "public, max-age=60" : "private, no-store";
                return Results.Redirect(result.Value.Location.ToString());
            })
            .AllowAnonymous()
            .WithName("GetFileContent")
            .WithSummary("Содержимое файла: 302 на короткую ссылку хранилища. download=true — скачать, а не открыть.")
            .Produces(StatusCodes.Status302Found)
            .ProducesProblem(StatusCodes.Status404NotFound);

        // То же, что /content, но ссылкой в JSON: <img> и <video> не передают токен входа,
        // поэтому для закрытых файлов фронт берёт ссылку здесь и показывает файл прямо из хранилища.
        files.MapGet("/{fileId:guid}/link", async (Guid fileId, bool? download, HttpContext http, IFileService service, CancellationToken ct) =>
            {
                var result = await service.DownloadAsync(http.User.GetUserId(), IsStaff(http.User), fileId, download == true, ct);
                if (result.IsFailure)
                {
                    return ProblemResult.From(result.Error);
                }

                http.Response.Headers.CacheControl = "private, no-store";
                return Results.Ok(new FileLinkResponse(result.Value.Location.ToString(), result.Value.ExpiresAt.UtcDateTime));
            })
            .RequireAuthorization()
            .WithName("GetFileLink")
            .WithSummary("Короткая ссылка на содержимое файла (действует 5 минут) — для закрытых файлов в браузере.")
            .Produces<FileLinkResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        app.MapPut("/api/blogger/profile/avatar", async (SetMediaRequest request, HttpContext http, IProfileMediaService service, CancellationToken ct) =>
                (await service.SetAvatarAsync(http.User.GetUserId(), request, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Blogger)
            .WithTags("Blogger profile")
            .WithName("SetBloggerAvatar")
            .WithSummary("Фото профиля: id проверенного файла (purpose = avatar) или null, чтобы убрать.")
            .Produces<OwnBloggerProfileResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        app.MapPut("/api/blogger/profile/cover", async (SetMediaRequest request, HttpContext http, IProfileMediaService service, CancellationToken ct) =>
                (await service.SetCoverAsync(http.User.GetUserId(), request, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Blogger)
            .WithTags("Blogger profile")
            .WithName("SetBloggerCover")
            .WithSummary("Обложка профиля: id проверенного файла (purpose = cover) или null.")
            .Produces<OwnBloggerProfileResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        app.MapPut("/api/blogger/profile/gallery", async (SetGalleryRequest request, HttpContext http, IProfileMediaService service, CancellationToken ct) =>
                (await service.SetGalleryAsync(http.User.GetUserId(), request, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Blogger)
            .WithTags("Blogger profile")
            .WithName("SetBloggerGallery")
            .WithSummary("Галерея аккаунта целиком, в порядке показа: до 5 проверенных файлов (purpose = gallery).")
            .Produces<OwnBloggerProfileResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        app.MapPut("/api/blogger/profile/intro-video", async (SetMediaRequest request, HttpContext http, IProfileMediaService service, CancellationToken ct) =>
                (await service.SetIntroVideoAsync(http.User.GetUserId(), request, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Blogger)
            .WithTags("Blogger profile")
            .WithName("SetBloggerIntroVideo")
            .WithSummary("Видео-визитка до 30 секунд: id проверенного файла (purpose = introVideo) или null.")
            .Produces<OwnBloggerProfileResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        app.MapPut("/api/company/profile/logo", async (SetMediaRequest request, HttpContext http, IProfileMediaService service, CancellationToken ct) =>
                (await service.SetLogoAsync(http.User.GetUserId(), request, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Company)
            .WithTags("Company profile")
            .WithName("SetCompanyLogo")
            .WithSummary("Логотип компании: id проверенного файла (purpose = companyLogo) или null.")
            .Produces<CompanyProfileResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        MapStatsReviews(app);
        return app;
    }

    private static void MapStatsReviews(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/blogger/channels/{channelId:guid}/stats-reviews", async (Guid channelId, SubmitStatsReviewRequest request, HttpContext http, IStatsReviewService service, CancellationToken ct) =>
            {
                var result = await service.SubmitAsync(http.User.GetUserId(), channelId, request, ct);
                return result.IsSuccess
                    ? Results.Created($"/api/blogger/channels/{channelId}", result.Value)
                    : ProblemResult.From(result.Error);
            })
            .RequireAuthorization(AuthorizationPolicies.Blogger)
            .WithTags("Blogger profile")
            .WithName("SubmitStatsReview")
            .WithSummary("Отправить статистику на проверку: цифры и 1–10 проверенных скриншотов или записей экрана. Только по подтверждённой площадке.")
            .Produces<StatsReviewResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        var moderation = app.MapGroup("/api/moderation/stats-reviews").WithTags("Moderation").RequireAuthorization(AuthorizationPolicies.Staff);

        moderation.MapGet("/", async (IStatsReviewService service, CancellationToken ct) => Results.Ok(await service.PendingAsync(ct)))
            .WithName("GetPendingStatsReviews")
            .WithSummary("Заявки на проверку статистики, старые сверху.")
            .Produces<IReadOnlyList<PendingStatsReviewResponse>>();

        moderation.MapGet("/{reviewId:guid}", async (Guid reviewId, IStatsReviewService service, CancellationToken ct) =>
                (await service.GetAsync(reviewId, ct)).ToOk())
            .WithName("GetStatsReview")
            .Produces<PendingStatsReviewResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        moderation.MapPost("/{reviewId:guid}/approve", async (Guid reviewId, ApproveStatsReviewRequest request, HttpContext http, IStatsReviewService service, CancellationToken ct) =>
                (await service.ApproveAsync(http.User.GetUserId(), reviewId, request, ct)).ToNoContent())
            .WithName("ApproveStatsReview")
            .WithSummary("Подтвердить цифры, видные на скриншотах (можно поправить заявленные). Охваты получают уровень «по скриншотам».")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        moderation.MapPost("/{reviewId:guid}/reject", async (Guid reviewId, RejectStatsReviewRequest request, HttpContext http, IStatsReviewService service, CancellationToken ct) =>
                (await service.RejectAsync(http.User.GetUserId(), reviewId, request, ct)).ToNoContent())
            .WithName("RejectStatsReview")
            .WithSummary("Отклонить с причиной — блогер увидит её в профиле.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static string Role(ClaimsPrincipal user) => user.FindFirst(AccessTokenIssuer.RoleClaim)?.Value ?? string.Empty;

    /// <summary>Сотрудник — только вошедший со вторым фактором, как в остальной админке.</summary>
    private static bool IsStaff(ClaimsPrincipal user) =>
        (user.IsInRole(Roles.Admin) || user.IsInRole(Roles.Moderator))
        && user.HasClaim(AccessTokenIssuer.AuthMethodClaim, AuthMethods.MultiFactor);
}
