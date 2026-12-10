using System.ComponentModel.DataAnnotations;
using PromoBirzha.Application.Payments;

namespace PromoBirzha.Infrastructure.Payments;

public sealed class PaymentsOptions
{
    public const string SectionName = "Payments";

    /// <summary>
    /// Способы оплаты пополнения в порядке показа: <c>Sandbox</c>, <c>Payme</c>, <c>Click</c>. Не задано — только Sandbox.
    /// Sandbox зачисляет деньги без оплаты, поэтому в Production запрещён (проверка при старте).
    /// Для Payme и Click нужны свои разделы настроек с ключами мерчанта (ADR 0016).
    /// </summary>
    public PaymentMethod[]? Methods { get; set; }

    /// <summary>
    /// Фиксированный сбор платформы за одно размещение, целыми сумами (около 1 доллара). Процентной комиссии нет (ADR 0021).
    /// Списывается с баланса блогера, когда деньги за заказ пришли к нему; 0 — без сбора.
    /// Сумма запоминается в заказе: новое значение действует только на новые заказы.
    /// </summary>
    [Range(0, 10_000_000)]
    public long PlatformFeeSums { get; set; } = 12_000;

    /// <summary>Сбор в минимальных единицах валюты рынка.</summary>
    public long PlatformFeeMinor(SharedKernel.Currency currency) => checked(PlatformFeeSums * (long)Math.Pow(10, currency.MinorUnitDigits));

    [Range(1, long.MaxValue)]
    public long MinTopUpSums { get; set; } = 10_000;

    [Range(1, long.MaxValue)]
    public long MaxTopUpSums { get; set; } = 100_000_000;

    [Range(1, long.MaxValue)]
    public long MinPayoutSums { get; set; } = 50_000;

    /// <summary>Неоплаченное пополнение без активной попытки оплаты закрывается через столько часов.</summary>
    [Range(1, 24 * 30)]
    public int PendingTopUpHours { get; set; } = 24;

    /// <summary>Попытка Click после Prepare без Complete закрывается через столько минут (Payme — через 12 часов по своему правилу).</summary>
    [Range(5, 24 * 60)]
    public int ClickPrepareMinutes { get; set; } = 60;

    /// <summary>Ежедневная сверка — в этот час по времени рынка (Asia/Tashkent). -1 — выключена (только по кнопке).</summary>
    [Range(-1, 23)]
    public int ReconcileHour { get; set; } = 4;

    /// <summary>Включённые способы без повторов; пусто в настройках — только Sandbox.</summary>
    public IReadOnlyList<PaymentMethod> EnabledMethods =>
        Methods is { Length: > 0 } methods ? methods.Distinct().ToArray() : [PaymentMethod.Sandbox];

    public bool IsEnabled(PaymentMethod method) => EnabledMethods.Contains(method);

    public bool SandboxEnabled => IsEnabled(PaymentMethod.Sandbox);
}

/// <summary>
/// Payme Business, Merchant API: Payme сам вызывает наш адрес (JSON-RPC) с Basic-авторизацией «Paycom:ключ кассы».
/// В песочнице (test.paycom.uz) — тестовый ключ кассы (TEST_KEY) и <see cref="Test"/> = true.
/// </summary>
public sealed class PaymeOptions
{
    public const string SectionName = "Payme";

    /// <summary>Логин в Basic-авторизации Payme — всегда «Paycom».</summary>
    public const string Login = "Paycom";

    /// <summary>Id веб-кассы (24 символа).</summary>
    public string MerchantId { get; set; } = string.Empty;

    /// <summary>Ключ кассы — секрет. Только из переменных окружения: Payme__Key.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Песочница: страница оплаты test.paycom.uz вместо checkout.paycom.uz.</summary>
    public bool Test { get; set; }

    /// <summary>Имя поля счёта в настройках кассы Payme («Параметры счёта»). У нас — id пополнения.</summary>
    [Required]
    [RegularExpression("^[a-z_]{2,32}$")]
    public string AccountField { get; set; } = "top_up";

    /// <summary>Язык страницы оплаты: ru, uz или en.</summary>
    [RegularExpression("^(ru|uz|en)$")]
    public string Language { get; set; } = "ru";

    public string CheckoutUrl => Test ? "https://test.paycom.uz" : "https://checkout.paycom.uz";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(MerchantId) && !string.IsNullOrWhiteSpace(Key);
}

/// <summary>
/// Click, SHOP API: Click вызывает Prepare и Complete с md5-подписью от секретного ключа.
/// Merchant API (регистрация чеков) — наш вызов к api.click.uz с заголовком Auth.
/// </summary>
public sealed class ClickOptions
{
    public const string SectionName = "Click";

    public int ServiceId { get; set; }

    public int MerchantId { get; set; }

    /// <summary>Для заголовка Auth в Merchant API.</summary>
    public int MerchantUserId { get; set; }

    /// <summary>Секретный ключ — только из переменных окружения: Click__SecretKey.</summary>
    public string SecretKey { get; set; } = string.Empty;

    [Required]
    [Url]
    public string PayUrl { get; set; } = "https://my.click.uz/services/pay";

    [Required]
    [Url]
    public string ApiBaseUrl { get; set; } = "https://api.click.uz/v2/merchant/";

    public bool IsConfigured => ServiceId > 0 && MerchantId > 0 && MerchantUserId > 0 && !string.IsNullOrWhiteSpace(SecretKey);
}

/// <summary>
/// Что пишем в фискальный чек пополнения. Код ИКПУ, код упаковки и ставку НДС даёт бухгалтер — их нельзя угадать:
/// от них зависит, как налоговая учтёт оплату (ADR 0016). Пока <see cref="Enabled"/> = false, чеки не формируются,
/// а в Production с настоящими способами оплаты это ошибка старта.
/// </summary>
public sealed class FiscalOptions
{
    public const string SectionName = "Fiscal";

    public bool Enabled { get; set; }

    /// <summary>Название позиции в чеке (Click — не длиннее 63 символов).</summary>
    [MaxLength(63)]
    public string ItemTitle { get; set; } = "Пополнение баланса ПромоБиржи";

    /// <summary>ИКПУ (SPIC) — 17 цифр из каталога tasnif.soliq.uz.</summary>
    [RegularExpression("^[0-9]{17}$")]
    public string? Ikpu { get; set; }

    /// <summary>Код упаковки из того же каталога.</summary>
    [MaxLength(20)]
    public string? PackageCode { get; set; }

    [Range(0, 100)]
    public int VatPercent { get; set; } = 12;

    /// <summary>Код единицы измерения (Click: Units). Пусто — не передаём (Payme).</summary>
    public long? Units { get; set; }

    /// <summary>ИНН продавца в чеке Click (CommissionInfo.TIN, 9 цифр).</summary>
    [RegularExpression("^[0-9]{9}$")]
    public string? Tin { get; set; }

    public bool IsComplete => !string.IsNullOrWhiteSpace(Ikpu) && !string.IsNullOrWhiteSpace(PackageCode) && !string.IsNullOrWhiteSpace(ItemTitle);
}
