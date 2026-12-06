using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace PromoBirzha.Infrastructure;

/// <summary>
/// Диапазон для <see cref="TimeSpan"/> в настройках. Замена <c>[Range(typeof(TimeSpan), …)]</c>:
/// тот лениво разбирает границы при первой проверке и не потокобезопасен — когда несколько хостов
/// валидируют настройки одновременно (параллельные тесты), падает с InvalidCastException.
/// Здесь границы разбираются один раз в конструкторе.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
public sealed class TimeSpanRangeAttribute : ValidationAttribute
{
    public TimeSpanRangeAttribute(string minimum, string maximum)
    {
        Minimum = TimeSpan.Parse(minimum, CultureInfo.InvariantCulture);
        Maximum = TimeSpan.Parse(maximum, CultureInfo.InvariantCulture);
    }

    public TimeSpan Minimum { get; }

    public TimeSpan Maximum { get; }

    public override bool IsValid(object? value) =>
        value is not TimeSpan span || (span >= Minimum && span <= Maximum);

    public override string FormatErrorMessage(string name) =>
        string.Create(CultureInfo.InvariantCulture, $"{name} должно быть в диапазоне {Minimum:c} – {Maximum:c}.");
}
