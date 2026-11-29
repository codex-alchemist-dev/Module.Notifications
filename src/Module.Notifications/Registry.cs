namespace Cdax.Notifications;

/// <summary>Raised when a request names a channel that is not registered.</summary>
public sealed class ChannelNotFoundException(ChannelId id)
    : Exception($"No channel is registered as '{id}'.")
{
    public ChannelId Id { get; } = id;
}

/// <summary>Raised when a request of one kind is sent to a channel of another kind, for example text sent to a wake channel.</summary>
public sealed class ChannelMismatchException(ChannelId id, string requested)
    : Exception($"Channel '{id}' does not accept a {requested} request.")
{
    public ChannelId Id { get; } = id;
}

/// <summary>Remembers the first receipt per channel and key, so a repeated send returns it instead of sending again.</summary>
public interface IReceiptStore
{
    Task<DeliveryReceipt?> FindAsync(ChannelId channel, string key, CancellationToken ct);

    Task SaveAsync(ChannelId channel, DeliveryReceipt receipt, CancellationToken ct);
}

/// <summary>Process-local receipt store, for tests and for consumers that do not need receipts to survive a restart.</summary>
public sealed class InMemoryReceiptStore : IReceiptStore
{
    private readonly Dictionary<(ChannelId, string), DeliveryReceipt> _receipts = [];
    private readonly Lock _gate = new();

    public Task<DeliveryReceipt?> FindAsync(ChannelId channel, string key, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(_receipts.TryGetValue((channel, key), out var receipt) ? receipt : null);
        }
    }

    public Task SaveAsync(ChannelId channel, DeliveryReceipt receipt, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _receipts.TryAdd((channel, receipt.Key), receipt);
        }

        return Task.CompletedTask;
    }
}

public interface INotificationChannelRegistry
{
    /// <summary>Registers a channel. Throws <see cref="ArgumentException"/> when the id is already taken.</summary>
    void Register(IChannel channel);

    IReadOnlyList<IChannel> List();

    Task<DeliveryReceipt> SendAsync(NotificationRequest request, CancellationToken ct);

    Task<DeliveryReceipt> WakeAsync(WakeRequest request, CancellationToken ct);

    Task<DeliveryReceipt> PostCardAsync(ApprovalCard card, CancellationToken ct);
}

/// <summary>
/// Routes a request to a registered channel of the matching kind and applies the idempotency rule: a repeated key on the
/// same channel returns the first receipt with <see cref="DeliveryReceipt.AlreadySent"/> set, and sends nothing.
/// </summary>
/// <remarks>
/// The check and the send are not atomic: two concurrent requests with the same key can both reach the channel. Consumers
/// that need a hard guarantee must serialise sends per key. Receipts are stored only after a successful send.
/// </remarks>
public sealed class NotificationChannelRegistry(IReceiptStore receipts) : INotificationChannelRegistry
{
    private readonly Dictionary<ChannelId, IChannel> _channels = [];
    private readonly IReceiptStore _receipts = receipts ?? throw new ArgumentNullException(nameof(receipts));

    public NotificationChannelRegistry()
        : this(new InMemoryReceiptStore())
    {
    }

    public void Register(IChannel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        if (!_channels.TryAdd(channel.Id, channel))
        {
            throw new ArgumentException($"A channel is already registered as '{channel.Id}'.", nameof(channel));
        }
    }

    public IReadOnlyList<IChannel> List() => [.. _channels.Values];

    public Task<DeliveryReceipt> SendAsync(NotificationRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Key);
        var channel = Resolve<INotificationChannel>(request.Channel, "text");
        return DispatchAsync(request.Channel, request.Key, token => channel.SendAsync(request, token), ct);
    }

    public Task<DeliveryReceipt> WakeAsync(WakeRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Key);
        var channel = Resolve<IWakeChannel>(request.Channel, "wake");
        return DispatchAsync(request.Channel, request.Key, token => channel.WakeAsync(request, token), ct);
    }

    public Task<DeliveryReceipt> PostCardAsync(ApprovalCard card, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentException.ThrowIfNullOrWhiteSpace(card.Key);
        ArgumentException.ThrowIfNullOrWhiteSpace(card.Title);
        if (card.Options.Count == 0)
        {
            throw new ArgumentException("An approval card needs at least one option.", nameof(card));
        }

        var channel = Resolve<IApprovalCardChannel>(card.Channel, "approval card");
        return DispatchAsync(card.Channel, card.Key, token => channel.PostCardAsync(card, token), ct);
    }

    private TChannel Resolve<TChannel>(ChannelId id, string requested)
        where TChannel : class, IChannel
    {
        if (!_channels.TryGetValue(id, out var channel))
        {
            throw new ChannelNotFoundException(id);
        }

        return channel as TChannel ?? throw new ChannelMismatchException(id, requested);
    }

    private async Task<DeliveryReceipt> DispatchAsync(
        ChannelId channelId,
        string key,
        Func<CancellationToken, Task<DeliveryReceipt>> send,
        CancellationToken ct)
    {
        var first = await _receipts.FindAsync(channelId, key, ct).ConfigureAwait(false);
        if (first is not null)
        {
            return first with { AlreadySent = true };
        }

        var receipt = await send(ct).ConfigureAwait(false);
        await _receipts.SaveAsync(channelId, receipt, ct).ConfigureAwait(false);
        return receipt;
    }
}
