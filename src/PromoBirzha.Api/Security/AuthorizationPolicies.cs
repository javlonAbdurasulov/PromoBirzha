using PromoBirzha.Domain.Users;
using PromoBirzha.Infrastructure.Identity;

namespace PromoBirzha.Api.Security;

public static class AuthorizationPolicies
{
    /// <summary>Админы и модераторы, вошедшие со вторым фактором (amr = mfa). Без 2FA — 403.</summary>
    public const string Staff = "staff";

    public static IServiceCollection AddAuthorizationPolicies(this IServiceCollection services)
    {
        services.AddAuthorizationBuilder()
            .AddPolicy(Staff, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(Roles.Admin, Roles.Moderator)
                .RequireClaim(AccessTokenIssuer.AuthMethodClaim, AuthMethods.MultiFactor));

        return services;
    }
}
