using System.Text.Json.Serialization;
using PromoBirzha.Application.Common;

namespace PromoBirzha.Application.Auth;

// Входные и выходные DTO отдельно от сущностей: лишние поля (role, rating) во входящем JSON
// просто некуда записать — защита от mass assignment.

/// <summary>Кем регистрируется пользователь. Админов и модераторов назначают, а не регистрируют.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<AccountType>))]
public enum AccountType
{
    Blogger = 1,
    Company = 2,
}

[JsonConverter(typeof(CamelCaseEnumConverter<AccountRole>))]
public enum AccountRole
{
    Blogger = 1,
    Company = 2,
    Moderator = 3,
    Admin = 4,
}

/// <summary>
/// Регистрация. <c>acceptMarketing</c> — отдельное необязательное согласие на рекламные рассылки:
/// без него аккаунт работает так же.
/// </summary>
public sealed record RegisterRequest(
    string Email,
    string Password,
    AccountType AccountType,
    string AcceptedTermsVersion,
    string AcceptedPrivacyVersion,
    bool AcceptMarketing = false);

public sealed record LoginRequest(string Email, string Password);

/// <summary>Второй шаг входа: токен из ответа на первый шаг и код из приложения или код восстановления.</summary>
public sealed record LoginTwoFactorRequest(string ChallengeToken, string Code);

public sealed record EmailRequest(string Email);

public sealed record TokenRequest(string Token);

public sealed record ResetPasswordRequest(string Token, string NewPassword);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

/// <summary>Смена почты: подтверждение паролем, ссылка уходит на новый адрес.</summary>
public sealed record ChangeEmailRequest(string Password, string NewEmail);

public sealed record PasswordRequest(string Password);

public sealed record TwoFactorCodeRequest(string Code);

public sealed record DisableTwoFactorRequest(string Password, string Code);

public sealed record MeResponse(
    Guid Id,
    string Email,
    AccountRole Role,
    bool EmailConfirmed,
    bool TwoFactorEnabled);

/// <summary>
/// Access-токен живёт в памяти фронта и уходит в заголовке Authorization.
/// Refresh-токен в тело не попадает никогда — только в cookie HttpOnly.
/// </summary>
public sealed record AuthSessionResponse(
    string AccessToken,
    int AccessTokenExpiresIn,
    MeResponse User);

/// <summary>
/// Ответ на вход. Если включена 2FA: <c>twoFactorRequired = true</c> и <c>challengeToken</c>
/// на 5 минут, а <c>session</c> пустая. Иначе — наоборот.
/// </summary>
public sealed record LoginResponse(
    bool TwoFactorRequired,
    string? ChallengeToken,
    AuthSessionResponse? Session);

public sealed record SessionResponse(
    Guid Id,
    DateTime CreatedAt,
    DateTime LastSeenAt,
    string? UserAgent,
    string? IpAddress,
    bool Current);

/// <summary>Секрет для приложения-аутентификатора: строкой и ссылкой otpauth:// для QR-кода.</summary>
public sealed record TwoFactorSetupResponse(string Secret, string OtpauthUri);

/// <summary>Коды восстановления показываются один раз — сохранить их должен пользователь.</summary>
public sealed record TwoFactorEnabledResponse(IReadOnlyList<string> RecoveryCodes);

public sealed record LegalVersionsResponse(string TermsVersion, string PrivacyVersion);

/// <summary>
/// Действующие версии и те, что человек принял последними. UpdateRequired — оферта или политика сменились:
/// фронт просит принять новые, прежде чем пускать дальше.
/// </summary>
public sealed record LegalStatusResponse(
    string TermsVersion,
    string PrivacyVersion,
    string? AcceptedTermsVersion,
    string? AcceptedPrivacyVersion,
    bool UpdateRequired);

/// <summary>Номера версий, которые человек видел, когда нажимал «Принимаю».</summary>
public sealed record AcceptLegalRequest(string TermsVersion, string PrivacyVersion);

/// <summary>Code нужен, только если включена двухфакторная защита.</summary>
public sealed record DeleteAccountRequest(string Password, string? Code);

/// <summary>Откуда пришёл запрос: для списка сессий и журнала согласий.</summary>
public sealed record ClientInfo(string? UserAgent, string? IpAddress);

/// <summary>Новый refresh-токен: API кладёт его в cookie и никуда больше.</summary>
public sealed record RefreshTokenGrant(string Token, DateTimeOffset ExpiresAt);

public sealed record LoginOutcome(LoginResponse Response, RefreshTokenGrant? RefreshToken);

/// <summary>
/// <see cref="RefreshToken"/> пустой, когда старый токен пришёл повторно в окне гонки вкладок:
/// новый токен уже выдан первой вкладке и лежит в cookie браузера.
/// </summary>
public sealed record RefreshOutcome(AuthSessionResponse Response, RefreshTokenGrant? RefreshToken);

/// <summary>Выгрузка своих данных: готовый JSON-файл и имя, под которым его скачать.</summary>
public sealed record AccountExportFile(byte[] Content, string FileName);
