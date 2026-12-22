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

    /// <summary>Выбрать основной аккаунт: под ним блогер виден в шапке, переписке и отзывах.</summary>
    Task<Result<OwnBloggerProfileResponse>> SetPrimaryChannelAsync(Guid userId, SetPrimaryChannelRequest request, CancellationToken cancellationToken);

    Task<Result<OwnChannelResponse>> ReplacePricesAsync(Guid userId, Guid channelId, ReplacePricesRequest request, CancellationToken cancellationToken);

    /// <summary>Цифры охватов прежние — обновить только дату, на которую они указаны.</summary>
    Task<Result<OwnChannelResponse>> ConfirmStatsActualAsync(Guid userId, Guid channelId, CancellationToken cancellationToken);

    Task<Result<OwnChannelResponse>> RequestOwnershipCheckAsync(Guid userId, Guid channelId, CancellationToken cancellationToken);

    /// <summary>Аудитория аккаунта со слов блогера (ADR 0030). Сверить со скриншотами — через заявку на проверку статистики.</summary>
    Task<Result<OwnChannelResponse>> SetAudienceAsync(Guid userId, Guid channelId, SetAudienceRequest request, CancellationToken cancellationToken);

    Task<Result<OwnBloggerProfileResponse>> ReplaceAvailabilityAsync(Guid userId, ReplaceAvailabilityRequest request, CancellationToken cancellationToken);

    Task<Result<OwnBloggerProfileResponse>> SetDayLimitAsync(Guid userId, SetDayLimitRequest request, CancellationToken cancellationToken);

    Task<Result<PublicBloggerProfileResponse>> GetPublicAsync(Guid profileId, CancellationToken cancellationToken);

    MarketResponse GetMarket();
}

/// <summary>Фото профиля, обложка и логотип: только свои проверенные файлы с подходящей целью.</summary>
public interface IProfileMediaService
{
    Task<Result<OwnBloggerProfileResponse>> SetAvatarAsync(Guid userId, Files.SetMediaRequest request, CancellationToken cancellationToken);

    Task<Result<OwnBloggerProfileResponse>> SetCoverAsync(Guid userId, Files.SetMediaRequest request, CancellationToken cancellationToken);

    /// <summary>Галерея аккаунта целиком (ADR 0030): до 5 своих проверенных файлов назначения gallery.</summary>
    Task<Result<OwnBloggerProfileResponse>> SetGalleryAsync(Guid userId, SetGalleryRequest request, CancellationToken cancellationToken);

    /// <summary>Видео-визитка: свой проверенный файл назначения introVideo (не длиннее минуты); null — убрать.</summary>
    Task<Result<OwnBloggerProfileResponse>> SetIntroVideoAsync(Guid userId, Files.SetMediaRequest request, CancellationToken cancellationToken);

    Task<Result<CompanyProfileResponse>> SetLogoAsync(Guid userId, Files.SetMediaRequest request, CancellationToken cancellationToken);
}

/// <summary>Проверка охватов по скриншотам: блогер подаёт заявку, модератор подтверждает или отклоняет.</summary>
public interface IStatsReviewService
{
    Task<Result<StatsReviewResponse>> SubmitAsync(Guid userId, Guid channelId, SubmitStatsReviewRequest request, CancellationToken cancellationToken);

    Task<IReadOnlyList<PendingStatsReviewResponse>> PendingAsync(CancellationToken cancellationToken);

    Task<Result<PendingStatsReviewResponse>> GetAsync(Guid reviewId, CancellationToken cancellationToken);

    Task<Result> ApproveAsync(Guid moderatorId, Guid reviewId, ApproveStatsReviewRequest request, CancellationToken cancellationToken);

    Task<Result> RejectAsync(Guid moderatorId, Guid reviewId, RejectStatsReviewRequest request, CancellationToken cancellationToken);
}

public interface ICompanyProfileService
{
    Task<Result<CompanyProfileResponse>> GetOwnAsync(Guid userId, CancellationToken cancellationToken);

    Task<Result<CompanyProfileResponse>> SaveAsync(Guid userId, SaveCompanyProfileRequest request, CancellationToken cancellationToken);

    Task<Result<CompanyProfileResponse>> SaveRequisitesAsync(Guid userId, SaveCompanyRequisitesRequest request, CancellationToken cancellationToken);

    /// <summary>Страница компании для блогеров: без телефона и реквизитов. Удалённый аккаунт — «не найден».</summary>
    Task<Result<PublicCompanyProfileResponse>> GetPublicAsync(Guid profileId, CancellationToken cancellationToken);
}

/// <summary>Модерация: проверка, что аккаунт на площадке принадлежит блогеру (код в описании).</summary>
public interface IModerationService
{
    Task<IReadOnlyList<PendingOwnershipResponse>> GetPendingOwnershipAsync(CancellationToken cancellationToken);

    Task<Result> ApproveOwnershipAsync(Guid moderatorId, Guid channelId, CancellationToken cancellationToken);

    Task<Result> RejectOwnershipAsync(Guid moderatorId, Guid channelId, RejectOwnershipRequest request, CancellationToken cancellationToken);
}

/// <summary>Портфолио блогера (ADR 0029): до 9 работ, свои ссылки и работы из завершённых сделок на сайте.</summary>
public interface IPortfolioService
{
    Task<Result<IReadOnlyList<PortfolioItemResponse>>> ListOwnAsync(Guid userId, CancellationToken cancellationToken);

    Task<Result<PortfolioItemResponse>> AddAsync(Guid userId, AddPortfolioItemRequest request, CancellationToken cancellationToken);

    Task<Result<PortfolioItemResponse>> AddDealAsync(Guid userId, AddDealToPortfolioRequest request, CancellationToken cancellationToken);

    Task<Result<PortfolioItemResponse>> UpdateAsync(Guid userId, Guid itemId, UpdatePortfolioItemRequest request, CancellationToken cancellationToken);

    /// <summary>Обложка работы: свой проверенный файл назначения portfolioCover; null — убрать.</summary>
    Task<Result<PortfolioItemResponse>> SetCoverAsync(Guid userId, Guid itemId, Files.SetMediaRequest request, CancellationToken cancellationToken);

    Task<Result> RemoveAsync(Guid userId, Guid itemId, CancellationToken cancellationToken);
}
