using PromoBirzha.Api.Auth;
using PromoBirzha.Api.Http;
using PromoBirzha.Api.Security;
using PromoBirzha.Application.Saved;

namespace PromoBirzha.Api.Saved;

/// <summary>«Мои блогеры» заказчика — компании или блогера (ADR 0037). Каждый видит только свой список.</summary>
public static class MyBloggersEndpoints
{
    public static IEndpointRouteBuilder MapMyBloggersEndpoints(this IEndpointRouteBuilder app)
    {
        var mine = app.MapGroup("/api/my-bloggers").WithTags("My bloggers").RequireAuthorization(AuthorizationPolicies.Member);

        mine.MapGet("/", async (HttpContext http, IMyBloggersService service, CancellationToken ct) =>
                Results.Ok(await service.ListAsync(http.User.GetUserId(), ct)))
            .WithName("GetMyBloggers")
            .WithSummary("Избранные блогеры и те, кто уже выполнял заказы смотрящего.")
            .Produces<IReadOnlyList<MyBloggerResponse>>();

        mine.MapGet("/saved", async (HttpContext http, IMyBloggersService service, CancellationToken ct) =>
                Results.Ok(await service.SavedIdsAsync(http.User.GetUserId(), ct)))
            .WithName("GetSavedBloggerIds")
            .WithSummary("Id избранных профилей — для отметок в каталоге.")
            .Produces<IReadOnlyList<Guid>>();

        mine.MapPut("/saved/{profileId:guid}", async (Guid profileId, HttpContext http, IMyBloggersService service, CancellationToken ct) =>
                (await service.SaveAsync(http.User.GetUserId(), profileId, ct)).ToNoContent())
            .WithName("SaveBlogger")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        mine.MapDelete("/saved/{profileId:guid}", async (Guid profileId, HttpContext http, IMyBloggersService service, CancellationToken ct) =>
            {
                await service.RemoveAsync(http.User.GetUserId(), profileId, ct);
                return Results.NoContent();
            })
            .WithName("RemoveSavedBlogger")
            .Produces(StatusCodes.Status204NoContent);

        return app;
    }
}
