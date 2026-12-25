using PromoBirzha.Domain.Profiles;
using PromoBirzha.Domain.Tasks;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.UnitTests;

/// <summary>Правила задания и отклика без базы: сроки, места, кто что может менять.</summary>
public sealed class AdTaskDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 22);

    private static AdTask Task(int needed = 2) => AdTask.Create(
        new AdTaskDraft(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Открываем кафе", "Расскажите об открытии кафе в центре.", BloggerTopic.Food,
            Platform.Telegram, AdFormat.Post, needed, Money.Create(300_000_000, Currency.FromCode("UZS").Value), Currency.FromCode("UZS").Value, null, Today.AddDays(5)),
        Now);

    private static TaskReply Reply() =>
        TaskReply.Send(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new TaskReplyTerms(Guid.NewGuid(), "dilnoza", 50_000_000, Today.AddDays(2), null), Now);

    [Fact]
    public void Task_takes_replies_through_its_last_day_and_not_after()
    {
        var task = Task();
        Assert.True(task.AcceptsReplies(Today.AddDays(5)));
        Assert.False(task.AcceptsReplies(Today.AddDays(6)));
        Assert.True(task.Close(Now).IsSuccess);
        Assert.False(task.AcceptsReplies(Today));
        Assert.Equal(AdTaskErrors.NotOpen, task.Close(Now).Error);
    }

    [Fact]
    public void Task_fills_when_enough_bloggers_are_chosen()
    {
        var task = Task(needed: 2);
        Assert.True(task.NoteChosen(1, Today, Now).IsSuccess);
        Assert.Equal(AdTaskStatus.Open, task.Status);
        Assert.True(task.NoteChosen(2, Today, Now).IsSuccess);
        Assert.Equal(AdTaskStatus.Filled, task.Status);
        Assert.Equal(AdTaskErrors.NotOpen, task.NoteChosen(3, Today, Now).Error);
    }

    [Fact]
    public void Reply_changes_until_the_company_decides_and_can_come_back_after_withdrawal()
    {
        var reply = Reply();
        var terms = new TaskReplyTerms(Guid.NewGuid(), "dilnoza", 40_000_000, Today.AddDays(3), "Могу раньше");
        Assert.True(reply.Withdraw(Now).IsSuccess);
        Assert.Equal(AdTaskErrors.ReplyDecided, reply.Choose(Guid.NewGuid(), Now).Error);
        Assert.True(reply.Change(terms, Now).IsSuccess);
        Assert.Equal(TaskReplyStatus.Sent, reply.Status);
        Assert.Equal(40_000_000, reply.PriceMinor);

        Assert.True(reply.Choose(Guid.NewGuid(), Now).IsSuccess);
        Assert.NotNull(reply.OrderId);
        Assert.Equal(AdTaskErrors.ReplyDecided, reply.Change(terms, Now).Error);
        Assert.Equal(AdTaskErrors.ReplyDecided, reply.Withdraw(Now).Error);
        Assert.Equal(AdTaskErrors.ReplyDecided, reply.Decline(Now).Error);
    }
}
