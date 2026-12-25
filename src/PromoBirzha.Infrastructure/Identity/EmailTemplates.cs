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

    public static EmailMessage GoogleLinked(string to) => new(
        to,
        "К ПромоБирже подключён вход через Google",
        """
        Здравствуйте!

        В вашу учётную запись в ПромоБирже только что вошли через Google с этой же почтой. Дальше можно входить и так, и по паролю.
        Если это были не вы, смените пароль в Google: у кого-то есть доступ к вашей почте.
        """);

    public static EmailMessage AccountDeleted(string to) => new(
        to,
        "Аккаунт в ПромоБирже удалён",
        """
        Здравствуйте!

        Ваш аккаунт в ПромоБирже удалён: профиль убран из каталога, имя, описание и фото стёрты, все устройства отключены.
        Сделки, платежи и чеки мы храним столько, сколько требует закон об учёте, — без связи с этой почтой.
        Если вы аккаунт не удаляли, ответьте на это письмо.
        """);

    public static EmailMessage TwoFactorChanged(string to, bool enabled) => new(
        to,
        enabled ? "Двухфакторная защита включена" : "Двухфакторная защита отключена",
        $"""
        Здравствуйте!

        В вашей учётной записи ПромоБиржи {(enabled ? "включили" : "отключили")} вход с кодом из приложения.
        Если это были не вы, смените пароль и напишите в поддержку.
        """);

    public static EmailMessage ConfirmEmailChange(string to, string frontendBaseUrl, string token, TimeSpan lifetime) => new(
        to,
        "Подтвердите новую почту в ПромоБирже",
        $"""
        Здравствуйте!

        Чтобы входить в ПромоБиржу с этой почтой, откройте ссылку:
        {Link(frontendBaseUrl, "confirm-email-change", token)}

        Ссылка действует {Describe(lifetime)}. Если вы ничего не меняли, просто удалите письмо — почта останется прежней.
        """);

    public static EmailMessage EmailChangeRequested(string to, string newEmail) => new(
        to,
        "Запрос на смену почты в ПромоБирже",
        $"""
        Здравствуйте!

        Для вашей учётной записи запросили смену почты на {MaskEmail(newEmail)}. Почта сменится, только когда по ссылке
        в письме на новый адрес перейдут.

        Если это были не вы, смените пароль: запрос подтверждали вашим паролем.
        """);

    public static EmailMessage EmailChangeTaken(string to) => new(
        to,
        "Попытка привязать вашу почту в ПромоБирже",
        """
        Здравствуйте!

        Кто-то попытался привязать эту почту к другой учётной записи ПромоБиржи. Почта уже ваша, ничего не изменилось.
        """);

    public static EmailMessage EmailChanged(string to, string newEmail) => new(
        to,
        "Почта в ПромоБирже изменена",
        $"""
        Здравствуйте!

        Теперь вход в ПромоБиржу — по адресу {MaskEmail(newEmail)}. Все устройства отключены.
        Если это были не вы, срочно напишите в поддержку.
        """);

    /// <summary>«d***@example.com»: старому адресу не раскрываем новый целиком.</summary>
    private static string MaskEmail(string email)
    {
        var at = email.IndexOf('@', StringComparison.Ordinal);
        return at <= 1 ? "***" + email[Math.Max(at, 0)..] : email[0] + "***" + email[at..];
    }

    private static string Link(string frontendBaseUrl, string path, string token) =>
        $"{frontendBaseUrl.TrimEnd('/')}/{path}#token={token}";

    private static string Describe(TimeSpan lifetime) =>
        lifetime.TotalHours >= 1 ? $"{(int)lifetime.TotalHours} ч" : $"{(int)lifetime.TotalMinutes} мин";
}
