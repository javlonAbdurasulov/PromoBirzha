using PromoBirzha.SharedKernel;

namespace PromoBirzha.Application.Auth;

/// <summary>Сценарии входа и учётной записи. Реализация — в Infrastructure (база, хэши, токены).</summary>
public interface IAuthService
{
    Task<Result> RegisterAsync(RegisterRequest request, ClientInfo client, CancellationToken cancellationToken);

    Task<Result> ConfirmEmailAsync(TokenRequest request, CancellationToken cancellationToken);

    Task<Result> ResendConfirmationAsync(EmailRequest request, CancellationToken cancellationToken);

    Task<Result<LoginOutcome>> LoginAsync(LoginRequest request, ClientInfo client, CancellationToken cancellationToken);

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
}
