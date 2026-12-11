using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Orders;

/// <summary>Коды ошибок заказов. Фронт показывает текст по коду — коды не переименовываем.</summary>
public static class OrderErrors
{
    public static readonly Error NotFound = Error.NotFound("order.not_found", "Заказ не найден.");

    public static readonly Error WrongStatus =
        Error.Conflict("order.wrong_status", "Заказ уже изменился — на странице показано, что с ним сейчас.");

    public static readonly Error ResponseTimeOver =
        Error.Conflict("order.response_time_over", "Время на ответ вышло — деньги вернутся заказчику.");

    public static readonly Error CancelAfterAccept =
        Error.Conflict("order.cancel_after_accept", "Блогер уже согласился. Отменить можно, если день выхода прошёл без поста.");

    public static readonly Error TooEarlyToPublish =
        Error.Conflict("order.too_early", "Ссылку на пост можно прислать начиная с дня выхода.");

    public static readonly Error DayNotFree =
        Error.Conflict("order.day_not_free", "В этот день у блогера нет свободных мест для этого формата. Выберите другой день.");

    public static readonly Error CompanyProfileRequired =
        Error.Conflict("order.company_profile_required", "Сначала заполните профиль: блогер увидит его в заявке.");

    public static readonly Error DisputeWindowClosed =
        Error.Conflict("order.dispute_window_closed", "Время на проверку поста вышло — оплата уже ушла блогеру.");

    public static readonly Error NotDisputed =
        Error.Conflict("order.not_disputed", "По заказу нет открытого спора.");

    public static readonly Error ChatClosed =
        Error.Conflict("order.chat_closed", "Заказ закрыт больше 30 дней назад — переписка только для чтения.");

    public static readonly Error CashPartTooLarge =
        Error.Conflict("order.cash_part_too_large", "Через сайт по этой цене остаётся меньше сбора платформы. Блогеру нужно обновить цену.");

    public static readonly Error PaymentTimeOver =
        Error.Conflict("order.payment_time_over", "Время на оплату вышло — заявка закрыта. Отправьте блогеру новую.");

    public static readonly Error TooManyUnpaid =
        Error.Conflict("order.too_many_unpaid", "На этот день уже 3 принятые заявки ждут оплаты. Дождитесь оплаты или откажите этой.");

    public static readonly Error CompanyPhoneRequired =
        Error.Conflict("order.company_phone_required", "Укажите телефон для связи в своём профиле: блогер увидит его в заявке.");

    public static readonly Error OwnChannel =
        Error.Conflict("order.own_channel", "Это ваш собственный аккаунт — заказать рекламу у себя нельзя.");

    public static readonly Error FormatNotSold =
        Error.Conflict("order.format_not_sold", "Блогер не продаёт этот формат на этой площадке.");
}
