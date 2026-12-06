using PromoBirzha.SharedKernel;

namespace PromoBirzha.Application.Payments;

/// <summary>Баланс, пополнение и выплаты своего пользователя (компании или блогера).</summary>
public interface IWalletService
{
    Task<WalletResponse> GetAsync(Guid userId, CancellationToken cancellationToken);

    Task<Result<OperationsPageResponse>> OperationsAsync(Guid userId, int page, CancellationToken cancellationToken);

    Task<Result<TopUpResponse>> CreateTopUpAsync(Guid userId, CreateTopUpRequest request, CancellationToken cancellationToken);

    Task<Result<TopUpResponse>> GetTopUpAsync(Guid userId, Guid topUpId, CancellationToken cancellationToken);

    /// <summary>Пополнения со ссылками на чеки, новые сверху (последние 50).</summary>
    Task<IReadOnlyList<TopUpResponse>> TopUpsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Только тестовый провайдер: «оплатить» пополнение без настоящих денег.</summary>
    Task<Result<TopUpResponse>> CompleteSandboxTopUpAsync(Guid userId, Guid topUpId, CancellationToken cancellationToken);

    Task<Result<PayoutResponse>> RequestPayoutAsync(Guid userId, CreatePayoutRequest request, CancellationToken cancellationToken);

    Task<IReadOnlyList<PayoutResponse>> PayoutsAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>Выплаты блогерам глазами сотрудника: перевести в банке и отметить или отклонить.</summary>
public interface IPayoutAdminService
{
    Task<IReadOnlyList<StaffPayoutResponse>> ListAsync(PayoutState? status, CancellationToken cancellationToken);

    Task<Result> MarkPaidAsync(Guid staffId, Guid payoutId, MarkPayoutPaidRequest request, CancellationToken cancellationToken);

    Task<Result> RejectAsync(Guid staffId, Guid payoutId, RejectPayoutRequest request, CancellationToken cancellationToken);

    Task<LedgerCheckResponse> CheckLedgerAsync(CancellationToken cancellationToken);
}

/// <summary>Сверка денег с платёжными системами: раз в сутки сама и по кнопке сотрудника.</summary>
public interface IReconciliationService
{
    Task<ReconciliationReportResponse> RunAsync(string trigger, CancellationToken cancellationToken);

    Task<IReadOnlyList<ReconciliationReportResponse>> RecentAsync(CancellationToken cancellationToken);
}
