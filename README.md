# Module.Notifications

Channel-neutral notification contracts: a channel registry, content-free wake requests, approval cards and idempotent delivery receipts. Design: Bazaar `docs/design/94-notifications-channel-registry.md` (PROPOSED).

## What is in this library

- `INotificationChannelRegistry` and `NotificationChannelRegistry`: register channels by id, then route a request to a channel of the matching kind.
- `INotificationChannel` (text, for example email), `IWakeChannel` (content-free wake) and `IApprovalCardChannel` (approval cards).
- `NotificationRequest`, `WakeRequest` and `ApprovalCard`. `WakeRequest` has no text field, so a wake cannot carry content by construction.
- `DeliveryReceipt`. A repeated key on the same channel returns the first receipt with `AlreadySent` set and sends nothing.
- `IReceiptStore` and `InMemoryReceiptStore`. The store decides how receipts persist.
- `ExternalSource` on a text request is a mark. The registry carries it and never clears it.

## What is not in this library

Providers stay in the consuming program (convergence section 4a):

- mail back ends, mailboxes and screening (Bazaar doc 22),
- push provider adapters (UnifiedPush, FCM) and the device wake handler,
- the approval screens and tier rules,
- receipt persistence beyond the in-memory store.

## Known limits

- The idempotency check and the send are not atomic. Two concurrent requests with the same key can both reach a channel. Consumers that need a hard guarantee must serialise sends per key.
- There is no dependency-injection adapter (`AddCdax...`) yet. The readiness checklist (doc 85 3b, item 4) is open.
- Approval decisions do not return to the caller yet. Doc 94 says they should; the return path is an open question there.
- No `Cdax.Core` dependency yet. The library will take one when `Cdax.Core` is available as a package.
- Namespace `Cdax.Notifications`. The repository and project are named `Module.Notifications`. The owner should confirm the namespace.

## Licence

AGPL-3.0-only, the same licence as the Bazaar repository (see `LICENSE`).

## Build and test

```
dotnet build Module.Notifications.slnx -c Release
dotnet run --project tests/Module.Notifications.Tests -c Release
dotnet format Module.Notifications.slnx --verify-no-changes
```

The SDK is pinned in `global.json` (.NET 11). Tests use xUnit v3 on Microsoft.Testing.Platform.
