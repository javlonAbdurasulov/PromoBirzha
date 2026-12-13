using PromoBirzha.Api.Auth;
using PromoBirzha.Api.Http;
using PromoBirzha.Api.Security;
using PromoBirzha.Application.Files;
using PromoBirzha.Application.Profiles;

namespace PromoBirzha.Api.Profiles;

/// <summary>Портфолио блогера (ADR 0029). Видят все — в публичном профиле; меняет только сам блогер.</summary>
public static class PortfolioEndpoints
{
    public static IEndpointRouteBuilder MapPortfolioEndpoints(this IEndpointRouteBuilder app)
    {
        var portfolio = app.MapGroup("/api/blogger/portfolio")
            .WithTags("Blogger portfolio")
            .RequireAuthorization(AuthorizationPolicies.Blogger);

        portfolio.MapGet("", async (HttpContext http, IPortfolioService service, CancellationToken ct) =>
                (await service.ListOwnAsync(http.User.GetUserId(), ct)).ToOk())
            .WithName("GetOwnPortfolio")
            .WithSummary("Свои работы: из сделок — первыми, затем свежие.")
            .Produces<IReadOnlyList<PortfolioItemResponse>>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        portfolio.MapPost("", async (AddPortfolioItemRequest request, HttpContext http, IPortfolioService service, CancellationToken ct) =>
                Created(await service.AddAsync(http.User.GetUserId(), request, ct)))
            .WithName("AddPortfolioItem")
            .WithSummary("Добавить работу: ссылка https на пост, рилс или видео в Telegram, Instagram, TikTok или YouTube. Не больше 9.")
            .Produces<PortfolioItemResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        portfolio.MapPost("/deals", async (AddDealToPortfolioRequest request, HttpContext http, IPortfolioService service, CancellationToken ct) =>
                Created(await service.AddDealAsync(http.User.GetUserId(), request, ct)))
            .WithName("AddDealToPortfolio")
            .WithSummary("Добавить в работы свою завершённую сделку: ссылка на пост — из заказа, с отметкой «подтверждено сделкой».")
            .Produces<PortfolioItemResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        portfolio.MapPut("/{itemId:guid}", async (Guid itemId, UpdatePortfolioItemRequest request, HttpContext http, IPortfolioService service, CancellationToken ct) =>
                (await service.UpdateAsync(http.User.GetUserId(), itemId, request, ct)).ToOk())
            .WithName("UpdatePortfolioItem")
            .Produces<PortfolioItemResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        portfolio.MapPut("/{itemId:guid}/cover", async (Guid itemId, SetMediaRequest request, HttpContext http, IPortfolioService service, CancellationToken ct) =>
                (await service.SetCoverAsync(http.User.GetUserId(), itemId, request, ct)).ToOk())
            .WithName("SetPortfolioCover")
            .WithSummary("Обложка работы: свой проверенный файл назначения portfolioCover; fileId = null — убрать.")
            .Produces<PortfolioItemResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        portfolio.MapDelete("/{itemId:guid}", async (Guid itemId, HttpContext http, IPortfolioService service, CancellationToken ct) =>
                (await service.RemoveAsync(http.User.GetUserId(), itemId, ct)).ToNoContent())
            .WithName("RemovePortfolioItem")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static IResult Created(SharedKernel.Result<PortfolioItemResponse> result) =>
        result.IsSuccess ? Results.Created($"/api/blogger/portfolio/{result.Value.Id}", result.Value) : ProblemResult.From(result.Error);
}
