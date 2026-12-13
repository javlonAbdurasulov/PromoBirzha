using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using PromoBirzha.Application.Files;
using PromoBirzha.Application.Profiles;
using PromoBirzha.Domain.Files;
using PromoBirzha.Domain.Orders;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Profiles;

/// <summary>
/// Портфолио блогера (ADR 0029). Ссылки — только на публикации четырёх площадок (не на произвольные сайты):
/// профиль смотрят заказчики, и ссылка «на пост» не должна вести на чужую страницу входа.
/// </summary>
internal sealed class PortfolioService(AppDbContext db, IOptions<MarketOptions> market, TimeProvider time) : IPortfolioService
{
    public async Task<Result<IReadOnlyList<PortfolioItemResponse>>> ListOwnAsync(Guid userId, CancellationToken cancellationToken)
    {
        var profileId = await ProfileIdAsync(userId, cancellationToken);
        if (profileId is null)
        {
            return Result.Failure<IReadOnlyList<PortfolioItemResponse>>(ProfileErrors.ProfileNotFound);
        }

        var items = await db.PortfolioItems.AsNoTracking()
            .Where(p => p.ProfileId == profileId)
            .OrderByDescending(p => p.OrderId != null)
            .ThenByDescending(p => p.CreatedAt)
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<PortfolioItemResponse>>(items.Select(p => p.ToResponse()).ToList());
    }

    public async Task<Result<PortfolioItemResponse>> AddAsync(Guid userId, AddPortfolioItemRequest request, CancellationToken cancellationToken)
    {
        var profileId = await ProfileIdAsync(userId, cancellationToken);
        if (profileId is not { } id)
        {
            return Result.Failure<PortfolioItemResponse>(ProfileErrors.ProfileNotFound);
        }

        if (await IsFullAsync(id, cancellationToken))
        {
            return Result.Failure<PortfolioItemResponse>(ProfileErrors.PortfolioFull);
        }

        var item = PortfolioItem.Create(id, request.Url, request.Caption, request.Views, time.GetUtcNow());
        if (item.IsFailure)
        {
            return Result.Failure<PortfolioItemResponse>(item.Error);
        }

        db.PortfolioItems.Add(item.Value);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success(item.Value.ToResponse());
    }

    public async Task<Result<PortfolioItemResponse>> AddDealAsync(Guid userId, AddDealToPortfolioRequest request, CancellationToken cancellationToken)
    {
        var profileId = await ProfileIdAsync(userId, cancellationToken);
        if (profileId is not { } id)
        {
            return Result.Failure<PortfolioItemResponse>(ProfileErrors.ProfileNotFound);
        }

        // Своя (блогер — исполнитель), завершённая, со ссылкой на пост: её приняла компания.
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == request.OrderId, cancellationToken);
        if (order is null || order.BloggerUserId != userId || order.Status != OrderStatus.Completed || order.PublicationUrl is not { } url)
        {
            return Result.Failure<PortfolioItemResponse>(ProfileErrors.PortfolioOrderNotEligible);
        }

        if (await db.PortfolioItems.AnyAsync(p => p.ProfileId == id && p.OrderId == order.Id, cancellationToken))
        {
            return Result.Failure<PortfolioItemResponse>(ProfileErrors.PortfolioOrderAlreadyAdded);
        }

        if (await IsFullAsync(id, cancellationToken))
        {
            return Result.Failure<PortfolioItemResponse>(ProfileErrors.PortfolioFull);
        }

        var now = time.GetUtcNow();
        var dealOn = ProfileValidation.Today(market.Value.DefaultTimeZone, order.ClosedAt ?? now);
        var item = PortfolioItem.FromOrder(id, order.Id, url, order.Platform, dealOn, request.Caption, now);
        if (item.IsFailure)
        {
            return Result.Failure<PortfolioItemResponse>(item.Error);
        }

