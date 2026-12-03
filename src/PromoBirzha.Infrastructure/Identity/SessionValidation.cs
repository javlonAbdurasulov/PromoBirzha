using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PromoBirzha.Infrastructure.Persistence;

namespace PromoBirzha.Infrastructure.Identity;

/// <summary>
/// Подпись JWT проверяет, что токен выдали мы. Эта проверка — что сессия ещё жива:
/// после «выйти со всех», смены пароля или отзыва устройства access-токен перестаёт работать сразу,
/// а не через 10 минут. Один запрос по первичному ключу.
/// </summary>
internal static class SessionValidation
{
    public static async Task OnTokenValidatedAsync(TokenValidatedContext context)
    {
        var sessionClaim = context.Principal?.FindFirst(AccessTokenIssuer.SessionClaim)?.Value;
        if (!Guid.TryParse(sessionClaim, out var sessionId))
        {
            context.Fail("В токене нет идентификатора сессии.");
            return;
        }

        var services = context.HttpContext.RequestServices;
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        var db = services.GetRequiredService<AppDbContext>();

        var active = await db.Sessions
            .AsNoTracking()
            .AnyAsync(s => s.Id == sessionId && s.RevokedAt == null && s.ExpiresAt > now, context.HttpContext.RequestAborted);

        if (!active)
        {
            context.Fail("Сессия отозвана или истекла.");
        }
    }
}
