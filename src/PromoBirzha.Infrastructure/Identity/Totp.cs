using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace PromoBirzha.Infrastructure.Identity;

/// <summary>
/// TOTP по RFC 6238: HMAC-SHA1, 6 цифр, шаг 30 секунд — то, что поддерживают Google Authenticator,
/// Microsoft Authenticator, 2FAS и другие. Принимаем соседние шаги (±30 с) на расхождение часов.
/// </summary>
public static class Totp
{
    public const int Digits = 6;
    public const int StepSeconds = 30;
    public const int SecretBytes = 20;

    public static long GetStep(DateTimeOffset time) => time.ToUnixTimeSeconds() / StepSeconds;

    public static string Compute(byte[] secret, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);

        var hash = HMACSHA1.HashData(secret, counter);
        var offset = hash[^1] & 0x0F;
        var binary = ((hash[offset] & 0x7F) << 24)
            | (hash[offset + 1] << 16)
            | (hash[offset + 2] << 8)
            | hash[offset + 3];

        return (binary % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Возвращает принятый шаг или <c>null</c>. Шаги не новее <paramref name="lastAcceptedStep"/>
    /// отклоняются: подсмотренный код нельзя ввести второй раз.
    /// </summary>
    public static long? Verify(byte[] secret, string code, DateTimeOffset now, long? lastAcceptedStep)
    {
        if (code.Length != Digits || !code.All(char.IsAsciiDigit))
        {
            return null;
        }

        var expected = Encoding.ASCII.GetBytes(code);
        var current = GetStep(now);

        for (var step = current - 1; step <= current + 1; step++)
        {
            if (lastAcceptedStep is { } last && step <= last)
            {
                continue;
            }

            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Compute(secret, step)), expected))
            {
                return step;
            }
        }

        return null;
    }

    public static string BuildOtpauthUri(string issuer, string accountName, string base32Secret)
    {
        var label = Uri.EscapeDataString($"{issuer}:{accountName}");
        return $"otpauth://totp/{label}?secret={base32Secret}&issuer={Uri.EscapeDataString(issuer)}"
            + $"&algorithm=SHA1&digits={Digits}&period={StepSeconds}";
    }
}
