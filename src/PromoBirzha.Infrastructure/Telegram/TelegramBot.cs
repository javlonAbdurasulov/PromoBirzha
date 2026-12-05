using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace PromoBirzha.Infrastructure.Telegram;

public enum TelegramSendResult
{
    Sent = 1,

    /// <summary>Пользователь заблокировал бота или удалил чат — слать больше некуда.</summary>
    Blocked = 2,
}

/// <summary>Bot API: только то, что нужно для уведомлений и привязки.</summary>
public interface ITelegramBot
{
    bool Enabled { get; }

    /// <summary>Отправить простой текст. Временный сбой (сеть, 429, 5xx) — исключение: очередь повторит.</summary>
    Task<TelegramSendResult> SendMessageAsync(long chatId, string text, CancellationToken cancellationToken);

    Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(long offset, int timeoutSeconds, CancellationToken cancellationToken);
}

/// <summary>Входящее обновление: нужны только личные сообщения боту.</summary>
public sealed record TelegramUpdate(
    [property: JsonPropertyName("update_id")] long UpdateId,
    [property: JsonPropertyName("message")] TelegramMessage? Message);

public sealed record TelegramMessage(
    [property: JsonPropertyName("chat")] TelegramChat Chat,
    [property: JsonPropertyName("from")] TelegramUser? From,
    [property: JsonPropertyName("text")] string? Text);

public sealed record TelegramChat(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("type")] string Type);

public sealed record TelegramUser([property: JsonPropertyName("username")] string? Username);

internal sealed record TelegramReply<T>(
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("result")] T? Result,
    [property: JsonPropertyName("description")] string? Description);

/// <summary>
/// Клиент Bot API. Токен — часть адреса запроса, поэтому логирование HttpClient для него выключено
/// (RemoveAllLoggers в DependencyInjection), а в исключения адрес не попадает.
/// </summary>
internal sealed class TelegramBot(HttpClient http, IOptions<TelegramOptions> options) : ITelegramBot
{
    public bool Enabled => options.Value.Enabled && !string.IsNullOrEmpty(options.Value.BotToken);

    public async Task<TelegramSendResult> SendMessageAsync(long chatId, string text, CancellationToken cancellationToken)
    {
        using var response = await http.PostAsJsonAsync(
            Method("sendMessage"),
            new Dictionary<string, object>
            {
                ["chat_id"] = chatId,
                ["text"] = text.Length <= 4096 ? text : text[..4095] + "…",
                ["link_preview_options"] = new Dictionary<string, bool> { ["is_disabled"] = true },
            },
            cancellationToken);

        if (response.IsSuccessStatusCode)
        {
            return TelegramSendResult.Sent;
        }

        // 403 — бот заблокирован; 400 «chat not found» — чата больше нет. Повторять бессмысленно.
        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            return TelegramSendResult.Blocked;
        }

        var reply = await ReadAsync<object>(response, cancellationToken);
        if (response.StatusCode == HttpStatusCode.BadRequest
            && reply?.Description?.Contains("chat not found", StringComparison.OrdinalIgnoreCase) == true)
        {
            return TelegramSendResult.Blocked;
        }

        throw new TelegramException($"Telegram sendMessage: {(int)response.StatusCode} {reply?.Description}");
    }

    public async Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(long offset, int timeoutSeconds, CancellationToken cancellationToken)
    {
        using var response = await http.PostAsJsonAsync(
            Method("getUpdates"),
            new Dictionary<string, object>
            {
                ["offset"] = offset,
                ["timeout"] = timeoutSeconds,
                ["allowed_updates"] = new[] { "message" },
            },
            cancellationToken);
        var reply = await ReadAsync<List<TelegramUpdate>>(response, cancellationToken);
        if (!response.IsSuccessStatusCode || reply is not { Ok: true })
        {
            throw new TelegramException($"Telegram getUpdates: {(int)response.StatusCode} {reply?.Description}");
        }

        return reply.Result ?? [];
    }

    private string Method(string name) => $"bot{options.Value.BotToken}/{name}";

    private static async Task<TelegramReply<T>?> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<TelegramReply<T>>(cancellationToken);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}

/// <summary>Ошибка Bot API без адреса запроса (в адресе токен).</summary>
public sealed class TelegramException(string message) : Exception(message);
