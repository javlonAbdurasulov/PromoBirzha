using Microsoft.EntityFrameworkCore;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Domain.Users;

namespace PromoBirzha.Infrastructure.Persistence;

/// <summary>
/// Единственный DbContext модульного монолита. Схема меняется только миграциями
/// (dotnet ef migrations add …), см. README, раздел «База данных».
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<Session> Sessions => Set<Session>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<OneTimeToken> OneTimeTokens => Set<OneTimeToken>();

    public DbSet<UserConsent> UserConsents => Set<UserConsent>();

    public DbSet<BloggerProfile> BloggerProfiles => Set<BloggerProfile>();

    public DbSet<BloggerChannel> BloggerChannels => Set<BloggerChannel>();

    public DbSet<CompanyProfile> CompanyProfiles => Set<CompanyProfile>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
}
