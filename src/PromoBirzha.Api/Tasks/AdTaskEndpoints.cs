using PromoBirzha.Api.Auth;
using PromoBirzha.Api.Http;
using PromoBirzha.Api.Security;
using PromoBirzha.Application.Orders;
using PromoBirzha.Application.Tasks;
using PromoBirzha.Infrastructure.Identity;

namespace PromoBirzha.Api.Tasks;

/// <summary>Задания компаний и отклики блогеров (ADR 0036). Гостям не видны.</summary>
public static class AdTaskEndpoints
{
    public static IEndpointRouteBuilder MapAdTaskEndpoints(this IEndpointRouteBuilder app)
    {
        var tasks = app.MapGroup("/api/tasks").WithTags("Tasks");

        tasks.MapPost("/", async (CreateAdTaskRequest request, HttpContext http, IAdTaskService service, CancellationToken ct) =>
            {
                var result = await service.CreateAsync(http.User.GetUserId(), request, ct);
                return result.IsSuccess
                    ? Results.Created($"/api/tasks/{result.Value.Id}", result.Value)
                    : ProblemResult.From(result.Error);
            })
            .RequireAuthorization(AuthorizationPolicies.Company)
            .WithName("CreateTask")
            .WithSummary("Разместить задание. Деньги не списываются: замораживаются, когда компания выберет блогера.")
            .Produces<AdTaskResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        tasks.MapGet("/", async (string? platform, string? topic, int? page, HttpContext http, IAdTaskService service, CancellationToken ct) =>
                (await service.FeedAsync(http.User.GetUserId(), platform, topic, page ?? 1, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Blogger)
            .WithName("GetTasksFeed")
            .WithSummary("Лента открытых заданий для блогера, новые сверху, по 20.")
            .Produces<AdTasksPageResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest);

        tasks.MapGet("/mine", async (HttpContext http, IAdTaskService service, CancellationToken ct) =>
                Results.Ok(await service.MineAsync(http.User.GetUserId(), ct)))
            .RequireAuthorization(AuthorizationPolicies.Company)
            .WithName("GetMyTasks")
            .WithSummary("Задания своей компании: открытые сверху.")
            .Produces<IReadOnlyList<AdTaskResponse>>();

        tasks.MapGet("/replied", async (HttpContext http, IAdTaskService service, CancellationToken ct) =>
                Results.Ok(await service.RepliedAsync(http.User.GetUserId(), ct)))
            .RequireAuthorization(AuthorizationPolicies.Blogger)
            .WithName("GetRepliedTasks")
            .WithSummary("Задания, на которые блогер откликнулся.")
            .Produces<IReadOnlyList<AdTaskResponse>>();

        tasks.MapGet("/{taskId:guid}", async (Guid taskId, HttpContext http, IAdTaskService service, CancellationToken ct) =>
                (await service.GetAsync(http.User.GetUserId(), http.User.IsInRole(Roles.Company), taskId, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Member)
            .WithName("GetTask")
            .WithSummary("Задание: компании — только своё, блогеру — любое, вместе со своим откликом.")
            .Produces<AdTaskResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        tasks.MapPost("/{taskId:guid}/close", async (Guid taskId, HttpContext http, IAdTaskService service, CancellationToken ct) =>
                (await service.CloseAsync(http.User.GetUserId(), taskId, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Company)
            .WithName("CloseTask")
            .Produces<AdTaskResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        tasks.MapGet("/{taskId:guid}/replies", async (Guid taskId, HttpContext http, IAdTaskService service, CancellationToken ct) =>
                (await service.RepliesAsync(http.User.GetUserId(), taskId, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Company)
            .WithName("GetTaskReplies")
            .WithSummary("Отклики на своё задание. Блогеры цен друг друга не видят.")
            .Produces<IReadOnlyList<TaskReplyResponse>>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        tasks.MapPut("/{taskId:guid}/my-reply", async (Guid taskId, SaveTaskReplyRequest request, HttpContext http, IAdTaskService service, CancellationToken ct) =>
                (await service.ReplyAsync(http.User.GetUserId(), taskId, request, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Blogger)
            .WithName("SaveMyTaskReply")
            .WithSummary("Откликнуться своей ценой и днём или изменить отклик, пока компания не решила. Новых откликов — не больше 10 в день.")
            .Produces<AdTaskResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        tasks.MapDelete("/{taskId:guid}/my-reply", async (Guid taskId, HttpContext http, IAdTaskService service, CancellationToken ct) =>
                (await service.WithdrawAsync(http.User.GetUserId(), taskId, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Blogger)
            .WithName("WithdrawMyTaskReply")
            .Produces<AdTaskResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        tasks.MapPost("/{taskId:guid}/replies/{replyId:guid}/choose", async (Guid taskId, Guid replyId, HttpContext http, IOrderService service, CancellationToken ct) =>
                (await service.ChooseReplyAsync(http.User.GetUserId(), taskId, replyId, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Company)
            .WithName("ChooseTaskReply")
            .WithSummary("Выбрать блогера: создаётся принятый заказ, деньги замораживаются. Не хватило — заказ ждёт оплаты.")
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        tasks.MapPost("/{taskId:guid}/replies/{replyId:guid}/decline", async (Guid taskId, Guid replyId, HttpContext http, IAdTaskService service, CancellationToken ct) =>
                (await service.DeclineAsync(http.User.GetUserId(), taskId, replyId, ct)).ToNoContent())
            .RequireAuthorization(AuthorizationPolicies.Company)
            .WithName("DeclineTaskReply")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }
}
