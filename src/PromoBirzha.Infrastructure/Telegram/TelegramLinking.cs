using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PromoBirzha.Application.Notifications;
using PromoBirzha.Domain.Notifications;
using PromoBirzha.Domain.Users;
using PromoBirzha.Infrastructure.Identity;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Telegram;

public static class TelegramErrors
{
    public static readonly Error Unavailable = Error.Conflict("telegram.unavailable", "Уведомления в Telegram сейчас недоступны.");
}

/// <summary>
/// Привязка аккаунта к чату: сайт выдаёт одноразовую ссылку t.me/бот?start=код, человек жмёт «Start»,
/// бот получает «/start код». В базе хранится только хэш кода, срок — минуты, использовать можно один раз.
/// </summary>
internal sealed class TelegramLinkService(
    AppDbContext db,
    ITelegramBot bot,
    IOptions<TelegramOptions> options,
    TimeProvider time) : ITelegramLinkService
{
    public async Task<TelegramStatusResponse> StatusAsync(Guid userId, CancellationToken cancellationToken)
    {
        var link = await db.TelegramLinks.AsNoTracking().FirstOrDefaultAsync(l => l.UserId == userId, cancellationToken);
        var available = bot.Enabled && !string.IsNullOrEmpty(options.Value.BotUsername);
        return new TelegramStatusResponse(available, available ? options.Value.BotUsername : null, link is not null, link?.Username, link?.LinkedAt);
    }

    public async Task<Result<TelegramLinkResponse>> CreateLinkAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!bot.Enabled || string.IsNullOrEmpty(options.Value.BotUsername))
        {
            return Result.Failure<TelegramLinkResponse>(TelegramErrors.Unavailable);
        }

        var now = time.GetUtcNow();
        // Новая ссылка отменяет прежние: работает только последняя.
        await db.OneTimeTokens
            .Where(t => t.UserId == userId && t.Purpose == OneTimeTokenPurpose.TelegramLink && t.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now), cancellationToken);

        var code = SecureTokens.Create();
        var lifetime = TimeSpan.FromMinutes(options.Value.LinkLifetimeMinutes);
        db.OneTimeTokens.Add(OneTimeToken.Issue(userId, OneTimeTokenPurpose.TelegramLink, SecureTokens.Hash(code), now, lifetime));
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success(new TelegramLinkResponse($"https://t.me/{options.Value.BotUsername}?start={code}", now + lifetime));
    }

    public Task UnlinkAsync(Guid userId, CancellationToken cancellationToken) =>
        db.TelegramLinks.Where(l => l.UserId == userId).ExecuteDeleteAsync(cancellationToken);
}

