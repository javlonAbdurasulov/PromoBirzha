using System.Security.Cryptography;

namespace PromoBirzha.Infrastructure.Identity;

/// <summary>Коды восстановления на случай потери телефона: 10 штук вида <c>k7m2p-x9q4t</c>, каждый одноразовый.</summary>
public static class RecoveryCodes
{
    public const int Count = 10;

    // Без 0/o, 1/l/i — чтобы код нельзя было неверно переписать с бумаги.
    private const string Alphabet = "abcdefghjkmnpqrstuvwxyz23456789";

    public static IReadOnlyList<string> Generate()
    {
        var codes = new string[Count];
        for (var i = 0; i < Count; i++)
        {
            var raw = RandomNumberGenerator.GetString(Alphabet, 10);
            codes[i] = $"{raw[..5]}-{raw[5..]}";
        }

        return codes;
    }

    public static string Normalize(string code) =>
        code.Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Trim()
            .ToLowerInvariant();

    public static string Hash(string code) => SecureTokens.Hash(Normalize(code));
}
