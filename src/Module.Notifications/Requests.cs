namespace Cdax.Notifications;

/// <summary>
/// A notice with text, sent through an <see cref="INotificationChannel"/>.
/// </summary>
/// <param name="Key">The idempotency key. A repeated key on the same channel sends nothing and returns the first receipt.</param>
/// <param name="Channel">The channel to send through.</param>
/// <param name="Recipient">The recipient, in the form the channel understands (for example an address). The library does not validate it.</param>
/// <param name="Text">The notice text.</param>
/// <param name="ExternalSource">
/// True when the text came from outside the consumer. The registry carries this mark to the channel and never clears it.
/// Channels decide what to do with external text; a channel that cannot apply its own gate should refuse it.
/// </param>
public sealed record NotificationRequest(
    string Key,
    ChannelId Channel,
    string Recipient,
    string Text,
    bool ExternalSource);

/// <summary>
/// A content-free wake. It has no text field by design: a wake carries a kind only.
/// </summary>
/// <param name="Key">The idempotency key. A repeated key on the same channel sends nothing and returns the first receipt.</param>
/// <param name="Channel">The wake channel to send through.</param>
/// <param name="Recipient">The device or endpoint to wake, in the form the channel understands.</param>
/// <param name="Kind">The wake kind, an open token.</param>
public sealed record WakeRequest(string Key, ChannelId Channel, string Recipient, WakeKind Kind);

/// <summary>
/// An approval card: a title, a reference to the body (never the body itself), and the options a person may pick.
/// </summary>
/// <param name="Key">The idempotency key. A repeated key on the same channel posts nothing and returns the first receipt.</param>
/// <param name="Channel">The approval-card channel to post through.</param>
/// <param name="Recipient">The person who may decide, in the form the channel understands.</param>
/// <param name="Title">A short title shown on the card. Must not be null, empty or white space.</param>
/// <param name="BodyReference">A reference to the full body, for example a link or an id. The body itself is never sent on the card.</param>
/// <param name="Options">The choices the person may pick. Must contain at least one option.</param>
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
/// <param name="Key">The idempotency key the delivery was made under.</param>
/// <param name="ChannelMessageId">The id the channel gave the delivery, for example a message id.</param>
/// <param name="AlreadySent">True when this receipt is a repeat of an earlier send under the same key.</param>
public sealed record DeliveryReceipt(string Key, string ChannelMessageId, bool AlreadySent);
