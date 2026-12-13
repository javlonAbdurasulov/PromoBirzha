using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PromoBirzha.Application.Stats;

namespace PromoBirzha.Infrastructure.Stats;

/// <summary>Пересчитанное раз в час: подборки главной и у кого из блогеров публичные значки.</summary>
internal sealed record StatsSnapshot(
    DateTimeOffset CalculatedAt,
    HomeStatsResponse Home,
    IReadOnlySet<Guid> Reliable,
    IReadOnlySet<Guid> FastResponders)
{
    public IReadOnlyList<BadgeCode> PublicBadges(Guid profileId)
    {
        var badges = new List<BadgeCode>(2);
        if (Reliable.Contains(profileId))
        {
            badges.Add(BadgeCode.Reliable);
        }

        if (FastResponders.Contains(profileId))
        {
            badges.Add(BadgeCode.FastResponder);
        }

        return badges;
    }
}

/// <summary>
/// Снимок в памяти процесса. Считает фоновая задача (<see cref="StatsWorker"/>); если снимка ещё нет
/// или он устарел — считает первый запрос, остальные ждут его, а не считают параллельно.
/// С фоновой задачей устаревшим считается снимок старше двух сроков: обычно его успевают обновить в фоне.
/// </summary>
internal sealed class StatsSnapshotStore(IServiceScopeFactory scopes, IOptions<StatsOptions> options, TimeProvider time) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private StatsSnapshot? _current;

    public async Task<StatsSnapshot> GetAsync(CancellationToken cancellationToken)
    {
        if (_current is { } ready && IsFresh(ready))
        {
            return ready;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_current is { } fresh && IsFresh(fresh))
            {
                return fresh;
            }

            return _current = await CalculateAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            _current = await CalculateAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();

    private bool IsFresh(StatsSnapshot snapshot)
    {
        var minutes = options.Value.RefreshMinutes * (options.Value.BackgroundRefresh ? 2 : 1);
        return minutes > 0 && time.GetUtcNow() - snapshot.CalculatedAt < TimeSpan.FromMinutes(minutes);
    }

    private async Task<StatsSnapshot> CalculateAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<StatsCalculator>().CalculateAsync(cancellationToken);
    }
}
