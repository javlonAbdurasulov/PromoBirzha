using System.Text.Json.Nodes;

namespace PromoBirzha.Infrastructure.Payments.Providers;

/// <summary>Вход для уведомлений платёжных систем из веб-слоя. Подлинность и все проверки — внутри.</summary>
public interface IPaymentCallbacks
{
    /// <summary>Наибольшее тело запроса Payme; больше — ответ «ошибка разбора».</summary>
    public const int PaymeMaxBodyBytes = PaymeMerchantApi.MaxBodyBytes;

    /// <summary>Запрос Payme Merchant API. <paramref name="body"/> null — тело слишком большое.</summary>
    Task<JsonObject> PaymeAsync(string? authorization, string? body, CancellationToken cancellationToken);

    Task<ClickReply> ClickPrepareAsync(ClickRequest request, CancellationToken cancellationToken);

    Task<ClickReply> ClickCompleteAsync(ClickRequest request, CancellationToken cancellationToken);
}

internal sealed class PaymentCallbacks(PaymeMerchantApi payme, ClickShopApi click) : IPaymentCallbacks
{
    public Task<JsonObject> PaymeAsync(string? authorization, string? body, CancellationToken cancellationToken) =>
        payme.HandleAsync(authorization, body, cancellationToken);

    public Task<ClickReply> ClickPrepareAsync(ClickRequest request, CancellationToken cancellationToken) =>
        click.PrepareAsync(request, cancellationToken);

    public Task<ClickReply> ClickCompleteAsync(ClickRequest request, CancellationToken cancellationToken) =>
        click.CompleteAsync(request, cancellationToken);
}
