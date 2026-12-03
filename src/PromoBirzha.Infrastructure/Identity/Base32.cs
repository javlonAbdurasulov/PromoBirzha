using System.Text;

namespace PromoBirzha.Infrastructure.Identity;

/// <summary>Base32 (RFC 4648) без выравнивания «=» — в таком виде секрет понимают приложения-аутентификаторы.</summary>
public static class Base32
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string Encode(ReadOnlySpan<byte> data)
    {
        var result = new StringBuilder(((data.Length * 8) + 4) / 5);
        var buffer = 0;
        var bits = 0;

        foreach (var value in data)
        {
            buffer = ((buffer << 8) | value) & 0xFFFF;
            bits += 8;
            while (bits >= 5)
            {
                result.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }

        if (bits > 0)
        {
            result.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        }

        return result.ToString();
    }

    public static byte[] Decode(string encoded)
    {
        var clean = encoded.Trim().TrimEnd('=').Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        var result = new List<byte>(clean.Length * 5 / 8);
        var buffer = 0;
        var bits = 0;

        foreach (var symbol in clean)
        {
            var index = Alphabet.IndexOf(symbol, StringComparison.Ordinal);
            if (index < 0)
            {
                throw new FormatException("Строка не в формате Base32.");
            }

            buffer = ((buffer << 5) | index) & 0xFFFF;
            bits += 5;
            if (bits >= 8)
            {
                result.Add((byte)((buffer >> (bits - 8)) & 0xFF));
                bits -= 8;
            }
        }

        return result.ToArray();
    }
}
