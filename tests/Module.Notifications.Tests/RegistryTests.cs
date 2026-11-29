using Cdax.Notifications;

namespace Cdax.Notifications.Tests;

public sealed class FakeTextChannel(string id) : INotificationChannel
{
    private readonly object _gate = new();

    public ChannelId Id { get; } = new(id);

    public ChannelKind Kind { get; } = new("email");

    public List<NotificationRequest> Sent { get; } = [];

    /// <summary>When set, each send throws this exception.</summary>
    public Exception? FailWith { get; set; }

    /// <summary>When set, each send waits for this gate before it completes.</summary>
    public Task? Gate { get; set; }

    public int Calls { get; private set; }

    public async Task<DeliveryReceipt> SendAsync(NotificationRequest request, CancellationToken ct)
    {
        lock (_gate)
        {
            Calls++;
        }

        if (Gate is not null)
        {
            await Gate.ConfigureAwait(false);
        }

        if (FailWith is not null)
        {
            throw FailWith;
        }

        lock (_gate)
        {
            Sent.Add(request);
            return new DeliveryReceipt(request.Key, $"{Id}-{Sent.Count}", AlreadySent: false);
        }
    }
}

public sealed class FakeWakeChannel(string id) : IWakeChannel
{
    public ChannelId Id { get; } = new(id);

    public ChannelKind Kind { get; } = new("push");

    public List<WakeRequest> Woken { get; } = [];

    public Task<DeliveryReceipt> WakeAsync(WakeRequest request, CancellationToken ct)
    {
        Woken.Add(request);
        return Task.FromResult(new DeliveryReceipt(request.Key, $"{Id}-{Woken.Count}", AlreadySent: false));
    }
}

public sealed class FakeCardChannel(string id) : IApprovalCardChannel
{
    public ChannelId Id { get; } = new(id);

    public ChannelKind Kind { get; } = new("card");

    public List<ApprovalCard> Posted { get; } = [];

    public Dictionary<string, ApprovalDecision> Decisions { get; } = [];

    public Task<DeliveryReceipt> PostCardAsync(ApprovalCard card, CancellationToken ct)
    {
        Posted.Add(card);
        return Task.FromResult(new DeliveryReceipt(card.Key, $"{Id}-{Posted.Count}", AlreadySent: false));
    }

    public Task<ApprovalDecision?> TryGetDecisionAsync(string key, CancellationToken ct) =>
        Task.FromResult(Decisions.TryGetValue(key, out var decision) ? decision : null);
}

public sealed class FakeProbeChannel(string id, bool reachable) : IProbeableChannel
{
    public ChannelId Id { get; } = new(id);

    public ChannelKind Kind { get; } = new("probe");

    public Task<ChannelHealth> ProbeAsync(CancellationToken ct) =>
        Task.FromResult(new ChannelHealth(reachable, reachable ? null : "down"));
}

public sealed class RegistryTests
{
    private static NotificationRequest Text(string key, string channel = "mail", bool external = false) =>
        new(key, new ChannelId(channel), "recipient-1", "Hello", external);

    [Fact]
    public async Task SendRoutesToTheRegisteredTextChannelAndReturnsItsReceipt()
    {
        var registry = new NotificationChannelRegistry();
        var mail = new FakeTextChannel("mail");
        registry.Register(mail);

        var receipt = await registry.SendAsync(Text("k1"), CancellationToken.None);

        Assert.Equal("k1", receipt.Key);
        Assert.False(receipt.AlreadySent);
        Assert.Single(mail.Sent);
    }

    [Fact]
    public async Task ARepeatedKeyReturnsTheFirstReceiptAndSendsNothingAgain()
    {
        var registry = new NotificationChannelRegistry();
        var mail = new FakeTextChannel("mail");
        registry.Register(mail);

        var first = await registry.SendAsync(Text("same"), CancellationToken.None);
        var second = await registry.SendAsync(Text("same"), CancellationToken.None);

        Assert.False(first.AlreadySent);
        Assert.True(second.AlreadySent);
        Assert.Equal(first.ChannelMessageId, second.ChannelMessageId);
        Assert.Single(mail.Sent);
    }

    [Fact]
    public async Task TheSameKeyOnTwoChannelsSendsOnBoth()
    {
        var registry = new NotificationChannelRegistry();
        var mail = new FakeTextChannel("mail");
        var other = new FakeTextChannel("other");
        registry.Register(mail);
        registry.Register(other);

        await registry.SendAsync(Text("shared", "mail"), CancellationToken.None);
        var receipt = await registry.SendAsync(Text("shared", "other"), CancellationToken.None);

        Assert.False(receipt.AlreadySent);
        Assert.Single(mail.Sent);
        Assert.Single(other.Sent);
    }

