using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using PromoBirzha.Application.Auth;
using PromoBirzha.Domain.Files;
using PromoBirzha.Domain.Payments;
using PromoBirzha.Domain.Users;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Identity;

/// <summary>
/// Выгрузка своих данных. Берём всё, что связано с человеком: аккаунт, согласия, сессии, профиль, заказы,
/// свои сообщения и отзывы, деньги, файлы, уведомления. Не отдаём секреты (хэш пароля, ключ 2FA, коды
/// восстановления) и полные реквизиты выплат — только маску, как в кабинете. Суммы — в сумах.
/// </summary>
internal static class AccountExport
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static async Task<Result<AccountExportFile>> BuildAsync(AppDbContext db, Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.DeletedAt == null, cancellationToken);
        if (user is null)
        {
            return Result.Failure<AccountExportFile>(AuthErrors.UserNotFound);
        }

        var consents = await db.UserConsents.AsNoTracking()
            .Where(c => c.UserId == userId)
            .OrderBy(c => c.AcceptedAt)
            .Select(c => new { c.Document, c.Version, c.AcceptedAt, c.IpAddress })
            .ToListAsync(cancellationToken);

        var sessions = await db.Sessions.AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.CreatedAt)
            .Select(s => new { s.CreatedAt, s.LastSeenAt, s.AuthMethod, s.UserAgent, s.IpAddress, s.RevokedAt, s.RevokeReason })
            .ToListAsync(cancellationToken);

        var blogger = await db.BloggerProfiles.AsNoTracking()
            .Include(p => p.Channels).ThenInclude(c => c.Prices)
            .Include(p => p.Availability)
            .Include(p => p.DayLimits)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);

        var company = await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);

        var orders = await db.Orders.AsNoTracking()
            .Where(o => o.CompanyUserId == userId || o.BloggerUserId == userId)
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync(cancellationToken);

        var tasks = await db.AdTasks.AsNoTracking()
            .Where(t => t.CompanyUserId == userId)
            .OrderBy(t => t.CreatedAt)
            .ToListAsync(cancellationToken);
        var taskReplies = await db.TaskReplies.AsNoTracking()
            .Where(r => r.BloggerUserId == userId)
            .OrderBy(r => r.CreatedAt)
            .ToListAsync(cancellationToken);

        var offers = await db.Offers.AsNoTracking()
            .Where(o => o.CompanyUserId == userId || (o.BloggerUserId == userId && o.Status != Domain.Offers.OfferStatus.Withdrawn))
            .OrderBy(o => o.CreatedAt)
            .Select(o => new { o.Id, Sent = o.CompanyUserId == userId, o.Kind, o.Title, o.Text, o.BudgetMinor, o.Currency, o.Status, o.DeclineReason, o.CreatedAt, o.AnsweredAt })
            .ToListAsync(cancellationToken);
        var offerMessages = await db.OfferMessages.AsNoTracking()
            .Where(m => m.AuthorUserId == userId)
            .OrderBy(m => m.CreatedAt)
            .Select(m => new { m.OfferId, m.Text, m.CreatedAt })
            .ToListAsync(cancellationToken);

        var pitches = await db.Pitches.AsNoTracking()
            .Where(p => p.BloggerUserId == userId || p.CompanyUserId == userId)
            .OrderBy(p => p.CreatedAt)
            .ToListAsync(cancellationToken);

        var adReports = await db.AdReports.AsNoTracking()
            .Where(r => r.SubmittedAt != null && db.Orders.Any(o => o.Id == r.OrderId && (o.CompanyUserId == userId || o.BloggerUserId == userId)))
            .OrderBy(r => r.SubmittedAt)
            .Select(r => new { r.OrderId, r.Period, r.Views, r.SubmittedAt, r.CorrectedAt })
            .ToListAsync(cancellationToken);

        var addons = await db.OrderAddons.AsNoTracking()
            .Where(a => db.Orders.Any(o => o.Id == a.OrderId && (o.CompanyUserId == userId || o.BloggerUserId == userId)))
            .OrderBy(a => a.CreatedAt)
            .Select(a => new { a.OrderId, offeredBy = a.Side, a.Text, a.AmountMinor, a.Status, a.CreatedAt, a.AnsweredAt })
            .ToListAsync(cancellationToken);

        var personalPrices = await db.PersonalPrices.AsNoTracking()
            .Where(p => p.BloggerUserId == userId || p.CustomerUserId == userId)
            .OrderBy(p => p.CreatedAt)
            .Select(p => new { given = p.BloggerUserId == userId, p.CustomerProfileId, p.ChannelId, p.Format, p.AmountMinor, p.CurrencyCode, p.CreatedAt })
            .ToListAsync(cancellationToken);

        var savedBloggers = await db.SavedBloggers.AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderBy(s => s.CreatedAt)
            .Select(s => new { s.BloggerProfileId, s.CreatedAt })
            .ToListAsync(cancellationToken);

        var messages = await db.OrderMessages.AsNoTracking()
            .Where(m => m.AuthorUserId == userId)
            .OrderBy(m => m.CreatedAt)
            .Select(m => new { m.OrderId, m.Text, m.CreatedAt })
            .ToListAsync(cancellationToken);

        var reviewsWritten = await db.Reviews.AsNoTracking()
            .Where(r => r.AuthorUserId == userId)
            .OrderBy(r => r.CreatedAt)
            .Select(r => new { r.OrderId, r.Rating, r.Text, r.CreatedAt })
            .ToListAsync(cancellationToken);

        var ownProfileIds = new[] { blogger?.Id, company?.Id }.Where(id => id is not null).Select(id => id!.Value).ToList();
        var reviewsAbout = await db.Reviews.AsNoTracking()
            .Where(r => ownProfileIds.Contains(r.TargetProfileId))
            .OrderBy(r => r.CreatedAt)
            .Select(r => new { r.OrderId, r.AuthorName, r.Rating, r.Text, r.CreatedAt })
            .ToListAsync(cancellationToken);

        var topUps = await db.TopUps.AsNoTracking()
            .Where(t => t.UserId == userId)
            .OrderBy(t => t.CreatedAt)
            .Select(t => new { t.Id, t.AmountMinor, t.Currency, t.Provider, t.Status, t.CreatedAt, t.CompletedAt })
            .ToListAsync(cancellationToken);

        var payouts = await db.Payouts.AsNoTracking()
            .Where(p => p.UserId == userId)
            .OrderBy(p => p.CreatedAt)
            .Select(p => new { p.Id, p.AmountMinor, p.Currency, p.MaskedRequisites, p.Status, p.CreatedAt, p.ProcessedAt, p.RejectReason })
            .ToListAsync(cancellationToken);

        var operations = await (
                from account in db.LedgerAccounts.AsNoTracking()
                where account.Kind == AccountKind.Wallet && account.OwnerId == userId
                join entry in db.LedgerEntries.AsNoTracking() on account.Id equals entry.AccountId
                join transaction in db.LedgerTransactions.AsNoTracking() on entry.TransactionId equals transaction.Id
                orderby transaction.CreatedAt
                select new { transaction.Type, entry.Amount, entry.BalanceAfter, transaction.Currency, transaction.OrderId, transaction.CreatedAt })
            .ToListAsync(cancellationToken);

        var files = await db.StoredFiles.AsNoTracking()
            .Where(f => f.OwnerUserId == userId && f.Status != FileStatus.AwaitingUpload)
            .OrderBy(f => f.CreatedAt)
            .Select(f => new { f.Id, f.Purpose, f.FileName, f.ContentType, f.Size, f.Status, f.CreatedAt })
            .ToListAsync(cancellationToken);

        var notificationSettings = await db.NotificationSettings.AsNoTracking().FirstOrDefaultAsync(s => s.UserId == userId, cancellationToken);
        var telegram = await db.TelegramLinks.AsNoTracking()
            .Where(l => l.UserId == userId)
            .Select(l => new { l.Username, l.LinkedAt })
            .FirstOrDefaultAsync(cancellationToken);
        var notifications = await db.Notifications.AsNoTracking()
            .Where(n => n.UserId == userId)
            .OrderByDescending(n => n.CreatedAt)
            .Select(n => new { n.Category, n.Title, n.Text, n.CreatedAt, n.ReadAt })
            .ToListAsync(cancellationToken);

        var document = new
        {
            exportedAt = now,
            about = "Данные вашего аккаунта в ПромоБирже. Пароль, ключ двухфакторной защиты и полные реквизиты выплат не выгружаются.",
            account = new
            {
                user.Id,
                user.Email,
                user.Role,
                user.CreatedAt,
                user.EmailConfirmedAt,
                googleLinked = user.GoogleSubject != null,
                user.TwoFactorEnabled,
            },
            consents,
            sessions,
            bloggerProfile = blogger is null ? null : new
            {
                blogger.Id,
                blogger.DisplayName,
                blogger.Niche,
                topics = blogger.Topics.Select(t => t.ToString()),
                blogger.City,
                blogger.About,
                blogger.CreatedAt,
                channels = blogger.Channels.Select(c => new
                {
                    c.Platform,
                    c.Handle,
                    c.Subscribers,
                    c.AverageViews,
                    c.StatsPeriodDays,
                    c.StatsVerification,
                    c.OwnershipStatus,
                    prices = c.Prices.Select(p => new { p.Format, amount = Sums(p.AmountMinor), cash = p.CashMinor.HasValue ? Sums(p.CashMinor.Value) : (decimal?)null, currency = p.CurrencyCode, p.PinHours, p.KeepDays, p.Note }),
                }),
                freeDays = blogger.Availability.Select(a => new { a.ChannelId, a.From, a.To }),
                dayLimits = blogger.DayLimits.Select(l => new { l.ChannelId, l.Format, l.Day, l.Limit }),
            },
            companyProfile = company is null ? null : new
            {
                company.Id,
                company.Name,
                company.Industry,
                company.Website,
                company.City,
                company.About,
                company.LegalName,
                company.Tin,
                company.CreatedAt,
            },
            orders = orders.Select(o => new
            {
                o.Id,
                youAre = o.CompanyUserId == userId ? "company" : "blogger",
                o.CompanyName,
                o.BloggerName,
                o.Platform,
                o.Handle,
                o.Format,
                price = Sums(o.PriceMinor),
                cashPart = o.CashMinor > 0 ? Sums(o.CashMinor) : (decimal?)null,
                platformFee = Sums(o.PlatformFeeMinor),
                currency = o.Currency,
                o.PublishOn,
                o.Topic,
                o.Brief,
                o.Status,
                o.PublicationUrl,
                o.DisputeReason,
                o.Resolution,
                o.CreatedAt,
                o.ClosedAt,
            }),
            tasks = tasks.Select(t => new { t.Id, t.Title, t.Brief, t.Topic, t.Platform, t.Format, t.BloggersNeeded, budget = t.BudgetMinor.HasValue ? Sums(t.BudgetMinor.Value) : (decimal?)null, t.Currency, t.PublishBy, t.KeepDays, t.Status, t.CreatedAt }),
            taskReplies = taskReplies.Select(r => new { r.TaskId, r.Handle, price = Sums(r.PriceMinor), r.PublishOn, r.Message, r.Status, r.OrderId, r.CreatedAt }),
            offers,
            offerMessages,
            pitches = pitches.Select(p => new
            {
                p.Id, Sent = p.BloggerUserId == userId, p.Title, p.Text, p.Handle, p.Format, p.Status, p.DeclineReason, p.OrderId, p.CreatedAt,
                terms = p.History.Select(t => new { t.Side, price = Sums(t.PriceMinor), p.Currency, t.PublishOn, t.Message, t.CreatedAt }),
            }),
            orderAddons = addons,
            personalPrices,
            adReports,
            savedBloggers,
            messages,
            reviewsWritten,
            reviewsAboutYou = reviewsAbout,
            wallet = new
            {
                topUps = topUps.Select(t => new { t.Id, amount = Sums(t.AmountMinor), t.Currency, t.Provider, t.Status, t.CreatedAt, t.CompletedAt }),
                payouts = payouts.Select(p => new { p.Id, amount = Sums(p.AmountMinor), p.Currency, requisites = p.MaskedRequisites, p.Status, p.CreatedAt, p.ProcessedAt, p.RejectReason }),
                operations = operations.Select(o => new { o.Type, amount = Sums(o.Amount), balanceAfter = Sums(o.BalanceAfter), o.Currency, o.OrderId, o.CreatedAt }),
            },
            files,
            notifications = new { settings = notificationSettings, telegram, items = notifications },
        };

        var content = JsonSerializer.SerializeToUtf8Bytes(document, Json);
        return Result.Success(new AccountExportFile(content, $"promobirzha-data-{now:yyyy-MM-dd}.json"));
    }

    private static decimal Sums(long minor) => minor / 100m;
}
