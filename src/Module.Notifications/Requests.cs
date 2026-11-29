namespace Cdax.Notifications;

/// <summary>
/// A notice with text, sent through an <see cref="INotificationChannel"/>. <see cref="ExternalSource"/> is a mark the caller
/// sets when the text came from outside; the registry carries it and never clears it.
/// </summary>
public sealed record NotificationRequest(
    string Key,
    ChannelId Channel,
    string Recipient,
    string Text,
    bool ExternalSource);

/// <summary>
/// A content-free wake. It has no text field by design: a wake carries a kind only, and the receiver fetches what it points at
/// over its own authenticated connection.
/// </summary>
public sealed record WakeRequest(string Key, ChannelId Channel, string Recipient, WakeKind Kind);

/// <summary>
/// An approval card: a title, a reference to the body (never the body itself), and the options a person may pick.
/// </summary>
public sealed record ApprovalCard(
    string Key,
    ChannelId Channel,
    string Recipient,
    string Title,
    string BodyReference,
    IReadOnlyList<string> Options);

/// <summary>
/// The result of one delivery. A repeated key on the same channel returns the first receipt with <see cref="AlreadySent"/> set,
/// and nothing is sent again.
/// </summary>
public sealed record DeliveryReceipt(string Key, string ChannelMessageId, bool AlreadySent);
