using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using PromoBirzha.Application.Abstractions;
using PromoBirzha.Infrastructure.Persistence;

namespace PromoBirzha.Infrastructure.Messaging;

/// <summary>Добавляет событие в текущую единицу работы — сохраняется вместе с остальными изменениями.</summary>
internal sealed class Outbox(AppDbContext db, TimeProvider time)
{
    public void Add<T>(string type, T payload) =>
        db.OutboxMessages.Add(OutboxMessage.Create(type, JsonSerializer.Serialize(payload, MessageJson.Options), time.GetUtcNow()));

    public void AddRaw(string type, string payload) =>
        db.OutboxMessages.Add(OutboxMessage.Create(type, payload, time.GetUtcNow()));
}

/// <summary>
/// Шифрует письма в outbox и в очереди: в письмах бывают ссылки сброса пароля, а база и брокер —
/// не место для действующих токенов в открытом виде. Расшифровывает только обработчик отправки.
/// </summary>
internal sealed class EmailSealing(IDataProtectionProvider provider)
{
    private readonly IDataProtector _protector = provider.CreateProtector("PromoBirzha.Outbox.Email.v1");

    public string Seal(EmailMessage message) => _protector.Protect(JsonSerializer.Serialize(message, MessageJson.Options));

    public EmailMessage Open(string sealedMessage) =>
        JsonSerializer.Deserialize<EmailMessage>(_protector.Unprotect(sealedMessage), MessageJson.Options)
        ?? throw new InvalidOperationException("Пустое письмо в очереди.");
}

/// <summary>Письма через outbox. Вызывать до SaveChanges/Commit — см. <see cref="IEmailOutbox"/>.</summary>
internal sealed class OutboxEmailWriter(Outbox outbox, EmailSealing sealing) : IEmailOutbox
{
    public void Enqueue(EmailMessage message) => outbox.AddRaw(MessageTypes.Email, sealing.Seal(message));
}
