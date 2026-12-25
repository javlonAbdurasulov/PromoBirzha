using Microsoft.EntityFrameworkCore;
using PromoBirzha.Domain.Audit;
using PromoBirzha.Domain.Files;
using PromoBirzha.Domain.Notifications;
using PromoBirzha.Domain.Offers;
using PromoBirzha.Domain.Orders;
using PromoBirzha.Domain.Payments;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Domain.Reviews;
using PromoBirzha.Domain.Tasks;
using PromoBirzha.Domain.Users;
using PromoBirzha.Infrastructure.Messaging;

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

    public DbSet<Order> Orders => Set<Order>();

    public DbSet<OrderMessage> OrderMessages => Set<OrderMessage>();

    public DbSet<OrderReadMark> OrderReadMarks => Set<OrderReadMark>();

    public DbSet<AdReport> AdReports => Set<AdReport>();

    public DbSet<SavedBlogger> SavedBloggers => Set<SavedBlogger>();

    public DbSet<Offer> Offers => Set<Offer>();

    public DbSet<Pitch> Pitches => Set<Pitch>();

    public DbSet<OfferMessage> OfferMessages => Set<OfferMessage>();

    public DbSet<AdTask> AdTasks => Set<AdTask>();

    public DbSet<TaskReply> TaskReplies => Set<TaskReply>();

    public DbSet<OrderAddon> OrderAddons => Set<OrderAddon>();

    public DbSet<PersonalPrice> PersonalPrices => Set<PersonalPrice>();

    public DbSet<Review> Reviews => Set<Review>();

    public DbSet<LedgerAccount> LedgerAccounts => Set<LedgerAccount>();

    public DbSet<LedgerTransaction> LedgerTransactions => Set<LedgerTransaction>();

    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();

    public DbSet<TopUp> TopUps => Set<TopUp>();

    public DbSet<Payout> Payouts => Set<Payout>();

    public DbSet<ProviderPayment> ProviderPayments => Set<ProviderPayment>();

    public DbSet<FiscalReceipt> FiscalReceipts => Set<FiscalReceipt>();

    public DbSet<ReconciliationReport> ReconciliationReports => Set<ReconciliationReport>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<InboxRecord> InboxRecords => Set<InboxRecord>();

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<NotificationSettings> NotificationSettings => Set<NotificationSettings>();

    public DbSet<TelegramLink> TelegramLinks => Set<TelegramLink>();

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    public DbSet<StoredFile> StoredFiles => Set<StoredFile>();

    public DbSet<StatsReview> StatsReviews => Set<StatsReview>();

    public DbSet<PortfolioItem> PortfolioItems => Set<PortfolioItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Триграммы для поиска в каталоге по части слова (ILIKE '%кафе%'). Расширение входит в образ postgres.
        modelBuilder.HasPostgresExtension("pg_trgm");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}
