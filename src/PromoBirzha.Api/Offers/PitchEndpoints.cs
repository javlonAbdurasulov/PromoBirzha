using PromoBirzha.Api.Auth;
using PromoBirzha.Api.Http;
using PromoBirzha.Api.Security;
using PromoBirzha.Application.Offers;
using PromoBirzha.Application.Orders;

namespace PromoBirzha.Api.Offers;

/// <summary>Предложения блогеров компаниям с ценой и торгом (ADR 0040).</summary>
public static class PitchEndpoints
{
    public static IEndpointRouteBuilder MapPitchEndpoints(this IEndpointRouteBuilder app)
    {
        var pitches = app.MapGroup("/api/pitches").WithTags("Pitches").RequireAuthorization(AuthorizationPolicies.Member);

        pitches.MapPost("/", async (CreatePitchRequest request, HttpContext http, IPitchService service, CancellationToken ct) =>
            {
                var result = await service.CreateAsync(http.User.GetUserId(), request, ct);
                return result.IsSuccess ? Results.Created($"/api/pitches/{result.Value.Id}", result.Value) : ProblemResult.From(result.Error);
            })
            .RequireAuthorization(AuthorizationPolicies.Blogger)
            .WithName("CreatePitch")
            .WithSummary("Блогер предлагает компании рекламу: площадка, формат, цена и день.")
            .Produces<PitchResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        pitches.MapGet("/", async (HttpContext http, IPitchService service, CancellationToken ct) =>
                Results.Ok(await service.ListAsync(http.User.GetUserId(), ct)))
            .WithName("GetPitches")
            .WithSummary("Блогеру — отправленные, компании — полученные; новые сверху.")
            .Produces<IReadOnlyList<PitchResponse>>();

        pitches.MapGet("/{pitchId:guid}", async (Guid pitchId, HttpContext http, IPitchService service, CancellationToken ct) =>
                (await service.GetAsync(http.User.GetUserId(), pitchId, ct)).ToOk())
            .WithName("GetPitch")
            .Produces<PitchResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        pitches.MapPost("/{pitchId:guid}/counter", async (Guid pitchId, CounterPitchRequest request, HttpContext http, IPitchService service, CancellationToken ct) =>
                (await service.CounterAsync(http.User.GetUserId(), pitchId, request, ct)).ToOk())
            .WithName("CounterPitch")
            .WithSummary("Назвать свои цену и день в ответ. Назвать — значит согласиться на них.")
            .Produces<PitchResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        pitches.MapPost("/{pitchId:guid}/accept", async (Guid pitchId, AcceptPitchRequest request, HttpContext http, IOrderService service, CancellationToken ct) =>
                (await service.AcceptPitchAsync(http.User.GetUserId(), pitchId, request.Round, ct)).ToOk())
            .WithName("AcceptPitch")
            .WithSummary("Согласиться на последние условия: создаётся принятый заказ, деньги компании замораживаются. Не хватило — заказ ждёт оплаты.")
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        pitches.MapPost("/{pitchId:guid}/decline", async (Guid pitchId, DeclinePitchRequest request, HttpContext http, IPitchService service, CancellationToken ct) =>
                (await service.DeclineAsync(http.User.GetUserId(), pitchId, request, ct)).ToOk())
            .WithName("DeclinePitch")
            .WithSummary("Отказаться. Можно и не в свою очередь: названные условия перестают действовать.")
            .Produces<PitchResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }
}
