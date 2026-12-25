using PromoBirzha.Domain.Abstractions;

namespace PromoBirzha.Domain.Users;

/// <summary>
/// Учётная запись. Здесь только правила входа: блокировка, подтверждение почты, 2FA.
/// Профиль блогера и компании — отдельные агрегаты (фаза 1б).
/// Криптография (хэши, шифрование секрета 2FA) — в Infrastructure, сюда приходят готовые строки.
/// </summary>
public sealed class User : Entity
{
    private User()
    {
    }

    private User(string email, string passwordHash, UserRole role, DateTimeOffset now)
    {
        Email = email;
        PasswordHash = passwordHash;
        Role = role;
        CreatedAt = now;
        SecurityStamp = Guid.NewGuid();
    }

    /// <summary>Нормализованный адрес: без пробелов по краям, в нижнем регистре.</summary>
    public string Email { get; private set; } = string.Empty;

    public string PasswordHash { get; private set; } = string.Empty;

    /// <summary>false — аккаунт создан через Google и пароля ещё нет: в <see cref="PasswordHash"/> хэш случайной строки (ADR 0042).</summary>
    public bool HasPassword { get; private set; } = true;

    /// <summary>Постоянный номер аккаунта Google (sub). Почта в Google может смениться, номер — нет.</summary>
    public string? GoogleSubject { get; private set; }

    public UserRole Role { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? EmailConfirmedAt { get; private set; }

    /// <summary>Меняется при смене пароля и настроек 2FA: старые коды входа перестают работать.</summary>
    public Guid SecurityStamp { get; private set; }

    public int FailedLoginCount { get; private set; }

    public DateTimeOffset? LockoutEndsAt { get; private set; }

    public bool TwoFactorEnabled { get; private set; }

    /// <summary>Секрет TOTP в зашифрованном виде.</summary>
    public string? TwoFactorSecret { get; private set; }

    /// <summary>Секрет, который пользователь ещё не подтвердил кодом из приложения.</summary>
    public string? PendingTwoFactorSecret { get; private set; }

    /// <summary>Последний принятый 30-секундный шаг TOTP: один и тот же код нельзя использовать дважды.</summary>
    public long? LastTotpStep { get; private set; }

    /// <summary>Хэши одноразовых кодов восстановления. Сами коды пользователь видит один раз.</summary>
    public List<string> RecoveryCodeHashes { get; private set; } = [];

    public bool IsEmailConfirmed => EmailConfirmedAt is not null;

    /// <summary>Админы и модераторы: для них 2FA обязательна.</summary>
    public bool IsStaff => Role is UserRole.Admin or UserRole.Moderator;

    /// <summary>Самостоятельно можно зарегистрироваться только блогером или компанией.</summary>
    public static User Register(string normalizedEmail, string passwordHash, UserRole role, DateTimeOffset now)
    {
        if (role is not (UserRole.Blogger or UserRole.Company))
        {
            throw new ArgumentException("При регистрации доступны только роли блогера и компании.", nameof(role));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedEmail);
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        return new User(normalizedEmail, passwordHash, role, now);
    }

    /// <summary>Регистрация через Google: почту Google уже проверил, пароля нет.</summary>
    public static User RegisterWithGoogle(string normalizedEmail, string googleSubject, string unusablePasswordHash, UserRole role, DateTimeOffset now)
    {
        var user = Register(normalizedEmail, unusablePasswordHash, role, now);
        user.HasPassword = false;
        user.LinkGoogle(googleSubject);
        user.ConfirmEmail(now);
        return user;
    }

    /// <summary>
    /// Почту при регистрации так и не подтвердили, а теперь пришёл её настоящий владелец через Google. Пароль и роль
    /// задавал неизвестно кто — их заменяем, иначе он вошёл бы в чужой аккаунт.
    /// </summary>
    public void ClaimWithGoogle(string googleSubject, string unusablePasswordHash, UserRole role, DateTimeOffset now)
    {
        if (IsEmailConfirmed || role is not (UserRole.Blogger or UserRole.Company))
        {
            throw new InvalidOperationException("Занять можно только аккаунт с неподтверждённой почтой.");
        }

        ChangePassword(unusablePasswordHash);
        HasPassword = false;
        Role = role;
        LinkGoogle(googleSubject);
        ConfirmEmail(now);
    }

    public void LinkGoogle(string googleSubject)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(googleSubject);
        GoogleSubject = googleSubject;
    }

    public void ConfirmEmail(DateTimeOffset now) => EmailConfirmedAt ??= now;

    public bool IsLockedOut(DateTimeOffset now) => LockoutEndsAt is { } end && end > now;

    public TimeSpan LockoutRemaining(DateTimeOffset now) =>
        LockoutEndsAt is { } end && end > now ? end - now : TimeSpan.Zero;

