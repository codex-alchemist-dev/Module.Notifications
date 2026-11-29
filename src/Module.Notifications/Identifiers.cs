namespace Cdax.Notifications;

/// <summary>Names one registered channel, for example an email sender or a push wake transport.</summary>
public readonly record struct ChannelId
{
    public ChannelId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value;
    }

    public string Value { get; }

    public override string ToString() => Value;
}

/// <summary>The transport family of a channel. An open token: the library does not fix the list of kinds.</summary>
public readonly record struct ChannelKind
{
    public ChannelKind(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value;
    }

    public string Value { get; }

    public override string ToString() => Value;
}

/// <summary>
/// The kind a content-free wake carries. An open token defined by the consumer; the wake never carries text, ids or cursors.
/// </summary>
public readonly record struct WakeKind
{
    public WakeKind(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value;
    }

    public string Value { get; }

    public override string ToString() => Value;
}
