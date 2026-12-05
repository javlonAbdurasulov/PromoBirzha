using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using PromoBirzha.Api.Auth;
using PromoBirzha.Api.Http;
using PromoBirzha.Api.Security;
using PromoBirzha.Application.Audit;
using PromoBirzha.Application.Notifications;
using PromoBirzha.Infrastructure.Identity;
using PromoBirzha.Infrastructure.Telegram;

namespace PromoBirzha.Api.Notifications;

/// <summary>Уведомления в приложении, настройки каналов, привязка Telegram и журнал действий сотрудников.</summary>
public static class NotificationEndpoints
{
    public static IEndpointRouteBuilder MapNotificationEndpoints(this IEndpointRouteBuilder app)
    {
        var notifications = app.MapGroup("/api/notifications").WithTags("Notifications").RequireAuthorization();

        notifications.MapGet("/", async (Guid? before, HttpContext http, INotificationService service, CancellationToken ct) =>
                Results.Ok(await service.ListAsync(http.User.GetUserId(), before, ct)))
            .WithName("GetNotifications")
            .WithSummary("Уведомления, новые сверху, по 30; более старые — before = id самого старого. unread — для счётчика.")
            .Produces<NotificationsPageResponse>();

        notifications.MapPost("/read", async (MarkNotificationsReadRequest request, HttpContext http, INotificationService service, CancellationToken ct) =>
            {
                await service.MarkReadAsync(http.User.GetUserId(), request, ct);
                return Results.NoContent();
            })
            .WithName("MarkNotificationsRead")
            .WithSummary("Отметить прочитанными: перечисленные ids или все, если список пуст.")
            .Produces(StatusCodes.Status204NoContent);

        notifications.MapGet("/settings", async (HttpContext http, INotificationService service, CancellationToken ct) =>
                Results.Ok(await service.GetSettingsAsync(http.User.GetUserId(), ct)))
            .WithName("GetNotificationSettings")
            .Produces<NotificationSettingsDto>();

        notifications.MapPut("/settings", async (NotificationSettingsDto request, HttpContext http, INotificationService service, CancellationToken ct) =>
                Results.Ok(await service.SaveSettingsAsync(http.User.GetUserId(), request, ct)))
            .WithName("SaveNotificationSettings")
            .WithSummary("Куда слать уведомления по категориям. Письма о безопасности аккаунта не отключаются.")
            .Produces<NotificationSettingsDto>();

        notifications.MapGet("/telegram", async (HttpContext http, ITelegramLinkService telegram, CancellationToken ct) =>
                Results.Ok(await telegram.StatusAsync(http.User.GetUserId(), ct)))
            .WithName("GetTelegramStatus")
            .Produces<TelegramStatusResponse>();

        notifications.MapPost("/telegram/link", async (HttpContext http, ITelegramLinkService telegram, CancellationToken ct) =>
                (await telegram.CreateLinkAsync(http.User.GetUserId(), ct)).ToOk())
            .RequireRateLimiting(AuthRateLimiting.Email)
            .WithName("CreateTelegramLink")
            .WithSummary("Одноразовая ссылка на бота (10 минут). Открыть, нажать «Start» — и уведомления придут в Telegram.")
            .Produces<TelegramLinkResponse>()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        notifications.MapDelete("/telegram", async (HttpContext http, ITelegramLinkService telegram, CancellationToken ct) =>
            {
                await telegram.UnlinkAsync(http.User.GetUserId(), ct);
                return Results.NoContent();
            })
            .WithName("UnlinkTelegram")
            .Produces(StatusCodes.Status204NoContent);

        // Telegram сам присылает сюда сообщения боту. Подлинность — секрет в заголовке, который знаем только мы и Telegram.
        app.MapPost("/api/telegram/webhook", async (TelegramUpdate update, HttpContext http, IOptions<TelegramOptions> options, TelegramUpdateHandler handler, CancellationToken ct) =>
            {
                var settings = options.Value;
                if (settings.Mode != TelegramMode.Webhook || string.IsNullOrEmpty(settings.WebhookSecret))
                {
                    return Results.NotFound();
                }

                if (!SecretMatches(http.Request.Headers["X-Telegram-Bot-Api-Secret-Token"].ToString(), settings.WebhookSecret))
                {
                    return Results.Unauthorized();
                }

                await handler.HandleAsync(update, ct);
                return Results.Ok();
            })
            .AllowAnonymous()
            .ExcludeFromDescription();

        app.MapGet("/api/admin/audit", async (
                string? action,
                Guid? actorId,
                Guid? targetId,
                DateTimeOffset? from,
                DateTimeOffset? to,
                Guid? before,
                IAuditReader reader,
                CancellationToken ct) =>
                Results.Ok(await reader.ReadAsync(new AuditQuery(action, actorId, targetId, from, to, before), ct)))
            .RequireAuthorization(AuthorizationPolicies.Admin)
            .WithTags("Moderation")
            .WithName("GetAuditLog")
            .WithSummary("Журнал действий сотрудников, новые сверху, по 50. Только администратор со вторым фактором.")
            .Produces<AuditPageResponse>();

        return app;
    }

    private static bool SecretMatches(string received, string expected) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(received), Encoding.UTF8.GetBytes(expected));
}

/// <summary>Кто действует — сотрудник из текущего запроса; вне запроса — система.</summary>
internal sealed class HttpAuditActor(IHttpContextAccessor accessor) : IAuditActor
{
    private ClaimsPrincipal? User => accessor.HttpContext?.User is { Identity.IsAuthenticated: true } user ? user : null;

    public Guid? UserId => User is { } user ? user.GetUserId() : null;

    public string Role => User?.FindFirst(AccessTokenIssuer.RoleClaim)?.Value ?? "system";

    public string? IpAddress => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
}
