using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using PromoBirzha.Application.Payments;
using PromoBirzha.Domain.Payments;
using PromoBirzha.Infrastructure.Persistence;

namespace PromoBirzha.Infrastructure.Payments.Providers;

/// <summary>
/// Payme Merchant API: Payme вызывает нас JSON-RPC запросами, мы отвечаем всегда HTTP 200 — результатом или ошибкой.
/// Пополнение — «заказ»: его id лежит в account.<see cref="PaymeOptions.AccountField"/>.
/// Состояния транзакции: 1 — создана, 2 — проведена (пополнение зачислено), -1 — отменена, -2 — отменена после
/// проведения (возврат). Повторные вызовы с тем же id возвращают то же, что и первый раз.
/// Документация: https://developer.help.paycom.uz/metody-merchant-api/
/// </summary>
internal sealed class PaymeMerchantApi(
    AppDbContext db,
    TopUpSettlement settlement,
    IOptions<PaymeOptions> paymeOptions,
    IOptions<PaymentsOptions> paymentsOptions,
    IOptions<FiscalOptions> fiscalOptions,
    TimeProvider time,
    ILogger<PaymeMerchantApi> logger)
{
    public const int MaxBodyBytes = 64 * 1024;

    private const int Attempts = 3;

    private PaymeOptions Options => paymeOptions.Value;

    private string Provider => nameof(PaymentMethod.Payme);

    /// <summary>Разобрать запрос Payme и выполнить метод. <paramref name="body"/> null — тело больше <see cref="MaxBodyBytes"/>.</summary>
    public async Task<JsonObject> HandleAsync(string? authorization, string? body, CancellationToken cancellationToken)
    {
        if (body is null)
        {
            return Response(null, Errors.InvalidRequest());
        }

        JsonObject request;
        try
        {
            request = JsonNode.Parse(body) as JsonObject ?? throw new JsonException("Не объект.");
        }
        catch (JsonException)
        {
            return Response(null, Errors.Parse());
        }

        var id = request["id"]?.DeepClone();
        if (!paymentsOptions.Value.IsEnabled(PaymentMethod.Payme) || !Authorized(authorization))
        {
            return Response(id, Errors.Unauthorized());
        }

        if (request["method"] is not JsonValue methodNode || !methodNode.TryGetValue<string>(out var method)
            || request["params"] is not JsonObject parameters)
        {
            return Response(id, Errors.InvalidRequest());
        }

        try
        {
            return Response(id, await DispatchAsync(method, parameters, cancellationToken));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Payme: сбой метода {Method}", method);
            db.ChangeTracker.Clear();
            return Response(id, Errors.System());
        }
    }

    /// <summary>Basic base64(«Paycom:ключ»). Сравнение за постоянное время — по времени ответа ключ не подобрать.</summary>
    internal static bool IsAuthorized(string? header, string key)
    {
        if (string.IsNullOrEmpty(key) || header is null || !header.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        byte[] given;
        try
        {
            given = Convert.FromBase64String(header[6..].Trim());
        }
        catch (FormatException)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(given, Encoding.UTF8.GetBytes($"{PaymeOptions.Login}:{key}"));
    }

    private bool Authorized(string? header) => Options.IsConfigured && IsAuthorized(header, Options.Key);

    private Task<Outcome> DispatchAsync(string method, JsonObject parameters, CancellationToken cancellationToken) => method switch
    {
        "CheckPerformTransaction" => CheckPerformAsync(parameters, cancellationToken),
        "CreateTransaction" => WithRetryAsync(() => CreateAsync(parameters, cancellationToken)),
        "PerformTransaction" => WithRetryAsync(() => PerformAsync(parameters, cancellationToken)),
        "CancelTransaction" => WithRetryAsync(() => CancelAsync(parameters, cancellationToken)),
        "CheckTransaction" => CheckAsync(parameters, cancellationToken),
        "GetStatement" => StatementAsync(parameters, cancellationToken),
        "SetFiscalData" => WithRetryAsync(() => SetFiscalDataAsync(parameters, cancellationToken)),
        _ => Task.FromResult(Errors.MethodNotFound(method)),
    };

    private async Task<Outcome> CheckPerformAsync(JsonObject parameters, CancellationToken cancellationToken)
    {
        var (topUp, error) = await ValidateOrderAsync(parameters, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var result = new JsonObject { ["allow"] = true };
        var fiscal = fiscalOptions.Value;
        if (fiscal.Enabled && fiscal.IsComplete)
        {
            // Позиции чека: Payme регистрирует фискальный чек по ним сам и потом присылает SetFiscalData.
            var item = new JsonObject
            {
                ["title"] = fiscal.ItemTitle,
                ["price"] = topUp!.AmountMinor,
                ["count"] = 1,
                ["code"] = fiscal.Ikpu,
                ["package_code"] = fiscal.PackageCode,
                ["vat_percent"] = fiscal.VatPercent,
            };
            if (fiscal.Units is { } units)
            {
                item["units"] = units;
            }

            result["detail"] = new JsonObject
            {
                ["receipt_type"] = 0,
                ["items"] = new JsonArray(item),
            };
        }

        return Outcome.Ok(result);
    }

    private async Task<Outcome> CreateAsync(JsonObject parameters, CancellationToken cancellationToken)
    {
        var externalId = Text(parameters, "id");
        var providerTime = Long(parameters, "time");
        if (externalId is null || externalId.Length > ProviderPayment.ExternalIdMaxLength || providerTime is not > 0)
        {
            return Errors.InvalidRequest();
        }

        var now = time.GetUtcNow();
        var existing = await FindAsync(externalId, cancellationToken);
        if (existing is not null)
        {
            if (existing.State != ProviderPaymentState.Created)
            {
                return Errors.CannotPerform();
            }

            if (existing.IsTimedOut(now))
            {
                existing.Cancel(CancelReasons.Timeout, now);
                await db.SaveChangesAsync(cancellationToken);
                return Errors.CannotPerform();
            }

            return Outcome.Ok(CreateResult(existing));
        }

        var (topUp, error) = await ValidateOrderAsync(parameters, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        // Пока по пополнению ждёт оплаты другая транзакция, новую не создаём (правило Payme: «заказ занят»).
        var active = await db.ProviderPayments.FirstOrDefaultAsync(
            p => p.TopUpId == topUp!.Id && p.State == ProviderPaymentState.Created,
            cancellationToken);
        if (active is not null)
        {
            // Payme для одноразового счёта ждёт ошибку «счёт занят» из диапазона -31050…-31099.
            if (!active.IsTimedOut(now))
            {
                return Errors.OrderBusy(Options.AccountField);
            }

            active.Cancel(CancelReasons.Timeout, now);
        }

        var payment = ProviderPayment.Create(
            PaymentProvider.Payme,
            externalId,
            externalPaymentId: null,
            topUp!.Id,
            topUp.AmountMinor,
            DateTimeOffset.FromUnixTimeMilliseconds(providerTime.Value),
            now);
        db.ProviderPayments.Add(payment);
        await db.SaveChangesAsync(cancellationToken);
        return Outcome.Ok(CreateResult(payment));
    }

    private async Task<Outcome> PerformAsync(JsonObject parameters, CancellationToken cancellationToken)
    {
        var payment = await FindAsync(Text(parameters, "id"), cancellationToken);
        if (payment is null)
        {
            return Errors.TransactionNotFound();
        }

        if (payment.State == ProviderPaymentState.Performed)
        {
            return Outcome.Ok(PerformResult(payment));
        }

        if (payment.State != ProviderPaymentState.Created)
        {
            return Errors.CannotPerform();
        }

        var now = time.GetUtcNow();
        if (payment.IsTimedOut(now))
        {
            payment.Cancel(CancelReasons.Timeout, now);
            await db.SaveChangesAsync(cancellationToken);
            return Errors.CannotPerform();
        }

        var topUp = await db.TopUps.FirstAsync(t => t.Id == payment.TopUpId, cancellationToken);
        if (!await settlement.CreditAsync(topUp, payment, cancellationToken))
        {
            return Errors.CannotPerform();
        }

        await db.SaveChangesAsync(cancellationToken);
        return Outcome.Ok(PerformResult(payment));
    }

    private async Task<Outcome> CancelAsync(JsonObject parameters, CancellationToken cancellationToken)
    {
        var payment = await FindAsync(Text(parameters, "id"), cancellationToken);
        if (payment is null)
        {
            return Errors.TransactionNotFound();
        }

        var reason = (int)Math.Clamp(Long(parameters, "reason") ?? 0, 0, 1000);
        var now = time.GetUtcNow();
        switch (payment.State)
        {
            case ProviderPaymentState.Created:
                // Пополнение остаётся ждать оплаты: человек может заплатить снова, а неоплаченное закроет сверка.
                payment.Cancel(reason, now);
                await db.SaveChangesAsync(cancellationToken);
                break;

            case ProviderPaymentState.Performed:
                var topUp = await db.TopUps.FirstAsync(t => t.Id == payment.TopUpId, cancellationToken);
                var refund = await settlement.RefundAsync(topUp, payment, reason, cancellationToken);
                if (refund.IsFailure)
                {
                    // Деньги уже ушли в заказы: вернуть их без согласия блогеров нельзя — Payme показывает «отменить невозможно».
                    db.ChangeTracker.Clear();
                    return Errors.CannotCancel();
                }

                await db.SaveChangesAsync(cancellationToken);
                break;
        }

        return Outcome.Ok(new JsonObject
        {
            ["transaction"] = Number(payment),
            ["cancel_time"] = Ms(payment.CancelledAt),
            ["state"] = (int)payment.State,
        });
    }

    private async Task<Outcome> CheckAsync(JsonObject parameters, CancellationToken cancellationToken)
    {
        var payment = await FindAsync(Text(parameters, "id"), cancellationToken, tracking: false);
        return payment is null ? Errors.TransactionNotFound() : Outcome.Ok(CheckResult(payment));
    }

    private async Task<Outcome> StatementAsync(JsonObject parameters, CancellationToken cancellationToken)
    {
        var from = Long(parameters, "from");
        var to = Long(parameters, "to");
        if (from is null || to is null || from > to)
        {
            return Errors.InvalidRequest();
        }

        var start = DateTimeOffset.FromUnixTimeMilliseconds(from.Value);
        var end = DateTimeOffset.FromUnixTimeMilliseconds(to.Value);
        var payments = await db.ProviderPayments.AsNoTracking()
            .Where(p => p.Provider == PaymentProvider.Payme && p.ProviderTime >= start && p.ProviderTime <= end)
            .OrderBy(p => p.ProviderTime)
            .ToListAsync(cancellationToken);

        var transactions = new JsonArray();
        foreach (var payment in payments)
        {
            var item = CheckResult(payment);
            item["id"] = payment.ExternalId;
            item["time"] = Ms(payment.ProviderTime);
            item["amount"] = payment.AmountMinor;
            item["account"] = new JsonObject { [Options.AccountField] = payment.TopUpId.ToString() };
            transactions.Add(item);
        }

        return Outcome.Ok(new JsonObject { ["transactions"] = transactions });
    }

    /// <summary>Payme сообщает, что фискальный чек зарегистрирован (или нет). type: PERFORM — чек оплаты, CANCEL — чек возврата.</summary>
    private async Task<Outcome> SetFiscalDataAsync(JsonObject parameters, CancellationToken cancellationToken)
    {
        var type = Text(parameters, "type");
        if (parameters["fiscal_data"] is not JsonObject data || type is not ("PERFORM" or "CANCEL"))
        {
            return Errors.InvalidParams("fiscal_data");
        }

        var payment = await FindAsync(Text(parameters, "id"), cancellationToken);
        if (payment is null)
        {
            return Errors.ReceiptNotFound();
        }

        var kind = type == "CANCEL" ? FiscalReceiptKind.Refund : FiscalReceiptKind.Sale;
        var now = time.GetUtcNow();
        var receipt = await db.FiscalReceipts.FirstOrDefaultAsync(r => r.ProviderPaymentId == payment.Id && r.Kind == kind, cancellationToken);
        if (receipt is null)
        {
            receipt = FiscalReceipt.Create(payment, kind, now);
            db.FiscalReceipts.Add(receipt);
        }

        var statusCode = (int?)Long(data, "status_code");
        var qr = Text(data, "qr_code_url");
        if (qr is not null && Uri.TryCreate(qr, UriKind.Absolute, out var qrUri) && qrUri.Scheme == Uri.UriSchemeHttps)
        {
            receipt.Register(qr, Scalar(data, "receipt_id"), Scalar(data, "terminal_id"), Scalar(data, "fiscal_sign"), Scalar(data, "date"), statusCode, now);
        }
        else
        {
            receipt.Fail(statusCode, Text(data, "message") ?? "Payme не прислал ссылку на чек.", now);
        }

        await db.SaveChangesAsync(cancellationToken);
        return Outcome.Ok(new JsonObject { ["success"] = true });
    }

    /// <summary>Пополнение по account: есть, оплачивается через Payme, сумма совпадает, ещё ждёт оплаты.</summary>
    private async Task<(TopUp? TopUp, Outcome? Error)> ValidateOrderAsync(JsonObject parameters, CancellationToken cancellationToken)
    {
        var field = Options.AccountField;
        var raw = parameters["account"] is JsonObject account ? Scalar(account, field) : null;
        if (!Guid.TryParse(raw, out var topUpId))
        {
            return (null, Errors.OrderNotFound(field));
        }

        var topUp = await db.TopUps.AsNoTracking().FirstOrDefaultAsync(t => t.Id == topUpId && t.Provider == Provider, cancellationToken);
        if (topUp is null)
        {
            return (null, Errors.OrderNotFound(field));
        }

        if (Long(parameters, "amount") != topUp.AmountMinor)
        {
            return (null, Errors.WrongAmount());
        }

        if (topUp.Status != TopUpStatus.Pending)
        {
            return (null, Errors.OrderClosed(field));
        }

        return (topUp, null);
    }

    /// <summary>
    /// Два одинаковых запроса Payme одновременно: второй упрётся в уникальный индекс или версию строки и повторится,
    /// уже увидев результат первого.
    /// </summary>
    private async Task<Outcome> WithRetryAsync(Func<Task<Outcome>> action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await action();
            }
            catch (DbUpdateException exception) when (attempt < Attempts && IsConflict(exception))
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    private static bool IsConflict(DbUpdateException exception) =>
        exception is DbUpdateConcurrencyException
        || exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private Task<ProviderPayment?> FindAsync(string? externalId, CancellationToken cancellationToken, bool tracking = true)
    {
        if (externalId is null)
        {
            return Task.FromResult<ProviderPayment?>(null);
        }

        var query = tracking ? db.ProviderPayments : db.ProviderPayments.AsNoTracking();
        return query.FirstOrDefaultAsync(p => p.Provider == PaymentProvider.Payme && p.ExternalId == externalId, cancellationToken);
    }

    private static JsonObject CreateResult(ProviderPayment payment) => new()
    {
        ["create_time"] = Ms(payment.CreatedAt),
        ["transaction"] = Number(payment),
        ["state"] = (int)payment.State,
    };

    private static JsonObject PerformResult(ProviderPayment payment) => new()
    {
        ["transaction"] = Number(payment),
        ["perform_time"] = Ms(payment.PerformedAt),
        ["state"] = (int)payment.State,
    };

    private static JsonObject CheckResult(ProviderPayment payment) => new()
    {
        ["create_time"] = Ms(payment.CreatedAt),
        ["perform_time"] = Ms(payment.PerformedAt),
        ["cancel_time"] = Ms(payment.CancelledAt),
        ["transaction"] = Number(payment),
        ["state"] = (int)payment.State,
        ["reason"] = payment.CancelReason,
    };

    private static string Number(ProviderPayment payment) => payment.Number.ToString(CultureInfo.InvariantCulture);

    /// <summary>Время у Payme — миллисекунды с 1970 года; нет времени — 0.</summary>
    private static long Ms(DateTimeOffset? value) => value?.ToUnixTimeMilliseconds() ?? 0;

    private static string? Text(JsonObject node, string name) =>
        node[name] is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) ? text : null;

    /// <summary>Строка или число как текст: id и номера Payme присылает то так, то так.</summary>
    private static string? Scalar(JsonObject node, string name) => node[name] switch
    {
        JsonValue value when value.TryGetValue<string>(out var text) => string.IsNullOrWhiteSpace(text) ? null : text,
        JsonValue value => value.ToJsonString(),
        _ => null,
    };

    /// <summary>Целое число: 500000 и 500000.0 — одно и то же, 500000.5 — нет.</summary>
    private static long? Long(JsonObject node, string name)
    {
        if (node[name] is not JsonValue value)
        {
            return null;
        }

        if (value.TryGetValue<long>(out var whole))
        {
            return whole;
        }

        return value.TryGetValue<decimal>(out var number) && number == decimal.Truncate(number) && number is >= long.MinValue and <= long.MaxValue
            ? (long)number
            : null;
    }

    private static JsonObject Response(JsonNode? id, Outcome outcome)
    {
        var response = new JsonObject { ["id"] = id };
        if (outcome.Error is { } error)
        {
            response["error"] = error;
        }
        else
        {
            response["result"] = outcome.Result;
        }

        return response;
    }

    private sealed record Outcome(JsonObject? Result, JsonObject? Error)
    {
        public static Outcome Ok(JsonObject result) => new(result, null);
    }

    /// <summary>Ошибки Payme: код, сообщение на трёх языках, для ошибок счёта — имя поля в data.</summary>
    private static class Errors
    {
        public static Outcome Unauthorized() => Fail(-32504, "Недостаточно привилегий для выполнения метода.", "Usulni bajarish uchun huquq yetarli emas.", "Insufficient privileges to perform the method.");

        public static Outcome Parse() => Fail(-32700, "Ошибка разбора JSON.", "JSON tahlilida xatolik.", "JSON parse error.");

        public static Outcome InvalidRequest() => Fail(-32600, "Не хватает обязательных полей или неверный тип поля.", "Majburiy maydonlar yetishmaydi yoki maydon turi noto‘g‘ri.", "Required fields are missing or have a wrong type.");

        public static Outcome InvalidParams(string field) => Fail(-32602, $"Неверный параметр: {field}.", $"Noto‘g‘ri parametr: {field}.", $"Invalid parameter: {field}.");

        public static Outcome MethodNotFound(string method) => Fail(-32601, "Метод не найден.", "Usul topilmadi.", "Method not found.", method);

        public static Outcome System() => Fail(-32400, "Внутренняя ошибка. Повторите позже.", "Ichki xatolik. Keyinroq qayta urinib ko‘ring.", "Internal error. Please try again later.");

        public static Outcome WrongAmount() => Fail(-31001, "Неверная сумма.", "Noto‘g‘ri summa.", "Incorrect amount.");

        public static Outcome TransactionNotFound() => Fail(-31003, "Транзакция не найдена.", "Tranzaksiya topilmadi.", "Transaction not found.");

        public static Outcome CannotCancel() => Fail(-31007, "Деньги уже потрачены на заказы — отменить оплату нельзя.", "Mablag‘ buyurtmalarga sarflangan — to‘lovni bekor qilib bo‘lmaydi.", "The funds have already been spent on orders — the payment cannot be cancelled.");

        public static Outcome CannotPerform() => Fail(-31008, "Невозможно выполнить операцию.", "Amalni bajarib bo‘lmaydi.", "Unable to perform the operation.");

        public static Outcome OrderNotFound(string field) => Fail(-31050, "Пополнение не найдено.", "Hisobni to‘ldirish topilmadi.", "Top-up not found.", field);

        public static Outcome OrderBusy(string field) => Fail(-31052, "Пополнение уже ожидает оплаты в другой транзакции.", "Hisobni to‘ldirish boshqa tranzaksiyada to‘lovni kutmoqda.", "The top-up is already awaiting payment in another transaction.", field);

        public static Outcome OrderClosed(string field) => Fail(-31051, "Пополнение уже оплачено или закрыто.", "Hisobni to‘ldirish allaqachon to‘langan yoki yopilgan.", "The top-up is already paid or closed.", field);

        public static Outcome ReceiptNotFound() => Fail(-32001, "Чек с таким id не найден.", "Bunday id bilan chek topilmadi.", "Receipt with this id not found.");

        private static Outcome Fail(int code, string ru, string uz, string en, string? data = null)
        {
            var error = new JsonObject
            {
                ["code"] = code,
                ["message"] = new JsonObject { ["ru"] = ru, ["uz"] = uz, ["en"] = en },
            };
            if (data is not null)
            {
                error["data"] = data;
            }

            return new Outcome(null, error);
        }
    }
}
