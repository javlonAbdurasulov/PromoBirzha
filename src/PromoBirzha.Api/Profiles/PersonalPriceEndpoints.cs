using PromoBirzha.Api.Auth;
using PromoBirzha.Api.Http;
using PromoBirzha.Api.Security;
using PromoBirzha.Application.Profiles;

namespace PromoBirzha.Api.Profiles;

/// <summary>Персональные цены (ADR 0045): блогер назначает, заказчик видит только свои.</summary>
public static class PersonalPriceEndpoints
{
    public static IEndpointRouteBuilder MapPersonalPriceEndpoints(this IEndpointRouteBuilder app)
    {
        var own = app.MapGroup("/api/blogger/personal-prices").WithTags("Personal prices").RequireAuthorization(AuthorizationPolicies.Blogger);

        own.MapGet("/", async (HttpContext http, IPersonalPriceService service, CancellationToken ct) =>
                Results.Ok(await service.ListAsync(http.User.GetUserId(), ct)))
            .WithName("GetPersonalPrices")
            .WithSummary("Персональные цены, которые блогер дал своим заказчикам.")
            .Produces<IReadOnlyList<PersonalPriceResponse>>();

        own.MapPut("/", async (SetPersonalPriceRequest request, HttpContext http, IPersonalPriceService service, CancellationToken ct) =>
                (await service.SetAsync(http.User.GetUserId(), request, ct)).ToOk())
            .WithName("SetPersonalPrice")
            .WithSummary("Назначить или изменить цену заказчику, у которого есть завершённый заказ. Ниже прайса.")
            .Produces<PersonalPriceResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        own.MapDelete("/{priceId:guid}", async (Guid priceId, HttpContext http, IPersonalPriceService service, CancellationToken ct) =>
                (await service.RemoveAsync(http.User.GetUserId(), priceId, ct)).ToNoContent())
            .WithName("RemovePersonalPrice")
            .WithSummary("Убрать персональную цену: дальше заказчик платит по прайсу. Уже отправленные заявки не меняются.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        // Не часть публичного профиля: тот одинаков для всех и кэшируется.
        app.MapGet("/api/my-prices/{profileId:guid}", async (Guid profileId, HttpContext http, IPersonalPriceService service, CancellationToken ct) =>
                Results.Ok(await service.MineAsync(http.User.GetUserId(), profileId, ct)))
            .RequireAuthorization(AuthorizationPolicies.Member)
            .WithTags("Personal prices")
            .WithName("GetMyPrices")
            .WithSummary("Персональные цены этого блогера для смотрящего. Нет — пустой список.")
            .Produces<IReadOnlyList<MyPriceResponse>>();

        return app;
    }
}
