using PromoBirzha.Api.Auth;
using PromoBirzha.Api.Http;
using PromoBirzha.Api.Security;
using PromoBirzha.Application.Orders;
using PromoBirzha.Application.Payments;

namespace PromoBirzha.Api.Payments;

/// <summary>
/// Баланс, пополнение, выплаты и заказы с эскроу. Всё — только своё: чужой заказ, пополнение или выплата дают 404.
/// Суммы в ответах — MoneyDto (минимальные единицы строкой).
/// </summary>
public static class PaymentEndpoints
{
    public static IEndpointRouteBuilder MapPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        MapWallet(app.MapGroup("/api/wallet").WithTags("Wallet").RequireAuthorization(AuthorizationPolicies.Member));
        MapOrders(app.MapGroup("/api/orders").WithTags("Orders").RequireAuthorization(AuthorizationPolicies.Member));
        MapStaff(app.MapGroup("/api/admin").WithTags("Payments admin").RequireAuthorization(AuthorizationPolicies.Staff));
        return app;
    }

    private static void MapWallet(RouteGroupBuilder wallet)
    {
        wallet.MapGet("/", async (HttpContext http, IWalletService service, CancellationToken ct) =>
                Results.Ok(await service.GetAsync(http.User.GetUserId(), ct)))
            .WithName("GetWallet")
            .WithSummary("Баланс: доступно, в заказах, выплаты в работе; комиссия и минимальные суммы.")
            .Produces<WalletResponse>();

        wallet.MapGet("/operations", async (int? page, HttpContext http, IWalletService service, CancellationToken ct) =>
                (await service.OperationsAsync(http.User.GetUserId(), page ?? 1, ct)).ToOk())
            .WithName("GetWalletOperations")
            .WithSummary("Движения по балансу, новые сверху, по 20 на странице.")
            .Produces<OperationsPageResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest);

        wallet.MapPost("/top-ups", async (CreateTopUpRequest request, HttpContext http, IWalletService service, CancellationToken ct) =>
            {
                var result = await service.CreateTopUpAsync(http.User.GetUserId(), request, ct);
                return result.IsSuccess
                    ? Results.Created($"/api/wallet/top-ups/{result.Value.Id}", result.Value)
                    : ProblemResult.From(result.Error);
            })
            .RequireAuthorization(AuthorizationPolicies.Member)
            .WithName("CreateTopUp")
            .WithSummary("Пополнить баланс. В ответе paymentUrl — куда отправить человека платить.")
            .Produces<TopUpResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest);

        wallet.MapGet("/top-ups/{topUpId:guid}", async (Guid topUpId, HttpContext http, IWalletService service, CancellationToken ct) =>
                (await service.GetTopUpAsync(http.User.GetUserId(), topUpId, ct)).ToOk())
            .WithName("GetTopUp")
            .WithSummary("Пополнение: статус, ссылка на оплату и, когда зарегистрирован, фискальный чек.")
            .Produces<TopUpResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        wallet.MapGet("/top-ups", async (HttpContext http, IWalletService service, CancellationToken ct) =>
                Results.Ok(await service.TopUpsAsync(http.User.GetUserId(), ct)))
            .RequireAuthorization(AuthorizationPolicies.Member)
            .WithName("GetTopUps")
            .WithSummary("Свои пополнения, новые сверху, до 50 — с чеками оплаты и возврата.")
            .Produces<IReadOnlyList<TopUpResponse>>();

        wallet.MapPost("/top-ups/{topUpId:guid}/sandbox-complete", async (Guid topUpId, HttpContext http, IWalletService service, CancellationToken ct) =>
                (await service.CompleteSandboxTopUpAsync(http.User.GetUserId(), topUpId, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Member)
            .WithName("CompleteSandboxTopUp")
            .WithSummary("Только способ Sandbox (Payments:Methods): «оплатить» пополнение без денег. Пополнение через Payme или Click — 404.")
            .Produces<TopUpResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        wallet.MapPost("/payouts", async (CreatePayoutRequest request, HttpContext http, IWalletService service, CancellationToken ct) =>
            {
                var result = await service.RequestPayoutAsync(http.User.GetUserId(), request, ct);
                return result.IsSuccess
                    ? Results.Created($"/api/wallet/payouts/{result.Value.Id}", result.Value)
                    : ProblemResult.From(result.Error);
            })
            .RequireAuthorization(AuthorizationPolicies.Blogger)
            .WithName("RequestPayout")
            .WithSummary("Вывести заработок на банковский счёт. Деньги сразу списываются с баланса и ждут перевода.")
            .Produces<PayoutResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        wallet.MapGet("/payouts", async (HttpContext http, IWalletService service, CancellationToken ct) =>
                Results.Ok(await service.PayoutsAsync(http.User.GetUserId(), ct)))
            .RequireAuthorization(AuthorizationPolicies.Blogger)
            .WithName("GetPayouts")
            .Produces<IReadOnlyList<PayoutResponse>>();
    }

    private static void MapOrders(RouteGroupBuilder orders)
    {
        orders.MapPost("/", async (CreateOrderRequest request, HttpContext http, IOrderService service, CancellationToken ct) =>
            {
                var result = await service.CreateAsync(http.User.GetUserId(), request, ct);
                return result.IsSuccess
                    ? Results.Created($"/api/orders/{result.Value.Id}", result.Value)
                    : ProblemResult.From(result.Error);
            })
            .RequireAuthorization(AuthorizationPolicies.Member)
            .WithName("CreateOrder")
            .WithSummary("Заказать размещение: цена из прайса блогера списывается с баланса в эскроу. Повтор с тем же requestId вернёт тот же заказ.")
            .Produces<OrderResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        orders.MapGet("/", async (HttpContext http, IOrderService service, CancellationToken ct) =>
                Results.Ok(await service.ListAsync(http.User.GetUserId(), ct)))
            .WithName("GetOrders")
            .WithSummary("Свои заказы (как заказчик или как блогер), новые сверху, до 100.")
            .Produces<IReadOnlyList<OrderResponse>>();

        orders.MapGet("/{orderId:guid}", async (Guid orderId, HttpContext http, IOrderService service, CancellationToken ct) =>
                (await service.GetAsync(http.User.GetUserId(), orderId, ct)).ToOk())
            .WithName("GetOrder")
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        orders.MapPost("/{orderId:guid}/accept", async (Guid orderId, HttpContext http, IOrderService service, CancellationToken ct) =>
                (await service.AcceptAsync(http.User.GetUserId(), orderId, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Blogger)
            .WithName("AcceptOrder")
            .WithSummary("Блогер принимает заявку. Хватает денег у компании — они замораживаются и день занят; нет — заявка ждёт оплаты (Orders:PayHours).")
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        orders.MapPost("/{orderId:guid}/decline", async (Guid orderId, DeclineOrderRequest request, HttpContext http, IOrderService service, CancellationToken ct) =>
                (await service.DeclineAsync(http.User.GetUserId(), orderId, request, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Blogger)
            .WithName("DeclineOrder")
            .WithSummary("Блогер отказывается от заявки. Если деньги уже были заморожены (старые заказы), они возвращаются компании.")
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        orders.MapPost("/{orderId:guid}/publish", async (Guid orderId, PublishOrderRequest request, HttpContext http, IOrderService service, CancellationToken ct) =>
                (await service.PublishAsync(http.User.GetUserId(), orderId, request, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Blogger)
            .WithName("PublishOrder")
            .WithSummary("Блогер присылает ссылку на пост (с дня выхода). У компании есть Orders:ConfirmHours на проверку.")
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        orders.MapPost("/{orderId:guid}/cancel", async (Guid orderId, CancelOrderRequest request, HttpContext http, IOrderService service, CancellationToken ct) =>
                (await service.CancelAsync(http.User.GetUserId(), orderId, request, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Member)
            .WithName("CancelOrder")
            .WithSummary("Компания отменяет заявку до ответа или оплаты, либо заказ, если день выхода прошёл без поста. Замороженное возвращается.")
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        orders.MapPost("/{orderId:guid}/pay", async (Guid orderId, HttpContext http, IOrderService service, CancellationToken ct) =>
                (await service.PayAsync(http.User.GetUserId(), orderId, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Member)
            .WithName("PayOrder")
            .WithSummary("Компания оплачивает принятую заявку: деньги замораживаются, день выхода занят.")
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        orders.MapPost("/{orderId:guid}/confirm", async (Guid orderId, HttpContext http, IOrderService service, CancellationToken ct) =>
                (await service.ConfirmAsync(http.User.GetUserId(), orderId, ct)).ToOk())
            .RequireAuthorization(AuthorizationPolicies.Member)
            .WithName("ConfirmOrder")
            .WithSummary("Компания подтверждает пост — деньги уходят блогеру, с его баланса списывается сбор.")
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static void MapStaff(RouteGroupBuilder staff)
    {
        staff.MapGet("/payouts", async (string? status, IPayoutAdminService service, CancellationToken ct) =>
            {
                if (status is not (null or "" or "requested" or "paid" or "rejected"))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "status: requested, paid или rejected.");
                }

                PayoutState? filter = status switch
                {
                    "requested" => PayoutState.Requested,
                    "paid" => PayoutState.Paid,
                    "rejected" => PayoutState.Rejected,
                    _ => null,
                };
                return Results.Ok(await service.ListAsync(filter, ct));
            })
            .WithName("GetStaffPayouts")
            .WithSummary("Выплаты блогерам с полными реквизитами — для перевода в банке. Старые сверху.")
            .Produces<IReadOnlyList<StaffPayoutResponse>>()
            .ProducesProblem(StatusCodes.Status400BadRequest);

        staff.MapPost("/payouts/{payoutId:guid}/paid", async (Guid payoutId, MarkPayoutPaidRequest request, HttpContext http, IPayoutAdminService service, CancellationToken ct) =>
                (await service.MarkPaidAsync(http.User.GetUserId(), payoutId, request, ct)).ToNoContent())
            .WithName("MarkPayoutPaid")
            .WithSummary("Перевод сделан в банке: номер платёжного поручения.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        staff.MapPost("/payouts/{payoutId:guid}/reject", async (Guid payoutId, RejectPayoutRequest request, HttpContext http, IPayoutAdminService service, CancellationToken ct) =>
                (await service.RejectAsync(http.User.GetUserId(), payoutId, request, ct)).ToNoContent())
            .WithName("RejectPayout")
            .WithSummary("Отклонить выплату с причиной — деньги вернутся на баланс блогера.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        staff.MapGet("/ledger/check", async (IPayoutAdminService service, CancellationToken ct) =>
                Results.Ok(await service.CheckLedgerAsync(ct)))
            .WithName("CheckLedger")
            .WithSummary("Сверка денег: все счета в сумме ноль, остатки совпадают с проводками.")
            .Produces<LedgerCheckResponse>();

        staff.MapGet("/payments/reconciliation", async (IReconciliationService service, CancellationToken ct) =>
                Results.Ok(await service.RecentAsync(ct)))
            .WithName("GetReconciliationReports")
            .WithSummary("Отчёты сверки платежей (Payme, Click ↔ пополнения ↔ проводки ↔ чеки), новые сверху, до 30.")
            .Produces<IReadOnlyList<ReconciliationReportResponse>>();

        staff.MapPost("/payments/reconciliation", async (IReconciliationService service, CancellationToken ct) =>
                Results.Ok(await service.RunAsync("staff", ct)))
            .RequireAuthorization(AuthorizationPolicies.Admin)
            .WithName("RunReconciliation")
            .WithSummary("Запустить сверку платежей сейчас. Закрывает просроченные попытки оплаты; расхождения — в отчёт и администраторам.")
            .Produces<ReconciliationReportResponse>();
    }
}
