using System.ComponentModel.DataAnnotations;

namespace PromoBirzha.Infrastructure.Orders;

public sealed class OrdersOptions
{
    public const string SectionName = "Orders";

    /// <summary>Сколько часов у блогера на ответ. Если день выхода наступает раньше — ответить нужно до него.</summary>
    [Range(1, 168)]
    public int RespondHours { get; set; } = 48;

    /// <summary>
    /// Сколько часов у компании оплатить заявку, которую блогер принял, когда на балансе не хватало денег (ADR 0022).
    /// Если день выхода наступает раньше — оплатить нужно до него.
    /// </summary>
    [Range(1, 168)]
    public int PayHours { get; set; } = 24;

    /// <summary>Сколько часов у компании проверить пост. Не подтвердила — деньги уходят блогеру автоматически.</summary>
    [Range(1, 336)]
    public int ConfirmHours { get; set; } = 72;

    /// <summary>Как часто фоновая задача проверяет сроки.</summary>
    [Range(5, 3600)]
    public int SweepIntervalSeconds { get; set; } = 60;

    /// <summary>В интеграционных тестах выключено: тесты вызывают обход сами, со своим временем.</summary>
    public bool BackgroundSweep { get; set; } = true;
}
