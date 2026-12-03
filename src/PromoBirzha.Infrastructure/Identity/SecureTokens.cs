using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace PromoBirzha.Infrastructure.Identity;

/// <summary>Случайные токены для ссылок и refresh: 256 бит энтропии, в базу — только SHA-256.</summary>
public static class SecureTokens
{
    public static string Create() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    /// <summary>
    /// Для токенов с 256 битами энтропии соль и медленный хэш не нужны: перебор невозможен,
    /// а быстрый хэш позволяет искать токен по индексу.
    /// </summary>
    public static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
