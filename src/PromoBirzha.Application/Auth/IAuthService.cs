using PromoBirzha.SharedKernel;

namespace PromoBirzha.Application.Auth;

/// <summary>Сценарии входа и учётной записи. Реализация — в Infrastructure (база, хэши, токены).</summary>
public interface IAuthService
{
    Task<Result> RegisterAsync(RegisterRequest request, ClientInfo client, CancellationToken cancellationToken);

    Task<Result> ConfirmEmailAsync(TokenRequest request, CancellationToken cancellationToken);

    Task<Result> ResendConfirmationAsync(EmailRequest request, CancellationToken cancellationToken);

    Task<Result<LoginOutcome>> LoginAsync(LoginRequest request, ClientInfo client, CancellationToken cancellationToken);

    AuthProvidersResponse GetProviders();

    /// <summary>Вход и регистрация через Google (ADR 0042): куда отправить человека и что запомнить до его возвращения.</summary>
    Result<GoogleStart> StartGoogle(StartGoogleRequest request);

    /// <summary>Человек вернулся от Google. <paramref name="sealedState"/> — из cookie, остальное — из адреса.</summary>
    Task<GoogleOutcome> FinishGoogleAsync(string? sealedState, string? state, string? code, string? error, ClientInfo client, CancellationToken cancellationToken);

    Task<Result<LoginOutcome>> LoginWithSecondFactorAsync(LoginTwoFactorRequest request, ClientInfo client, CancellationToken cancellationToken);

    Task<Result<RefreshOutcome>> RefreshAsync(string? refreshToken, CancellationToken cancellationToken);

    Task LogoutAsync(string? refreshToken, CancellationToken cancellationToken);

    Task<Result> ForgotPasswordAsync(EmailRequest request, CancellationToken cancellationToken);

    Task<Result> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken);

    Task<Result> ChangePasswordAsync(Guid userId, Guid sessionId, ChangePasswordRequest request, CancellationToken cancellationToken);

    Task<Result> ChangeEmailAsync(Guid userId, ChangeEmailRequest request, CancellationToken cancellationToken);

    Task<Result> ConfirmEmailChangeAsync(TokenRequest request, CancellationToken cancellationToken);

    Task<Result<MeResponse>> GetMeAsync(Guid userId, CancellationToken cancellationToken);

    Task<IReadOnlyList<SessionResponse>> GetSessionsAsync(Guid userId, Guid currentSessionId, CancellationToken cancellationToken);

    Task<Result> RevokeSessionAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken);

    Task RevokeAllSessionsAsync(Guid userId, CancellationToken cancellationToken);

    Task<Result<TwoFactorSetupResponse>> BeginTwoFactorSetupAsync(Guid userId, PasswordRequest request, CancellationToken cancellationToken);

    Task<Result<TwoFactorEnabledResponse>> EnableTwoFactorAsync(Guid userId, TwoFactorCodeRequest request, CancellationToken cancellationToken);

    Task<Result> DisableTwoFactorAsync(Guid userId, DisableTwoFactorRequest request, CancellationToken cancellationToken);

    LegalVersionsResponse GetLegalVersions();

    /// <summary>Какие версии документов принял пользователь и нужно ли принять новые.</summary>
    Task<Result<LegalStatusResponse>> GetLegalStatusAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Принять действующие редакции оферты и политики (после их смены).</summary>
    Task<Result<LegalStatusResponse>> AcceptLegalAsync(Guid userId, AcceptLegalRequest request, ClientInfo client, CancellationToken cancellationToken);

    /// <summary>Всё, что мы храним о человеке, одним JSON-файлом (закон о персональных данных, право на доступ).</summary>
    Task<Result<AccountExportFile>> ExportAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Удалить свой аккаунт: пароль (и код, если включена 2FA), без открытых сделок и денег на кошельке.</summary>
    Task<Result> DeleteAccountAsync(Guid userId, DeleteAccountRequest request, CancellationToken cancellationToken);
}
