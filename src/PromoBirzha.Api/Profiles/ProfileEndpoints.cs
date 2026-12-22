using PromoBirzha.Api.Auth;
using PromoBirzha.Api.Http;
using PromoBirzha.Api.Security;
using PromoBirzha.Application.Profiles;
using PromoBirzha.Application.Stats;

namespace PromoBirzha.Api.Profiles;

/// <summary>
/// Профили. Эндпоинты блогера и компании не принимают id профиля: профиль всегда свой, по токену.
/// Площадку ищем только внутри своего профиля — чужая даёт 404 (проверка владения).
/// </summary>
public static class ProfileEndpoints
{
    public static IEndpointRouteBuilder MapProfileEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/market", (IBloggerProfileService service) => Results.Ok(service.GetMarket()))
            .WithTags("Profiles")
            .WithName("GetMarket")
            .WithSummary("Рынок: валюта, площадки, разрешена ли на них реклама, какие форматы есть.")
            .Produces<MarketResponse>();

        app.MapGet("/api/bloggers/{profileId:guid}", async (Guid profileId, IBloggerProfileService service, IStatsService stats, CancellationToken ct) =>
            {
                var result = await service.GetPublicAsync(profileId, ct);
                return result.IsSuccess
                    ? Results.Ok(result.Value with { Badges = await stats.PublicBadgesAsync(profileId, ct) })
                    : result.ToOk();
            })
            .WithTags("Profiles")
            .WithName("GetBloggerProfile")
            .WithSummary("Профиль блогера для заказчика: площадки, охваты с уровнем проверки, цены, свободные даты на 90 дней.")
            .Produces<PublicBloggerProfileResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        // Только вошедшим: страница нужна блогеру, который решает, брать ли заказ, а не всему интернету (ADR 0035).
        app.MapGet("/api/companies/{profileId:guid}", async (Guid profileId, ICompanyProfileService service, CancellationToken ct) =>
                (await service.GetPublicAsync(profileId, ct)).ToOk())
            .RequireAuthorization()
            .WithTags("Profiles")
            .WithName("GetCompanyProfile")
            .WithSummary("Страница компании для блогеров: чем занимается, выполненные заказы, отзывы. Без телефона и реквизитов.")
            .Produces<PublicCompanyProfileResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        MapBlogger(app.MapGroup("/api/blogger").WithTags("Blogger profile").RequireAuthorization(AuthorizationPolicies.Blogger));
        MapCompany(app.MapGroup("/api/company").WithTags("Company profile").RequireAuthorization(AuthorizationPolicies.Company));
        MapModeration(app.MapGroup("/api/moderation").WithTags("Moderation").RequireAuthorization(AuthorizationPolicies.Staff));

