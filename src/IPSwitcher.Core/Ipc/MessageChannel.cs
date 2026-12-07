using System.Buffers.Binary;
using System.Text.Json;
using IPSwitcher.Core.Serialization;

namespace IPSwitcher.Core.Ipc;

/// <summary>Length-prefixed JSON messages over a stream.</summary>
public sealed class MessageChannel(Stream stream)
{
    public const int MaxMessageBytes = 1024 * 1024;

    /// <typeparam name="T">The polymorphic base type; otherwise the type discriminator would be missing.</typeparam>
    public async Task SendAsync<T>(T message, CancellationToken cancellationToken = default)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(message, JsonDefaults.Strict);
        if (payload.Length > MaxMessageBytes)
        {
            throw new InvalidDataException("The message is too large.");
        }

        var frame = new byte[sizeof(int) + payload.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, payload.Length);
        payload.CopyTo(frame, sizeof(int));
        await stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <exception cref="EndOfStreamException">The other side closed the connection.</exception>
    /// <exception cref="InvalidDataException">The message is malformed, unknown or too large.</exception>
    public async Task<T> ReceiveAsync<T>(CancellationToken cancellationToken = default)
        where T : class
    {
        var header = new byte[sizeof(int)];
        await stream.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > MaxMessageBytes)
        {
            throw new InvalidDataException("The message length is invalid.");
        }

        var payload = new byte[length];
        await stream.ReadExactlyAsync(payload, cancellationToken).ConfigureAwait(false);
        try
        {
            return JsonSerializer.Deserialize<T>(payload, JsonDefaults.Strict) ?? throw new InvalidDataException("The message is empty.");
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            throw new InvalidDataException("The message is malformed.", exception);
        }
    }
}
