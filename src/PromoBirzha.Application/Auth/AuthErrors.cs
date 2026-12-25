using PromoBirzha.SharedKernel;

namespace PromoBirzha.Application.Auth;

/// <summary>Коды ошибок входа. Фронт показывает текст по коду, поэтому коды не переименовываем.</summary>
public static class AuthErrors
{
    /// <summary>Одна и та же ошибка для «нет такой почты» и «неверный пароль»: аккаунты нельзя перебрать.</summary>
    public static readonly Error InvalidCredentials =
        Error.Unauthorized("auth.invalid_credentials", "Неверная почта или пароль.");

    public static readonly Error EmailNotConfirmed =
        Error.Forbidden("auth.email_not_confirmed", "Подтвердите почту: ссылка в письме, которое мы отправили при регистрации.");

    public static readonly Error ChallengeInvalid =
        Error.Unauthorized("auth.challenge_invalid", "Время на ввод кода вышло. Войдите заново.");

    public static readonly Error InvalidCode =
        Error.Unauthorized("auth.invalid_code", "Неверный код. Проверьте время на телефоне или введите код восстановления.");

    public static readonly Error TokenInvalid =
        Error.Validation("auth.token_invalid", "Ссылка недействительна или устарела. Запросите новое письмо.");

    public static readonly Error RefreshInvalid =
        Error.Unauthorized("auth.refresh_invalid", "Сессия закончилась. Войдите заново.");

    public static readonly Error RefreshReused =
        Error.Unauthorized("auth.refresh_reused", "Сессия закончилась. Войдите заново.");

    public static readonly Error SessionNotFound =
        Error.NotFound("auth.session_not_found", "Сессия не найдена.");

    public static readonly Error UserNotFound =
        Error.NotFound("auth.user_not_found", "Учётная запись не найдена.");

    public static readonly Error TwoFactorAlreadyEnabled =
        Error.Conflict("auth.2fa_already_enabled", "Двухфакторная защита уже включена.");

    public static readonly Error TwoFactorSetupNotStarted =
        Error.Conflict("auth.2fa_setup_not_started", "Сначала получите секрет для приложения-аутентификатора.");

    public static readonly Error TwoFactorNotEnabled =
        Error.Conflict("auth.2fa_not_enabled", "Двухфакторная защита не включена.");

    public static readonly Error TwoFactorRequiredForRole =
        Error.Forbidden("auth.2fa_required_for_role", "Администраторам и модераторам нельзя отключать двухфакторную защиту.");

    public static readonly Error EmailTaken =
        Error.Conflict("auth.email_taken", "Эта почта уже занята другим аккаунтом.");

    public static readonly Error StaffCannotDelete =
        Error.Forbidden("account.staff_cannot_delete", "Аккаунт администратора или модератора удаляет администратор, а не владелец.");

    public static readonly Error OpenOrders =
        Error.Conflict("account.open_orders", "Есть незакрытые заказы или спор. Дождитесь, когда они закончатся, и удалите аккаунт.");

    public static readonly Error BalanceNotEmpty =
        Error.Conflict("account.balance_not_empty", "На кошельке остались деньги. Выведите их, потом удаляйте аккаунт.");

    public static readonly Error PaymentsInProgress =
        Error.Conflict("account.payments_in_progress", "Идёт пополнение или вывод. Дождитесь, когда оно закончится.");

    public static readonly Error GoogleDisabled =
        Error.NotFound("auth.google_disabled", "Вход через Google сейчас выключен. Войдите по почте и паролю.");

    public static readonly Error PasswordNotSet = Error.Conflict(
        "auth.password_not_set", "У аккаунта ещё нет пароля: вы входите через Google. Задайте пароль по ссылке из письма.");

    public static Error LockedOut(TimeSpan retryAfter) =>
        Error.TooManyRequests("auth.locked_out", "Слишком много неудачных попыток. Вход временно закрыт.", retryAfter);
}
