using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PromoBirzha.Application.Files;
using PromoBirzha.Application.Profiles;
using PromoBirzha.Domain.Files;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Profiles;

/// <summary>
/// Фото профиля, обложка и логотип. Ставится только свой проверенный файл, загруженный именно для этого;
/// прежний открепляется — уборщик удалит его из хранилища.
/// </summary>
internal sealed class ProfileMediaService(AppDbContext db, IOptions<MarketOptions> market, TimeProvider time) : IProfileMediaService
{
    public Task<Result<OwnBloggerProfileResponse>> SetAvatarAsync(Guid userId, SetMediaRequest request, CancellationToken cancellationToken) =>
        SetBloggerMediaAsync(userId, request.FileId, FilePurpose.Avatar, cancellationToken);

    public Task<Result<OwnBloggerProfileResponse>> SetCoverAsync(Guid userId, SetMediaRequest request, CancellationToken cancellationToken) =>
        SetBloggerMediaAsync(userId, request.FileId, FilePurpose.Cover, cancellationToken);

    public Task<Result<OwnBloggerProfileResponse>> SetIntroVideoAsync(Guid userId, SetMediaRequest request, CancellationToken cancellationToken) =>
        SetBloggerMediaAsync(userId, request.FileId, FilePurpose.IntroVideo, cancellationToken);

    /// <summary>
    /// Галерея целиком (ADR 0030): новые файлы прикрепляются (свои, проверенные, назначения gallery),
    /// убранные — открепляются, уборщик удалит их из хранилища. Порядок — как прислали.
    /// </summary>
    public async Task<Result<OwnBloggerProfileResponse>> SetGalleryAsync(Guid userId, SetGalleryRequest request, CancellationToken cancellationToken)
    {
        var profile = await LoadAsync(userId, cancellationToken);
        if (profile is null)
        {
            return Result.Failure<OwnBloggerProfileResponse>(ProfileErrors.ProfileNotFound);
        }

        var wanted = (request.FileIds ?? []).ToList();
        var now = time.GetUtcNow();
        var current = profile.GalleryFileIds.ToHashSet();
        var set = profile.SetGallery(wanted, now);
        if (set.IsFailure)
        {
            return Result.Failure<OwnBloggerProfileResponse>(set.Error);
        }

        foreach (var added in wanted.Where(id => !current.Contains(id)))
        {
            var file = await db.StoredFiles.FirstOrDefaultAsync(f => f.Id == added, cancellationToken);
            if (file is null)
            {
                return Result.Failure<OwnBloggerProfileResponse>(FileErrors.NotFound);
            }

            var attached = file.AttachTo(userId, FilePurpose.Gallery, profile.Id, now);
            if (attached.IsFailure)
            {
                return Result.Failure<OwnBloggerProfileResponse>(attached.Error);
            }
        }

        var removed = current.Except(wanted).ToList();
        foreach (var old in await db.StoredFiles.Where(f => removed.Contains(f.Id)).ToListAsync(cancellationToken))
        {
            old.Detach();
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result.Success(await profile.ToOwnAsync(db, market.Value, ProfileValidation.Today(market.Value.DefaultTimeZone, now), cancellationToken));
    }

    public async Task<Result<CompanyProfileResponse>> SetLogoAsync(Guid userId, SetMediaRequest request, CancellationToken cancellationToken)
    {
        var profile = await db.CompanyProfiles.FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        if (profile is null)
        {
            return Result.Failure<CompanyProfileResponse>(ProfileErrors.ProfileNotFound);
        }

        var now = time.GetUtcNow();
        var swapped = await SwapAsync(userId, profile.Id, profile.LogoFileId, request.FileId, FilePurpose.CompanyLogo, now, cancellationToken);
        if (swapped.IsFailure)
        {
            return Result.Failure<CompanyProfileResponse>(swapped.Error);
        }

        profile.SetLogo(request.FileId, now);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success(profile.ToResponse());
    }

    private async Task<Result<OwnBloggerProfileResponse>> SetBloggerMediaAsync(Guid userId, Guid? fileId, FilePurpose purpose, CancellationToken cancellationToken)
    {
        var profile = await LoadAsync(userId, cancellationToken);
        if (profile is null)
        {
            return Result.Failure<OwnBloggerProfileResponse>(ProfileErrors.ProfileNotFound);
        }

        var now = time.GetUtcNow();
        var current = purpose switch
        {
            FilePurpose.Avatar => profile.AvatarFileId,
            FilePurpose.IntroVideo => profile.IntroVideoFileId,
            _ => profile.CoverFileId,
        };
        var swapped = await SwapAsync(userId, profile.Id, current, fileId, purpose, now, cancellationToken);
        if (swapped.IsFailure)
        {
            return Result.Failure<OwnBloggerProfileResponse>(swapped.Error);
        }

        switch (purpose)
        {
            case FilePurpose.Avatar:
                profile.SetAvatar(fileId, now);
                break;
            case FilePurpose.IntroVideo:
                profile.SetIntroVideo(fileId, now);
                break;
            default:
                profile.SetCover(fileId, now);
                break;
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result.Success(await profile.ToOwnAsync(db, market.Value, ProfileValidation.Today(market.Value.DefaultTimeZone, now), cancellationToken));
    }

    private Task<BloggerProfile?> LoadAsync(Guid userId, CancellationToken cancellationToken) =>
        db.BloggerProfiles
            .Include(p => p.Channels).ThenInclude(c => c.Prices)
            .Include(p => p.Availability)
            .Include(p => p.DayLimits)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);

    /// <summary>Прикрепить новый файл к профилю и открепить прежний.</summary>
    private async Task<Result> SwapAsync(Guid userId, Guid profileId, Guid? currentId, Guid? newId, FilePurpose purpose, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (currentId == newId)
        {
            return Result.Success();
        }

        if (newId is { } id)
        {
            var file = await db.StoredFiles.FirstOrDefaultAsync(f => f.Id == id, cancellationToken);
            if (file is null)
            {
                return Result.Failure(FileErrors.NotFound);
            }

            var attached = file.AttachTo(userId, purpose, profileId, now);
            if (attached.IsFailure)
            {
                return attached;
            }
        }

        if (currentId is { } oldId && await db.StoredFiles.FirstOrDefaultAsync(f => f.Id == oldId, cancellationToken) is { } old)
        {
            old.Detach();
        }

        return Result.Success();
    }
}
