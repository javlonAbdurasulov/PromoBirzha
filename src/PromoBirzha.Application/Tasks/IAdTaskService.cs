using PromoBirzha.Application.Profiles;
using PromoBirzha.SharedKernel;

namespace PromoBirzha.Application.Tasks;

/// <summary>
/// Задания компаний и отклики блогеров (ADR 0036). Выбор отклика — в <see cref="Orders.IOrderService"/>: там же,
/// где деньги и места в дне. Чужое задание для компании — «не найдено».
/// </summary>
public interface IAdTaskService
{
    Task<Result<AdTaskResponse>> CreateAsync(Guid companyUserId, CreateAdTaskRequest request, CancellationToken cancellationToken);

    /// <summary>Задания компании: открытые сверху, всего до 100.</summary>
    Task<IReadOnlyList<AdTaskResponse>> MineAsync(Guid companyUserId, CancellationToken cancellationToken);

    /// <summary>Закрыть приём откликов. Кто ждал ответа, получит уведомление.</summary>
    Task<Result<AdTaskResponse>> CloseAsync(Guid companyUserId, Guid taskId, CancellationToken cancellationToken);

    /// <summary>Лента для блогера: только открытые, новые сверху. Фильтры — строки, как в каталоге: ошибку объясняем по полю.</summary>
    Task<Result<AdTasksPageResponse>> FeedAsync(Guid bloggerUserId, string? platform, string? topic, int page, CancellationToken cancellationToken);

    /// <summary>Задания, на которые блогер откликнулся: новые сверху, до 100.</summary>
    Task<IReadOnlyList<AdTaskResponse>> RepliedAsync(Guid bloggerUserId, CancellationToken cancellationToken);

    /// <summary>Одно задание: компании — только своё, блогеру — любое, со своим откликом.</summary>
    Task<Result<AdTaskResponse>> GetAsync(Guid userId, bool asCompany, Guid taskId, CancellationToken cancellationToken);

    /// <summary>Отклики на задание — только владельцу.</summary>
    Task<Result<IReadOnlyList<TaskReplyResponse>>> RepliesAsync(Guid companyUserId, Guid taskId, CancellationToken cancellationToken);

    /// <summary>Откликнуться или изменить отклик, пока компания не решила.</summary>
    Task<Result<AdTaskResponse>> ReplyAsync(Guid bloggerUserId, Guid taskId, SaveTaskReplyRequest request, CancellationToken cancellationToken);

    Task<Result<AdTaskResponse>> WithdrawAsync(Guid bloggerUserId, Guid taskId, CancellationToken cancellationToken);

    Task<Result> DeclineAsync(Guid companyUserId, Guid taskId, Guid replyId, CancellationToken cancellationToken);
}
