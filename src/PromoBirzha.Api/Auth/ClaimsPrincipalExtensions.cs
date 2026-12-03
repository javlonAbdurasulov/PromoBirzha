using System.Security.Claims;
using PromoBirzha.Application.Auth;
using PromoBirzha.Infrastructure.Identity;

namespace PromoBirzha.Api.Auth;

public static class ClaimsPrincipalExtensions
{
    /// <summary>Вызывается только на эндпоинтах с RequireAuthorization: токен уже проверен.</summary>
    public static Guid GetUserId(this ClaimsPrincipal principal) =>
        Guid.Parse(principal.FindFirst(AccessTokenIssuer.SubjectClaim)?.Value
            ?? throw new InvalidOperationException("В токене нет sub."));

    public static Guid GetSessionId(this ClaimsPrincipal principal) =>
        Guid.Parse(principal.FindFirst(AccessTokenIssuer.SessionClaim)?.Value
            ?? throw new InvalidOperationException("В токене нет sid."));

    public static ClientInfo GetClientInfo(this HttpContext httpContext) => new(
        httpContext.Request.Headers.UserAgent.ToString(),
        httpContext.Connection.RemoteIpAddress?.ToString());
}
