using Microsoft.EntityFrameworkCore;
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

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
}
