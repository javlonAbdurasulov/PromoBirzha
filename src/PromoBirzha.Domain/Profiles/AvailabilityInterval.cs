using PromoBirzha.Domain.Abstractions;

namespace PromoBirzha.Domain.Profiles;

/// <summary>
/// Период свободных дат, обе границы включительно. Даты — <see cref="DateOnly"/> в часовом поясе блогера:
/// «свободен 9 декабря» значит 9 декабря у него, где бы ни был заказчик.
/// </summary>
public sealed class AvailabilityInterval : Entity
{
    private AvailabilityInterval()
    {
    }

    internal AvailabilityInterval(Guid profileId, DateOnly from, DateOnly to)
    {
        ProfileId = profileId;
        From = from;
        To = to;
    }

    public Guid ProfileId { get; private set; }

    public DateOnly From { get; private set; }

    public DateOnly To { get; private set; }
}
