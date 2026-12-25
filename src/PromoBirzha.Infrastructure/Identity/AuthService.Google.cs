using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using PromoBirzha.Application.Auth;
using PromoBirzha.Application.Common;
using PromoBirzha.Domain.Users;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Identity;

/// <summary>Вход и регистрация через Google (ADR 0042): код меняет сервер, токены Google в браузер не попадают и не хранятся.</summary>
internal sealed partial class AuthService
{
    private const string GoogleAuthorizeEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    private const int ReturnToMaxLength = 500;

    private string GoogleRedirectUri => Options.FrontendBaseUrl.TrimEnd('/') + GoogleOptions.CallbackPath;

    public AuthProvidersResponse GetProviders() => new(googleOptions.Value.Enabled);

    public Result<GoogleStart> StartGoogle(StartGoogleRequest request)
    {
        if (!googleOptions.Value.Enabled)
        {
            return Result.Failure<GoogleStart>(AuthErrors.GoogleDisabled);
        }

        // Роль выбрана — это регистрация: согласия нужны до того, как человек уйдёт к Google.
        if (request.AccountType is { } type)
        {
            var errors = new FieldErrors();
            if (type is not (AccountType.Blogger or AccountType.Company))
            {
                errors.Add("accountType", "Выберите, кто вы: блогер или компания.");
            }

            CheckLegal(errors, request.AcceptedTermsVersion, request.AcceptedPrivacyVersion);
            if (errors.HasErrors)
            {
                return Result.Failure<GoogleStart>(errors.ToError());
            }
        }

        var returnTo = request.ReturnTo is { Length: <= ReturnToMaxLength } path && path.StartsWith('/') ? path : null;
        var state = new GoogleState(SecureTokens.Create(), SecureTokens.Create(), SecureTokens.Create(), request with { ReturnTo = returnTo });
        var url = QueryHelpers.AddQueryString(GoogleAuthorizeEndpoint, new Dictionary<string, string?>
        {
            ["client_id"] = googleOptions.Value.ClientId,
            ["redirect_uri"] = GoogleRedirectUri,
            ["response_type"] = "code",
            ["scope"] = "openid email",
            ["state"] = state.State,
            ["nonce"] = state.Nonce,
            ["code_challenge"] = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(state.Verifier))),
            ["code_challenge_method"] = "S256",
            // На общем компьютере Google иначе молча взял бы чужой аккаунт.
            ["prompt"] = "select_account",
        });
        return Result.Success(new GoogleStart(url, googleStates.Seal(state)));
    }

    public async Task<GoogleOutcome> FinishGoogleAsync(
        string? sealedState, string? state, string? code, string? error, ClientInfo client, CancellationToken cancellationToken)
    {
        var started = googleStates.Open(sealedState);
        if (!googleOptions.Value.Enabled || started is null || !GoogleIdToken.Same(started.State, state))
        {
            return new GoogleOutcome(GoogleResult.Failed);
        }

        var returnTo = started.Request.ReturnTo;
        if (error is not null || string.IsNullOrEmpty(code))
        {
            return new GoogleOutcome(error == "access_denied" ? GoogleResult.Cancelled : GoogleResult.Failed, null, returnTo);
        }

        var identity = await googleTokens.ExchangeAsync(code, started, GoogleRedirectUri, cancellationToken);
        if (identity is null)
        {
            return new GoogleOutcome(GoogleResult.Failed, null, returnTo);
        }

        try
        {
            return await SignInWithGoogleAsync(identity, started.Request, client, cancellationToken) with { ReturnTo = returnTo };
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            // Две вкладки зарегистрировали одну почту одновременно: вторая войдёт со следующей попытки.
            return new GoogleOutcome(GoogleResult.Failed, null, returnTo);
        }
    }

    private async Task<GoogleOutcome> SignInWithGoogleAsync(GoogleIdentity identity, StartGoogleRequest request, ClientInfo client, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var user = await db.Users.FirstOrDefaultAsync(u => u.GoogleSubject == identity.Subject, cancellationToken);
        if (user is null)
        {
            // Google этот аккаунт у нас ещё не открывал: дальше решает почта, поэтому она должна быть точно его.
            if (!identity.OwnsEmail)
            {
                return new GoogleOutcome(GoogleResult.UsePassword);
            }

            user = await db.Users.FirstOrDefaultAsync(u => u.Email == identity.Email, cancellationToken);
            if (user is { IsEmailConfirmed: true })
            {
                if (user.GoogleSubject is not null)
                {
                    // Адрес тот же, а аккаунт Google другой: почту могли отдать новому человеку.
                    return new GoogleOutcome(GoogleResult.UsePassword);
                }

                user.LinkGoogle(identity.Subject);
                emails.Enqueue(EmailTemplates.GoogleLinked(user.Email));
            }
            else
            {
                if (request.AccountType is null)
                {
                    return new GoogleOutcome(GoogleResult.NeedsRegistration);
                }

                user = await RegisterWithGoogleAsync(user, identity, request, client, now, cancellationToken);
            }
        }

        if (user.TwoFactorEnabled)
        {
            // Google заменяет пароль, но не второй фактор.
            await db.SaveChangesAsync(cancellationToken);
            var challenge = twoFactor.CreateChallenge(user.Id, user.SecurityStamp, Options.LoginChallengeLifetime);
            return new GoogleOutcome(GoogleResult.SignedIn, new LoginOutcome(new LoginResponse(true, challenge, null), null));
        }

        var (session, grant) = await StartSessionAsync(user, AuthMethods.Google, client, now, cancellationToken);
        return new GoogleOutcome(GoogleResult.SignedIn, new LoginOutcome(new LoginResponse(false, null, session), grant));
    }

    private async Task<User> RegisterWithGoogleAsync(
        User? unconfirmed, GoogleIdentity identity, StartGoogleRequest request, ClientInfo client, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var role = request.AccountType == AccountType.Company ? UserRole.Company : UserRole.Blogger;
        var noPassword = passwords.Hash(SecureTokens.Create());
        var user = unconfirmed;
        if (user is null)
        {
            user = User.RegisterWithGoogle(identity.Email, identity.Subject, noPassword, role, now);
            db.Users.Add(user);
        }
        else
        {
            user.ClaimWithGoogle(identity.Subject, noPassword, role, now);
            await InvalidateOneTimeTokensAsync(user.Id, OneTimeTokenPurpose.EmailConfirmation, now, cancellationToken);
            await InvalidateOneTimeTokensAsync(user.Id, OneTimeTokenPurpose.PasswordReset, now, cancellationToken);
        }

        AddConsents(user.Id, request.AcceptedTermsVersion!, request.AcceptedPrivacyVersion!, request.AcceptMarketing, client, now);
        LogRegistered(logger, user.Id, role);
        return user;
    }
}
