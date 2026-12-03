using Microsoft.AspNetCore.Identity;

namespace PromoBirzha.Infrastructure.Identity;

public enum PasswordCheck
{
    Invalid,
    Valid,
    ValidNeedsRehash,
}

/// <summary>
/// Хэширование паролей через PasswordHasher из ASP.NET Core Identity (PBKDF2-HMAC-SHA512, 100 000 итераций, соль).
/// Без остальной Identity: пользователи, роли и токены у нас свои.
/// </summary>
public sealed class PasswordHashing
{
    // Пользователь в PasswordHasher не участвует в вычислении, поэтому параметр типа — сам этот класс.
    private readonly PasswordHasher<PasswordHashing> _hasher = new();
    private readonly Lazy<string> _timingHash;

    public PasswordHashing()
    {
        _timingHash = new Lazy<string>(() => Hash(SecureTokens.Create()));
    }

    public string Hash(string password) => _hasher.HashPassword(this, password);

    public PasswordCheck Verify(string passwordHash, string password) =>
        _hasher.VerifyHashedPassword(this, passwordHash, password) switch
        {
            PasswordVerificationResult.Success => PasswordCheck.Valid,
            PasswordVerificationResult.SuccessRehashNeeded => PasswordCheck.ValidNeedsRehash,
            _ => PasswordCheck.Invalid,
        };

    /// <summary>
    /// Проверка пароля против случайного хэша, когда пользователя нет: ответ занимает
    /// столько же времени, и по задержке нельзя понять, зарегистрирована ли почта.
    /// </summary>
    public void VerifyAgainstDummy(string password) =>
        _ = _hasher.VerifyHashedPassword(this, _timingHash.Value, password);
}
