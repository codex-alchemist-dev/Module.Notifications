using Cdax.Notifications;

namespace Cdax.Notifications.Tests;

public sealed class FakeTextChannel(string id) : INotificationChannel
{
    public ChannelId Id { get; } = new(id);

    public ChannelKind Kind { get; } = new("email");

    public List<NotificationRequest> Sent { get; } = [];

    public Exception? FailWith { get; set; }

    public Task<DeliveryReceipt> SendAsync(NotificationRequest request, CancellationToken ct)
    {
        if (FailWith is not null)
        {
            throw FailWith;
        }

        Sent.Add(request);
        return Task.FromResult(new DeliveryReceipt(request.Key, $"{Id}-{Sent.Count}", AlreadySent: false));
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

    public Task<DeliveryReceipt> PostCardAsync(ApprovalCard card, CancellationToken ct)
    {
        Posted.Add(card);
        return Task.FromResult(new DeliveryReceipt(card.Key, $"{Id}-{Posted.Count}", AlreadySent: false));
    }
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
    public async Task AFailedSendStoresNoReceiptSoTheNextAttemptSends()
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
    public void ListReturnsEveryRegisteredChannel()
    {
        var registry = new NotificationChannelRegistry();
        registry.Register(new FakeTextChannel("mail"));
        registry.Register(new FakeWakeChannel("push"));

        Assert.Equal(2, registry.List().Count);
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
}
