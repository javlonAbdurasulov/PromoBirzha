using PromoBirzha.Domain.Abstractions;

namespace PromoBirzha.Domain.Users;

public enum LegalDocument
{
    /// <summary>Пользовательское соглашение (оферта).</summary>
    Terms = 1,

    /// <summary>Политика обработки персональных данных.</summary>
    Privacy = 2,

    /// <summary>Согласие на рекламные рассылки. Отдельно от остальных и необязательно.</summary>
    Marketing = 3,
}

/// <summary>Согласие с документом: какая версия, когда и с какого адреса. Записи не меняются и не удаляются.</summary>
public sealed class UserConsent : Entity
{
    public const int VersionMaxLength = 32;

    private UserConsent()
    {
    }

    private UserConsent(Guid userId, LegalDocument document, string version, DateTimeOffset acceptedAt, string? ipAddress)
    {
        UserId = userId;
        Document = document;
        Version = version;
        AcceptedAt = acceptedAt;
        IpAddress = ipAddress is { Length: > Session.IpAddressMaxLength } ? ipAddress[..Session.IpAddressMaxLength] : ipAddress;
    }

    public Guid UserId { get; private set; }

    public LegalDocument Document { get; private set; }

    public string Version { get; private set; } = string.Empty;

    public DateTimeOffset AcceptedAt { get; private set; }

    public string? IpAddress { get; private set; }

    public static UserConsent Accept(Guid userId, LegalDocument document, string version, DateTimeOffset now, string? ipAddress)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        return new UserConsent(userId, document, version, now, ipAddress);
    }
}
