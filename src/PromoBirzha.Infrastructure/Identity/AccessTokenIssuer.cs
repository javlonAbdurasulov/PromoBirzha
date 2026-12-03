using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using PromoBirzha.Domain.Users;

namespace PromoBirzha.Infrastructure.Identity;

/// <summary>
/// Короткий access JWT (по умолчанию 10 минут), HS256. Внутри только идентификаторы и роль —
/// без почты и других персональных данных: токен читается кем угодно, у кого он оказался.
/// </summary>
public sealed class AccessTokenIssuer(IOptions<AuthOptions> options, TimeProvider time)
{
    public const string SubjectClaim = "sub";
    public const string SessionClaim = "sid";
    public const string RoleClaim = "role";
    public const string AuthMethodClaim = "amr";

    private readonly JsonWebTokenHandler _handler = new();

    public (string Token, int ExpiresInSeconds) Issue(User user, Session session)
    {
        var settings = options.Value;
        var now = time.GetUtcNow();

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = settings.Issuer,
            Audience = settings.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = (now + settings.AccessTokenLifetime).UtcDateTime,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(settings.GetSigningKeyBytes()),
                SecurityAlgorithms.HmacSha256),
            Claims = new Dictionary<string, object>
            {
                [SubjectClaim] = user.Id.ToString(),
                [SessionClaim] = session.Id.ToString(),
                [RoleClaim] = RoleName(user.Role),
                [AuthMethodClaim] = session.AuthMethod,
                ["jti"] = Guid.NewGuid().ToString(),
            },
        };

        return (_handler.CreateToken(descriptor), (int)settings.AccessTokenLifetime.TotalSeconds);
    }

    public static string RoleName(UserRole role) => role switch
    {
        UserRole.Blogger => Roles.Blogger,
        UserRole.Company => Roles.Company,
        UserRole.Moderator => Roles.Moderator,
        UserRole.Admin => Roles.Admin,
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, null),
    };
}

/// <summary>Значения claim <c>role</c>.</summary>
public static class Roles
{
    public const string Blogger = "blogger";
    public const string Company = "company";
    public const string Moderator = "moderator";
    public const string Admin = "admin";
}
