using PromoBirzha.Application.Common;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Application.Profiles;

/// <summary><c>customerProfileId</c> — <c>companyProfileId</c> из завершённого заказа: компания или блогер-заказчик.</summary>
public sealed record SetPersonalPriceRequest(Guid CustomerProfileId, Guid ChannelId, AdFormatCode Format, MoneyDto? Price);

/// <summary>
/// Персональная цена глазами блогера. <c>listPrice</c> — цена в прайсе, null — формат сняли с продажи.
/// <c>active</c> — действует: false, если цена в прайсе стала такой же или ниже, либо формата там нет.
/// </summary>
public sealed record PersonalPriceResponse(
    Guid Id, Guid CustomerProfileId, Guid ChannelId, PlatformCode Platform, string Handle, AdFormatCode Format, MoneyDto Price, MoneyDto? ListPrice, bool Active);

/// <summary>Цена, по которой этот блогер продаёт формат именно смотрящему. Только действующие.</summary>
public sealed record MyPriceResponse(Guid ChannelId, AdFormatCode Format, MoneyDto Price);

/// <summary>Персональные цены (ADR 0045): видят только блогер и его заказчик.</summary>
public interface IPersonalPriceService
{
    Task<IReadOnlyList<PersonalPriceResponse>> ListAsync(Guid bloggerUserId, CancellationToken cancellationToken);

    /// <summary>Назначить или изменить цену для заказчика на площадку и формат.</summary>
    Task<Result<PersonalPriceResponse>> SetAsync(Guid bloggerUserId, SetPersonalPriceRequest request, CancellationToken cancellationToken);

    Task<Result> RemoveAsync(Guid bloggerUserId, Guid priceId, CancellationToken cancellationToken);

    Task<IReadOnlyList<MyPriceResponse>> MineAsync(Guid customerUserId, Guid bloggerProfileId, CancellationToken cancellationToken);
}
