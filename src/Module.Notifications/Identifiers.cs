namespace Cdax.Notifications;

/// <summary>
/// Names one registered channel, for example an email sender or a push wake transport. Two ids are equal when their text is equal.
/// </summary>
public readonly record struct ChannelId
{
    /// <summary>Creates a channel id.</summary>
    /// <param name="value">The id text. Must not be null, empty or white space.</param>
    /// <exception cref="ArgumentException"><paramref name="value"/> is null, empty or white space.</exception>
    public ChannelId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value;
    }

    /// <summary>The id text.</summary>
    public string Value { get; }

    /// <inheritdoc />
    public override string ToString() => Value;
}

/// <summary>
/// The transport family of a channel, for example <c>email</c>, <c>push</c> or <c>card</c>. An open token: the library does
/// not fix the list of kinds, so a consumer may use its own.
/// </summary>
public readonly record struct ChannelKind
{
    /// <summary>Creates a channel kind.</summary>
    /// <param name="value">The kind text. Must not be null, empty or white space.</param>
    /// <exception cref="ArgumentException"><paramref name="value"/> is null, empty or white space.</exception>
    public ChannelKind(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value;
    }

    /// <summary>The kind text.</summary>
    public string Value { get; }

    /// <inheritdoc />
    public override string ToString() => Value;
}

/// <summary>
/// The kind a content-free wake carries. An open token defined by the consumer. A wake never carries text, ids or cursors:
/// the receiver fetches what it points at over its own authenticated connection.
/// </summary>
public readonly record struct WakeKind
{
    /// <summary>Creates a wake kind.</summary>
    /// <param name="value">The kind text. Must not be null, empty or white space.</param>
    /// <exception cref="ArgumentException"><paramref name="value"/> is null, empty or white space.</exception>
    public WakeKind(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value;
    }

    /// <summary>The kind text.</summary>
    public string Value { get; }

    /// <inheritdoc />
    public override string ToString() => Value;
}