        return app;
    }

    private static void MapBlogger(RouteGroupBuilder blogger)
    {
        blogger.MapGet("/profile", async (HttpContext http, IBloggerProfileService service, CancellationToken ct) =>
                (await service.GetOwnAsync(http.User.GetUserId(), ct)).ToOk())
            .WithName("GetOwnBloggerProfile")
            .Produces<OwnBloggerProfileResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        blogger.MapPut("/profile", async (SaveBloggerProfileRequest request, HttpContext http, IBloggerProfileService service, CancellationToken ct) =>
                (await service.SaveAsync(http.User.GetUserId(), request, ct)).ToOk())
            .WithName("SaveBloggerProfile")
            .WithSummary("Создать или обновить анкету. С version — проверка, что профиль не меняли в другой вкладке.")
            .Produces<OwnBloggerProfileResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        blogger.MapPost("/channels", async (SaveChannelRequest request, HttpContext http, IBloggerProfileService service, CancellationToken ct) =>
            {
                var result = await service.AddChannelAsync(http.User.GetUserId(), request, ct);
                return result.IsSuccess
                    ? Results.Created($"/api/blogger/channels/{result.Value.Id}", result.Value)
                    : ProblemResult.From(result.Error);
            })
            .WithName("AddChannel")
            .WithSummary("Добавить площадку. Выдаётся код для описания аккаунта — по нему модератор подтвердит владение.")
            .Produces<OwnChannelResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        blogger.MapPut("/channels/{channelId:guid}", async (Guid channelId, SaveChannelRequest request, HttpContext http, IBloggerProfileService service, CancellationToken ct) =>
                (await service.UpdateChannelAsync(http.User.GetUserId(), channelId, request, ct)).ToOk())
            .WithName("UpdateChannel")
            .WithSummary("Обновить аккаунт и охваты. Новые цифры снова «со слов блогера»; новое имя аккаунта — новая проверка.")
            .Produces<OwnChannelResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        blogger.MapDelete("/channels/{channelId:guid}", async (Guid channelId, HttpContext http, IBloggerProfileService service, CancellationToken ct) =>
                (await service.RemoveChannelAsync(http.User.GetUserId(), channelId, ct)).ToNoContent())
            .WithName("RemoveChannel")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        blogger.MapPut("/profile/primary-channel", async (SetPrimaryChannelRequest request, HttpContext http, IBloggerProfileService service, CancellationToken ct) =>
                (await service.SetPrimaryChannelAsync(http.User.GetUserId(), request, ct)).ToOk())
            .WithName("SetPrimaryChannel")
            .WithSummary("Основной аккаунт: под ним блогер виден в шапке, переписке и отзывах. Не выбран — подтверждённый с наибольшей аудиторией.")
            .Produces<OwnBloggerProfileResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        blogger.MapPut("/channels/{channelId:guid}/prices", async (Guid channelId, ReplacePricesRequest request, HttpContext http, IBloggerProfileService service, CancellationToken ct) =>
                (await service.ReplacePricesAsync(http.User.GetUserId(), channelId, request, ct)).ToOk())
            .WithName("ReplaceChannelPrices")
            .WithSummary("Прайс площадки целиком: формат, цена в сумах (минимальные единицы строкой), закреп и срок до удаления.")
            .Produces<OwnChannelResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        blogger.MapPost("/channels/{channelId:guid}/stats-actual", async (Guid channelId, HttpContext http, IBloggerProfileService service, CancellationToken ct) =>
                (await service.ConfirmStatsActualAsync(http.User.GetUserId(), channelId, ct)).ToOk())
            .WithName("ConfirmChannelStatsActual")
            .WithSummary("Цифры охватов прежние: обновить только дату, на которую они указаны. Уровень проверки не меняется.")
            .Produces<OwnChannelResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        blogger.MapPut("/channels/{channelId:guid}/audience", async (Guid channelId, SetAudienceRequest request, HttpContext http, IBloggerProfileService service, CancellationToken ct) =>
                (await service.SetAudienceAsync(http.User.GetUserId(), channelId, request, ct)).ToOk())
            .WithName("SetChannelAudience")
            .WithSummary("Аудитория аккаунта со слов блогера: пол, возраст, города. Сверить со скриншотами — в заявке на проверку статистики.")
            .Produces<OwnChannelResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        blogger.MapPost("/channels/{channelId:guid}/ownership-check", async (Guid channelId, HttpContext http, IBloggerProfileService service, CancellationToken ct) =>
                (await service.RequestOwnershipCheckAsync(http.User.GetUserId(), channelId, ct)).ToOk())
            .WithName("RequestOwnershipCheck")
            .WithSummary("Код размещён в описании аккаунта — отправить на проверку модератору.")
            .Produces<OwnChannelResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        blogger.MapPut("/availability", async (ReplaceAvailabilityRequest request, HttpContext http, IBloggerProfileService service, CancellationToken ct) =>
                (await service.ReplaceAvailabilityAsync(http.User.GetUserId(), request, ct)).ToOk())
            .WithName("ReplaceAvailability")
            .WithSummary("Свободные даты площадок с сегодняшнего дня целиком: channelIds — каким площадкам (пусто — всем). Периоды без пересечений, соседние склеиваются.")
            .Produces<OwnBloggerProfileResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        blogger.MapPut("/day-limits", async (SetDayLimitRequest request, HttpContext http, IBloggerProfileService service, CancellationToken ct) =>
                (await service.SetDayLimitAsync(http.User.GetUserId(), request, ct)).ToOk())
            .WithName("SetDayLimit")
            .WithSummary("«Реклам в день» на выбранные дни для формата площадки; dailyLimit = null — как в прайсе.")
            .Produces<OwnBloggerProfileResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static void MapCompany(RouteGroupBuilder company)
    {
        company.MapGet("/profile", async (HttpContext http, ICompanyProfileService service, CancellationToken ct) =>
                (await service.GetOwnAsync(http.User.GetUserId(), ct)).ToOk())
            .WithName("GetOwnCompanyProfile")
            .Produces<CompanyProfileResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        company.MapPut("/profile", async (SaveCompanyProfileRequest request, HttpContext http, ICompanyProfileService service, CancellationToken ct) =>
                (await service.SaveAsync(http.User.GetUserId(), request, ct)).ToOk())
            .WithName("SaveCompanyProfile")
            .Produces<CompanyProfileResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        company.MapPut("/requisites", async (SaveCompanyRequisitesRequest request, HttpContext http, ICompanyProfileService service, CancellationToken ct) =>
                (await service.SaveRequisitesAsync(http.User.GetUserId(), request, ct)).ToOk())
            .WithName("SaveCompanyRequisites")
            .WithSummary("Реквизиты для закрывающих документов: юридическое название и ИНН (9 цифр). Сначала нужен профиль.")
            .Produces<CompanyProfileResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static void MapModeration(RouteGroupBuilder moderation)
    {
        moderation.MapGet("/ownership", async (IModerationService service, CancellationToken ct) =>
                Results.Ok(await service.GetPendingOwnershipAsync(ct)))
            .WithName("GetPendingOwnership")
            .WithSummary("Аккаунты, ждущие проверки кода в описании, — сначала самые старые заявки.")
            .Produces<IReadOnlyList<PendingOwnershipResponse>>();

        moderation.MapPost("/ownership/{channelId:guid}/approve", async (Guid channelId, HttpContext http, IModerationService service, CancellationToken ct) =>
                (await service.ApproveOwnershipAsync(http.User.GetUserId(), channelId, ct)).ToNoContent())
            .WithName("ApproveOwnership")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        moderation.MapPost("/ownership/{channelId:guid}/reject", async (Guid channelId, RejectOwnershipRequest request, HttpContext http, IModerationService service, CancellationToken ct) =>
                (await service.RejectOwnershipAsync(http.User.GetUserId(), channelId, request, ct)).ToNoContent())
            .WithName("RejectOwnership")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }
}
