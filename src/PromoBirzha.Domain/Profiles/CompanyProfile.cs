using PromoBirzha.Domain.Abstractions;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Profiles;

/// <summary>Профиль компании-заказчика. Реквизиты для договора и оплаты появятся вместе с платежами.</summary>
public sealed class CompanyProfile : Entity
{
    public const int NameMaxLength = 120;
    public const int IndustryMaxLength = 60;
    public const int WebsiteMaxLength = 200;
    public const int CityMaxLength = 80;
    public const int AboutMaxLength = 1000;
    public const int LegalNameMaxLength = 200;
    public const int TinLength = 9;

    private CompanyProfile()
    {
    }

    private CompanyProfile(Guid userId, DateTimeOffset now)
    {
        UserId = userId;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid UserId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string Industry { get; private set; } = string.Empty;

    public string? Website { get; private set; }

    public string? City { get; private set; }

    public string? About { get; private set; }

    /// <summary>Телефон для связи в формате +998XXXXXXXXX. Без него компания не отправит заявку блогеру (ADR 0022).</summary>
    public string? Phone { get; private set; }

    /// <summary>Обычный бюджет на одну рекламу — помогает блогерам понять заказчика. Необязателен.</summary>
    public long? TypicalBudgetMinor { get; private set; }

    public string? TypicalBudgetCurrency { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public uint Version { get; private set; }

    /// <summary>Юридическое название для закрывающих документов: «ООО "Kofe Lab"». Необязательно, пока не нужны документы.</summary>
    public string? LegalName { get; private set; }

    /// <summary>ИНН (STIR) — 9 цифр. Для счетов-фактур и актов.</summary>
    public string? Tin { get; private set; }

    public void SetRequisites(string? legalName, string? tin, DateTimeOffset now)
    {
        LegalName = legalName;
        Tin = tin;
        UpdatedAt = now;
    }

    /// <summary>Логотип — проверенный файл; null — без логотипа.</summary>
    public Guid? LogoFileId { get; private set; }

    public void SetLogo(Guid? fileId, DateTimeOffset now)
    {
        LogoFileId = fileId;
        UpdatedAt = now;
    }

    public Money? TypicalBudget => TypicalBudgetMinor is { } amount && TypicalBudgetCurrency is { } code
        ? Money.Create(amount, Currency.FromCode(code).Value)
        : null;

    public static CompanyProfile Create(Guid userId, DateTimeOffset now) => new(userId, now);

    /// <summary>Аккаунт удалён: всё о компании стирается, в прошлых сделках остаётся название на момент заказа.</summary>
    public void Anonymize(DateTimeOffset now)
    {
        Name = BloggerProfile.DeletedName;
        Industry = string.Empty;
        Website = null;
        City = null;
        About = null;
        Phone = null;
        TypicalBudgetMinor = null;
        TypicalBudgetCurrency = null;
        LegalName = null;
        Tin = null;
        LogoFileId = null;
        UpdatedAt = now;
    }

    public void Update(string name, string industry, string? website, string? city, string? about, Money? typicalBudget, DateTimeOffset now, string? phone = null)
    {
        Name = name;
        Phone = phone;
        Industry = industry;
        Website = website;
        City = city;
        About = about;
        TypicalBudgetMinor = typicalBudget?.MinorUnits;
        TypicalBudgetCurrency = typicalBudget?.Currency.Code;
        UpdatedAt = now;
    }
}
