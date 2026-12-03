using System.Text;
using PromoBirzha.Infrastructure.Identity;

namespace PromoBirzha.UnitTests;

public sealed class Base32Tests
{
    // RFC 4648, раздел 10, без выравнивания «=».
    [Theory]
    [InlineData("", "")]
    [InlineData("f", "MY")]
    [InlineData("fo", "MZXQ")]
    [InlineData("foo", "MZXW6")]
    [InlineData("foob", "MZXW6YQ")]
    [InlineData("fooba", "MZXW6YTB")]
    [InlineData("foobar", "MZXW6YTBOI")]
    public void Encodes_rfc_4648_vectors(string plain, string encoded)
    {
        Assert.Equal(encoded, Base32.Encode(Encoding.ASCII.GetBytes(plain)));
        Assert.Equal(plain, Encoding.ASCII.GetString(Base32.Decode(encoded)));
    }

    [Fact]
    public void Decodes_padded_lowercase_input_with_spaces()
    {
        Assert.Equal("foobar", Encoding.ASCII.GetString(Base32.Decode("mzxw 6ytb oi======")));
    }

    [Fact]
    public void Round_trips_a_totp_secret()
    {
        var secret = Enumerable.Range(0, Totp.SecretBytes).Select(i => (byte)(i * 37)).ToArray();

        Assert.Equal(secret, Base32.Decode(Base32.Encode(secret)));
    }
}
