using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using PromoBirzha.Application.Abstractions;
using PromoBirzha.Application.Audit;
using PromoBirzha.Application.Auth;
using PromoBirzha.Application.Common;
using PromoBirzha.Domain.Audit;
using PromoBirzha.Domain.Files;
using PromoBirzha.Domain.Orders;
using PromoBirzha.Domain.Payments;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Domain.Offers;
using PromoBirzha.Domain.Tasks;
using PromoBirzha.Domain.Users;
using PromoBirzha.Infrastructure.Persistence;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Infrastructure.Identity;

/// <summary>
/// Регистрация, вход, refresh с ротацией, сессии, сброс пароля и 2FA.
/// Правила безопасности — в docs/adr/0007-authentication.md.
/// </summary>
internal sealed partial class AuthService(
    AppDbContext db,
    PasswordHashing passwords,
    AccessTokenIssuer accessTokens,
    TwoFactorProtection twoFactor,
    IBreachedPasswords breached,
    UnknownEmailLockout unknownLockout,
    IEmailOutbox emails,
    IAuditLog audit,
    IOptions<AuthOptions> authOptions,
    IOptions<LegalOptions> legalOptions,
    IOptions<GoogleOptions> googleOptions,
    IGoogleTokens googleTokens,
    GoogleStateProtector googleStates,
    TimeProvider time,
    ILogger<AuthService> logger) : IAuthService
{
    private AuthOptions Options => authOptions.Value;

    public async Task<Result> RegisterAsync(RegisterRequest request, ClientInfo client, CancellationToken cancellationToken)
    {
        var email = AuthValidation.NormalizeEmail(request.Email);
        var legal = legalOptions.Value;

        var errors = new FieldErrors();
        AuthValidation.ValidateEmail(errors, "email", email);
        AuthValidation.ValidateNewPassword(errors, "password", request.Password, email);
        if (request.AccountType is not (AccountType.Blogger or AccountType.Company))
        {
            errors.Add("accountType", "Выберите, кто вы: блогер или компания.");
        }

        CheckLegal(errors, request.AcceptedTermsVersion, request.AcceptedPrivacyVersion);

        await CheckBreachedAsync(errors, "password", request.Password, cancellationToken);
        if (errors.HasErrors)
        {
            return Result.Failure(errors.ToError());
        }

        var now = time.GetUtcNow();
        var existing = await db.Users.FirstOrDefaultAsync(u => u.Email == email, cancellationToken);
        if (existing is not null)
        {
            // Ответ тот же, что и для новой почты: регистрацией нельзя проверить, есть ли аккаунт.
            // Хэш считаем ради одинакового времени ответа, владельцу почты пишем, что произошло.
            _ = passwords.Hash(request.Password);
            await NotifyExistingAccountAsync(existing, now, cancellationToken);
            return Result.Success();
        }

        var role = request.AccountType == AccountType.Company ? UserRole.Company : UserRole.Blogger;
        var user = User.Register(email, passwords.Hash(request.Password), role, now);
        db.Users.Add(user);
        AddConsents(user.Id, legal.TermsVersion, legal.PrivacyVersion, request.AcceptMarketing, client, now);
        var token = AddOneTimeToken(user.Id, OneTimeTokenPurpose.EmailConfirmation, now, Options.EmailConfirmationLifetime);
        // Письмо — в той же транзакции (outbox): не сохранился пользователь — письма нет.
        emails.Enqueue(EmailTemplates.ConfirmEmail(user.Email, Options.FrontendBaseUrl, token, Options.EmailConfirmationLifetime));

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            // Две регистрации одной почты одновременно: вторая молча получает тот же ответ.
            return Result.Success();
        }

        LogRegistered(logger, user.Id, role);
        return Result.Success();
    }

    public async Task<Result> ConfirmEmailAsync(TokenRequest request, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var token = await ClaimOneTimeTokenAsync(request.Token, OneTimeTokenPurpose.EmailConfirmation, now, cancellationToken);
        if (token is null)
        {
            return Result.Failure(AuthErrors.TokenInvalid);
        }

        var user = await db.Users.FirstAsync(u => u.Id == token.UserId, cancellationToken);
        user.ConfirmEmail(now);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> ResendConfirmationAsync(EmailRequest request, CancellationToken cancellationToken)
    {
        var email = AuthValidation.NormalizeEmail(request.Email);
        if (!AuthValidation.IsValidEmail(email))
        {
            return Result.Failure(FieldErrors.Single("email", "Введите почту в формате name@example.com."));
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email, cancellationToken);
        if (user is { IsEmailConfirmed: false })
        {
            await SendEmailConfirmationAsync(user, time.GetUtcNow(), cancellationToken);
        }

        return Result.Success();
    }

    public async Task<Result<LoginOutcome>> LoginAsync(LoginRequest request, ClientInfo client, CancellationToken cancellationToken)
    {
        var email = AuthValidation.NormalizeEmail(request.Email);
        var password = request.Password ?? string.Empty;
        var now = time.GetUtcNow();

        var user = AuthValidation.IsValidEmail(email) && password.Length is > 0 and <= AuthValidation.PasswordMaxLength
            ? await db.Users.FirstOrDefaultAsync(u => u.Email == email, cancellationToken)
            : null;

        if (user is null)
        {
            return Result.Failure<LoginOutcome>(await FailUnknownLoginAsync(email, password, cancellationToken));
        }

        if (user.IsLockedOut(now))
        {
            return Result.Failure<LoginOutcome>(AuthErrors.LockedOut(user.LockoutRemaining(now)));
        }

        var check = passwords.Verify(user.PasswordHash, password);
        if (check == PasswordCheck.Invalid)
        {
            return Result.Failure<LoginOutcome>(await RegisterFailedAttemptAsync(user, now, AuthErrors.InvalidCredentials, cancellationToken));
        }

        if (check == PasswordCheck.ValidNeedsRehash)
        {
            user.RehashPassword(passwords.Hash(password));
        }

        if (!user.IsEmailConfirmed)
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Failure<LoginOutcome>(AuthErrors.EmailNotConfirmed);
        }

        if (user.TwoFactorEnabled)
        {
            // Пароль верный, но счётчик неудач не сбрасываем до второго фактора:
            // иначе подбор кода можно было бы бесконечно «обнулять» верным паролем.
            await db.SaveChangesAsync(cancellationToken);
            var challenge = twoFactor.CreateChallenge(user.Id, user.SecurityStamp, Options.LoginChallengeLifetime);
            return Result.Success(new LoginOutcome(new LoginResponse(true, challenge, null), null));
        }

        user.RegisterSuccessfulLogin();
        var (session, grant) = await StartSessionAsync(user, AuthMethods.Password, client, now, cancellationToken);
        return Result.Success(new LoginOutcome(new LoginResponse(false, null, session), grant));
    }

    public async Task<Result<LoginOutcome>> LoginWithSecondFactorAsync(
        LoginTwoFactorRequest request,
        ClientInfo client,
        CancellationToken cancellationToken)
    {
        var challenge = twoFactor.ReadChallenge(request.ChallengeToken);
        if (challenge is null)
        {
            return Result.Failure<LoginOutcome>(AuthErrors.ChallengeInvalid);
        }

        var (userId, stamp) = challenge.Value;
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null || user.SecurityStamp != stamp || !user.TwoFactorEnabled)
        {
            return Result.Failure<LoginOutcome>(AuthErrors.ChallengeInvalid);
        }

        var now = time.GetUtcNow();
        if (user.IsLockedOut(now))
        {
            return Result.Failure<LoginOutcome>(AuthErrors.LockedOut(user.LockoutRemaining(now)));
        }

        if (!VerifySecondFactor(user, request.Code, now))
        {
            return Result.Failure<LoginOutcome>(await RegisterFailedAttemptAsync(user, now, AuthErrors.InvalidCode, cancellationToken));
        }

        user.RegisterSuccessfulLogin();
        var (session, grant) = await StartSessionAsync(user, AuthMethods.MultiFactor, client, now, cancellationToken);
        return Result.Success(new LoginOutcome(new LoginResponse(false, null, session), grant));
    }

    public async Task<Result<RefreshOutcome>> RefreshAsync(string? refreshToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return Result.Failure<RefreshOutcome>(AuthErrors.RefreshInvalid);
        }

        var now = time.GetUtcNow();
        var hash = SecureTokens.Hash(refreshToken);
        var token = await db.RefreshTokens.AsNoTracking().FirstOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);
        if (token is null)
        {
            return Result.Failure<RefreshOutcome>(AuthErrors.RefreshInvalid);
        }

        var session = await db.Sessions.FirstAsync(s => s.Id == token.SessionId, cancellationToken);
        if (!session.IsActive(now) || token.IsExpired(now))
        {
            return Result.Failure<RefreshOutcome>(AuthErrors.RefreshInvalid);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Атомарно помечаем токен использованным. Если параллельный запрос успел раньше, строк будет 0.
        var claimed = await db.RefreshTokens
            .Where(t => t.Id == token.Id && t.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, (DateTimeOffset?)now), cancellationToken);

        if (claimed == 0)
        {
            var usedAt = await db.RefreshTokens
                .Where(t => t.Id == token.Id)
                .Select(t => t.UsedAt)
                .FirstAsync(cancellationToken);

            if (usedAt is { } used && now - used < Options.RefreshReuseGracePeriod)
            {
                // Гонка вкладок: две вкладки обновили токен почти одновременно. Новый токен уже
                // у первой вкладки (и в общей cookie), второй выдаём только access-токен.
                await transaction.CommitAsync(cancellationToken);
                var racingUser = await db.Users.FirstAsync(u => u.Id == session.UserId, cancellationToken);
                return Result.Success(new RefreshOutcome(IssueAccess(racingUser, session), null));
            }

            // Старый токен пришёл после окна — его кто-то сохранил. Отзываем всю сессию:
            // и вор, и владелец выйдут, владелец войдёт заново паролем.
            session.Revoke(now, SessionRevokeReasons.RefreshTokenReuse);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            LogRefreshReuse(logger, session.UserId, session.Id);
            return Result.Failure<RefreshOutcome>(AuthErrors.RefreshReused);
        }

        var user = await db.Users.FirstAsync(u => u.Id == session.UserId, cancellationToken);
        session.Touch(now);
        var grant = AddRefreshToken(session, now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Result.Success(new RefreshOutcome(IssueAccess(user, session), grant));
    }

    public async Task LogoutAsync(string? refreshToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return;
        }

        var hash = SecureTokens.Hash(refreshToken);
        var sessionId = await db.RefreshTokens
            .Where(t => t.TokenHash == hash)
            .Select(t => (Guid?)t.SessionId)
            .FirstOrDefaultAsync(cancellationToken);

        if (sessionId is null)
        {
            return;
        }

        var session = await db.Sessions.FirstAsync(s => s.Id == sessionId.Value, cancellationToken);
        session.Revoke(time.GetUtcNow(), SessionRevokeReasons.Logout);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<Result> ForgotPasswordAsync(EmailRequest request, CancellationToken cancellationToken)
    {
        var email = AuthValidation.NormalizeEmail(request.Email);
        if (!AuthValidation.IsValidEmail(email))
        {
            return Result.Failure(FieldErrors.Single("email", "Введите почту в формате name@example.com."));
        }

        // Ответ одинаковый, есть такая почта или нет. Письмо уходит в фоне, поэтому и время ответа одинаковое.
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email, cancellationToken);
        if (user is not null)
        {
            var now = time.GetUtcNow();
            await InvalidateOneTimeTokensAsync(user.Id, OneTimeTokenPurpose.PasswordReset, now, cancellationToken);
            var token = AddOneTimeToken(user.Id, OneTimeTokenPurpose.PasswordReset, now, Options.PasswordResetLifetime);
            emails.Enqueue(EmailTemplates.ResetPassword(user.Email, Options.FrontendBaseUrl, token, Options.PasswordResetLifetime));
            await db.SaveChangesAsync(cancellationToken);
        }

        return Result.Success();
    }

    public async Task<Result> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        // Длину пароля проверяем до того, как потратить одноразовую ссылку.
        var errors = new FieldErrors();
        AuthValidation.ValidateNewPassword(errors, "newPassword", request.NewPassword, null);
        if (errors.HasErrors)
        {
            return Result.Failure(errors.ToError());
        }

        var now = time.GetUtcNow();
        var lookup = await FindUsableTokenAsync(request.Token, OneTimeTokenPurpose.PasswordReset, now, cancellationToken);
        if (lookup is null)
        {
            return Result.Failure(AuthErrors.TokenInvalid);
        }

        var user = await db.Users.FirstAsync(u => u.Id == lookup.UserId, cancellationToken);
        AuthValidation.ValidateNewPassword(errors, "newPassword", request.NewPassword, user.Email);
        await CheckBreachedAsync(errors, "newPassword", request.NewPassword, cancellationToken);
        if (errors.HasErrors)
        {
            return Result.Failure(errors.ToError());
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await TryMarkUsedAsync(lookup.Id, now, cancellationToken))
        {
            return Result.Failure(AuthErrors.TokenInvalid);
        }

        user.ChangePassword(passwords.Hash(request.NewPassword));
        // Ссылку из письма открыл владелец почты — значит, почта подтверждена.
        user.ConfirmEmail(now);
        emails.Enqueue(EmailTemplates.PasswordChanged(user.Email));
        await db.SaveChangesAsync(cancellationToken);
        await RevokeSessionsAsync(user.Id, exceptSessionId: null, SessionRevokeReasons.PasswordReset, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> ChangePasswordAsync(
        Guid userId,
        Guid sessionId,
        ChangePasswordRequest request,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return Result.Failure(AuthErrors.UserNotFound);
        }

        var errors = new FieldErrors();
        AuthValidation.ValidateNewPassword(errors, "newPassword", request.NewPassword, user.Email);
        await CheckBreachedAsync(errors, "newPassword", request.NewPassword, cancellationToken);
        if (errors.HasErrors)
        {
            return Result.Failure(errors.ToError());
        }

        var now = time.GetUtcNow();
        var reauth = await ReauthenticateAsync(user, request.CurrentPassword, "currentPassword", now, cancellationToken);
        if (reauth.IsFailure)
        {
            return reauth;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        user.ChangePassword(passwords.Hash(request.NewPassword));
        emails.Enqueue(EmailTemplates.PasswordChanged(user.Email));
        await db.SaveChangesAsync(cancellationToken);
        // Текущее устройство остаётся в системе, остальные выходят.
        await RevokeSessionsAsync(user.Id, sessionId, SessionRevokeReasons.PasswordChanged, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> ChangeEmailAsync(Guid userId, ChangeEmailRequest request, CancellationToken cancellationToken)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return Result.Failure(AuthErrors.UserNotFound);
        }

        var newEmail = AuthValidation.NormalizeEmail(request.NewEmail);
        var errors = new FieldErrors();
        AuthValidation.ValidateEmail(errors, "newEmail", newEmail);
        if (!errors.HasErrors && string.Equals(newEmail, user.Email, StringComparison.Ordinal))
        {
            errors.Add("newEmail", "Это и так ваша почта.");
        }

        if (errors.HasErrors)
        {
            return Result.Failure(errors.ToError());
        }

        var now = time.GetUtcNow();
        var reauth = await ReauthenticateAsync(user, request.Password, "password", now, cancellationToken);
        if (reauth.IsFailure)
        {
            return reauth;
        }

        // Как и регистрация, ответ не говорит, занята ли почта: владельцу занятой почты уходит предупреждение.
        if (await db.Users.AnyAsync(u => u.Email == newEmail, cancellationToken))
        {
            emails.Enqueue(EmailTemplates.EmailChangeTaken(newEmail));
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }

        await InvalidateOneTimeTokensAsync(user.Id, OneTimeTokenPurpose.EmailChange, now, cancellationToken);
        var value = SecureTokens.Create();
        db.OneTimeTokens.Add(OneTimeToken.IssueEmailChange(user.Id, newEmail, SecureTokens.Hash(value), now, Options.EmailChangeLifetime));
        emails.Enqueue(EmailTemplates.ConfirmEmailChange(newEmail, Options.FrontendBaseUrl, value, Options.EmailChangeLifetime));
        emails.Enqueue(EmailTemplates.EmailChangeRequested(user.Email, newEmail));
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> ConfirmEmailChangeAsync(TokenRequest request, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var token = await FindUsableTokenAsync(request.Token, OneTimeTokenPurpose.EmailChange, now, cancellationToken);
        if (token?.NewEmail is null)
        {
            return Result.Failure(AuthErrors.TokenInvalid);
        }

        var newEmail = token.NewEmail;
        if (await db.Users.AnyAsync(u => u.Email == newEmail, cancellationToken))
        {
            return Result.Failure(AuthErrors.EmailTaken);
        }

        var user = await db.Users.FirstAsync(u => u.Id == token.UserId, cancellationToken);
        var oldEmail = user.Email;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await TryMarkUsedAsync(token.Id, now, cancellationToken))
        {
            return Result.Failure(AuthErrors.TokenInvalid);
        }

        user.ChangeEmail(newEmail, now);
        emails.Enqueue(EmailTemplates.EmailChanged(oldEmail, newEmail));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            return Result.Failure(AuthErrors.EmailTaken);
        }

        // Почта — ключ к сбросу пароля. После смены выходим везде: если меняла не владелица, она это увидит.
        await RevokeSessionsAsync(user.Id, exceptSessionId: null, SessionRevokeReasons.EmailChanged, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result<MeResponse>> GetMeAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        return user is null
            ? Result.Failure<MeResponse>(AuthErrors.UserNotFound)
            : Result.Success(ToMe(user));
    }

    public async Task<IReadOnlyList<SessionResponse>> GetSessionsAsync(
        Guid userId,
        Guid currentSessionId,
        CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var sessions = await db.Sessions
            .AsNoTracking()
            .Where(s => s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now)
            .OrderByDescending(s => s.LastSeenAt)
            .ToListAsync(cancellationToken);

        return sessions
            .Select(s => new SessionResponse(
                s.Id,
                s.CreatedAt.UtcDateTime,
                s.LastSeenAt.UtcDateTime,
                s.UserAgent,
                s.IpAddress,
                s.Id == currentSessionId))
            .ToList();
    }

    public async Task<Result> RevokeSessionAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken)
    {
        // Проверка владения: чужая сессия выглядит так же, как несуществующая.
        var session = await db.Sessions.FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, cancellationToken);
        if (session is null)
        {
            return Result.Failure(AuthErrors.SessionNotFound);
        }

        session.Revoke(time.GetUtcNow(), SessionRevokeReasons.RevokedByUser);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public Task RevokeAllSessionsAsync(Guid userId, CancellationToken cancellationToken) =>
        RevokeSessionsAsync(userId, exceptSessionId: null, SessionRevokeReasons.LogoutAll, time.GetUtcNow(), cancellationToken);

    public async Task<Result<TwoFactorSetupResponse>> BeginTwoFactorSetupAsync(
        Guid userId,
        PasswordRequest request,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return Result.Failure<TwoFactorSetupResponse>(AuthErrors.UserNotFound);
        }

        if (user.TwoFactorEnabled)
        {
            return Result.Failure<TwoFactorSetupResponse>(AuthErrors.TwoFactorAlreadyEnabled);
        }

        var now = time.GetUtcNow();
        var reauth = await ReauthenticateAsync(user, request.Password, "password", now, cancellationToken);
        if (reauth.IsFailure)
        {
            return Result.Failure<TwoFactorSetupResponse>(reauth.Error);
        }

        var secret = System.Security.Cryptography.RandomNumberGenerator.GetBytes(Totp.SecretBytes);
        user.BeginTwoFactorSetup(twoFactor.ProtectSecret(secret));
        await db.SaveChangesAsync(cancellationToken);

        var base32 = Base32.Encode(secret);
        return Result.Success(new TwoFactorSetupResponse(base32, Totp.BuildOtpauthUri(Options.TotpIssuer, user.Email, base32)));
    }

    public async Task<Result<TwoFactorEnabledResponse>> EnableTwoFactorAsync(
        Guid userId,
        TwoFactorCodeRequest request,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return Result.Failure<TwoFactorEnabledResponse>(AuthErrors.UserNotFound);
        }

        if (user.TwoFactorEnabled)
        {
            return Result.Failure<TwoFactorEnabledResponse>(AuthErrors.TwoFactorAlreadyEnabled);
        }

        if (user.PendingTwoFactorSecret is null)
        {
            return Result.Failure<TwoFactorEnabledResponse>(AuthErrors.TwoFactorSetupNotStarted);
        }

        var now = time.GetUtcNow();
        var secret = twoFactor.UnprotectSecret(user.PendingTwoFactorSecret);
        var step = Totp.Verify(secret, NormalizeCode(request.Code), now, lastAcceptedStep: null);
        if (step is null)
        {
            return Result.Failure<TwoFactorEnabledResponse>(
                FieldErrors.Single("code", "Неверный код. Введите 6 цифр из приложения."));
        }

        var codes = RecoveryCodes.Generate();
        user.EnableTwoFactor(step.Value, codes.Select(RecoveryCodes.Hash));
        emails.Enqueue(EmailTemplates.TwoFactorChanged(user.Email, enabled: true));
        await db.SaveChangesAsync(cancellationToken);

        return Result.Success(new TwoFactorEnabledResponse(codes));
    }

    public async Task<Result> DisableTwoFactorAsync(Guid userId, DisableTwoFactorRequest request, CancellationToken cancellationToken)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return Result.Failure(AuthErrors.UserNotFound);
        }

        if (!user.TwoFactorEnabled)
        {
            return Result.Failure(AuthErrors.TwoFactorNotEnabled);
        }

        if (user.IsStaff)
        {
            return Result.Failure(AuthErrors.TwoFactorRequiredForRole);
        }

        var now = time.GetUtcNow();
        var reauth = await ReauthenticateAsync(user, request.Password, "password", now, cancellationToken);
        if (reauth.IsFailure)
        {
            return reauth;
        }

        if (!VerifySecondFactor(user, request.Code, now))
        {
            return Result.Failure(await RegisterFailedAttemptAsync(
                user,
                now,
                FieldErrors.Single("code", "Неверный код."),
                cancellationToken));
        }

        user.DisableTwoFactor();
        emails.Enqueue(EmailTemplates.TwoFactorChanged(user.Email, enabled: false));
        await db.SaveChangesAsync(cancellationToken);

        return Result.Success();
    }

    public LegalVersionsResponse GetLegalVersions() =>
        new(legalOptions.Value.TermsVersion, legalOptions.Value.PrivacyVersion);

    public async Task<Result<LegalStatusResponse>> GetLegalStatusAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!await db.Users.AnyAsync(u => u.Id == userId, cancellationToken))
        {
            return Result.Failure<LegalStatusResponse>(AuthErrors.UserNotFound);
        }

        return Result.Success(await LegalStatusAsync(userId, cancellationToken));
    }

    public async Task<Result<LegalStatusResponse>> AcceptLegalAsync(
        Guid userId,
        AcceptLegalRequest request,
        ClientInfo client,
        CancellationToken cancellationToken)
    {
        if (!await db.Users.AnyAsync(u => u.Id == userId, cancellationToken))
        {
            return Result.Failure<LegalStatusResponse>(AuthErrors.UserNotFound);
        }

        // Принять можно только то, что действует сейчас: если редакция сменилась, пока человек читал, — пусть прочтёт новую.
        var legal = legalOptions.Value;
        var errors = new FieldErrors();
        if (!string.Equals(request.TermsVersion, legal.TermsVersion, StringComparison.Ordinal))
        {
            errors.Add("termsVersion", "Пользовательское соглашение обновилось ещё раз. Обновите страницу и прочтите новую редакцию.");
        }

        if (!string.Equals(request.PrivacyVersion, legal.PrivacyVersion, StringComparison.Ordinal))
        {
            errors.Add("privacyVersion", "Политика обработки данных обновилась ещё раз. Обновите страницу и прочтите новую редакцию.");
        }

        if (errors.HasErrors)
        {
            return Result.Failure<LegalStatusResponse>(errors.ToError());
        }

        var current = await LegalStatusAsync(userId, cancellationToken);
        var now = time.GetUtcNow();
        if (!string.Equals(current.AcceptedTermsVersion, legal.TermsVersion, StringComparison.Ordinal))
        {
            db.UserConsents.Add(UserConsent.Accept(userId, LegalDocument.Terms, legal.TermsVersion, now, client.IpAddress));
        }

        if (!string.Equals(current.AcceptedPrivacyVersion, legal.PrivacyVersion, StringComparison.Ordinal))
        {
            db.UserConsents.Add(UserConsent.Accept(userId, LegalDocument.Privacy, legal.PrivacyVersion, now, client.IpAddress));
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result.Success(await LegalStatusAsync(userId, cancellationToken));
    }

    public Task<Result<AccountExportFile>> ExportAsync(Guid userId, CancellationToken cancellationToken) =>
        AccountExport.BuildAsync(db, userId, time.GetUtcNow(), cancellationToken);

    public async Task<Result> DeleteAccountAsync(Guid userId, DeleteAccountRequest request, CancellationToken cancellationToken)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.DeletedAt == null, cancellationToken);
        if (user is null)
        {
            return Result.Failure(AuthErrors.UserNotFound);
        }

        if (user.IsStaff)
        {
            return Result.Failure(AuthErrors.StaffCannotDelete);
        }

        var now = time.GetUtcNow();
        var reauth = await ReauthenticateAsync(user, request.Password, "password", now, cancellationToken);
        if (reauth.IsFailure)
        {
            return reauth;
        }

        if (user.TwoFactorEnabled && !VerifySecondFactor(user, request.Code, now))
        {
            return Result.Failure(await RegisterFailedAttemptAsync(user, now, FieldErrors.Single("code", "Неверный код."), cancellationToken));
        }

        var blocker = await DeletionBlockerAsync(userId, cancellationToken);
        if (blocker is not null)
        {
            return Result.Failure(blocker);
        }

        var formerEmail = user.Email;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Пароль — хэш случайной строки, которую никто не знает: войти нельзя, а формат хэша остаётся обычным.
        user.Delete(User.DeletedEmail(user.Id), passwords.Hash(SecureTokens.Create()), now);

        var blogger = await db.BloggerProfiles
            .Include(p => p.Channels).ThenInclude(c => c.Prices)
            .Include(p => p.Availability)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        blogger?.Anonymize(now);
        if (blogger is not null)
        {
            // Портфолио — витрина человека, а не материалы сделок: удаляем вместе с профилем (ADR 0029).
            await db.PortfolioItems.Where(p => p.ProfileId == blogger.Id).ExecuteDeleteAsync(cancellationToken);
        }

        var company = await db.CompanyProfiles.FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        company?.Anonymize(now);

        // Фото профиля и логотип отвязываем — уборщик файлов сотрёт их из хранилища. Вложения в чатах
        // и скриншоты статистики остаются: это материалы прошлых сделок.
        var pictures = await db.StoredFiles
            .Where(f => f.OwnerUserId == userId
                && (f.Purpose == FilePurpose.Avatar || f.Purpose == FilePurpose.Cover || f.Purpose == FilePurpose.CompanyLogo
                    || f.Purpose == FilePurpose.PortfolioCover || f.Purpose == FilePurpose.Gallery || f.Purpose == FilePurpose.IntroVideo))
            .ToListAsync(cancellationToken);
        foreach (var picture in pictures)
        {
            picture.Detach();
        }

        // Телефон компании в её прошлых заявках стираем: это личные данные, а не условия сделки.
        await db.Orders
            .Where(o => o.CompanyUserId == userId && o.CompanyPhone != null)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.CompanyPhone, (string?)null), cancellationToken);

        // Задания компании закрываются, отклики блогера без заказа исчезают: по ним уже никто не ответит (ADR 0036).
        await db.AdTasks
            .Where(t => t.CompanyUserId == userId && t.Status == AdTaskStatus.Open)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, AdTaskStatus.Closed).SetProperty(t => t.ClosedAt, (DateTimeOffset?)now), cancellationToken);
        await db.TaskReplies
            .Where(r => r.BloggerUserId == userId && r.OrderId == null)
            .ExecuteDeleteAsync(cancellationToken);

        // Предложения: без ответа — забраны или отклонены, разговоры завершены (ADR 0039). Телефоны в них не хранятся.
        await db.Offers
            .Where(o => o.CompanyUserId == userId && o.Status == OfferStatus.Sent)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, OfferStatus.Withdrawn).SetProperty(o => o.ClosedAt, (DateTimeOffset?)now), cancellationToken);
        await db.Offers
            .Where(o => (o.CompanyUserId == userId || o.BloggerUserId == userId) && (o.Status == OfferStatus.Sent || o.Status == OfferStatus.Interested))
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, OfferStatus.Closed).SetProperty(o => o.ClosedAt, (DateTimeOffset?)now), cancellationToken);

        // Торг закрывается: другой стороне уже никто не ответит (ADR 0040).
        await db.Pitches
            .Where(p => (p.CompanyUserId == userId || p.BloggerUserId == userId) && p.Status == PitchStatus.Open)
            .ExecuteUpdateAsync(
                s => s.SetProperty(p => p.Status, PitchStatus.Declined)
                    .SetProperty(p => p.ClosedBy, p => (Domain.Orders.OrderSide?)(p.CompanyUserId == userId ? Domain.Orders.OrderSide.Company : Domain.Orders.OrderSide.Blogger))
                    .SetProperty(p => p.ClosedAt, (DateTimeOffset?)now),
                cancellationToken);

        // Персональные цены: и те, что дал, и те, что получил (ADR 0045).
        await db.PersonalPrices
            .Where(p => p.BloggerUserId == userId || p.CustomerUserId == userId)
            .ExecuteDeleteAsync(cancellationToken);

        // Избранное: и своё, и то, где сохранили удалённого блогера (ADR 0037).
        await db.SavedBloggers
            .Where(s => s.UserId == userId || db.BloggerProfiles.Any(p => p.Id == s.BloggerProfileId && p.UserId == userId))
            .ExecuteDeleteAsync(cancellationToken);

        // В отзывах, которые человек оставил, вместо имени — «Аккаунт удалён». Оценка и текст остаются у того, о ком отзыв.
        await db.Reviews
            .Where(r => r.AuthorUserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.AuthorName, BloggerProfile.DeletedName), cancellationToken);

        audit.Record(AuditActions.AccountDeleted, "user", user.Id, null);
        emails.Enqueue(EmailTemplates.AccountDeleted(formerEmail));
        await db.SaveChangesAsync(cancellationToken);

        await db.TelegramLinks.Where(l => l.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.Notifications.Where(n => n.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.OneTimeTokens
            .Where(t => t.UserId == userId && t.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, (DateTimeOffset?)now), cancellationToken);
        await RevokeSessionsAsync(user.Id, exceptSessionId: null, SessionRevokeReasons.AccountDeleted, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        LogAccountDeleted(logger, user.Id);
        return Result.Success();
    }

    private async Task<LegalStatusResponse> LegalStatusAsync(Guid userId, CancellationToken cancellationToken)
    {
        var legal = legalOptions.Value;
        // Согласий у человека — единицы, считаем последнее по каждому документу в памяти.
        var consents = await db.UserConsents
            .AsNoTracking()
            .Where(c => c.UserId == userId && (c.Document == LegalDocument.Terms || c.Document == LegalDocument.Privacy))
            .Select(c => new { c.Document, c.Version, c.AcceptedAt })
            .ToListAsync(cancellationToken);
        var terms = consents.Where(c => c.Document == LegalDocument.Terms).MaxBy(c => c.AcceptedAt)?.Version;
        var privacy = consents.Where(c => c.Document == LegalDocument.Privacy).MaxBy(c => c.AcceptedAt)?.Version;
        var updateRequired = !string.Equals(terms, legal.TermsVersion, StringComparison.Ordinal)
            || !string.Equals(privacy, legal.PrivacyVersion, StringComparison.Ordinal);
        return new LegalStatusResponse(legal.TermsVersion, legal.PrivacyVersion, terms, privacy, updateRequired);
    }

    /// <summary>
    /// Что мешает удалить аккаунт. Деньги и сделки должны быть закрыты: иначе кто-то останется без оплаты
    /// или без размещения, а деньги на кошельке пропадут.
    /// </summary>
    private async Task<Error?> DeletionBlockerAsync(Guid userId, CancellationToken cancellationToken)
    {
        var openOrders = await db.Orders.AnyAsync(
            o => (o.CompanyUserId == userId || o.BloggerUserId == userId)
                && (o.Status == OrderStatus.AwaitingBlogger || o.Status == OrderStatus.AwaitingPayment || o.Status == OrderStatus.Accepted
                    || o.Status == OrderStatus.Published || o.Status == OrderStatus.Disputed),
            cancellationToken);
        if (openOrders)
        {
            return AuthErrors.OpenOrders;
        }

        var paymentsInProgress = await db.Payouts.AnyAsync(p => p.UserId == userId && p.Status == PayoutStatus.Requested, cancellationToken)
            || await db.TopUps.AnyAsync(t => t.UserId == userId && t.Status == TopUpStatus.Pending, cancellationToken);
        if (paymentsInProgress)
        {
            return AuthErrors.PaymentsInProgress;
        }

        var hasMoney = await db.LedgerAccounts.AnyAsync(
            a => a.Kind == AccountKind.Wallet && a.OwnerId == userId && a.Balance != 0,
            cancellationToken);
        return hasMoney ? AuthErrors.BalanceNotEmpty : null;
    }

    private void CheckLegal(FieldErrors errors, string? termsVersion, string? privacyVersion)
    {
        if (!string.Equals(termsVersion, legalOptions.Value.TermsVersion, StringComparison.Ordinal))
        {
            errors.Add("acceptedTermsVersion", "Примите действующую версию пользовательского соглашения.");
        }

        if (!string.Equals(privacyVersion, legalOptions.Value.PrivacyVersion, StringComparison.Ordinal))
        {
            errors.Add("acceptedPrivacyVersion", "Примите действующую версию политики обработки данных.");
        }
    }

    private void AddConsents(Guid userId, string termsVersion, string privacyVersion, bool marketing, ClientInfo client, DateTimeOffset now)
    {
        db.UserConsents.Add(UserConsent.Accept(userId, LegalDocument.Terms, termsVersion, now, client.IpAddress));
        db.UserConsents.Add(UserConsent.Accept(userId, LegalDocument.Privacy, privacyVersion, now, client.IpAddress));
        if (marketing)
        {
            db.UserConsents.Add(UserConsent.Accept(userId, LegalDocument.Marketing, privacyVersion, now, client.IpAddress));
        }
    }

    private static MeResponse ToMe(User user) => new(
        user.Id,
        user.Email,
        (AccountRole)(int)user.Role,
        user.IsEmailConfirmed,
        user.TwoFactorEnabled,
        user.HasPassword);

    private static string NormalizeCode(string? code) =>
        (code ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal).Trim();

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private AuthSessionResponse IssueAccess(User user, Session session)
    {
        var (token, expiresIn) = accessTokens.Issue(user, session);
        return new AuthSessionResponse(token, expiresIn, ToMe(user));
    }

    private async Task<(AuthSessionResponse Session, RefreshTokenGrant Grant)> StartSessionAsync(
        User user,
        string authMethod,
        ClientInfo client,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var session = Session.Start(user.Id, authMethod, now, Options.SessionMaxLifetime, client.UserAgent, client.IpAddress);
        db.Sessions.Add(session);
        var grant = AddRefreshToken(session, now);
        await db.SaveChangesAsync(cancellationToken);
        return (IssueAccess(user, session), grant);
    }

    private RefreshTokenGrant AddRefreshToken(Session session, DateTimeOffset now)
    {
        var value = SecureTokens.Create();
        var expiresAt = now + Options.RefreshTokenLifetime;
        if (expiresAt > session.ExpiresAt)
        {
            expiresAt = session.ExpiresAt;
        }

        db.RefreshTokens.Add(RefreshToken.Issue(session.Id, SecureTokens.Hash(value), now, expiresAt));
        return new RefreshTokenGrant(value, expiresAt);
    }

    private string AddOneTimeToken(Guid userId, OneTimeTokenPurpose purpose, DateTimeOffset now, TimeSpan lifetime)
    {
        var value = SecureTokens.Create();
        db.OneTimeTokens.Add(OneTimeToken.Issue(userId, purpose, SecureTokens.Hash(value), now, lifetime));
        return value;
    }

    private async Task SendEmailConfirmationAsync(User user, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // Новая ссылка отменяет прежние: в почте работает только последнее письмо.
        await InvalidateOneTimeTokensAsync(user.Id, OneTimeTokenPurpose.EmailConfirmation, now, cancellationToken);
        var token = AddOneTimeToken(user.Id, OneTimeTokenPurpose.EmailConfirmation, now, Options.EmailConfirmationLifetime);
        emails.Enqueue(EmailTemplates.ConfirmEmail(user.Email, Options.FrontendBaseUrl, token, Options.EmailConfirmationLifetime));
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task NotifyExistingAccountAsync(User user, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (user.IsEmailConfirmed)
        {
            emails.Enqueue(EmailTemplates.AccountAlreadyExists(user.Email, Options.FrontendBaseUrl));
            await db.SaveChangesAsync(cancellationToken);
        }
        else
        {
            await SendEmailConfirmationAsync(user, now, cancellationToken);
        }
    }

    private Task<int> InvalidateOneTimeTokensAsync(Guid userId, OneTimeTokenPurpose purpose, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.OneTimeTokens
            .Where(t => t.UserId == userId && t.Purpose == purpose && t.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, (DateTimeOffset?)now), cancellationToken);

    private async Task<OneTimeToken?> FindUsableTokenAsync(
        string? value,
        OneTimeTokenPurpose purpose,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var hash = SecureTokens.Hash(value.Trim());
        var token = await db.OneTimeTokens
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.TokenHash == hash && t.Purpose == purpose, cancellationToken);

        return token is not null && token.CanBeUsed(now) ? token : null;
    }

    private async Task<bool> TryMarkUsedAsync(Guid tokenId, DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.OneTimeTokens
            .Where(t => t.Id == tokenId && t.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, (DateTimeOffset?)now), cancellationToken) == 1;

    private async Task<OneTimeToken?> ClaimOneTimeTokenAsync(
        string? value,
        OneTimeTokenPurpose purpose,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var token = await FindUsableTokenAsync(value, purpose, now, cancellationToken);
        return token is not null && await TryMarkUsedAsync(token.Id, now, cancellationToken) ? token : null;
    }

    private Task<int> RevokeSessionsAsync(
        Guid userId,
        Guid? exceptSessionId,
        string reason,
        DateTimeOffset now,
        CancellationToken cancellationToken) =>
        db.Sessions
            .Where(s => s.UserId == userId && s.RevokedAt == null && (exceptSessionId == null || s.Id != exceptSessionId))
            .ExecuteUpdateAsync(
                s => s
                    .SetProperty(x => x.RevokedAt, (DateTimeOffset?)now)
                    .SetProperty(x => x.RevokeReason, reason),
                cancellationToken);

    /// <summary>
    /// Повторное подтверждение паролем перед опасным действием. Неверный пароль считается
    /// неудачной попыткой входа: украденный access-токен не даёт подбирать пароль.
    /// </summary>
    private async Task<Result> ReauthenticateAsync(
        User user,
        string? password,
        string field,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (!user.HasPassword)
        {
            return Result.Failure(AuthErrors.PasswordNotSet);
        }

        if (user.IsLockedOut(now))
        {
            return Result.Failure(AuthErrors.LockedOut(user.LockoutRemaining(now)));
        }

        if (string.IsNullOrEmpty(password) || passwords.Verify(user.PasswordHash, password) == PasswordCheck.Invalid)
        {
            return Result.Failure(await RegisterFailedAttemptAsync(user, now, FieldErrors.Single(field, "Неверный пароль."), cancellationToken));
        }

        return Result.Success();
    }

    /// <summary>
    /// Вход в несуществующий аккаунт отвечает так же, как в настоящий: та же ошибка, то же время на хэш
    /// и та же блокировка после серии неудач — по ответу нельзя узнать, зарегистрирована ли почта.
    /// </summary>
    private async Task<Error> FailUnknownLoginAsync(string email, string password, CancellationToken cancellationToken)
    {
        if (!AuthValidation.IsValidEmail(email))
        {
            passwords.VerifyAgainstDummy(password);
            return AuthErrors.InvalidCredentials;
        }

        if (await unknownLockout.RemainingAsync(email, cancellationToken) is { } remaining)
        {
            return AuthErrors.LockedOut(remaining);
        }

        passwords.VerifyAgainstDummy(password);
        return await unknownLockout.RegisterFailureAsync(email, cancellationToken) is { } lockedFor
            ? AuthErrors.LockedOut(lockedFor)
            : AuthErrors.InvalidCredentials;
    }

    /// <summary>Пароль из базы утечек не принимаем. Проверяем, только когда остальное в пароле в порядке.</summary>
    private async Task CheckBreachedAsync(FieldErrors errors, string field, string? password, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(password) || errors.Has(field))
        {
            return;
        }

        if (await breached.IsBreachedAsync(password, cancellationToken) == true)
        {
            errors.Add(field, "Этот пароль есть в базах утёкших паролей — его подбирают первым. Придумайте другой.");
        }
    }

    private async Task<Error> RegisterFailedAttemptAsync(User user, DateTimeOffset now, Error error, CancellationToken cancellationToken)
    {
        var lockedNow = user.RegisterFailedLogin(now, Options.MaxFailedLoginAttempts, Options.LockoutDuration);
        await db.SaveChangesAsync(cancellationToken);

        if (!lockedNow)
        {
            return error;
        }

        LogLockedOut(logger, user.Id);
        return AuthErrors.LockedOut(user.LockoutRemaining(now));
    }

    private bool VerifySecondFactor(User user, string? code, DateTimeOffset now)
    {
        var normalized = NormalizeCode(code);
        if (normalized.Length == 0 || user.TwoFactorSecret is null)
        {
            return false;
        }

        if (normalized.Length == Totp.Digits && normalized.All(char.IsAsciiDigit))
        {
            var step = Totp.Verify(twoFactor.UnprotectSecret(user.TwoFactorSecret), normalized, now, user.LastTotpStep);
            if (step is null)
            {
                return false;
            }

            user.AcceptTotpStep(step.Value);
            return true;
        }

        return user.TryUseRecoveryCode(RecoveryCodes.Hash(normalized));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Зарегистрирован пользователь {UserId} с ролью {Role}")]
    private static partial void LogRegistered(ILogger logger, Guid userId, UserRole role);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Вход для пользователя {UserId} временно заблокирован после серии неудачных попыток")]
    private static partial void LogLockedOut(ILogger logger, Guid userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Пользователь {UserId} удалил аккаунт")]
    private static partial void LogAccountDeleted(ILogger logger, Guid userId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Повтор refresh-токена: сессия {SessionId} пользователя {UserId} отозвана")]
    private static partial void LogRefreshReuse(ILogger logger, Guid userId, Guid sessionId);
}
