using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Orders;

/// <summary>Коды ошибок заказов. Фронт показывает текст по коду — коды не переименовываем.</summary>
public static class OrderErrors
{
    public static readonly Error NotFound = Error.NotFound("order.not_found", "Заказ не найден.");

    public static readonly Error WrongStatus =
        Error.Conflict("order.wrong_status", "Заказ уже в другом статусе. Обновите страницу.");

    public static readonly Error ResponseTimeOver =
        Error.Conflict("order.response_time_over", "Время на ответ вышло — деньги вернутся заказчику.");

    public static readonly Error CancelAfterAccept =
        Error.Conflict("order.cancel_after_accept", "Блогер уже согласился. Отменить можно, если день выхода прошёл без поста.");

    public static readonly Error TooEarlyToPublish =
        Error.Conflict("order.too_early", "Ссылку на пост можно прислать начиная с дня выхода.");

    public static readonly Error DayNotFree =
        Error.Conflict("order.day_not_free", "Этот день у блогера уже занят или не отмечен свободным.");

    public static readonly Error CompanyProfileRequired =
        Error.Conflict("order.company_profile_required", "Сначала заполните профиль компании: блогер увидит его в заказе.");

    public static readonly Error DisputeWindowClosed =
        Error.Conflict("order.dispute_window_closed", "Время на проверку поста вышло — оплата уже ушла блогеру.");

    public static readonly Error NotDisputed =
        Error.Conflict("order.not_disputed", "По заказу нет открытого спора.");

    public static readonly Error ChatClosed =
        Error.Conflict("order.chat_closed", "Заказ закрыт больше 30 дней назад — переписка только для чтения.");

    public static readonly Error CashPartTooLarge =
        Error.Conflict("order.cash_part_too_large", "Через сайт по этой цене остаётся меньше сбора платформы. Блогеру нужно обновить цену.");

    public static readonly Error FormatNotSold =
        Error.Conflict("order.format_not_sold", "Блогер не продаёт этот формат на этой площадке.");
}