    [Fact]
    public async Task AFailedSendReleasesTheKeySoALaterAttemptSends()
    {
        var registry = new NotificationChannelRegistry();
        var mail = new FakeTextChannel("mail") { FailWith = new InvalidOperationException("down") };
        registry.Register(mail);

        await Assert.ThrowsAsync<InvalidOperationException>(() => registry.SendAsync(Text("retry"), CancellationToken.None));

        mail.FailWith = null;
        var receipt = await registry.SendAsync(Text("retry"), CancellationToken.None);

        Assert.False(receipt.AlreadySent);
        Assert.Single(mail.Sent);
    }

    [Fact]
    public async Task TheExternalMarkReachesTheChannelUnchanged()
    {
        var registry = new NotificationChannelRegistry();
        var mail = new FakeTextChannel("mail");
        registry.Register(mail);

        await registry.SendAsync(Text("tainted", external: true), CancellationToken.None);

        Assert.True(mail.Sent.Single().ExternalSource);
    }

    [Fact]
    public async Task AWakeIsRoutedToAWakeChannelAndCarriesOnlyAKind()
    {
        var registry = new NotificationChannelRegistry();
        var push = new FakeWakeChannel("push");
        registry.Register(push);

        var receipt = await registry.WakeAsync(
            new WakeRequest("w1", new ChannelId("push"), "device-1", new WakeKind("mention")),
            CancellationToken.None);

        Assert.False(receipt.AlreadySent);
        Assert.Equal("mention", push.Woken.Single().Kind.Value);
    }

    [Fact]
    public async Task AnApprovalCardIsPostedToACardChannel()
    {
        var registry = new NotificationChannelRegistry();
        var cards = new FakeCardChannel("cards");
        registry.Register(cards);

        await registry.PostCardAsync(
            new ApprovalCard("c1", new ChannelId("cards"), "owner", "Approve release", "ref-1", ["Approve", "Decline"]),
            CancellationToken.None);

        Assert.Equal("Approve release", cards.Posted.Single().Title);
    }

    [Fact]
    public async Task TextSentToAWakeChannelIsRefused()
    {
        var registry = new NotificationChannelRegistry();
        registry.Register(new FakeWakeChannel("push"));

        await Assert.ThrowsAsync<ChannelMismatchException>(
            () => registry.SendAsync(Text("x", "push"), CancellationToken.None));
    }

    [Fact]
    public async Task AWakeSentToATextChannelIsRefused()
    {
        var registry = new NotificationChannelRegistry();
        registry.Register(new FakeTextChannel("mail"));

        await Assert.ThrowsAsync<ChannelMismatchException>(
            () => registry.WakeAsync(
                new WakeRequest("w", new ChannelId("mail"), "r", new WakeKind("mention")),
                CancellationToken.None));
    }

    [Fact]
    public async Task AnUnknownChannelIsRefused()
    {
        var registry = new NotificationChannelRegistry();

        await Assert.ThrowsAsync<ChannelNotFoundException>(
            () => registry.SendAsync(Text("x", "nowhere"), CancellationToken.None));
    }

    [Fact]
    public void RegisteringAChannelIdTwiceIsRefused()
    {
        var registry = new NotificationChannelRegistry();
        registry.Register(new FakeTextChannel("mail"));

        Assert.Throws<ArgumentException>(() => registry.Register(new FakeTextChannel("mail")));
    }

    [Fact]
    public void ListReturnsEveryRegisteredChannelInIdOrder()
    {
        var registry = new NotificationChannelRegistry();
        registry.Register(new FakeWakeChannel("push"));
        registry.Register(new FakeTextChannel("mail"));

        var ids = registry.List().Select(c => c.Id.Value).ToArray();

        Assert.Equal(["mail", "push"], ids);
    }

    [Fact]
    public async Task AnApprovalCardWithoutOptionsIsRefused()
    {
        var registry = new NotificationChannelRegistry();
        registry.Register(new FakeCardChannel("cards"));

        await Assert.ThrowsAsync<ArgumentException>(
            () => registry.PostCardAsync(
                new ApprovalCard("c", new ChannelId("cards"), "owner", "Title", "ref", []),
                CancellationToken.None));
    }

    [Fact]
    public async Task ABlankKeyIsRefused()
    {
        var registry = new NotificationChannelRegistry();
        registry.Register(new FakeTextChannel("mail"));

        await Assert.ThrowsAsync<ArgumentException>(
            () => registry.SendAsync(Text(" "), CancellationToken.None));
    }

    [Fact]
    public void BlankChannelIdsAndKindsAreRefused()
    {
        Assert.Throws<ArgumentException>(() => new ChannelId(""));
        Assert.Throws<ArgumentException>(() => new ChannelKind(" "));
        Assert.Throws<ArgumentException>(() => new WakeKind(""));
    }

