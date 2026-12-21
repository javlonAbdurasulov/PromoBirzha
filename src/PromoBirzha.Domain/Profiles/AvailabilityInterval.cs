using PromoBirzha.Domain.Abstractions;

namespace PromoBirzha.Domain.Profiles;

/// <summary>
/// Период свободных дат площадки, обе границы включительно. Даты — <see cref="DateOnly"/> в часовом поясе платформы:
/// «свободен 9 декабря» значит 9 декабря по Ташкенту, где бы ни был заказчик. С ADR 0033 даты у каждой площадки свои:
/// в Instagram блогер может быть свободен, а в Telegram — нет.
/// </summary>
public sealed class AvailabilityInterval : Entity
{
    private AvailabilityInterval()
    {
    }

    internal AvailabilityInterval(Guid profileId, Guid channelId, DateOnly from, DateOnly to)
    {
        ProfileId = profileId;
        ChannelId = channelId;
        From = from;
        To = to;
    }

    public Guid ProfileId { get; private set; }

    /// <summary>Площадка (аккаунт) блогера, к которой относятся даты.</summary>
    public Guid ChannelId { get; private set; }

    public DateOnly From { get; private set; }

    public DateOnly To { get; private set; }
}
