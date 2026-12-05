using System.Net;
using System.Net.Mail;
using System.Text;
using Microsoft.Extensions.Options;
using PromoBirzha.Application.Abstractions;

namespace PromoBirzha.Infrastructure.Email;

/// <summary>Отправка по SMTP. Повторы при сбое — забота очереди (EmailConsumer), здесь одна попытка.</summary>
internal sealed class SmtpEmailSender(IOptions<EmailOptions> options) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        using var client = new SmtpClient(settings.SmtpHost, settings.SmtpPort)
        {
            EnableSsl = settings.EnableSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
        };

        if (!string.IsNullOrEmpty(settings.UserName))
        {
            client.Credentials = new NetworkCredential(settings.UserName, settings.Password);
        }

        using var mail = new MailMessage(new MailAddress(settings.FromAddress, settings.FromName), new MailAddress(message.To))
        {
            Subject = message.Subject,
            Body = message.Body,
            IsBodyHtml = false,
            SubjectEncoding = Encoding.UTF8,
            BodyEncoding = Encoding.UTF8,
        };

        await client.SendMailAsync(mail, cancellationToken);
    }
}
