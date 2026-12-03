using PromoBirzha.Application.Abstractions;

namespace PromoBirzha.Infrastructure.Identity;

/// <summary>
/// Тексты писем. Токен — во фрагменте ссылки (после #): браузер не отправляет фрагмент на сервер,
/// поэтому токен не попадает в логи веб-сервера, прокси и в заголовок Referer.
/// </summary>
internal static class EmailTemplates
{
    public static EmailMessage ConfirmEmail(string to, string frontendBaseUrl, string token, TimeSpan lifetime) => new(
        to,
        "Подтвердите почту в ПромоБирже",
        $"""
        Здравствуйте!

        Чтобы закончить регистрацию в ПромоБирже, откройте ссылку:
        {Link(frontendBaseUrl, "confirm-email", token)}

        Ссылка действует {Describe(lifetime)}. Если вы не регистрировались, просто удалите письмо.
        """);

    public static EmailMessage AccountAlreadyExists(string to, string frontendBaseUrl) => new(
        to,
        "Попытка регистрации в ПромоБирже",
        $"""
        Здравствуйте!

        Кто-то попытался зарегистрироваться в ПромоБирже с этой почтой, но учётная запись уже есть.
        Если это были вы и забыли пароль, восстановите его: {frontendBaseUrl.TrimEnd('/')}/forgot-password

        Если это были не вы, ничего делать не нужно: без доступа к почте войти нельзя.
        """);

    public static EmailMessage ResetPassword(string to, string frontendBaseUrl, string token, TimeSpan lifetime) => new(
        to,
        "Восстановление пароля в ПромоБирже",
        $"""
        Здравствуйте!

        Чтобы задать новый пароль, откройте ссылку:
        {Link(frontendBaseUrl, "reset-password", token)}

        Ссылка действует {Describe(lifetime)} и сработает один раз. После смены пароля мы выйдем со всех устройств.
        Если вы не просили восстановить пароль, просто удалите письмо.
        """);

    public static EmailMessage PasswordChanged(string to) => new(
        to,
        "Пароль в ПромоБирже изменён",
        """
        Здравствуйте!

        Пароль от вашей учётной записи в ПромоБирже только что изменили, другие устройства отключены.
        Если это были не вы, сразу восстановите пароль через «Забыли пароль?» на странице входа.
        """);

    public static EmailMessage TwoFactorChanged(string to, bool enabled) => new(
        to,
        enabled ? "Двухфакторная защита включена" : "Двухфакторная защита отключена",
        $"""
        Здравствуйте!

        В вашей учётной записи ПромоБиржи {(enabled ? "включили" : "отключили")} вход с кодом из приложения.
        Если это были не вы, смените пароль и напишите в поддержку.
        """);

    private static string Link(string frontendBaseUrl, string path, string token) =>
        $"{frontendBaseUrl.TrimEnd('/')}/{path}#token={token}";

    private static string Describe(TimeSpan lifetime) =>
        lifetime.TotalHours >= 1 ? $"{(int)lifetime.TotalHours} ч" : $"{(int)lifetime.TotalMinutes} мин";
}
