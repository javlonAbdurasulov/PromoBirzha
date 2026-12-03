using System.Threading.Channels;
using PromoBirzha.Application.Abstractions;

namespace PromoBirzha.Infrastructure.Email;

/// <summary>
/// Очередь писем в памяти процесса. При перезапуске неотправленные письма теряются —
/// пользователь запросит ссылку повторно. Надёжная доставка (outbox в базе + RabbitMQ) — в BACKLOG.
/// </summary>
public sealed class ChannelEmailOutbox : IEmailOutbox
{
    private readonly Channel<EmailMessage> _channel = Channel.CreateBounded<EmailMessage>(
        new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    public ChannelReader<EmailMessage> Reader => _channel.Reader;

    public void Enqueue(EmailMessage message) => _channel.Writer.TryWrite(message);
}
