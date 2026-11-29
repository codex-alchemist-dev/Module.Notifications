namespace Cdax.Notifications;

/// <summary>Raised when a request names a channel that is not registered.</summary>
public sealed class ChannelNotFoundException(ChannelId id) : Exception($"No channel is registered as '{id}'.")
{
    /// <summary>The id that was not found.</summary>
    public ChannelId Id { get; } = id;
}

/// <summary>Raised when a request of one kind is sent to a channel of another kind, for example text sent to a wake channel.</summary>
public sealed class ChannelMismatchException(ChannelId id, string requested)
    : Exception($"Channel '{id}' does not accept a {requested} request.")
{
    /// <summary>The channel the request was sent to.</summary>
    public ChannelId Id { get; } = id;
}

/// <summary>The outcome of asking the receipt store to reserve a key.</summary>
public enum ReservationKind
{
    /// <summary>The key is free. The caller now owns it and must complete or release it.</summary>
    Reserved,

    /// <summary>The key was already delivered. The receipt is returned.</summary>
    Existing,

    /// <summary>Another caller is sending under this key right now.</summary>
    InFlight,
}

/// <summary>The result of <see cref="IReceiptStore.ReserveAsync"/>.</summary>
/// <param name="Kind">What the store found.</param>
/// <param name="Receipt">The earlier receipt, set only when <see cref="Kind"/> is <see cref="ReservationKind.Existing"/>.</param>
public readonly record struct Reservation(ReservationKind Kind, DeliveryReceipt? Receipt);

/// <summary>
/// Remembers, per channel and key, whether a delivery is in flight or done. The reserve step must be atomic: at most one
/// caller may hold a key at a time. Implementations may persist receipts; the library only needs the three calls.
/// </summary>
public interface IReceiptStore
{
    /// <summary>Reserves the key on the channel, or reports the earlier receipt or the in-flight send.</summary>
    /// <param name="channel">The channel the key belongs to.</param>
    /// <param name="key">The idempotency key.</param>
    /// <param name="ct">A token that cancels the call.</param>
    /// <returns>What the store found, atomically.</returns>
    Task<Reservation> ReserveAsync(ChannelId channel, string key, CancellationToken ct);

    /// <summary>Stores the receipt of a successful send and releases the reservation.</summary>
    /// <param name="channel">The channel the receipt belongs to.</param>
    /// <param name="receipt">The receipt of the send.</param>
    /// <param name="ct">A token that cancels the call.</param>
    Task CompleteAsync(ChannelId channel, DeliveryReceipt receipt, CancellationToken ct);

    /// <summary>Releases a reservation after a failed send, so a later attempt with the same key may proceed.</summary>
    /// <param name="channel">The channel the reservation belongs to.</param>
    /// <param name="key">The idempotency key.</param>
    /// <param name="ct">A token that cancels the call.</param>
    Task ReleaseAsync(ChannelId channel, string key, CancellationToken ct);
}

/// <summary>Process-local receipt store, for tests and for consumers that do not need receipts to survive a restart.</summary>
public sealed class InMemoryReceiptStore : IReceiptStore
{
    private readonly Dictionary<(ChannelId, string), DeliveryReceipt> _done = [];
    private readonly HashSet<(ChannelId, string)> _inFlight = [];
    private readonly Lock _gate = new();

    /// <inheritdoc />
    public Task<Reservation> ReserveAsync(ChannelId channel, string key, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var slot = (channel, key);
        lock (_gate)
        {
            if (_done.TryGetValue(slot, out var receipt))
            {
                return Task.FromResult(new Reservation(ReservationKind.Existing, receipt));
            }

            return Task.FromResult(_inFlight.Add(slot)
                ? new Reservation(ReservationKind.Reserved, null)
                : new Reservation(ReservationKind.InFlight, null));
        }
    }

    /// <inheritdoc />
    public Task CompleteAsync(ChannelId channel, DeliveryReceipt receipt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        ct.ThrowIfCancellationRequested();
        var slot = (channel, receipt.Key);
        lock (_gate)
        {
            _inFlight.Remove(slot);
            _done.TryAdd(slot, receipt);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task ReleaseAsync(ChannelId channel, string key, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _inFlight.Remove((channel, key));
        }

        return Task.CompletedTask;
    }
}

/// <summary>The registry's public surface: register channels, send through them, and read their outcomes.</summary>
public interface INotificationChannelRegistry
{
    /// <summary>Registers a channel. Throws <see cref="ArgumentException"/> when the id is already taken.</summary>
    /// <param name="channel">The channel to register.</param>
    void Register(IChannel channel);

    /// <summary>Lists every registered channel, ordered by id.</summary>
    IReadOnlyList<IChannel> List();

    /// <summary>Sends a notice. Throws <see cref="DeliveryFailedException"/> when the send does not happen.</summary>
    Task<DeliveryReceipt> SendAsync(NotificationRequest request, CancellationToken ct);

    /// <summary>Sends a notice and returns the outcome as data.</summary>
    Task<DeliveryAttempt> TrySendAsync(NotificationRequest request, CancellationToken ct);

    /// <summary>Sends a content-free wake. Throws <see cref="DeliveryFailedException"/> when the send does not happen.</summary>
    Task<DeliveryReceipt> WakeAsync(WakeRequest request, CancellationToken ct);

    /// <summary>Sends a content-free wake and returns the outcome as data.</summary>
    Task<DeliveryAttempt> TryWakeAsync(WakeRequest request, CancellationToken ct);

    /// <summary>Posts an approval card. Throws <see cref="DeliveryFailedException"/> when the post does not happen.</summary>
    Task<DeliveryReceipt> PostCardAsync(ApprovalCard card, CancellationToken ct);

