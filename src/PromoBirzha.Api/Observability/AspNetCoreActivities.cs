using System.Diagnostics;

namespace PromoBirzha.Api.Observability;

/// <summary>
/// Гарантирует, что ASP.NET Core создаёт Activity на каждый запрос.
/// Без слушателя Activity может не появиться, и тогда traceId в ответе не совпадёт с логами.
/// В фазе 7 эту роль возьмёт OpenTelemetry.
/// </summary>
internal static class AspNetCoreActivities
{
    private static readonly object Sync = new();
    private static ActivityListener? _listener;

    public static void EnsureCreated()
    {
        lock (Sync)
        {
            if (_listener is not null)
            {
                return;
            }

            _listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == "Microsoft.AspNetCore",
                Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            };
            ActivitySource.AddActivityListener(_listener);
        }
    }
}
