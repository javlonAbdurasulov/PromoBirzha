using PromoBirzha.Domain.Abstractions;

namespace PromoBirzha.Domain.Profiles;

/// <summary>
/// «Реклам в день» на конкретный день для площадки и формата — вместо числа из прайса (<see cref="ChannelPrice.DailyLimit"/>).
/// Например, обычно 2 поста в день, а 31 декабря — только 1. Хранятся только дни, где число отличается от прайса.
/// День — <see cref="DateOnly"/> в часовом поясе платформы, как свободные даты.
/// </summary>
public sealed class DayLimit : Entity
{
    private DayLimit()
    {
    }

    internal DayLimit(Guid profileId, Guid channelId, AdFormat format, DateOnly day, int limit)
    {
        ProfileId = profileId;
        ChannelId = channelId;
        Format = format;
        Day = day;
        Limit = limit;
    }

    public Guid ProfileId { get; private set; }

    public Guid ChannelId { get; private set; }

    public AdFormat Format { get; private set; }

    public DateOnly Day { get; private set; }

    /// <summary>Сколько реклам этого формата блогер берёт в этот день, 1–<see cref="ChannelPrice.MaxDailyLimit"/>.</summary>
    public int Limit { get; private set; }
}
