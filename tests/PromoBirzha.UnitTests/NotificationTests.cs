using System.Text;
using PromoBirzha.Domain.Audit;
using PromoBirzha.Domain.Notifications;
using PromoBirzha.Infrastructure.Messaging;

namespace PromoBirzha.UnitTests;

public sealed class NotificationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Defaults_send_everything_except_chat_letters()
    {
        var settings = NotificationSettings.Default(Guid.NewGuid());

        Assert.True(settings.ByEmail(NotificationCategory.Orders));
        Assert.False(settings.ByEmail(NotificationCategory.Messages));
        Assert.True(settings.ByEmail(NotificationCategory.Money));
        Assert.All(Enum.GetValues<NotificationCategory>(), c => Assert.True(settings.ByTelegram(c)));
    }

    [Fact]
    public void Each_category_is_switched_on_its_own()
    {
        var settings = NotificationSettings.Default(Guid.NewGuid());
        settings.Change(emailOrders: false, emailMessages: true, emailMoney: true, telegramOrders: true, telegramMessages: false, telegramMoney: false);

        Assert.False(settings.ByEmail(NotificationCategory.Orders));
        Assert.True(settings.ByEmail(NotificationCategory.Messages));
        Assert.True(settings.ByTelegram(NotificationCategory.Orders));
        Assert.False(settings.ByTelegram(NotificationCategory.Messages));
        Assert.False(settings.ByTelegram(NotificationCategory.Money));
    }

    [Fact]
    public void Long_texts_are_cut_with_an_ellipsis_and_reading_keeps_the_first_time()
    {
        var notification = Notification.Create(Guid.NewGuid(), Guid.NewGuid(), NotificationCategory.Messages, new string('з', 300), new string('т', 900), "orders/1", null, Now);

        Assert.Equal(Notification.TitleMaxLength, notification.Title.Length);
        Assert.EndsWith("…", notification.Title, StringComparison.Ordinal);
        Assert.Equal(Notification.TextMaxLength, notification.Text.Length);

        notification.MarkRead(Now);
        notification.MarkRead(Now.AddHours(1));
        Assert.Equal(Now, notification.ReadAt);
    }

    [Fact]
    public void Audit_actions_are_known_and_details_are_bounded()
    {
        var entry = AuditEntry.Record(Guid.NewGuid(), "admin", AuditActions.PayoutPaid, "payout", Guid.NewGuid(), new string('д', 5000), "203.0.113.7", Now);

        Assert.Contains(AuditActions.PayoutPaid, AuditActions.All);
        Assert.Equal(AuditEntry.DetailsMaxLength, entry.Details!.Length);
    }

    [Fact]
    public void Failed_attempts_count_only_rejections_in_this_queue()
    {
        static Dictionary<string, object?> Death(string queue, string reason, long count) => new()
        {
            ["queue"] = Encoding.UTF8.GetBytes(queue),
            ["reason"] = Encoding.UTF8.GetBytes(reason),
            ["count"] = count,
        };

        var headers = new Dictionary<string, object?>
        {
            ["x-death"] = new List<object?>
            {
                Death(Topology.EmailQueue, "rejected", 2),
                Death(Topology.EmailQueue + ".retry", "expired", 2),
                Death(Topology.InAppQueue, "rejected", 5),
            },
        };

        Assert.Equal(2, Topology.FailedAttempts(headers, Topology.EmailQueue));
        Assert.Equal(5, Topology.FailedAttempts(headers, Topology.InAppQueue));
        Assert.Equal(0, Topology.FailedAttempts(headers, Topology.TelegramQueue));
        Assert.Equal(0, Topology.FailedAttempts(null, Topology.EmailQueue));
    }
}
