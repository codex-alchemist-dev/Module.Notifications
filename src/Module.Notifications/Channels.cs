namespace Cdax.Notifications;

/// <summary>What every registered channel exposes: an identity and a kind.</summary>
public interface IChannel
{
    /// <summary>The id the registry routes requests to.</summary>
    ChannelId Id { get; }

    /// <summary>The transport family of this channel.</summary>
    ChannelKind Kind { get; }
}

/// <summary>A channel that sends notices with text, for example email.</summary>
public interface INotificationChannel : IChannel
{
    /// <summary>
    /// Sends one notice. Implementations should use the request key as an idempotency key where the transport allows it.
    /// Report a failed delivery by throwing <see cref="DeliveryFailedException"/>.
    /// </summary>
    /// <param name="request">The notice to send.</param>
    /// <param name="ct">A token that cancels the send.</param>
    /// <returns>The receipt for the send.</returns>
    Task<DeliveryReceipt> SendAsync(NotificationRequest request, CancellationToken ct);
}

/// <summary>A channel that sends content-free wakes, for example a device push provider.</summary>
public interface IWakeChannel : IChannel
{
    /// <summary>Sends one content-free wake. Report a failed delivery by throwing <see cref="DeliveryFailedException"/>.</summary>
    /// <param name="request">The wake to send.</param>
    /// <param name="ct">A token that cancels the send.</param>
    /// <returns>The receipt for the wake.</returns>
    Task<DeliveryReceipt> WakeAsync(WakeRequest request, CancellationToken ct);
}

/// <summary>A channel that shows approval cards to a person and reports their decisions.</summary>
public interface IApprovalCardChannel : IChannel
{
    /// <summary>Posts one approval card. Report a failed post by throwing <see cref="DeliveryFailedException"/>.</summary>
    /// <param name="card">The card to post.</param>
    /// <param name="ct">A token that cancels the post.</param>
    /// <returns>The receipt for the card.</returns>
    Task<DeliveryReceipt> PostCardAsync(ApprovalCard card, CancellationToken ct);

    /// <summary>Returns the person's decision on the card posted under <paramref name="key"/>, or null while it is undecided.</summary>
    /// <param name="key">The key the card was posted under.</param>
    /// <param name="ct">A token that cancels the read.</param>
    /// <returns>The decision, or null when there is none yet.</returns>
    Task<ApprovalDecision?> TryGetDecisionAsync(string key, CancellationToken ct);
}

/// <summary>A channel that can report its health when asked.</summary>
public interface IProbeableChannel : IChannel
{
    /// <summary>Probes the channel and reports whether it answered.</summary>
    /// <param name="ct">A token that cancels the probe.</param>
    /// <returns>The health the channel reported.</returns>
    Task<ChannelHealth> ProbeAsync(CancellationToken ct);
}
