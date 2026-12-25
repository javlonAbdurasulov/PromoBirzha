using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PromoBirzha.Application.Common;
using PromoBirzha.Application.Orders;
using PromoBirzha.Application.Profiles;
using PromoBirzha.Application.Reviews;
using PromoBirzha.Application.Tasks;
using PromoBirzha.Domain.Notifications;
using PromoBirzha.Domain.Orders;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Domain.Tasks;
using PromoBirzha.Infrastructure.Notifications;
using PromoBirzha.Infrastructure.Orders;
using PromoBirzha.Infrastructure.Payments;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.Infrastructure.Profiles;
using PromoBirzha.Infrastructure.Reviews;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Tasks;

internal sealed class AdTaskService(
    AppDbContext db,
    Notifier notifier,
    IOptions<OrdersOptions> orders,
    IOptions<PaymentsOptions> payments,
    IOptions<MarketOptions> market,
    TimeProvider time) : IAdTaskService
{
    public const int PageSize = 20;
    private const int ListShown = 100;

    private MarketOptions Market => market.Value;

    private DateOnly Today => ProfileValidation.Today(Market.DefaultTimeZone, time.GetUtcNow());

    public async Task<Result<AdTaskResponse>> CreateAsync(Guid companyUserId, CreateAdTaskRequest request, CancellationToken cancellationToken)
    {
        var today = Today;
        var errors = new FieldErrors();
        if (request.RequestId == Guid.Empty)
        {
            errors.Add("requestId", "Нужен случайный UUID запроса.");
        }

        var title = ProfileValidation.Text(errors, "title", request.Title, AdTask.TitleMaxLength, required: true, AdTask.TitleMinLength);
        var brief = ProfileValidation.Text(errors, "brief", request.Brief, AdTask.BriefMaxLength, required: true, AdTask.BriefMinLength);
        if (!Enum.IsDefined(request.Topic))
        {
            errors.Add("topic", "Выберите тематику из списка.");
        }

        if (!ProfileMapping.IsDefinedPlatform(request.Platform) || !Market.AdsAllowed(request.Platform.ToDomain()))
        {
            errors.Add("platform", "Выберите площадку, на которой разрешена реклама.");
        }
        else if (!ProfileMapping.IsDefinedFormat(request.Format) || !PlatformRules.Supports(request.Platform.ToDomain(), request.Format.ToDomain()))
        {
            errors.Add("format", "На этой площадке нет такого формата.");
        }

        if (request.BloggersNeeded is < 1 or > AdTask.MaxBloggers)
        {
            errors.Add("bloggersNeeded", $"От 1 до {AdTask.MaxBloggers} блогеров.");
        }

        if (request.KeepDays is < 1 or > AdTask.MaxKeepDays)
        {
            errors.Add("keepDays", $"От 1 до {AdTask.MaxKeepDays} дней или оставьте пустым.");
        }

        if (request.PublishBy < today || request.PublishBy > today.AddDays(AdTask.HorizonDays))
        {
            errors.Add("publishBy", $"Не раньше сегодняшнего дня и не дальше чем через {AdTask.HorizonDays} дней.");
        }

        var budget = request.Budget is null ? null : Amount(errors, "budget", request.Budget);
        var fee = payments.Value.PlatformFeeMinor(Market.GetCurrency());
        if (budget is not null && request.BloggersNeeded is >= 1 and <= AdTask.MaxBloggers && budget.Value.MinorUnits / request.BloggersNeeded < fee)
        {
            errors.Add("budget", $"Слишком мало: на одного блогера должно выходить хотя бы {MoneyText.Format(fee, Market.Currency)}.");
        }

        if (errors.HasErrors)
        {
            return Result.Failure<AdTaskResponse>(errors.ToError());
        }

        var result = await ConflictRetry.RunAsync(db, async () =>
        {
            var existing = await db.AdTasks.FirstOrDefaultAsync(t => t.CompanyUserId == companyUserId && t.RequestId == request.RequestId, cancellationToken);
            if (existing is not null)
            {
                return Result.Success(existing);
            }

            var company = await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync(c => c.UserId == companyUserId, cancellationToken);
            if (company is null)
            {
                return Result.Failure<AdTask>(OrderErrors.CompanyProfileRequired);
            }

            // Телефон понадобится, как только компания выберет блогера: лучше попросить сразу, чем в последний момент.
            if (string.IsNullOrEmpty(company.Phone))
            {
                return Result.Failure<AdTask>(OrderErrors.CompanyPhoneRequired);
            }

            var open = await db.AdTasks.CountAsync(
                t => t.CompanyUserId == companyUserId && t.Status == AdTaskStatus.Open && t.PublishBy >= today, cancellationToken);
            if (open >= AdTask.MaxOpenPerCompany)
            {
                return Result.Failure<AdTask>(AdTaskErrors.TooManyOpen);
            }

            var task = AdTask.Create(
                new AdTaskDraft(
                    request.RequestId,
                    companyUserId,
                    company.Id,
                    title!,
                    brief!,
                    request.Topic.ToDomain(),
                    request.Platform.ToDomain(),
                    request.Format.ToDomain(),
                    request.BloggersNeeded,
                    budget,
                    Market.GetCurrency(),
                    request.KeepDays,
                    request.PublishBy),
                time.GetUtcNow());
            db.AdTasks.Add(task);
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success(task);
        });

        return result.IsFailure
            ? Result.Failure<AdTaskResponse>(result.Error)
            : Result.Success(await OneAsync(result.Value, companyUserId, asCompany: true, cancellationToken));
    }

    public async Task<IReadOnlyList<AdTaskResponse>> MineAsync(Guid companyUserId, CancellationToken cancellationToken)
    {
        var today = Today;
        var list = await db.AdTasks.AsNoTracking()
            .Where(t => t.CompanyUserId == companyUserId)
            .OrderByDescending(t => t.Status == AdTaskStatus.Open && t.PublishBy >= today)
            .ThenByDescending(t => t.CreatedAt)
            .Take(ListShown)
            .ToListAsync(cancellationToken);
        return await ToResponsesAsync(list, companyUserId, asCompany: true, cancellationToken);
    }

    public async Task<Result<AdTasksPageResponse>> FeedAsync(Guid bloggerUserId, string? platform, string? topic, int page, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        if (page is < 1 or > 500)
        {
            errors.Add("page", "Число от 1 до 500.");
        }

        var platformCode = Code<PlatformCode>(errors, "platform", platform, "Неизвестная площадка.");
        var topicCode = Code<TopicCode>(errors, "topic", topic, "Неизвестная тематика.");

        if (errors.HasErrors)
        {
            return Result.Failure<AdTasksPageResponse>(errors.ToError());
        }

        var today = Today;
        var open = db.AdTasks.AsNoTracking().Where(x => x.Status == AdTaskStatus.Open && x.PublishBy >= today);
        if (platformCode is { } byPlatform)
        {
            var wanted = byPlatform.ToDomain();
            open = open.Where(x => x.Platform == wanted);
        }

        if (topicCode is { } byTopic)
        {
            var wanted = byTopic.ToDomain();
            open = open.Where(x => x.Topic == wanted);
        }

        var total = await open.CountAsync(cancellationToken);
        var list = await open.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
            .Skip((page - 1) * PageSize)
            .Take(PageSize)
            .ToListAsync(cancellationToken);
        var items = await ToResponsesAsync(list, bloggerUserId, asCompany: false, cancellationToken);
        var left = Math.Max(0, orders.Value.TaskRepliesPerDay - await SentTodayAsync(bloggerUserId, cancellationToken));
        return Result.Success(new AdTasksPageResponse(items, total, page, PageSize, left));
    }

    public async Task<IReadOnlyList<AdTaskResponse>> RepliedAsync(Guid bloggerUserId, CancellationToken cancellationToken)
    {
        var list = await (
                from reply in db.TaskReplies.AsNoTracking()
                where reply.BloggerUserId == bloggerUserId
                join task in db.AdTasks.AsNoTracking() on reply.TaskId equals task.Id
                orderby reply.CreatedAt descending
                select task)
            .Take(ListShown)
            .ToListAsync(cancellationToken);
        return await ToResponsesAsync(list, bloggerUserId, asCompany: false, cancellationToken);
    }

    public async Task<Result<AdTaskResponse>> GetAsync(Guid userId, bool asCompany, Guid taskId, CancellationToken cancellationToken)
    {
        var task = await db.AdTasks.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == taskId && (!asCompany || t.CompanyUserId == userId), cancellationToken);
        return task is null
            ? Result.Failure<AdTaskResponse>(AdTaskErrors.NotFound)
            : Result.Success(await OneAsync(task, userId, asCompany, cancellationToken));
    }

    public async Task<Result<IReadOnlyList<TaskReplyResponse>>> RepliesAsync(Guid companyUserId, Guid taskId, CancellationToken cancellationToken)
    {
        var task = await db.AdTasks.AsNoTracking().FirstOrDefaultAsync(t => t.Id == taskId && t.CompanyUserId == companyUserId, cancellationToken);
        if (task is null)
        {
            return Result.Failure<IReadOnlyList<TaskReplyResponse>>(AdTaskErrors.NotFound);
        }

        // Забранные отклики компания не видит: блогер передумал, предложения больше нет.
        var replies = await db.TaskReplies.AsNoTracking()
            .Where(r => r.TaskId == taskId && r.Status != TaskReplyStatus.Withdrawn)
            .OrderBy(r => r.CreatedAt)
            .ToListAsync(cancellationToken);

        var profileIds = replies.Select(r => r.BloggerProfileId).ToList();
        var profiles = await db.BloggerProfiles.AsNoTracking()
            .Where(p => profileIds.Contains(p.Id))
            .Select(p => new { p.Id, p.Niche, p.City, p.AvatarFileId })
            .ToDictionaryAsync(p => p.Id, cancellationToken);
        var channelIds = replies.Select(r => r.ChannelId).ToList();
        var channels = await db.BloggerChannels.AsNoTracking()
            .Where(c => channelIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, cancellationToken);
        var trust = await TrustQueries.ForManyAsync(db, profileIds, OrderSide.Company, cancellationToken);
        var states = await OrderStatesAsync(replies, cancellationToken);

        return Result.Success<IReadOnlyList<TaskReplyResponse>>(replies
            .Where(r => profiles.ContainsKey(r.BloggerProfileId))
            .Select(r =>
            {
                var profile = profiles[r.BloggerProfileId];
                var blogger = new TaskReplyBloggerResponse(
                    profile.Id,
                    profile.Niche,
                    profile.City,
                    ProfileMapping.MediaUrl(profile.AvatarFileId),
                    PlatformRules.ProfileUrl(task.Platform, r.Handle),
                    channels.TryGetValue(r.ChannelId, out var channel) ? channel.ToStats() : null,
                    trust[profile.Id]);
                return ToResponse(r, task.Currency, states, blogger);
            })
            .ToList());
    }

    public async Task<Result<AdTaskResponse>> ReplyAsync(Guid bloggerUserId, Guid taskId, SaveTaskReplyRequest request, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        var message = ProfileValidation.Text(errors, "message", request.Message, TaskReply.MessageMaxLength, required: false);
        var price = Amount(errors, "price", request.Price);
        var fee = payments.Value.PlatformFeeMinor(Market.GetCurrency());
        if (price is { } sum && sum.MinorUnits <= fee)
        {
            errors.Add("price", $"Цена должна быть больше сбора платформы — {MoneyText.Format(fee, Market.Currency)}.");
        }

        if (errors.HasErrors)
        {
            return Result.Failure<AdTaskResponse>(errors.ToError());
        }

        var result = await ConflictRetry.RunAsync(db, async () =>
        {
            var now = time.GetUtcNow();
            var today = Today;
            var task = await db.AdTasks.AsNoTracking().FirstOrDefaultAsync(t => t.Id == taskId, cancellationToken);
            if (task is null)
            {
                return Result.Failure<AdTask>(AdTaskErrors.NotFound);
            }

            if (!task.AcceptsReplies(today))
            {
                return Result.Failure<AdTask>(AdTaskErrors.NotOpen);
            }

            if (task.BudgetMinor is { } budget && price!.Value.MinorUnits > budget)
            {
                return Result.Failure<AdTask>(FieldErrors.Single(
                    "price", $"Это больше всего бюджета задания — {MoneyText.Format(budget, task.Currency)}."));
            }

            var profile = await db.BloggerProfiles.WithDays().FirstOrDefaultAsync(p => p.UserId == bloggerUserId, cancellationToken);
            if (profile is null)
            {
                return Result.Failure<AdTask>(AdTaskErrors.BloggerProfileRequired);
            }

            var channel = profile.FindChannel(request.ChannelId);
            if (channel is null || channel.Platform != task.Platform)
            {
                return Result.Failure<AdTask>(FieldErrors.Single("channelId", "Выберите свою площадку, которая подходит заданию."));
            }

            if (!channel.IsOwnershipVerified)
            {
                return Result.Failure<AdTask>(AdTaskErrors.ChannelNotVerified);
            }

            if (request.PublishOn < today || request.PublishOn > task.PublishBy)
            {
                return Result.Failure<AdTask>(FieldErrors.Single("publishOn", $"Реклама должна выйти не позже {OrderService.Day(task.PublishBy)}."));
            }

            if (!profile.IsFreeOn(channel.Id, request.PublishOn))
            {
                return Result.Failure<AdTask>(FieldErrors.Single("publishOn", "Этот день не отмечен свободным у площадки. Отметьте его в «Свободных датах»."));
            }

            if (await db.IsFullAsync(profile, channel.Id, task.Format, request.PublishOn, cancellationToken))
            {
                return Result.Failure<AdTask>(FieldErrors.Single("publishOn", "Этот день уже занят другим заказом. Выберите другой."));
            }

            var terms = new TaskReplyTerms(channel.Id, channel.Handle, price!.Value.MinorUnits, request.PublishOn, message);
            var reply = await db.TaskReplies.FirstOrDefaultAsync(r => r.TaskId == taskId && r.BloggerProfileId == profile.Id, cancellationToken);
            var fresh = reply is null || reply.Status == TaskReplyStatus.Withdrawn;
            if (reply is null)
            {
                var limit = orders.Value.TaskRepliesPerDay;
                if (await SentTodayAsync(bloggerUserId, cancellationToken) >= limit)
                {
                    return Result.Failure<AdTask>(AdTaskErrors.DailyLimit(limit));
                }

                db.TaskReplies.Add(TaskReply.Send(taskId, bloggerUserId, profile.Id, terms, now));
            }
            else if (reply.Change(terms, now) is { IsFailure: true } changed)
            {
                return Result.Failure<AdTask>(changed.Error);
            }

            // Об изменённом отклике не пишем: компания видит свежие условия на странице задания.
            if (fresh)
            {
                await notifier.StageAsync(
                    task.CompanyUserId,
                    NotificationCategory.Orders,
                    $"Новый отклик: @{channel.Handle}",
                    $"{MoneyText.Format(terms.PriceMinor, task.Currency)}, выйдет {OrderService.Day(terms.PublishOn)}. Задание «{task.Title}».",
                    $"tasks/{task.Id}",
                    $"""
                    Здравствуйте!

                    На ваше задание «{task.Title}» откликнулся @{channel.Handle}: {MoneyText.Format(terms.PriceMinor, task.Currency)}, реклама выйдет {OrderService.Day(terms.PublishOn)}.
                    Посмотреть отклики и выбрать блогера: {notifier.Link($"tasks/{task.Id}")}
                    """,
                    null,
                    cancellationToken);
            }

            await db.SaveChangesAsync(cancellationToken);
            return Result.Success(task);
        });

        return result.IsFailure
            ? Result.Failure<AdTaskResponse>(result.Error)
            : Result.Success(await OneAsync(result.Value, bloggerUserId, asCompany: false, cancellationToken));
    }

    public async Task<Result<AdTaskResponse>> WithdrawAsync(Guid bloggerUserId, Guid taskId, CancellationToken cancellationToken)
    {
        var result = await ConflictRetry.RunUnitAsync(db, async () =>
        {
            var reply = await db.TaskReplies.FirstOrDefaultAsync(r => r.TaskId == taskId && r.BloggerUserId == bloggerUserId, cancellationToken);
            if (reply is null)
            {
                return Result.Failure(AdTaskErrors.ReplyNotFound);
            }

            var withdrawn = reply.Withdraw(time.GetUtcNow());
            if (withdrawn.IsSuccess)
            {
                await db.SaveChangesAsync(cancellationToken);
            }

            return withdrawn;
        });
        return result.IsFailure
            ? Result.Failure<AdTaskResponse>(result.Error)
            : await GetAsync(bloggerUserId, asCompany: false, taskId, cancellationToken);
    }

    public Task<Result> DeclineAsync(Guid companyUserId, Guid taskId, Guid replyId, CancellationToken cancellationToken) =>
        ConflictRetry.RunUnitAsync(db, async () =>
        {
            var task = await db.AdTasks.AsNoTracking().FirstOrDefaultAsync(t => t.Id == taskId && t.CompanyUserId == companyUserId, cancellationToken);
            var reply = task is null ? null : await db.TaskReplies.FirstOrDefaultAsync(r => r.Id == replyId && r.TaskId == taskId, cancellationToken);
            if (task is null || reply is null)
            {
                return Result.Failure(AdTaskErrors.ReplyNotFound);
            }

            var declined = reply.Decline(time.GetUtcNow());
            if (declined.IsFailure)
            {
                return declined;
            }

            await TaskNotices.StageNotChosenAsync(notifier, task, reply, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        });

    public async Task<Result<AdTaskResponse>> CloseAsync(Guid companyUserId, Guid taskId, CancellationToken cancellationToken)
    {
        var result = await ConflictRetry.RunAsync(db, async () =>
        {
            var task = await db.AdTasks.FirstOrDefaultAsync(t => t.Id == taskId && t.CompanyUserId == companyUserId, cancellationToken);
            if (task is null)
            {
                return Result.Failure<AdTask>(AdTaskErrors.NotFound);
            }

            var now = time.GetUtcNow();
            var closed = task.Close(now);
            if (closed.IsFailure)
            {
                return Result.Failure<AdTask>(closed.Error);
            }

            await TaskNotices.DeclineWaitingAsync(db, notifier, task, exceptReplyId: null, now, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success(task);
        });
        return result.IsFailure
            ? Result.Failure<AdTaskResponse>(result.Error)
            : Result.Success(await OneAsync(result.Value, companyUserId, asCompany: true, cancellationToken));
    }

    /// <summary>Сколько заданий блогер откликнулся сегодня (по Ташкенту). Забранные тоже считаются: компания о них уже узнала.</summary>
    private Task<int> SentTodayAsync(Guid bloggerUserId, CancellationToken cancellationToken)
    {
        var start = OrderService.StartOfDay(Today, Market.DefaultTimeZone);
        return db.TaskReplies.CountAsync(r => r.BloggerUserId == bloggerUserId && r.CreatedAt >= start, cancellationToken);
    }

    /// <summary>Имя из адреса («youTube») → код; числа не принимаем. Пусто — без фильтра.</summary>
    private static T? Code<T>(FieldErrors errors, string field, string? value, string message)
        where T : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (char.IsLetter(value[0]) && Enum.TryParse<T>(value, ignoreCase: true, out var code) && Enum.IsDefined(code))
        {
            return code;
        }

        errors.Add(field, message);
        return null;
    }

    private Money? Amount(FieldErrors errors, string field, MoneyDto? dto)
    {
        var money = dto?.ToMoney();
        if (money is not { IsSuccess: true } || money.Value.Currency != Market.GetCurrency() || money.Value.MinorUnits <= 0)
        {
            errors.Add(field, $"Укажите сумму больше нуля в {Market.Currency}.");
            return null;
        }

        return money.Value;
    }

    private async Task<AdTaskResponse> OneAsync(AdTask task, Guid viewerId, bool asCompany, CancellationToken cancellationToken) =>
        (await ToResponsesAsync([task], viewerId, asCompany, cancellationToken))[0];

    private async Task<IReadOnlyList<AdTaskResponse>> ToResponsesAsync(List<AdTask> list, Guid viewerId, bool asCompany, CancellationToken cancellationToken)
    {
        if (list.Count == 0)
        {
            return [];
        }

        var ids = list.Select(t => t.Id).ToList();
        var counts = await db.TaskReplies.AsNoTracking()
            .Where(r => ids.Contains(r.TaskId) && r.Status != TaskReplyStatus.Withdrawn)
            .GroupBy(r => r.TaskId)
            .Select(g => new { TaskId = g.Key, All = g.Count(), Waiting = g.Count(r => r.Status == TaskReplyStatus.Sent) })
            .ToDictionaryAsync(x => x.TaskId, cancellationToken);
        var chosen = await db.ActiveChosen()
            .Where(r => ids.Contains(r.TaskId))
            .GroupBy(r => r.TaskId)
            .Select(g => new { TaskId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.TaskId, x => x.Count, cancellationToken);

        var companyIds = list.Select(t => t.CompanyProfileId).Distinct().ToList();
        var companies = await db.CompanyProfiles.AsNoTracking().Where(c => companyIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, cancellationToken);
        var trust = await TrustQueries.ForManyAsync(db, companyIds, OrderSide.Blogger, cancellationToken);

        List<TaskReply> own = asCompany
            ? []
            : await db.TaskReplies.AsNoTracking().Where(r => ids.Contains(r.TaskId) && r.BloggerUserId == viewerId).ToListAsync(cancellationToken);
        var states = await OrderStatesAsync(own, cancellationToken);

        var today = Today;
        return list.Select(t =>
        {
            var company = companies[t.CompanyProfileId];
            var count = counts.GetValueOrDefault(t.Id);
            var mine = own.Find(r => r.TaskId == t.Id);
            return new AdTaskResponse(
                t.Id,
                t.Status == AdTaskStatus.Open && !t.AcceptsReplies(today) ? AdTaskState.Expired : (AdTaskState)(int)t.Status,
                t.Title,
                t.Brief,
                t.Topic.ToCode(),
                t.Platform.ToCode(),
                t.Format.ToCode(),
                t.BloggersNeeded,
                chosen.GetValueOrDefault(t.Id),
                t.Budget is { } budget ? MoneyDto.From(budget) : null,
                t.KeepDays,
                t.PublishBy,
                t.CreatedAt.UtcDateTime,
                t.ClosedAt?.UtcDateTime,
                count?.All ?? 0,
                asCompany ? count?.Waiting ?? 0 : null,
                new AdTaskCompanyResponse(company.Id, company.Name, company.Industry, company.City, ProfileMapping.MediaUrl(company.LogoFileId), trust[company.Id]),
                mine is null ? null : ToResponse(mine, t.Currency, states, blogger: null));
        }).ToList();
    }

    private async Task<Dictionary<Guid, OrderStatus>> OrderStatesAsync(IEnumerable<TaskReply> replies, CancellationToken cancellationToken)
    {
        var orderIds = replies.Where(r => r.OrderId != null).Select(r => r.OrderId!.Value).ToList();
        return orderIds.Count == 0
            ? []
            : await db.Orders.AsNoTracking().Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Status, cancellationToken);
    }

    private static TaskReplyResponse ToResponse(TaskReply reply, string currency, Dictionary<Guid, OrderStatus> states, TaskReplyBloggerResponse? blogger) => new(
        reply.Id,
        (TaskReplyState)(int)reply.Status,
        reply.ChannelId,
        reply.Handle,
        MoneyDto.From(Money.Create(reply.PriceMinor, Currency.FromCode(currency).Value)),
        reply.PublishOn,
        reply.Message,
        reply.CreatedAt.UtcDateTime,
        reply.OrderId,
        reply.OrderId is { } orderId && states.TryGetValue(orderId, out var status) ? (OrderState)(int)status : null,
        blogger);
}

