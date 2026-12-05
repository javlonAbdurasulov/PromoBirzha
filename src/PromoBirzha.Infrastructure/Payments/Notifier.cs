using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PromoBirzha.Application.Abstractions;
using PromoBirzha.Infrastructure.Identity;
using PromoBirzha.Infrastructure.Persistence;

namespace PromoBirzha.Infrastructure.Payments;

/// <summary>
/// Письма о заказах и деньгах. Отправляются после записи в базу: письмо о том, чего не случилось, хуже,
/// чем письмо, которое не дошло. Надёжная доставка через outbox и RabbitMQ — в BACKLOG.
/// </summary>
internal sealed class Notifier(AppDbContext db, IEmailOutbox outbox, IOptions<AuthOptions> auth)
{
    public string Link(string path) => auth.Value.FrontendBaseUrl.TrimEnd('/') + "/" + path.TrimStart('/');

    public async Task SendAsync(Guid userId, string subject, string body, CancellationToken cancellationToken)
    {
        var email = await db.Users.Where(u => u.Id == userId).Select(u => u.Email).FirstOrDefaultAsync(cancellationToken);
        if (email is not null)
        {
            outbox.Enqueue(new EmailMessage(email, subject, body));
        }
    }
}
