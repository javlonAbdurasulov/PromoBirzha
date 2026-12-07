using PromoBirzha.SharedKernel;

namespace PromoBirzha.Application.Common;

/// <summary>Собирает ошибки по полям, чтобы вернуть их все разом, а не по одной.</summary>
public sealed class FieldErrors
{
    public const string ValidationCode = "validation.failed";

    private readonly Dictionary<string, List<string>> _errors = new(StringComparer.Ordinal);

    public bool HasErrors => _errors.Count > 0;

    public bool Has(string field) => _errors.ContainsKey(field);

    public void Add(string field, string message)
    {
        if (!_errors.TryGetValue(field, out var messages))
        {
            messages = [];
            _errors[field] = messages;
        }

        messages.Add(message);
    }

    public Error ToError() => Error.Validation(
        ValidationCode,
        "Проверьте поля формы.",
        _errors.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.Ordinal));

    public static Error Single(string field, string message)
    {
        var errors = new FieldErrors();
        errors.Add(field, message);
        return errors.ToError();
    }
}
