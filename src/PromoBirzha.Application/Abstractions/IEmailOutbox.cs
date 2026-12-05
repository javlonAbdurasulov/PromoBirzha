namespace PromoBirzha.Application.Abstractions;

/// <summary>Письмо простым текстом. Ссылки с токенами — только в теле, никогда в логах.</summary>
public sealed record EmailMessage(string To, string Subject, string Body);

/// <summary>
/// Очередь писем (transactional outbox). <see cref="Enqueue"/> добавляет письмо в текущую единицу работы:
/// оно сохраняется в базу тем же SaveChanges, что и само изменение, а отправляется в фоне через RabbitMQ.
/// Поэтому вызывать — до SaveChanges/Commit: откатилась транзакция — письма нет, сохранилась — письмо уйдёт,
/// даже если процесс упадёт сразу после ответа. Ответ API не ждёт SMTP — по времени ответа нельзя понять,
/// существует ли адрес.
/// </summary>
public interface IEmailOutbox
{
    void Enqueue(EmailMessage message);
}

/// <summary>Последний шаг доставки: отправка письма (SMTP). Вызывается только обработчиком очереди.</summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}
