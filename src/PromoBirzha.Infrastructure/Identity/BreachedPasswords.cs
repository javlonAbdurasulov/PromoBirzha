using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;

namespace PromoBirzha.Infrastructure.Identity;

/// <summary>Есть ли пароль в базах утёкших паролей. null — проверить не удалось (сервис недоступен).</summary>
public interface IBreachedPasswords
{
    Task<bool?> IsBreachedAsync(string password, CancellationToken cancellationToken);
}

/// <summary>
/// Have I Been Pwned, Pwned Passwords API с k-анонимностью: наружу уходят только первые 5 символов SHA-1,
/// сам пароль и его полный хэш не покидают сервер. Ответ дополняется ложными строками (Add-Padding),
/// чтобы по размеру ответа нельзя было угадать префикс. Сервис не ответил — регистрацию не блокируем.
/// </summary>
internal sealed partial class PwnedPasswords(HttpClient http, ILogger<PwnedPasswords> logger) : IBreachedPasswords
{
    public const string BaseUrl = "https://api.pwnedpasswords.com/";

    public async Task<bool?> IsBreachedAsync(string password, CancellationToken cancellationToken)
    {
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(password)));
        var (prefix, suffix) = (hash[..5], hash[5..]);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"range/{prefix}");
            request.Headers.TryAddWithoutValidation("Add-Padding", "true");
            using var response = await http.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            return Contains(await response.Content.ReadAsStringAsync(cancellationToken), suffix);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            LogUnavailable(logger, exception);
            return null;
        }
    }

    /// <summary>Строки ответа: «SUFFIX:COUNT». Строки-заполнители приходят с COUNT = 0.</summary>
    internal static bool Contains(string body, string suffix)
    {
        foreach (var line in body.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon == suffix.Length
                && string.Compare(line, 0, suffix, 0, suffix.Length, StringComparison.OrdinalIgnoreCase) == 0
                && long.TryParse(line.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var count))
            {
                return count > 0;
            }
        }

        return false;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Проверка пароля по базе утечек недоступна — пароль принят без неё.")]
    private static partial void LogUnavailable(ILogger logger, Exception exception);
}

/// <summary>Проверка выключена настройкой (Auth:CheckBreachedPasswords=false) — например, без доступа в интернет.</summary>
internal sealed class NoBreachCheck : IBreachedPasswords
{
    public Task<bool?> IsBreachedAsync(string password, CancellationToken cancellationToken) => Task.FromResult<bool?>(null);
}