    /// <summary>
    /// Неудачная попытка входа или повторного подтверждения. После <paramref name="maxAttempts"/> подряд
    /// вход закрывается на <paramref name="lockoutDuration"/>, счётчик начинается заново.
    /// </summary>
    /// <returns><c>true</c>, если эта попытка включила блокировку.</returns>
    public bool RegisterFailedLogin(DateTimeOffset now, int maxAttempts, TimeSpan lockoutDuration)
    {
        FailedLoginCount++;
        if (FailedLoginCount < maxAttempts)
        {
            return false;
        }

        FailedLoginCount = 0;
        LockoutEndsAt = now + lockoutDuration;
        return true;
    }

    public void RegisterSuccessfulLogin()
    {
        FailedLoginCount = 0;
        LockoutEndsAt = null;
    }

    /// <summary>Новый пароль: снимаем блокировку и меняем штамп безопасности.</summary>
    public void ChangePassword(string newPasswordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newPasswordHash);
        PasswordHash = newPasswordHash;
        HasPassword = true;
        SecurityStamp = Guid.NewGuid();
        RegisterSuccessfulLogin();
    }

    /// <summary>Новая почта подтверждена ссылкой из письма на неё же. Старые коды входа больше не действуют.</summary>
    public void ChangeEmail(string normalizedEmail, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedEmail);
        Email = normalizedEmail;
        EmailConfirmedAt = now;
        SecurityStamp = Guid.NewGuid();
    }

    /// <summary>Тот же пароль, но хэш пересчитан более стойкими параметрами.</summary>
    public void RehashPassword(string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);
        PasswordHash = passwordHash;
    }

    public void BeginTwoFactorSetup(string protectedSecret)
    {
        if (TwoFactorEnabled)
        {
            throw new InvalidOperationException("2FA уже включена.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(protectedSecret);
        PendingTwoFactorSecret = protectedSecret;
    }

    public void EnableTwoFactor(long acceptedStep, IEnumerable<string> recoveryCodeHashes)
    {
        if (PendingTwoFactorSecret is null)
        {
            throw new InvalidOperationException("Нет секрета, ожидающего подтверждения.");
        }

        TwoFactorSecret = PendingTwoFactorSecret;
        PendingTwoFactorSecret = null;
        TwoFactorEnabled = true;
        LastTotpStep = acceptedStep;
        RecoveryCodeHashes = recoveryCodeHashes.ToList();
        SecurityStamp = Guid.NewGuid();
    }

    public void DisableTwoFactor()
    {
        TwoFactorEnabled = false;
        TwoFactorSecret = null;
        PendingTwoFactorSecret = null;
        LastTotpStep = null;
        RecoveryCodeHashes = [];
        SecurityStamp = Guid.NewGuid();
    }

    public void AcceptTotpStep(long step)
    {
        if (LastTotpStep is { } last && step <= last)
        {
            throw new InvalidOperationException("Этот код уже использован.");
        }

        LastTotpStep = step;
    }

    /// <summary>Код восстановления одноразовый: после использования его хэш удаляется.</summary>
    public bool TryUseRecoveryCode(string codeHash)
    {
        if (!RecoveryCodeHashes.Contains(codeHash, StringComparer.Ordinal))
        {
            return false;
        }

        // Новый список, а не Remove: так EF Core гарантированно увидит изменение массива.
        RecoveryCodeHashes = RecoveryCodeHashes.Where(h => !string.Equals(h, codeHash, StringComparison.Ordinal)).ToList();
        return true;
    }

    /// <summary>Назначение ролей появится в админке. Сейчас — для тестов и ручной настройки.</summary>
    public void ChangeRole(UserRole role) => Role = role;

    /// <summary>Когда владелец удалил аккаунт; null — аккаунт действует.</summary>
    public DateTimeOffset? DeletedAt { get; private set; }

    public bool IsDeleted => DeletedAt is not null;

    /// <summary>
    /// Удаление по просьбе владельца. Строку не стираем — на неё ссылаются сделки и проводки, которые
    /// храним для учёта. Почта меняется на заглушку (адрес можно зарегистрировать заново), пароль — на хэш
    /// случайной строки, 2FA и коды восстановления стираются. Войти в такой аккаунт нельзя.
    /// </summary>
    public void Delete(string placeholderEmail, string unusablePasswordHash, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(placeholderEmail);
        ArgumentException.ThrowIfNullOrWhiteSpace(unusablePasswordHash);

        DisableTwoFactor();
        Email = placeholderEmail;
        PasswordHash = unusablePasswordHash;
        GoogleSubject = null;
        FailedLoginCount = 0;
        LockoutEndsAt = null;
        DeletedAt = now;
    }

    /// <summary>Адрес-заглушка удалённого аккаунта: домен .invalid не существует, писем туда не будет.</summary>
    public static string DeletedEmail(Guid userId) => $"deleted-{userId:N}@deleted.invalid";
}