        db.PortfolioItems.Add(item.Value);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Две вкладки нажали одновременно — вторая видит понятный ответ, а не 500.
            return Result.Failure<PortfolioItemResponse>(ProfileErrors.PortfolioOrderAlreadyAdded);
        }

        return Result.Success(item.Value.ToResponse());
    }

    public async Task<Result<PortfolioItemResponse>> UpdateAsync(Guid userId, Guid itemId, UpdatePortfolioItemRequest request, CancellationToken cancellationToken)
    {
        var item = await OwnItemAsync(userId, itemId, cancellationToken);
        if (item is null)
        {
            return Result.Failure<PortfolioItemResponse>(ProfileErrors.PortfolioItemNotFound);
        }

        var updated = item.Update(request.Caption, request.Views);
        if (updated.IsFailure)
        {
            return Result.Failure<PortfolioItemResponse>(updated.Error);
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result.Success(item.ToResponse());
    }

    public async Task<Result<PortfolioItemResponse>> SetCoverAsync(Guid userId, Guid itemId, SetMediaRequest request, CancellationToken cancellationToken)
    {
        var item = await OwnItemAsync(userId, itemId, cancellationToken);
        if (item is null)
        {
            return Result.Failure<PortfolioItemResponse>(ProfileErrors.PortfolioItemNotFound);
        }

        if (item.CoverFileId == request.FileId)
        {
            return Result.Success(item.ToResponse());
        }

        if (request.FileId is { } fileId)
        {
            var file = await db.StoredFiles.FirstOrDefaultAsync(f => f.Id == fileId, cancellationToken);
            if (file is null)
            {
                return Result.Failure<PortfolioItemResponse>(FileErrors.NotFound);
            }

            var attached = file.AttachTo(userId, FilePurpose.PortfolioCover, item.Id, time.GetUtcNow());
            if (attached.IsFailure)
            {
                return Result.Failure<PortfolioItemResponse>(attached.Error);
            }
        }

        await DetachAsync(item.CoverFileId, cancellationToken);
        item.SetCover(request.FileId);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success(item.ToResponse());
    }

    public async Task<Result> RemoveAsync(Guid userId, Guid itemId, CancellationToken cancellationToken)
    {
        var item = await OwnItemAsync(userId, itemId, cancellationToken);
        if (item is null)
        {
            return Result.Failure(ProfileErrors.PortfolioItemNotFound);
        }

        await DetachAsync(item.CoverFileId, cancellationToken);
        db.PortfolioItems.Remove(item);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    private Task<Guid?> ProfileIdAsync(Guid userId, CancellationToken cancellationToken) =>
        db.BloggerProfiles.Where(p => p.UserId == userId).Select(p => (Guid?)p.Id).FirstOrDefaultAsync(cancellationToken);

    private async Task<bool> IsFullAsync(Guid profileId, CancellationToken cancellationToken) =>
        await db.PortfolioItems.CountAsync(p => p.ProfileId == profileId, cancellationToken) >= PortfolioItem.MaxItems;

    /// <summary>Работа своего профиля; чужая — как несуществующая (404), чтобы не подтверждать, что такая есть.</summary>
    private async Task<PortfolioItem?> OwnItemAsync(Guid userId, Guid itemId, CancellationToken cancellationToken)
    {
        var profileId = await ProfileIdAsync(userId, cancellationToken);
        return profileId is null
            ? null
            : await db.PortfolioItems.FirstOrDefaultAsync(p => p.Id == itemId && p.ProfileId == profileId, cancellationToken);
    }

    /// <summary>Прежнюю обложку открепляем — уборщик файлов удалит её из хранилища.</summary>
    private async Task DetachAsync(Guid? fileId, CancellationToken cancellationToken)
    {
        if (fileId is { } id && await db.StoredFiles.FirstOrDefaultAsync(f => f.Id == id, cancellationToken) is { } old)
        {
            old.Detach();
        }
    }
}
