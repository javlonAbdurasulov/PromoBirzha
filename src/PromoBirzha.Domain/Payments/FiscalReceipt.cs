using PromoBirzha.Domain.Abstractions;

namespace PromoBirzha.Domain.Payments;

public enum FiscalReceiptKind
{
    /// <summary>Чек оплаты.</summary>
    Sale = 1,

    /// <summary>Чек возврата — налоговая формирует его отдельно от чека оплаты.</summary>
    Refund = 2,
}

public enum FiscalReceiptStatus
{
    /// <summary>Ждём регистрации у оператора фискальных данных (через платёжную систему).</summary>
    Pending = 1,

    /// <summary>Click: позиции отправлены, ссылки на чек ещё нет.</summary>
    Submitted = 2,

    /// <summary>Чек зарегистрирован, есть ссылка (QR) на ofd.soliq.uz.</summary>
    Registered = 3,

    /// <summary>Регистрация не удалась — нужен разбор сотрудником.</summary>
    Failed = 4,
}

/// <summary>
/// Фискальный чек по оплате или возврату пополнения. Чек регистрирует платёжная система у оператора фискальных
/// данных; мы храним его реквизиты не меньше 5 лет (требование к маркетплейсам) и показываем ссылку компании.
/// Строки не удаляются: уборки для этой таблицы нет.
/// </summary>
public sealed class FiscalReceipt : Entity
{
    public const int TextMaxLength = 500;
    public const int ShortMaxLength = 64;

    private FiscalReceipt()
    {
    }

    private FiscalReceipt(Guid providerPaymentId, Guid topUpId, PaymentProvider provider, FiscalReceiptKind kind, long amountMinor, DateTimeOffset now)
    {
        ProviderPaymentId = providerPaymentId;
        TopUpId = topUpId;
        Provider = provider;
        Kind = kind;
        AmountMinor = amountMinor;
        Status = FiscalReceiptStatus.Pending;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid ProviderPaymentId { get; private set; }

    public Guid TopUpId { get; private set; }

    public PaymentProvider Provider { get; private set; }

    public FiscalReceiptKind Kind { get; private set; }

    public long AmountMinor { get; private set; }

    public FiscalReceiptStatus Status { get; private set; }

    /// <summary>Ссылка на чек на сайте налоговой (её же кодирует QR).</summary>
    public string? QrCodeUrl { get; private set; }

    /// <summary>Номер чека в виртуальном фискальном модуле.</summary>
    public string? ReceiptNumber { get; private set; }

    /// <summary>Номер виртуального фискального модуля (терминала).</summary>
    public string? TerminalId { get; private set; }

    public string? FiscalSign { get; private set; }

    /// <summary>Дата регистрации у оператора — как прислала платёжная система.</summary>
    public string? RegisteredAtText { get; private set; }

    /// <summary>Код ответа платёжной системы о регистрации (Payme: status_code, Click: error_code).</summary>
    public int? StatusCode { get; private set; }

    /// <summary>Что пошло не так при регистрации.</summary>
    public string? Error { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public uint Version { get; private set; }

    public static FiscalReceipt Create(ProviderPayment payment, FiscalReceiptKind kind, DateTimeOffset now) =>
        new(payment.Id, payment.TopUpId, payment.Provider, kind, payment.AmountMinor, now);

    public void MarkSubmitted(DateTimeOffset now)
    {
        if (Status is FiscalReceiptStatus.Pending or FiscalReceiptStatus.Failed)
        {
            Status = FiscalReceiptStatus.Submitted;
            Error = null;
            UpdatedAt = now;
        }
    }

    /// <summary>Чек зарегистрирован. Повторное сообщение с теми же данными ничего не портит.</summary>
    public void Register(string qrCodeUrl, string? receiptNumber, string? terminalId, string? fiscalSign, string? registeredAt, int? statusCode, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(qrCodeUrl);
        Status = FiscalReceiptStatus.Registered;
        QrCodeUrl = Cut(qrCodeUrl, TextMaxLength);
        ReceiptNumber = Cut(receiptNumber, ShortMaxLength);
        TerminalId = Cut(terminalId, ShortMaxLength);
        FiscalSign = Cut(fiscalSign, ShortMaxLength);
        RegisteredAtText = Cut(registeredAt, ShortMaxLength);
        StatusCode = statusCode;
        Error = null;
        UpdatedAt = now;
    }

    public void Fail(int? statusCode, string? error, DateTimeOffset now)
    {
        // Зарегистрированный чек не «портим» поздним сообщением об ошибке.
        if (Status == FiscalReceiptStatus.Registered)
        {
            return;
        }

        Status = FiscalReceiptStatus.Failed;
        StatusCode = statusCode;
        Error = Cut(error, TextMaxLength) ?? "Без описания.";
        UpdatedAt = now;
    }

    private static string? Cut(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Length > max ? value[..max] : value;
}
