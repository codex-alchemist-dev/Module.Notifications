namespace Cdax.Notifications;

/// <summary>What every registered channel exposes: an identity and a kind.</summary>
public interface IChannel
{
    ChannelId Id { get; }

    ChannelKind Kind { get; }
}

/// <summary>A channel that sends notices with text, for example email.</summary>
public interface INotificationChannel : IChannel
{
    Task<DeliveryReceipt> SendAsync(NotificationRequest request, CancellationToken ct);
}

/// <summary>A channel that sends content-free wakes, for example a device push provider.</summary>
public interface IWakeChannel : IChannel
{
    Task<DeliveryReceipt> WakeAsync(WakeRequest request, CancellationToken ct);
}

/// <summary>A channel that shows approval cards to a person.</summary>
public interface IApprovalCardChannel : IChannel
{
    Task<DeliveryReceipt> PostCardAsync(ApprovalCard card, CancellationToken ct);
}
