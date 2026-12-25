using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using PromoBirzha.Infrastructure.Identity;

namespace PromoBirzha.UnitTests;

/// <summary>Что принимаем в ID-токене Google (ADR 0042).</summary>
public sealed class GoogleIdTokenTests
{
    private const string Client = "client.apps.googleusercontent.com";
    private const string Nonce = "nonce-of-this-sign-in";
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 9, 0, 0, TimeSpan.Zero);

    private static string Token(Action<Dictionary<string, object?>>? change = null)
    {
        var claims = new Dictionary<string, object?>
        {
            ["iss"] = "https://accounts.google.com",
            ["aud"] = Client,
            ["sub"] = "1234567890",
            ["email"] = "Aziz@Gmail.com",
            ["email_verified"] = true,
            ["nonce"] = Nonce,
            ["exp"] = Now.AddHours(1).ToUnixTimeSeconds(),
        };
        change?.Invoke(claims);
        return $"header.{WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(claims)))}.signature";
    }

    private static GoogleIdentity? Read(Action<Dictionary<string, object?>>? change = null) => GoogleIdToken.Read(Token(change), Client, Nonce, Now);

    [Fact]
    public void Reads_the_person_and_normalizes_the_email() =>
        Assert.Equal(new GoogleIdentity("1234567890", "aziz@gmail.com", true), Read());

    [Theory]
    [InlineData("iss", "https://evil.example")]
    [InlineData("aud", "other-client")]
    [InlineData("nonce", "nonce-of-another-sign-in")]
    [InlineData("exp", 1)]
    [InlineData("sub", "")]
    [InlineData("email", "not-an-email")]
    public void Wrong_claims_are_refused(string claim, object value) => Assert.Null(Read(c => c[claim] = value));

    [Theory]
    [InlineData("aziz@mail.ru", null, true, false)]
    [InlineData("aziz@kofelab.uz", "kofelab.uz", true, true)]
    [InlineData("aziz@kofelab.uz", "kofelab.uz", false, false)]
    [InlineData("aziz@gmail.com.evil.uz", null, true, false)]
    public void Google_answers_only_for_its_own_mail(string email, string? domain, bool verified, bool owns) =>
        Assert.Equal(owns, Read(c =>
        {
            c["email"] = email;
            c["email_verified"] = verified;
            if (domain is not null)
            {
                c["hd"] = domain;
            }
        })!.OwnsEmail);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a.b.c")]
    [InlineData("a.b")]
    public void Garbage_is_refused(string? token) => Assert.Null(GoogleIdToken.Read(token, Client, Nonce, Now));
}