/// <summary>Общее для заданий и заказов: кто из выбранных в деле и что сообщить остальным.</summary>
internal static class TaskNotices
{
    /// <summary>Выбранные, чей заказ не сорвался: только они занимают место в «нужно N блогеров».</summary>
    public static IQueryable<TaskReply> ActiveChosen(this AppDbContext db) =>
        from reply in db.TaskReplies.AsNoTracking()
        where reply.Status == TaskReplyStatus.Chosen
        join order in db.Orders.AsNoTracking() on reply.OrderId equals order.Id
        where order.Status != OrderStatus.Declined && order.Status != OrderStatus.Cancelled
            && order.Status != OrderStatus.Expired && order.Status != OrderStatus.Refunded
        select reply;

    /// <summary>Задание закрылось: все, кто ждал ответа, получают «не выбрали». Сохраняет вызывающий.</summary>
    public static async Task DeclineWaitingAsync(
        AppDbContext db, Notifier notifier, AdTask task, Guid? exceptReplyId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var waiting = await db.TaskReplies
            .Where(r => r.TaskId == task.Id && r.Status == TaskReplyStatus.Sent && r.Id != exceptReplyId)
            .ToListAsync(cancellationToken);
        foreach (var reply in waiting)
        {
            if (reply.Decline(now).IsSuccess)
            {
                await StageNotChosenAsync(notifier, task, reply, cancellationToken);
            }
        }
    }

    public static Task StageNotChosenAsync(Notifier notifier, AdTask task, TaskReply reply, CancellationToken cancellationToken) => notifier.StageAsync(
        reply.BloggerUserId,
        NotificationCategory.Orders,
        "По вашему отклику решили не продолжать",
        $"Задание «{task.Title}». Другие открытые задания — в разделе «Задания».",
        $"tasks/{task.Id}",
        $"""
        Здравствуйте!

        По вашему отклику на задание «{task.Title}» компания решила не продолжать.
        Другие открытые задания: {notifier.Link("tasks")}
        """,
        null,
        cancellationToken);
}
