using PromoBirzha.Domain.Users;
using PromoBirzha.Infrastructure.Identity;

namespace PromoBirzha.Api.Security;

public static class AuthorizationPolicies
{
    /// <summary>Админы и модераторы, вошедшие со вторым фактором (amr = mfa). Без 2FA — 403.</summary>
    public const string Staff = "staff";

    /// <summary>Только администратор со вторым фактором: журнал действий сотрудников.</summary>
    public const string Admin = "admin";

    /// <summary>Только блогер: свой профиль, площадки, прайс и календарь.</summary>
    public const string Blogger = "blogger";

    /// <summary>Только компания-заказчик.</summary>
    public const string Company = "company";

    /// <summary>Участник сделок: блогер или компания (баланс, заказы).</summary>
    public const string Member = "member";

    public static IServiceCollection AddAuthorizationPolicies(this IServiceCollection services)
    {
        services.AddAuthorizationBuilder()
            .AddPolicy(Staff, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(Roles.Admin, Roles.Moderator)
                .RequireClaim(AccessTokenIssuer.AuthMethodClaim, AuthMethods.MultiFactor))
            .AddPolicy(Admin, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(Roles.Admin)
                .RequireClaim(AccessTokenIssuer.AuthMethodClaim, AuthMethods.MultiFactor))
            .AddPolicy(Blogger, policy => policy.RequireAuthenticatedUser().RequireRole(Roles.Blogger))
            .AddPolicy(Company, policy => policy.RequireAuthenticatedUser().RequireRole(Roles.Company))
            .AddPolicy(Member, policy => policy.RequireAuthenticatedUser().RequireRole(Roles.Blogger, Roles.Company));

        return services;
    }
}
