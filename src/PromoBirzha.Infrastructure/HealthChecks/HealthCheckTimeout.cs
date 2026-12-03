namespace PromoBirzha.Infrastructure.HealthChecks;

internal static class HealthCheckTimeout
{
    public static readonly TimeSpan Value = TimeSpan.FromSeconds(5);

    public static CancellationTokenSource Create(CancellationToken cancellationToken)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        source.CancelAfter(Value);
        return source;
    }
}