/// <summary>Что бот делает с входящими сообщениями: /start код — привязать, /stop — отвязать, остальное — подсказка.</summary>
public sealed partial class TelegramUpdateHandler(
    AppDbContext db,
    ITelegramBot bot,
    IOptions<AuthOptions> auth,
    TimeProvider time,
    ILogger<TelegramUpdateHandler> logger)
{
    public async Task HandleAsync(TelegramUpdate update, CancellationToken cancellationToken)
    {
        var message = update.Message;
        // Только личный чат с ботом: в группе уведомления увидели бы посторонние.
        if (message?.Text is null || message.Chat.Type != "private")
        {
            return;
        }

        var text = message.Text.Trim();
        var chatId = message.Chat.Id;
        if (text.StartsWith("/start", StringComparison.Ordinal))
        {
            var code = text["/start".Length..].Trim();
            await ReplyAsync(chatId, await LinkAsync(code, chatId, message.From?.Username, cancellationToken), cancellationToken);
            return;
        }

        if (text.StartsWith("/stop", StringComparison.Ordinal))
        {
            var removed = await db.TelegramLinks.Where(l => l.ChatId == chatId).ExecuteDeleteAsync(cancellationToken);
            await ReplyAsync(
                chatId,
                removed > 0
                    ? "Готово: уведомления ПромоБиржи сюда больше не придут. Включить снова — в настройках уведомлений на сайте."
                    : "Этот чат не привязан к аккаунту ПромоБиржи.",
                cancellationToken);
            return;
        }

        await ReplyAsync(chatId, $"Я только присылаю уведомления ПромоБиржи. Отвечать на заказы и писать в переписку — на сайте: {Site()}", cancellationToken);
    }

    private async Task<string> LinkAsync(string code, long chatId, string? username, CancellationToken cancellationToken)
    {
        var again = $"Откройте на сайте «Настройки уведомлений» → «Подключить Telegram» и нажмите «Start» по новой ссылке: {Site()}settings/notifications";
        if (code.Length is 0 or > 64)
        {
            return "Чтобы получать уведомления, подключите Telegram на сайте. " + again;
        }

        var now = time.GetUtcNow();
        var hash = SecureTokens.Hash(code);
        var token = await db.OneTimeTokens.AsNoTracking()
            .FirstOrDefaultAsync(t => t.TokenHash == hash && t.Purpose == OneTimeTokenPurpose.TelegramLink, cancellationToken);
        if (token is null || !token.CanBeUsed(now))
        {
            return "Ссылка устарела или уже использована. " + again;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var used = await db.OneTimeTokens
            .Where(t => t.Id == token.Id && t.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now), cancellationToken);
        if (used == 0)
        {
            return "Ссылка уже использована. " + again;
        }

        // Один чат — один аккаунт: прежние привязки этого чата и этого аккаунта снимаем.
        await db.TelegramLinks.Where(l => l.ChatId == chatId || l.UserId == token.UserId).ExecuteDeleteAsync(cancellationToken);
        db.TelegramLinks.Add(TelegramLink.Create(token.UserId, chatId, username, now));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        LogLinked(logger, token.UserId);
        return "Готово! Уведомления о заказах, сообщениях и деньгах будут приходить сюда. Что именно присылать — в настройках уведомлений на сайте. Отключить — команда /stop.";
    }

    private async Task ReplyAsync(long chatId, string text, CancellationToken cancellationToken)
    {
        try
        {
            await bot.SendMessageAsync(chatId, text, cancellationToken);
        }
        catch (Exception exception) when (exception is TelegramException or HttpRequestException or TaskCanceledException)
        {
            // Ответ бота — вежливость; привязка уже сохранена.
            LogReplyFailed(logger, exception);
        }
    }

    private string Site() => auth.Value.FrontendBaseUrl.TrimEnd('/') + "/";

    [LoggerMessage(Level = LogLevel.Information, Message = "Telegram привязан к пользователю {UserId}")]
    private static partial void LogLinked(ILogger logger, Guid userId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Бот не смог ответить в Telegram")]
    private static partial void LogReplyFailed(ILogger logger, Exception exception);
}

/// <summary>Режим Polling (разработка): спрашиваем Telegram о новых сообщениях боту, публичный адрес не нужен.</summary>
internal sealed partial class TelegramPollingWorker(
    IServiceScopeFactory scopes,
    IOptions<TelegramOptions> options,
    ILogger<TelegramPollingWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.Value.Mode != TelegramMode.Polling || string.IsNullOrEmpty(options.Value.BotToken))
        {
            return;
        }

        long offset = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                IReadOnlyList<TelegramUpdate> updates;
                await using (var poll = scopes.CreateAsyncScope())
                {
                    updates = await poll.ServiceProvider.GetRequiredService<ITelegramBot>().GetUpdatesAsync(offset, timeoutSeconds: 25, stoppingToken);
                }

                foreach (var update in updates)
                {
                    offset = Math.Max(offset, update.UpdateId + 1);
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<TelegramUpdateHandler>().HandleAsync(update, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                LogPollFailed(logger, exception);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Telegram getUpdates не удался, повторим через 5 секунд")]
    private static partial void LogPollFailed(ILogger logger, Exception exception);
}
