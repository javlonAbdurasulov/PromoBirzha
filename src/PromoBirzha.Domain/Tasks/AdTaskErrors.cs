using PromoBirzha.SharedKernel;

namespace PromoBirzha.Domain.Tasks;

/// <summary>Коды ошибок заданий. Фронт показывает текст по коду — коды не переименовываем.</summary>
public static class AdTaskErrors
{
    public static readonly Error NotFound = Error.NotFound("task.not_found", "Задание не найдено.");

    public static readonly Error ReplyNotFound = Error.NotFound("task.reply_not_found", "Отклик не найден.");

    public static readonly Error NotOpen = Error.Conflict("task.not_open", "Задание уже закрыто.");

    public static readonly Error TooManyOpen =
        Error.Conflict("task.too_many_open", $"Открытых заданий может быть не больше {AdTask.MaxOpenPerCompany}. Закройте одно из прежних.");

    public static readonly Error ReplyDecided =
        Error.Conflict("task.reply_decided", "Отклик уже изменился — на странице показано, что с ним сейчас.");

    public static readonly Error ReplyDayPassed =
        Error.Conflict("task.reply_day_passed", "День из отклика уже прошёл. Попросите блогера выбрать другой.");

    public static readonly Error BloggerProfileRequired =
        Error.Conflict("task.blogger_profile_required", "Сначала заполните профиль и добавьте площадку: по ним компания выбирает блогера.");

    public static readonly Error ChannelNotVerified =
        Error.Conflict("task.channel_not_verified", "Откликаться можно только с подтверждённой площадки. Подтвердите её в разделе «Площадки и цены».");

    public static readonly Error ChannelGone =
        Error.Conflict("task.channel_gone", "Блогер убрал эту площадку или она больше не подтверждена. Выберите другой отклик.");

    public static Error DailyLimit(int limit) =>
        Error.Conflict("task.daily_limit", $"Сегодня вы уже отправили {limit} откликов. Новые можно отправить завтра.");
}
