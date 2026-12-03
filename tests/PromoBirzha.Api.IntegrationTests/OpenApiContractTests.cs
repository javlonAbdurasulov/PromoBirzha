using System.Text.Json;
using System.Text.Json.Nodes;

namespace PromoBirzha.Api.IntegrationTests;

/// <summary>
/// Контракт раньше кода: API должен публиковать ровно тот OpenAPI, что лежит в openapi/v1.json.
/// Изменил эндпоинт — обнови файл (UPDATE_OPENAPI=1 dotnet test), закоммить и сообщи фронту.
/// Ломающие изменения дополнительно ловит oasdiff в CI на pull request.
/// </summary>
public sealed class OpenApiContractTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    [Fact]
    public async Task Published_contract_matches_committed_file()
    {
        var json = await factory.CreateClient().GetStringAsync("/openapi/v1.json");
        var actual = JsonNode.Parse(json)!;

        var path = Path.Combine(RepositoryRoot.Find(), "openapi", "v1.json");
        var update = Environment.GetEnvironmentVariable("UPDATE_OPENAPI") == "1";

        if (update || !File.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, actual.ToJsonString(Indented) + "\n");
            Assert.True(update, $"Файла контракта не было, он создан: {path}. Закоммить его и запусти тесты ещё раз.");
            return;
        }

        var expected = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        Assert.True(
            JsonNode.DeepEquals(expected, actual),
            "Контракт API изменился. Если это намеренно: UPDATE_OPENAPI=1 dotnet test, закоммить openapi/v1.json и предупреди фронт.");
    }
}
