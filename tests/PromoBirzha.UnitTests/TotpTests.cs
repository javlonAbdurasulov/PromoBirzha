using System.Text;
using PromoBirzha.Infrastructure.Identity;

namespace PromoBirzha.UnitTests;

public sealed class TotpTests
{
    // RFC 6238, приложение B: секрет "12345678901234567890", SHA1. Коды — последние 6 цифр 8-значных эталонов.
    private static readonly byte[] RfcSecret = Encoding.ASCII.GetBytes("12345678901234567890");

    [Theory]
    [InlineData(59L, "287082")]
    [InlineData(1111111109L, "081804")]
    [InlineData(1111111111L, "050471")]
    [InlineData(1234567890L, "005924")]
    [InlineData(2000000000L, "279037")]
    [InlineData(20000000000L, "353130")]
    public void Matches_rfc_6238_test_vectors(long unixSeconds, string expected)
    {
        var step = Totp.GetStep(DateTimeOffset.FromUnixTimeSeconds(unixSeconds));

        Assert.Equal(expected, Totp.Compute(RfcSecret, step));
    }

    [Fact]
    public void Accepts_neighbouring_step_for_clock_drift()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var previous = Totp.Compute(RfcSecret, Totp.GetStep(now) - 1);

        Assert.Equal(Totp.GetStep(now) - 1, Totp.Verify(RfcSecret, previous, now, lastAcceptedStep: null));
    }

    [Fact]
    public void Rejects_code_from_far_away_step()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var old = Totp.Compute(RfcSecret, Totp.GetStep(now) - 5);

        Assert.Null(Totp.Verify(RfcSecret, old, now, lastAcceptedStep: null));
    }

    [Fact]
    public void Same_code_cannot_be_used_twice()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var code = Totp.Compute(RfcSecret, Totp.GetStep(now));
        var accepted = Totp.Verify(RfcSecret, code, now, lastAcceptedStep: null);

        Assert.NotNull(accepted);
        Assert.Null(Totp.Verify(RfcSecret, code, now, lastAcceptedStep: accepted));
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12a456")]
    public void Malformed_codes_are_rejected(string code)
    {
        Assert.Null(Totp.Verify(RfcSecret, code, DateTimeOffset.UtcNow, lastAcceptedStep: null));
    }

    [Fact]
    public void Otpauth_uri_contains_issuer_account_and_secret()
    {
        var uri = Totp.BuildOtpauthUri("PromoBirzha", "user@example.com", "JBSWY3DPEHPK3PXP");

        Assert.Equal(
            "otpauth://totp/PromoBirzha%3Auser%40example.com?secret=JBSWY3DPEHPK3PXP&issuer=PromoBirzha&algorithm=SHA1&digits=6&period=30",
            uri);
    }
}
