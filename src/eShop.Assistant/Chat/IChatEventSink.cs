namespace eShop.Assistant.Chat;

public interface IChatEventSink
{
    ValueTask WriteAsync(ChatEvent e, CancellationToken ct);
}
