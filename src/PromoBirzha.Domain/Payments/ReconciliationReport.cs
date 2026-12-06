using PromoBirzha.Domain.Abstractions;

namespace PromoBirzha.Domain.Payments;

/// <summary>
/// Итог сверки: попытки оплаты у платёжных систем ↔ пополнения ↔ проводки ↔ чеки.
/// Расхождения — простым текстом по строке на каждое, чтобы сотрудник сразу понял, что смотреть.
/// </summary>
public sealed class ReconciliationReport : Entity
{
    public const int IssuesMaxLength = 20_000;

    private ReconciliationReport()
    {
    }

    private ReconciliationReport(DateTimeOffset ranAt, string trigger, int checkedPayments, int cleanedUp, IReadOnlyList<string> issues)
    {
        RanAt = ranAt;
        Trigger = trigger;
        CheckedPayments = checkedPayments;
        CleanedUp = cleanedUp;
        IssueCount = issues.Count;
        var text = string.Join('\n', issues);
        Issues = text.Length > IssuesMaxLength ? text[..IssuesMaxLength] : text;
    }

    public DateTimeOffset RanAt { get; private set; }

    /// <summary>«schedule» — ежедневная, «staff» — запустил сотрудник.</summary>
    public string Trigger { get; private set; } = string.Empty;

    public int CheckedPayments { get; private set; }

    /// <summary>Сколько зависших попыток и пополнений закрыто по сроку.</summary>
    public int CleanedUp { get; private set; }

    public int IssueCount { get; private set; }

    /// <summary>Расхождения, по одному на строку. Пусто — всё сошлось.</summary>
    public string Issues { get; private set; } = string.Empty;

    public static ReconciliationReport Create(DateTimeOffset ranAt, string trigger, int checkedPayments, int cleanedUp, IReadOnlyList<string> issues) =>
        new(ranAt, trigger, checkedPayments, cleanedUp, issues);
}
