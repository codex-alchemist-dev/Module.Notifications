# Module.Notifications

Channel-neutral notification contracts for any .NET 11 application: a channel registry, content-free wake requests, approval cards with decisions, typed delivery failures, and idempotent sends. Design: Bazaar `docs/design/94-notifications-channel-registry.md` (PROPOSED).

Namespace: `Cdax.Notifications`. Licence: AGPL-3.0-only.

## What it gives you

| Type | Purpose |
|---|---|
| `INotificationChannelRegistry`, `NotificationChannelRegistry` | Register channels by id; route a request to a channel of the matching kind. |
| `INotificationChannel` | Sends notices with text (for example email). |
| `IWakeChannel` | Sends content-free wakes. `WakeRequest` has no text field, so a wake cannot carry content. |
| `IApprovalCardChannel` | Posts approval cards and reads the person's decision back. |
| `IProbeableChannel`, `ChannelHealth` | Optional health probe for dashboards. |
| `DeliveryReceipt`, `DeliveryAttempt`, `DeliveryFailure` | The result of a send. Failures are data: `Retryable` and `RetryAfter` say whether and when to try again. |
| `DeliveryFailedException` | Thrown by a channel to report a failed delivery. The throwing registry methods rethrow it. |
| `IReceiptStore`, `InMemoryReceiptStore` | Per-channel, per-key reservation store. Persistence is the consumer's choice. |

## Usage

### 1. Implement a channel

Providers stay in your program. The library holds only the contract.

```csharp
using Cdax.Notifications;

public sealed class SmtpChannel(ChannelId id, ISmtpClient smtp) : INotificationChannel
{
    public ChannelId Id { get; } = id;
    public ChannelKind Kind { get; } = new("email");

    public async Task<DeliveryReceipt> SendAsync(NotificationRequest request, CancellationToken ct)
    {
        // Refuse text from outside until your own gate applies.
        if (request.ExternalSource)
        {
            throw new DeliveryFailedException(
                new DeliveryFailure(request.Key, "External text is refused by this channel.", Retryable: false, RetryAfter: null));
        }

        try
        {
            var messageId = await smtp.SendAsync(request.Recipient, request.Text, ct);
            return new DeliveryReceipt(request.Key, messageId, AlreadySent: false);
        }
        catch (TimeoutException)
        {
            throw new DeliveryFailedException(
                new DeliveryFailure(request.Key, "The mail server timed out.", Retryable: true, RetryAfter: TimeSpan.FromMinutes(5)));
        }
    }
}
```

### 2. Register and send

```csharp
var registry = new NotificationChannelRegistry();
registry.Register(new SmtpChannel(new ChannelId("mail"), smtp));

var attempt = await registry.TrySendAsync(
    new NotificationRequest("build-42-done", new ChannelId("mail"), "owner@example.test", "Build 42 is green.", ExternalSource: false),
    ct);

if (attempt.Succeeded)
{
    Console.WriteLine($"Sent: {attempt.Receipt!.ChannelMessageId}");
}
else if (attempt.Failure!.Retryable)
{
    // Retry after attempt.Failure.RetryAfter, with the same key.
}
```

A repeated key on the same channel returns the first receipt with `AlreadySent = true`, and the channel is not called again.

### 3. Wake a device without content

```csharp
await registry.WakeAsync(
    new WakeRequest("wake-7", new ChannelId("push"), "device-1", new WakeKind("mention")),
    ct);
```

### 4. Post an approval card and read the decision

```csharp
var card = new ApprovalCard(
    Key: "release-9",
    Channel: new ChannelId("cards"),
    Recipient: "owner",
    Title: "Ship release 9?",
    BodyReference: "docs/releases/9.md",
    Options: ["Ship", "Hold"]);

await registry.PostCardAsync(card, ct);

// Later, poll until the person has decided.
var decision = await registry.TryGetDecisionAsync(new ChannelId("cards"), "release-9", ct);
if (decision is not null)
{
    var choice = card.Options[decision.OptionIndex];
}
```

### 5. Probe a channel

```csharp
var health = await registry.ProbeAsync(new ChannelId("mail"), ct); // null when the channel cannot report health
```

### Dependency injection

The library has no DI dependency. Create the registry as a singleton in your own composition root and register your channels there.

## Guarantees

- **At most one send per channel and key.** The reservation is atomic in `InMemoryReceiptStore`. A caller that arrives while the same key is being sent gets a retryable `InFlight` failure, and the channel is not called a second time.
- **A failed send releases its key.** A later attempt with the same key can proceed.
- **Text reaches a channel with its external mark intact.** The registry never clears `ExternalSource`.
- **Wakes carry no content.** `WakeRequest` has no text field.

## Not in this library

Providers and their dependencies stay in your program: mail back ends, push provider adapters, database receipt stores, approval screens, and tier or approval policy.

## Known limits (v0.1.0)

- Fan-out to several channels, per-category preferences, quiet hours, and retry scheduling are not included. Those are policy, and each consumer chooses them.
- The idempotency guarantee holds per process. A persistent `IReceiptStore` must provide an atomic reserve across processes.
- The library has no `Cdax.Core` dependency yet.
- The namespace is `Cdax.Notifications`, not `Module.Notifications`, because `Module` is a reserved C# keyword.

## Licence

AGPL-3.0-only (see `LICENSE`).

## Targets

The day-zero rule: the latest LTS (net10.0) and the latest stable (net11.0) are required, and the net12 preview is advisory. Consumers on either required target can reference the package unchanged.

## Build and test

```
dotnet build Module.Notifications.slnx -c Release
dotnet run --project tests/Module.Notifications.Tests -c Release -f net11.0
dotnet format Module.Notifications.slnx --verify-no-changes
```

The SDK is pinned in `global.json` (.NET 11). The library targets `net10.0` (LTS) and `net11.0` (stable). Run the tests on either with `-f net10.0` or `-f net11.0`. Tests use xUnit v3 on Microsoft.Testing.Platform. CI runs both targets (required) and .NET 12 preview (advisory).
