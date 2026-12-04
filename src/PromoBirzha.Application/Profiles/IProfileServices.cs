using PromoBirzha.SharedKernel;

namespace PromoBirzha.Application.Profiles;

/// <summary>Профиль блогера. Всё — только своего: профиль ищется по userId из токена, площадки — внутри него.</summary>
public interface IBloggerProfileService
{
    Task<Result<OwnBloggerProfileResponse>> GetOwnAsync(Guid userId, CancellationToken cancellationToken);

    Task<Result<OwnBloggerProfileResponse>> SaveAsync(Guid userId, SaveBloggerProfileRequest request, CancellationToken cancellationToken);

    Task<Result<OwnChannelResponse>> AddChannelAsync(Guid userId, SaveChannelRequest request, CancellationToken cancellationToken);

    Task<Result<OwnChannelResponse>> UpdateChannelAsync(Guid userId, Guid channelId, SaveChannelRequest request, CancellationToken cancellationToken);

    Task<Result> RemoveChannelAsync(Guid userId, Guid channelId, CancellationToken cancellationToken);

    Task<Result<OwnChannelResponse>> ReplacePricesAsync(Guid userId, Guid channelId, ReplacePricesRequest request, CancellationToken cancellationToken);

    Task<Result<OwnChannelResponse>> RequestOwnershipCheckAsync(Guid userId, Guid channelId, CancellationToken cancellationToken);

    Task<Result<OwnBloggerProfileResponse>> ReplaceAvailabilityAsync(Guid userId, ReplaceAvailabilityRequest request, CancellationToken cancellationToken);

    Task<Result<PublicBloggerProfileResponse>> GetPublicAsync(Guid profileId, CancellationToken cancellationToken);

    MarketResponse GetMarket();
}

public interface ICompanyProfileService
{
    Task<Result<CompanyProfileResponse>> GetOwnAsync(Guid userId, CancellationToken cancellationToken);

    Task<Result<CompanyProfileResponse>> SaveAsync(Guid userId, SaveCompanyProfileRequest request, CancellationToken cancellationToken);
}

/// <summary>Модерация: проверка, что аккаунт на площадке принадлежит блогеру (код в описании).</summary>
public interface IModerationService
{
    Task<IReadOnlyList<PendingOwnershipResponse>> GetPendingOwnershipAsync(CancellationToken cancellationToken);

    Task<Result> ApproveOwnershipAsync(Guid moderatorId, Guid channelId, CancellationToken cancellationToken);

    Task<Result> RejectOwnershipAsync(Guid moderatorId, Guid channelId, RejectOwnershipRequest request, CancellationToken cancellationToken);
}
