using Microsoft.AspNetCore.RateLimiting;
using PromoBirzha.Api.Http;
using PromoBirzha.Api.Security;
using PromoBirzha.Application.Auth;

namespace PromoBirzha.Api.Auth;

/// <summary>
/// Вход и учётная запись. Все ошибки — ProblemDetails с <c>code</c>. Лимиты запросов — в AuthRateLimiting.
/// </summary>
public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Auth");

        auth.MapPost("/register", async (RegisterRequest request, HttpContext http, IAuthService service, CancellationToken ct) =>
                (await service.RegisterAsync(request, http.GetClientInfo(), ct)).ToAccepted())
            .WithName("Register")
            .WithSummary("Регистрация. Ответ одинаковый, занята почта или нет; ссылка для подтверждения уходит письмом.")
            .RequireRateLimiting(AuthRateLimiting.Register)
            .Produces(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        auth.MapPost("/confirm-email", async (TokenRequest request, IAuthService service, CancellationToken ct) =>
                (await service.ConfirmEmailAsync(request, ct)).ToNoContent())
            .WithName("ConfirmEmail")
            .RequireRateLimiting(AuthRateLimiting.Tokens)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        auth.MapPost("/resend-confirmation", async (EmailRequest request, IAuthService service, CancellationToken ct) =>
                (await service.ResendConfirmationAsync(request, ct)).ToAccepted())
            .WithName("ResendConfirmation")
            .RequireRateLimiting(AuthRateLimiting.Email)
            .Produces(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        auth.MapPost("/login", async (LoginRequest request, HttpContext http, IAuthService service, CancellationToken ct) =>
                WithRefreshCookie(http, await service.LoginAsync(request, http.GetClientInfo(), ct)))
            .WithName("Login")
            .WithSummary("Вход по почте и паролю. При включённой 2FA вернёт challengeToken для второго шага.")
            .RequireRateLimiting(AuthRateLimiting.Login)
            .Produces<LoginResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        auth.MapPost("/login/2fa", async (LoginTwoFactorRequest request, HttpContext http, IAuthService service, CancellationToken ct) =>
                WithRefreshCookie(http, await service.LoginWithSecondFactorAsync(request, http.GetClientInfo(), ct)))
            .WithName("LoginTwoFactor")
            .WithSummary("Второй шаг входа: код из приложения-аутентификатора или код восстановления.")
            .RequireRateLimiting(AuthRateLimiting.TwoFactor)
            .Produces<LoginResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        auth.MapGet("/providers", (IAuthService service) => Results.Ok(service.GetProviders()))
            .WithName("GetAuthProviders")
            .WithSummary("Какие способы входа включены, кроме почты и пароля.")
            .Produces<AuthProvidersResponse>();

        auth.MapPost("/google/start", (StartGoogleRequest request, HttpContext http, IAuthService service) =>
            {
                var result = service.StartGoogle(request);
                if (result.IsFailure)
                {
                    return ProblemResult.From(result.Error);
                }

                GoogleStateCookie.Write(http.Response, result.Value.State);
                return Results.Ok(new StartGoogleResponse(result.Value.Url));
            })
            .WithName("StartGoogle")
            .WithSummary("Начать вход через Google: фронт переходит по адресу из ответа. Требует заголовок X-CSRF-Protection.")
            .RequireCsrfHeader()
            .RequireRateLimiting(AuthRateLimiting.Login)
            .Produces<StartGoogleResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        // Сюда человека возвращает Google, поэтому ответ — всегда переход на страницу сайта, а не JSON.
        auth.MapGet("/google/callback", async (string? state, string? code, string? error, HttpContext http, IAuthService service, CancellationToken ct) =>
            {
                var outcome = await service.FinishGoogleAsync(GoogleStateCookie.Read(http.Request), state, code, error, http.GetClientInfo(), ct);
                GoogleStateCookie.Clear(http.Response);
                if (outcome.Login?.RefreshToken is { } grant)
                {
                    RefreshCookie.Write(http.Response, grant.Token, grant.ExpiresAt);
                }

                http.Response.Headers.CacheControl = "no-store";
                return Results.LocalRedirect(GoogleLanding.For(outcome));
            })
            .RequireRateLimiting(AuthRateLimiting.Login)
            .ExcludeFromDescription();

        auth.MapPost("/refresh", async (HttpContext http, IAuthService service, CancellationToken ct) =>
            {
                var result = await service.RefreshAsync(RefreshCookie.Read(http.Request), ct);
                if (result.IsFailure)
                {
                    RefreshCookie.Clear(http.Response);
                    return ProblemResult.From(result.Error);
                }

                if (result.Value.RefreshToken is { } grant)
                {
                    RefreshCookie.Write(http.Response, grant.Token, grant.ExpiresAt);
                }

                return Results.Ok(result.Value.Response);
            })
            .WithName("RefreshSession")
            .WithSummary("Новый access-токен по refresh-cookie. Требует заголовок X-CSRF-Protection.")
            .RequireCsrfHeader()
            .RequireRateLimiting(AuthRateLimiting.Refresh)
            .Produces<AuthSessionResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        auth.MapPost("/logout", async (HttpContext http, IAuthService service, CancellationToken ct) =>
            {
                await service.LogoutAsync(RefreshCookie.Read(http.Request), ct);
                RefreshCookie.Clear(http.Response);
                return Results.NoContent();
            })
            .WithName("Logout")
            .WithSummary("Выход с этого устройства. Требует заголовок X-CSRF-Protection.")
            .RequireCsrfHeader()
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        auth.MapPost("/forgot-password", async (EmailRequest request, IAuthService service, CancellationToken ct) =>
                (await service.ForgotPasswordAsync(request, ct)).ToAccepted())
            .WithName("ForgotPassword")
            .WithSummary("Письмо со ссылкой для нового пароля. Ответ одинаковый, есть такая почта или нет.")
            .RequireRateLimiting(AuthRateLimiting.Email)
            .Produces(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        auth.MapPost("/reset-password", async (ResetPasswordRequest request, IAuthService service, CancellationToken ct) =>
                (await service.ResetPasswordAsync(request, ct)).ToNoContent())
            .WithName("ResetPassword")
            .WithSummary("Новый пароль по ссылке из письма. Все сессии завершаются.")
            .RequireRateLimiting(AuthRateLimiting.Tokens)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        auth.MapPost("/confirm-email-change", async (TokenRequest request, IAuthService service, CancellationToken ct) =>
                (await service.ConfirmEmailChangeAsync(request, ct)).ToNoContent())
            .WithName("ConfirmEmailChange")
            .WithSummary("Подтверждение новой почты по ссылке из письма. Все сессии завершаются.")
            .RequireRateLimiting(AuthRateLimiting.Tokens)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        // Дальше — только с access-токеном.
        var account = app.MapGroup("/api/auth").WithTags("Auth").RequireAuthorization();

        account.MapPost("/change-password", async (ChangePasswordRequest request, HttpContext http, IAuthService service, CancellationToken ct) =>
                (await service.ChangePasswordAsync(http.User.GetUserId(), http.User.GetSessionId(), request, ct)).ToNoContent())
            .WithName("ChangePassword")
            .WithSummary("Смена пароля с подтверждением текущим. Остальные устройства выходят.")
            .RequireRateLimiting(AuthRateLimiting.TwoFactor)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        account.MapPost("/change-email", async (ChangeEmailRequest request, HttpContext http, IAuthService service, CancellationToken ct) =>
                (await service.ChangeEmailAsync(http.User.GetUserId(), request, ct)).ToAccepted())
            .WithName("ChangeEmail")
            .WithSummary("Смена почты с подтверждением паролем. Ссылка уходит на новый адрес, почта меняется после перехода по ней.")
            .RequireRateLimiting(AuthRateLimiting.TwoFactor)
            .Produces(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        account.MapGet("/sessions", async (HttpContext http, IAuthService service, CancellationToken ct) =>
                Results.Ok(await service.GetSessionsAsync(http.User.GetUserId(), http.User.GetSessionId(), ct)))
            .WithName("GetSessions")
            .WithSummary("Устройства, с которых выполнен вход.")
            .Produces<IReadOnlyList<SessionResponse>>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        account.MapDelete("/sessions/{sessionId:guid}", async (Guid sessionId, HttpContext http, IAuthService service, CancellationToken ct) =>
                (await service.RevokeSessionAsync(http.User.GetUserId(), sessionId, ct)).ToNoContent())
            .WithName("RevokeSession")
            .WithSummary("Выйти на выбранном устройстве.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        account.MapPost("/logout-all", async (HttpContext http, IAuthService service, CancellationToken ct) =>
            {
                await service.RevokeAllSessionsAsync(http.User.GetUserId(), ct);
                RefreshCookie.Clear(http.Response);
                return Results.NoContent();
            })
            .WithName("LogoutAll")
            .WithSummary("Выйти на всех устройствах, включая это.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        account.MapPost("/2fa/setup", async (PasswordRequest request, HttpContext http, IAuthService service, CancellationToken ct) =>
                (await service.BeginTwoFactorSetupAsync(http.User.GetUserId(), request, ct)).ToOk())
            .WithName("BeginTwoFactorSetup")
            .WithSummary("Секрет для приложения-аутентификатора. Требует пароль.")
            .RequireRateLimiting(AuthRateLimiting.TwoFactor)
            .Produces<TwoFactorSetupResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        account.MapPost("/2fa/enable", async (TwoFactorCodeRequest request, HttpContext http, IAuthService service, CancellationToken ct) =>
                (await service.EnableTwoFactorAsync(http.User.GetUserId(), request, ct)).ToOk())
            .WithName("EnableTwoFactor")
            .WithSummary("Включить 2FA кодом из приложения. Возвращает коды восстановления — показываются один раз.")
            .RequireRateLimiting(AuthRateLimiting.TwoFactor)
            .Produces<TwoFactorEnabledResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        account.MapPost("/2fa/disable", async (DisableTwoFactorRequest request, HttpContext http, IAuthService service, CancellationToken ct) =>
                (await service.DisableTwoFactorAsync(http.User.GetUserId(), request, ct)).ToNoContent())
            .WithName("DisableTwoFactor")
            .WithSummary("Отключить 2FA. Требует пароль и код. Админам и модераторам недоступно.")
            .RequireRateLimiting(AuthRateLimiting.TwoFactor)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        app.MapGet("/api/me", async (HttpContext http, IAuthService service, CancellationToken ct) =>
                (await service.GetMeAsync(http.User.GetUserId(), ct)).ToOk())
            .WithTags("Account")
            .WithName("GetMe")
            .RequireAuthorization()
            .Produces<MeResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        var me = app.MapGroup("/api/me").WithTags("Account").RequireAuthorization();

        me.MapGet("/legal", async (HttpContext http, IAuthService service, CancellationToken ct) =>
                (await service.GetLegalStatusAsync(http.User.GetUserId(), ct)).ToOk())
            .WithName("GetMyLegalStatus")
            .WithSummary("Какие редакции оферты и политики приняты. UpdateRequired — вышли новые, их нужно принять.")
            .Produces<LegalStatusResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        me.MapPost("/legal", async (AcceptLegalRequest request, HttpContext http, IAuthService service, CancellationToken ct) =>
                (await service.AcceptLegalAsync(http.User.GetUserId(), request, http.GetClientInfo(), ct)).ToOk())
            .WithName("AcceptLegal")
            .WithSummary("Принять действующие редакции оферты и политики. Согласие пишется в журнал с датой и адресом.")
            .Produces<LegalStatusResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        me.MapGet("/export", async (HttpContext http, IAuthService service, CancellationToken ct) =>
            {
                var export = await service.ExportAsync(http.User.GetUserId(), ct);
                return export.IsSuccess
                    ? Results.File(export.Value.Content, "application/json", export.Value.FileName)
                    : ProblemResult.From(export.Error);
            })
            .WithName("ExportMyData")
            .WithSummary("Все данные аккаунта одним JSON-файлом: профиль, согласия, сессии, заказы, сообщения, отзывы, деньги, файлы.")
            .RequireRateLimiting(AuthRateLimiting.Email)
            .Produces(StatusCodes.Status200OK, contentType: "application/json")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        me.MapPost("/delete", async (DeleteAccountRequest request, HttpContext http, IAuthService service, CancellationToken ct) =>
            {
                var result = await service.DeleteAccountAsync(http.User.GetUserId(), request, ct);
                if (result.IsSuccess)
                {
                    RefreshCookie.Clear(http.Response);
                }

                return result.ToNoContent();
            })
            .WithName("DeleteMyAccount")
            .WithSummary("Удалить аккаунт: пароль и код 2FA, если включена. Нельзя при открытых заказах, деньгах на кошельке, идущих платежах.")
            .RequireRateLimiting(AuthRateLimiting.TwoFactor)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        app.MapGet("/api/legal/versions", (IAuthService service) => Results.Ok(service.GetLegalVersions()))
            .WithTags("Account")
            .WithName("GetLegalVersions")
            .WithSummary("Действующие версии оферты и политики: их номера отправляются при регистрации.")
            .Produces<LegalVersionsResponse>();

        // Заготовка админки: доступ только с ролью admin/moderator и входом через 2FA.
        app.MapGet("/api/admin/access-check", () => Results.NoContent())
            .WithTags("Admin")
            .WithName("AdminAccessCheck")
            .RequireAuthorization(AuthorizationPolicies.Staff)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return app;
    }

    private static IResult WithRefreshCookie(HttpContext http, PromoBirzha.SharedKernel.Result<LoginOutcome> result)
    {
        if (result.IsFailure)
        {
            return ProblemResult.From(result.Error);
        }

        if (result.Value.RefreshToken is { } grant)
        {
            RefreshCookie.Write(http.Response, grant.Token, grant.ExpiresAt);
        }

        return Results.Ok(result.Value.Response);
    }
}