    /// <summary>Posts an approval card and returns the outcome as data.</summary>
    Task<DeliveryAttempt> TryPostCardAsync(ApprovalCard card, CancellationToken ct);

    /// <summary>Reads the decision on a card, or null while it is undecided.</summary>
    Task<ApprovalDecision?> TryGetDecisionAsync(ChannelId channel, string key, CancellationToken ct);

    /// <summary>Probes a probeable channel. Returns null for a channel that cannot report health.</summary>
    Task<ChannelHealth?> ProbeAsync(ChannelId channel, CancellationToken ct);
}

/// <summary>
/// Routes requests to registered channels of the matching kind, and applies the idempotency rule: at most one send per channel
/// and key. A repeated key returns the first receipt with <see cref="DeliveryReceipt.AlreadySent"/> set. A key that is being sent
/// right now is refused as a retryable failure, so concurrent callers never reach the channel twice.
/// </summary>
/// <remarks>
/// The <c>Send</c>, <c>Wake</c>, <c>PostCard</c> methods throw on failure. The <c>Try</c> methods return the failure as data.
/// A failed send releases its reservation, so a later attempt with the same key can proceed.
/// </remarks>
public sealed class NotificationChannelRegistry(IReceiptStore receipts) : INotificationChannelRegistry
{
    private readonly Dictionary<ChannelId, IChannel> _channels = [];
    private readonly IReceiptStore _receipts = receipts ?? throw new ArgumentNullException(nameof(receipts));

    /// <summary>Creates a registry with an in-memory receipt store.</summary>
    public NotificationChannelRegistry()
        : this(new InMemoryReceiptStore())
    {
    }

    /// <inheritdoc />
    public void Register(IChannel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        if (!_channels.TryAdd(channel.Id, channel))
        {
            throw new ArgumentException($"A channel is already registered as '{channel.Id}'.", nameof(channel));
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<IChannel> List() => [.. _channels.Values.OrderBy(c => c.Id.Value, StringComparer.Ordinal)];

    /// <inheritdoc />
    public async Task<DeliveryReceipt> SendAsync(NotificationRequest request, CancellationToken ct)
    {
        var attempt = await TrySendAsync(request, ct).ConfigureAwait(false);
        return attempt.Receipt ?? throw new DeliveryFailedException(attempt.Failure!);
    }

    /// <inheritdoc />
    public Task<DeliveryAttempt> TrySendAsync(NotificationRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Key);
        var channel = Resolve<INotificationChannel>(request.Channel, "text");
        return DispatchAsync(request.Channel, request.Key, token => channel.SendAsync(request, token), ct);
    }

    /// <inheritdoc />
    public async Task<DeliveryReceipt> WakeAsync(WakeRequest request, CancellationToken ct)
    {
        var attempt = await TryWakeAsync(request, ct).ConfigureAwait(false);
        return attempt.Receipt ?? throw new DeliveryFailedException(attempt.Failure!);
    }

    /// <inheritdoc />
    public Task<DeliveryAttempt> TryWakeAsync(WakeRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Key);
        var channel = Resolve<IWakeChannel>(request.Channel, "wake");
        return DispatchAsync(request.Channel, request.Key, token => channel.WakeAsync(request, token), ct);
    }

    /// <inheritdoc />
    public async Task<DeliveryReceipt> PostCardAsync(ApprovalCard card, CancellationToken ct)
    {
        var attempt = await TryPostCardAsync(card, ct).ConfigureAwait(false);
        return attempt.Receipt ?? throw new DeliveryFailedException(attempt.Failure!);
    }

    /// <inheritdoc />
    public Task<DeliveryAttempt> TryPostCardAsync(ApprovalCard card, CancellationToken ct)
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

    /// <inheritdoc />
    public Task<ApprovalDecision?> TryGetDecisionAsync(ChannelId channel, string key, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return Resolve<IApprovalCardChannel>(channel, "approval decision read").TryGetDecisionAsync(key, ct);
    }

    /// <inheritdoc />
    public async Task<ChannelHealth?> ProbeAsync(ChannelId channel, CancellationToken ct)
    {
        if (!_channels.TryGetValue(channel, out var found))
        {
            throw new ChannelNotFoundException(channel);
        }

        return found is IProbeableChannel probeable
            ? await probeable.ProbeAsync(ct).ConfigureAwait(false)
            : null;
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

    private async Task<DeliveryAttempt> DispatchAsync(
        ChannelId channelId,
        string key,
        Func<CancellationToken, Task<DeliveryReceipt>> send,
        CancellationToken ct)
    {
        var reservation = await _receipts.ReserveAsync(channelId, key, ct).ConfigureAwait(false);
        switch (reservation.Kind)
        {
            case ReservationKind.Existing:
                return new DeliveryAttempt(reservation.Receipt! with { AlreadySent = true }, null);
            case ReservationKind.InFlight:
                return new DeliveryAttempt(
                    null,
                    new DeliveryFailure(key, "A send under this key is already in progress.", Retryable: true, RetryAfter: null));
        }

        try
        {
            var receipt = await send(ct).ConfigureAwait(false);
            await _receipts.CompleteAsync(channelId, receipt, ct).ConfigureAwait(false);
            return new DeliveryAttempt(receipt, null);
        }
        catch (DeliveryFailedException failed)
        {
            await _receipts.ReleaseAsync(channelId, key, CancellationToken.None).ConfigureAwait(false);
            return new DeliveryAttempt(null, failed.Failure);
        }
        catch
        {
            await _receipts.ReleaseAsync(channelId, key, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }
}
