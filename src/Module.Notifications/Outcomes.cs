namespace Cdax.Notifications;

/// <summary>
/// A failed delivery, as data. A channel reports a failure by throwing <see cref="DeliveryFailedException"/>; the registry's
/// <c>Try</c> methods return it instead of throwing.
/// </summary>
/// <param name="Key">The idempotency key the delivery was attempted under.</param>
/// <param name="Reason">A short, human-readable reason. It must not contain secrets or recipient content.</param>
/// <param name="Retryable">True when a later attempt with the same key may succeed.</param>
/// <param name="RetryAfter">The earliest time a retry is worth making, when the channel knows it. Null when unknown.</param>
public sealed record DeliveryFailure(string Key, string Reason, bool Retryable, TimeSpan? RetryAfter);

/// <summary>
/// The result of a <c>Try</c> call: exactly one of <see cref="Receipt"/> or <see cref="Failure"/> is set.
/// </summary>
/// <param name="Receipt">The receipt when the delivery succeeded or was already sent under the key.</param>
/// <param name="Failure">The failure when the delivery did not happen.</param>
public sealed record DeliveryAttempt(DeliveryReceipt? Receipt, DeliveryFailure? Failure)
{
    /// <summary>True when <see cref="Receipt"/> is set.</summary>
    public bool Succeeded => Receipt is not null;
}

/// <summary>
/// Thrown by a channel to report a failed delivery, and by the registry's throwing methods when a send does not happen.
/// </summary>
public sealed class DeliveryFailedException(DeliveryFailure failure) : Exception(failure.Reason)
{
    /// <summary>The failure, as data.</summary>
    public DeliveryFailure Failure { get; } = failure ?? throw new ArgumentNullException(nameof(failure));
}

/// <summary>The health a probeable channel reports.</summary>
/// <param name="Reachable">True when the channel answered the probe.</param>
/// <param name="Detail">An optional short detail, for dashboards. Must not contain secrets.</param>
public sealed record ChannelHealth(bool Reachable, string? Detail);

/// <summary>A person's decision on an approval card.</summary>
/// <param name="Key">The key of the card the decision answers.</param>
/// <param name="OptionIndex">The zero-based index of the option the person picked, in the card's option list.</param>
/// <param name="DecidedBy">The person who decided, in the form the channel understands.</param>
public sealed record ApprovalDecision(string Key, int OptionIndex, string DecidedBy);
