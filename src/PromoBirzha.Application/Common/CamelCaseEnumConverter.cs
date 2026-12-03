using System.Text.Json;
using System.Text.Json.Serialization;

namespace PromoBirzha.Application.Common;

/// <summary>
/// Перечисления в контракте — строки в camelCase (<c>"blogger"</c>), а не числа:
/// фронт видит понятные значения, а порядок членов enum можно менять без поломки клиента.
/// </summary>
public sealed class CamelCaseEnumConverter<TEnum>() : JsonStringEnumConverter<TEnum>(JsonNamingPolicy.CamelCase, allowIntegerValues: false)
    where TEnum : struct, Enum;
