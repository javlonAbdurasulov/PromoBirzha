using PromoBirzha.Api.Auth;
using PromoBirzha.Api.Http;
using PromoBirzha.Api.Security;
using PromoBirzha.Application.Orders;
using PromoBirzha.Application.Reviews;
using PromoBirzha.Domain.Users;
using PromoBirzha.Infrastructure.Identity;

namespace PromoBirzha.Api.Orders;

/// <summary>Переписка, споры, отзывы и отчёт по рекламе.</summary>
public static class OrderTrustEndpoints
{
    public static IEndpointRouteBuilder MapOrderTrustEndpoints(this IEndpointRouteBuilder app)
    {
        var orders = app.MapGroup("/api/orders/{orderId:guid}").WithTags("Orders").RequireAuthorization();

        orders.MapGet("/messages", async (Guid orderId, Guid? before, HttpContext http, IOrderChatService chat, CancellationToken ct) =>
                (await chat.MessagesAsync(http.User.GetUserId(), IsStaff(http), orderId, before, ct)).ToOk())
            .WithName("GetOrderMessages")
            .WithSummary("Переписка заказа, по 50 сообщений; более старые — before = id самого раннего. Модератор читает любой заказ.")
            .Produces<MessagesPageResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        orders.MapPost("/messages", async (Guid orderId, SendMessageRequest request, HttpContext http, IOrderChatService chat, CancellationToken ct) =>
            {
                var result = await chat.SendAsync(http.User.GetUserId(), IsStaff(http), orderId, request, ct);
                return result.IsSuccess
                    ? Results.Created($"/api/orders/{orderId}/messages", result.Value)
                    : ProblemResult.From(result.Error);
            })
            .RequireRateLimiting(AuthRateLimiting.Chat)
            .WithName("SendOrderMessage")
            .WithSummary("Написать в переписку заказа. Повтор с тем же clientId вернёт то же сообщение.")
            .Produces<MessageResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        orders.MapPost("/messages/read", async (Guid orderId, HttpContext http, IOrderChatService chat, CancellationToken ct) =>
                (await chat.MarkReadAsync(http.User.GetUserId(), orderId, ct)).ToNoContent())
            .RequireAuthorization(AuthorizationPolicies.Member)
            .WithName("MarkOrderMessagesRead")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        orders.MapPost("/addons", async (Guid orderId, OfferAddonRequest request, HttpContext http, IOrderService service, CancellationToken ct) =>
                (await service.OfferAddonAsync(http.User.GetUserId(), orderId, request, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Member)
            .WithName("OfferOrderAddon")
            .WithSummary("Предложить доп к заказу в работе: что ещё сделать и за сколько. Согласиться должна другая сторона.")
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        orders.MapPost("/addons/{addonId:guid}/accept", async (Guid orderId, Guid addonId, HttpContext http, IOrderService service, CancellationToken ct) =>
                (await service.AcceptAddonAsync(http.User.GetUserId(), orderId, addonId, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Member)
            .WithName("AcceptOrderAddon")
            .WithSummary("Согласиться на доп: сумма списывается с баланса заказчика и замораживается вместе с заказом.")
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        orders.MapPost("/addons/{addonId:guid}/decline", async (Guid orderId, Guid addonId, HttpContext http, IOrderService service, CancellationToken ct) =>
                (await service.DeclineAddonAsync(http.User.GetUserId(), orderId, addonId, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Member)
            .WithName("DeclineOrderAddon")
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        orders.MapPost("/addons/{addonId:guid}/withdraw", async (Guid orderId, Guid addonId, HttpContext http, IOrderService service, CancellationToken ct) =>
                (await service.WithdrawAddonAsync(http.User.GetUserId(), orderId, addonId, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Member)
            .WithName("WithdrawOrderAddon")
            .WithSummary("Забрать свой доп, пока на него не ответили.")
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        orders.MapGet("/report", async (Guid orderId, HttpContext http, IAdReportService reports, CancellationToken ct) =>
                (await reports.GetAsync(http.User.GetUserId(), IsStaff(http), orderId, ct)).ToOk())
            .WithName("GetAdReport")
            .WithSummary("Отчёт по рекламе: просмотры через 24 часа и 7 дней со слов блогера. До выхода поста — пустой список.")
            .Produces<AdReportResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        orders.MapPut("/report/{period}", async (Guid orderId, string period, SubmitAdReportRequest request, HttpContext http, IAdReportService reports, CancellationToken ct) =>
                (await reports.SubmitAsync(http.User.GetUserId(), orderId, period, request, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Member)
            .WithName("SubmitAdReport")
            .WithSummary("Блогер присылает просмотры (period: day или week) или исправляет их в течение суток. На оплату не влияет.")
            .Produces<AdReportResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        orders.MapPost("/dispute", async (Guid orderId, OpenDisputeRequest request, HttpContext http, IOrderService service, CancellationToken ct) =>
                (await service.OpenDisputeAsync(http.User.GetUserId(), orderId, request, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Member)
            .WithName("OpenDispute")
            .WithSummary("Компания не согласна с постом: деньги замораживаются до решения модератора, автоплатёж останавливается.")
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        orders.MapPost("/review", async (Guid orderId, WriteReviewRequest request, HttpContext http, IReviewService reviews, CancellationToken ct) =>
            {
                var result = await reviews.WriteAsync(http.User.GetUserId(), orderId, request, ct);
                return result.IsSuccess
                    ? Results.Created($"/api/orders/{orderId}/review", result.Value)
                    : ProblemResult.From(result.Error);
            })
            .RequireAuthorization(AuthorizationPolicies.Member)
            .WithName("WriteReview")
            .WithSummary("Отзыв о другой стороне выполненного заказа: оценка 1–5 и текст. Один раз, в течение 30 дней.")
            .Produces<ReviewResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        app.MapGet("/api/bloggers/{profileId:guid}/reviews", async (Guid profileId, int? page, IReviewService reviews, CancellationToken ct) =>
                (await reviews.ForBloggerAsync(profileId, page ?? 1, ct)).ToOk())
            .WithTags("Profiles")
            .WithName("GetBloggerReviews")
            .WithSummary("Отзывы компаний о блогере по оплаченным заказам, новые сверху, по 10.")
            .Produces<ReviewsPageResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        app.MapGet("/api/companies/{profileId:guid}/reviews", async (Guid profileId, int? page, IReviewService reviews, CancellationToken ct) =>
                (await reviews.ForCompanyAsync(profileId, page ?? 1, ct)).ToOk())
            .RequireAuthorization()
            .WithTags("Profiles")
            .WithName("GetCompanyReviews")
            .WithSummary("Отзывы блогеров о компании по выполненным заказам, новые сверху, по 10.")
            .Produces<ReviewsPageResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        var staff = app.MapGroup("/api/admin/disputes").WithTags("Moderation").RequireAuthorization(AuthorizationPolicies.Staff);

        staff.MapGet("/", async (IOrderService service, CancellationToken ct) => Results.Ok(await service.DisputesAsync(ct)))
            .WithName("GetDisputes")
            .WithSummary("Открытые споры, старые сверху. Переписку заказа модератор читает через /api/orders/{id}/messages.")
            .Produces<IReadOnlyList<OrderResponse>>();

        staff.MapGet("/{orderId:guid}", async (Guid orderId, IOrderService service, CancellationToken ct) =>
                (await service.GetForStaffAsync(orderId, ct)).ToOk())
            .WithName("GetDisputeOrder")
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        staff.MapPost("/{orderId:guid}/resolve", async (Guid orderId, ResolveDisputeRequest request, HttpContext http, IOrderService service, CancellationToken ct) =>
                (await service.ResolveDisputeAsync(http.User.GetUserId(), orderId, request, ct)).ToOk())
            .WithName("ResolveDispute")
            .WithSummary("Решить спор: деньги блогеру (минус комиссия) или компании. Комментарий видят обе стороны.")
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }

    /// <summary>
    /// Модератор видит переписку любого заказа — но только вошедший со вторым фактором, как в остальной админке.
    /// </summary>
    private static bool IsStaff(HttpContext http) =>
        (http.User.IsInRole(Roles.Admin) || http.User.IsInRole(Roles.Moderator))
        && http.User.HasClaim(AccessTokenIssuer.AuthMethodClaim, AuthMethods.MultiFactor);
}
