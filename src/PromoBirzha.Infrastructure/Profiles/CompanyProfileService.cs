using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PromoBirzha.Application.Common;
using PromoBirzha.Application.Profiles;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Profiles;

internal sealed class CompanyProfileService(AppDbContext db, IOptions<MarketOptions> market, TimeProvider time) : ICompanyProfileService
{
    public async Task<Result<CompanyProfileResponse>> GetOwnAsync(Guid userId, CancellationToken cancellationToken)
    {
        var profile = await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        return profile is null
            ? Result.Failure<CompanyProfileResponse>(ProfileErrors.ProfileNotFound)
            : Result.Success(profile.ToResponse());
    }

    public async Task<Result<PublicCompanyProfileResponse>> GetPublicAsync(Guid profileId, CancellationToken cancellationToken)
    {
        var profile = await db.CompanyProfiles.AsNoTracking().Active(db).FirstOrDefaultAsync(p => p.Id == profileId, cancellationToken);
        if (profile is null)
        {
            return Result.Failure<PublicCompanyProfileResponse>(ProfileErrors.ProfileNotFound);
        }

        var trust = await Reviews.TrustQueries.ForCompanyAsync(db, profile.Id, cancellationToken);
        var latest = await Reviews.TrustQueries.LatestForCompanyAsync(db, profile.Id, 3, cancellationToken);
        return Result.Success(profile.ToPublic(trust, latest));
    }

    public async Task<Result<CompanyProfileResponse>> SaveAsync(Guid userId, SaveCompanyProfileRequest request, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        var name = ProfileValidation.Text(errors, "name", request.Name, CompanyProfile.NameMaxLength, required: true, minLength: 2);
        var industry = ProfileValidation.Text(errors, "industry", request.Industry, CompanyProfile.IndustryMaxLength, required: true, minLength: 2);
        var website = ProfileValidation.Website(errors, "website", request.Website, CompanyProfile.WebsiteMaxLength);
        var city = ProfileValidation.Text(errors, "city", request.City, CompanyProfile.CityMaxLength, required: false);
        var about = ProfileValidation.Text(errors, "about", request.About, CompanyProfile.AboutMaxLength, required: false);
        var phone = ProfileValidation.UzPhone(errors, "phone", request.Phone);

        Money? budget = null;
        if (request.TypicalBudget is not null)
        {
            var money = request.TypicalBudget.ToMoney();
            if (money.IsFailure)
            {
                errors.Add("typicalBudget", money.Error.Message);
            }
            else if (money.Value.Currency != market.Value.GetCurrency() || money.Value.MinorUnits <= 0)
            {
                errors.Add("typicalBudget", $"Укажите сумму больше нуля в {market.Value.Currency}.");
            }
            else
            {
                budget = money.Value;
            }
        }

        if (errors.HasErrors)
        {
            return Result.Failure<CompanyProfileResponse>(errors.ToError());
        }

        var now = time.GetUtcNow();
        var profile = await db.CompanyProfiles.FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        if (profile is null)
        {
            profile = CompanyProfile.Create(userId, now);
            db.CompanyProfiles.Add(profile);
        }
        else if (request.Version is { } version)
        {
            db.Entry(profile).Property(p => p.Version).OriginalValue = version;
        }

        profile.Update(name!, industry!, website, city, about, budget, now, phone);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure<CompanyProfileResponse>(ProfileErrors.VersionConflict);
        }
        catch (DbUpdateException exception) when (exception.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            return Result.Failure<CompanyProfileResponse>(ProfileErrors.VersionConflict);
        }

        return Result.Success(profile.ToResponse());
    }

    public async Task<Result<CompanyProfileResponse>> SaveRequisitesAsync(Guid userId, SaveCompanyRequisitesRequest request, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        var legalName = ProfileValidation.Text(errors, "legalName", request.LegalName, CompanyProfile.LegalNameMaxLength, required: false, minLength: 2);
        var tin = string.IsNullOrWhiteSpace(request.Tin) ? null : new string(request.Tin.Where(c => !char.IsWhiteSpace(c)).ToArray());
        if (tin is not null && (tin.Length != CompanyProfile.TinLength || !tin.All(char.IsAsciiDigit)))
        {
            errors.Add("tin", "ИНН — 9 цифр.");
        }

        if (errors.HasErrors)
        {
            return Result.Failure<CompanyProfileResponse>(errors.ToError());
        }

        var profile = await db.CompanyProfiles.FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        if (profile is null)
        {
            return Result.Failure<CompanyProfileResponse>(ProfileErrors.ProfileNotFound);
        }

        profile.SetRequisites(legalName, tin, time.GetUtcNow());
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure<CompanyProfileResponse>(ProfileErrors.VersionConflict);
        }

        return Result.Success(profile.ToResponse());
    }
}

internal static class CompanyProfileQueries
{
    /// <summary>Без удалённых аккаунтов: их профиль обезличен, по старой ссылке — «не найден».</summary>
    public static IQueryable<CompanyProfile> Active(this IQueryable<CompanyProfile> profiles, AppDbContext db) =>
        profiles.Where(p => !db.Users.Any(u => u.Id == p.UserId && u.DeletedAt != null));
}