    [Fact]
    public async Task ATypedFailureComesBackAsDataFromTrySend()
    {
        var registry = new NotificationChannelRegistry();
        var failure = new DeliveryFailedException(new DeliveryFailure("f1", "rate limited", Retryable: true, RetryAfter: TimeSpan.FromMinutes(5)));
        registry.Register(new FakeTextChannel("mail") { FailWith = failure });

        var attempt = await registry.TrySendAsync(Text("f1"), CancellationToken.None);

        Assert.False(attempt.Succeeded);
        Assert.Null(attempt.Receipt);
        Assert.True(attempt.Failure!.Retryable);
        Assert.Equal(TimeSpan.FromMinutes(5), attempt.Failure.RetryAfter);
        Assert.Equal("rate limited", attempt.Failure.Reason);
    }

    [Fact]
    public async Task ATypedFailureIsThrownByTheThrowingSend()
    {
        var registry = new NotificationChannelRegistry();
        registry.Register(new FakeTextChannel("mail")
        {
            FailWith = new DeliveryFailedException(new DeliveryFailure("f2", "no route", Retryable: false, RetryAfter: null)),
        });

        var thrown = await Assert.ThrowsAsync<DeliveryFailedException>(
            () => registry.SendAsync(Text("f2"), CancellationToken.None));

        Assert.False(thrown.Failure.Retryable);
    }

    [Fact]
    public async Task ASuccessfulTrySendReturnsTheReceipt()
    {
        var registry = new NotificationChannelRegistry();
        registry.Register(new FakeTextChannel("mail"));

        var attempt = await registry.TrySendAsync(Text("ok"), CancellationToken.None);

        Assert.True(attempt.Succeeded);
        Assert.Null(attempt.Failure);
    }

    [Fact]
    public async Task AKeyInFlightIsRefusedAsARetryableFailureAndTheChannelIsCalledOnce()
    {
        var gate = new TaskCompletionSource();
        var registry = new NotificationChannelRegistry();
        var mail = new FakeTextChannel("mail") { Gate = gate.Task };
        registry.Register(mail);

        var first = registry.SendAsync(Text("busy"), CancellationToken.None);
        var second = await registry.TrySendAsync(Text("busy"), CancellationToken.None);

        Assert.False(second.Succeeded);
        Assert.True(second.Failure!.Retryable);

        gate.SetResult();
        await first;
        Assert.Equal(1, mail.Calls);
    }

    [Fact]
    public async Task ThirtyTwoConcurrentCallersWithOneKeyReachTheChannelExactlyOnce()
    {
        var gate = new TaskCompletionSource();
        var registry = new NotificationChannelRegistry();
        var mail = new FakeTextChannel("mail") { Gate = gate.Task };
        registry.Register(mail);

        var callers = Enumerable.Range(0, 32)
            .Select(_ => registry.TrySendAsync(Text("race"), CancellationToken.None))
            .ToArray();

        gate.SetResult();
        var attempts = await Task.WhenAll(callers);

        Assert.Equal(1, mail.Calls);
        Assert.Equal(1, attempts.Count(a => a.Succeeded && !a.Receipt!.AlreadySent));
        Assert.All(attempts, a => Assert.True(a.Succeeded || a.Failure!.Retryable));
    }

    [Fact]
    public async Task ADecisionIsReadBackOnceTheCardIsDecided()
    {
        var registry = new NotificationChannelRegistry();
        var cards = new FakeCardChannel("cards");
        registry.Register(cards);
        await registry.PostCardAsync(
            new ApprovalCard("c2", new ChannelId("cards"), "owner", "Ship it?", "ref-2", ["Yes", "No"]),
            CancellationToken.None);

        Assert.Null(await registry.TryGetDecisionAsync(new ChannelId("cards"), "c2", CancellationToken.None));

        cards.Decisions["c2"] = new ApprovalDecision("c2", 0, "owner");
        var decision = await registry.TryGetDecisionAsync(new ChannelId("cards"), "c2", CancellationToken.None);

        Assert.Equal(0, decision!.OptionIndex);
        Assert.Equal("owner", decision.DecidedBy);
    }

    [Fact]
    public async Task AProbeReportsHealthForAProbeableChannel()
    {
        var registry = new NotificationChannelRegistry();
        registry.Register(new FakeProbeChannel("ping", reachable: false));

        var health = await registry.ProbeAsync(new ChannelId("ping"), CancellationToken.None);

        Assert.False(health!.Reachable);
        Assert.Equal("down", health.Detail);
    }

    [Fact]
    public async Task AProbeOnAChannelThatCannotReportHealthReturnsNull()
    {
        var registry = new NotificationChannelRegistry();
        registry.Register(new FakeTextChannel("mail"));

        Assert.Null(await registry.ProbeAsync(new ChannelId("mail"), CancellationToken.None));
    }
}
