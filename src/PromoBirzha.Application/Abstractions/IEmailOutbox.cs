namespace PromoBirzha.Application.Abstractions;

/// <summary>Письмо простым текстом. Ссылки с токенами — только в теле, никогда в логах.</summary>
public sealed record EmailMessage(string To, string Subject, string Body);

/// <summary>
/// Очередь писем. Отправка идёт в фоне: ответ API не ждёт SMTP, поэтому по времени ответа
/// нельзя понять, существует ли адрес.
/// </summary>
public interface IEmailOutbox
{
    void Enqueue(EmailMessage message);
}
