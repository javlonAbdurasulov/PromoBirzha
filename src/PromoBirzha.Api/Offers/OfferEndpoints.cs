using PromoBirzha.Api.Auth;
using PromoBirzha.Api.Http;
using PromoBirzha.Api.Security;
using PromoBirzha.Application.Offers;

namespace PromoBirzha.Api.Offers;

/// <summary>Предложения компаний блогерам: амбассадорство, интеграция, баннер (ADR 0039).</summary>
public static class OfferEndpoints
{
    public static IEndpointRouteBuilder MapOfferEndpoints(this IEndpointRouteBuilder app)
    {
        var offers = app.MapGroup("/api/offers").WithTags("Offers").RequireAuthorization(AuthorizationPolicies.Member);

        offers.MapPost("/", async (CreateOfferRequest request, HttpContext http, IOfferService service, CancellationToken ct) =>
            {
                var result = await service.CreateAsync(http.User.GetUserId(), request, ct);
                return result.IsSuccess ? Results.Created($"/api/offers/{result.Value.Id}", result.Value) : ProblemResult.From(result.Error);
            })
            .RequireAuthorization(AuthorizationPolicies.Company)
            .WithName("CreateOffer")
            .WithSummary("Предложить блогеру сотрудничество. Деньги не списываются.")
            .Produces<OfferResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        offers.MapGet("/", async (HttpContext http, IOfferService service, CancellationToken ct) =>
                Results.Ok(await service.ListAsync(http.User.GetUserId(), ct)))
            .WithName("GetOffers")
            .WithSummary("Компании — отправленные предложения, блогеру — полученные; новые сверху.")
            .Produces<IReadOnlyList<OfferResponse>>();

        offers.MapGet("/{offerId:guid}", async (Guid offerId, HttpContext http, IOfferService service, CancellationToken ct) =>
                (await service.GetAsync(http.User.GetUserId(), offerId, ct)).ToOk())
            .WithName("GetOffer")
            .Produces<OfferResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        Change(offers.MapPost("/{offerId:guid}/interested", async (Guid offerId, HttpContext http, IOfferService service, CancellationToken ct) =>
                (await service.InterestedAsync(http.User.GetUserId(), offerId, ct)).ToOk()))
            .RequireAuthorization(AuthorizationPolicies.Blogger)
            .WithName("AcceptOfferTalk")
            .WithSummary("Блогеру интересно: стороны видят телефоны друг друга и могут переписываться.");

        Change(offers.MapPost("/{offerId:guid}/decline", async (Guid offerId, DeclineOfferRequest request, HttpContext http, IOfferService service, CancellationToken ct) =>
                (await service.DeclineAsync(http.User.GetUserId(), offerId, request, ct)).ToOk()))
            .RequireAuthorization(AuthorizationPolicies.Blogger)
            .WithName("DeclineOffer")
            .ProducesProblem(StatusCodes.Status400BadRequest);

        Change(offers.MapPost("/{offerId:guid}/withdraw", async (Guid offerId, HttpContext http, IOfferService service, CancellationToken ct) =>
                (await service.WithdrawAsync(http.User.GetUserId(), offerId, ct)).ToOk()))
            .RequireAuthorization(AuthorizationPolicies.Company)
            .WithName("WithdrawOffer")
            .WithSummary("Компания забирает предложение, пока блогер не ответил.");

        Change(offers.MapPost("/{offerId:guid}/close", async (Guid offerId, HttpContext http, IOfferService service, CancellationToken ct) =>
                (await service.CloseAsync(http.User.GetUserId(), offerId, ct)).ToOk()))
            .WithName("CloseOffer")
            .WithSummary("Завершить разговор: писать больше нельзя, телефоны скрыты.");

        offers.MapGet("/{offerId:guid}/messages", async (Guid offerId, HttpContext http, IOfferService service, CancellationToken ct) =>
                (await service.MessagesAsync(http.User.GetUserId(), offerId, ct)).ToOk())
            .WithName("GetOfferMessages")
            .Produces<IReadOnlyList<OfferMessageResponse>>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        offers.MapPost("/{offerId:guid}/messages", async (Guid offerId, SendOfferMessageRequest request, HttpContext http, IOfferService service, CancellationToken ct) =>
                (await service.SendAsync(http.User.GetUserId(), offerId, request, ct)).ToOk())
            .WithName("SendOfferMessage")
            .Produces<OfferMessageResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        offers.MapPost("/{offerId:guid}/read", async (Guid offerId, HttpContext http, IOfferService service, CancellationToken ct) =>
            {
                var result = await service.MarkReadAsync(http.User.GetUserId(), offerId, ct);
                return result.IsSuccess ? Results.NoContent() : ProblemResult.From(result.Error);
            })
            .WithName("ReadOffer")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static RouteHandlerBuilder Change(RouteHandlerBuilder route) => route
        .Produces<OfferResponse>()
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict);
}
