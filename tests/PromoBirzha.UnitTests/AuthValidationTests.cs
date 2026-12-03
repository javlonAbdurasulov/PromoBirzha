using PromoBirzha.Application.Auth;
using PromoBirzha.Application.Common;
using PromoBirzha.Infrastructure.Identity;

namespace PromoBirzha.UnitTests;

public sealed class AuthValidationTests
{
    [Theory]
    [InlineData("  User@Example.COM ", "user@example.com")]
    [InlineData(null, "")]
    public void Email_is_trimmed_and_lowercased(string? input, string expected)
    {
        Assert.Equal(expected, AuthValidation.NormalizeEmail(input));
    }

    [Theory]
    [InlineData("user@example.com", true)]
    [InlineData("first.last+tag@sub.example.uz", true)]
    [InlineData("user@localhost", false)]
    [InlineData("user@@example.com", false)]
    [InlineData("@example.com", false)]
    [InlineData("user example@example.com", false)]
    [InlineData("", false)]
    public void Email_format(string email, bool valid)
    {
        Assert.Equal(valid, AuthValidation.IsValidEmail(email));
    }

    [Theory]
    [InlineData("short", false)]
    [InlineData("          ", false)]
    [InlineData("user@example.com", false)]
    [InlineData("long-enough-pass", true)]
    public void Password_rules(string password, bool valid)
    {
        var errors = new FieldErrors();

        AuthValidation.ValidateNewPassword(errors, "password", password, "user@example.com");

        Assert.Equal(valid, !errors.HasErrors);
    }

    [Fact]
    public void Too_long_password_is_rejected()
    {
        var errors = new FieldErrors();

        AuthValidation.ValidateNewPassword(errors, "password", new string('x', AuthValidation.PasswordMaxLength + 1), null);

        Assert.True(errors.HasErrors);
    }

    [Fact]
    public void Field_errors_are_keyed_by_field_name()
    {
        var errors = new FieldErrors();
        errors.Add("email", "a");
        errors.Add("email", "b");

        var error = errors.ToError();

        Assert.Equal(FieldErrors.ValidationCode, error.Code);
        Assert.NotNull(error.FieldErrors);
        Assert.Equal(new[] { "a", "b" }, error.FieldErrors["email"]);
    }

    [Fact]
    public void Secure_tokens_are_random_and_hashed_to_hex()
    {
        var first = SecureTokens.Create();
        var second = SecureTokens.Create();

        Assert.NotEqual(first, second);
        Assert.Equal(43, first.Length);
        Assert.Matches("^[0-9a-f]{64}$", SecureTokens.Hash(first));
        Assert.Equal(SecureTokens.Hash(first), SecureTokens.Hash(first));
    }

    [Fact]
    public void Recovery_codes_are_unique_and_normalized_before_hashing()
    {
        var codes = RecoveryCodes.Generate();

        Assert.Equal(RecoveryCodes.Count, codes.Distinct().Count());
        Assert.All(codes, code => Assert.Matches("^[a-z2-9]{5}-[a-z2-9]{5}$", code));
        Assert.Equal(RecoveryCodes.Hash(codes[0]), RecoveryCodes.Hash(" " + codes[0].ToUpperInvariant().Replace("-", " ", StringComparison.Ordinal)));
    }

    [Fact]
    public void Access_token_role_names_are_stable()
    {
        Assert.Equal("admin", AccessTokenIssuer.RoleName(PromoBirzha.Domain.Users.UserRole.Admin));
        Assert.Equal("blogger", AccessTokenIssuer.RoleName(PromoBirzha.Domain.Users.UserRole.Blogger));
    }
}
