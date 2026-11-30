using System.Buffers;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Sunmeat.Nexus.WebSockets;

public sealed record NexusWebSocketMessage(WebSocketMessageType Type, byte[] Bytes)
{
    public string Text => Type == WebSocketMessageType.Text
        ? new UTF8Encoding(false, true).GetString(Bytes)
        : throw new InvalidOperationException("This message contains binary data.");
}

public sealed class NexusWebSocket : IAsyncDisposable
{
    private readonly ClientWebSocket _socket;
    private readonly int _limit;
    private readonly SemaphoreSlim _send = new(1);
    private readonly SemaphoreSlim _receive = new(1);

    private NexusWebSocket(ClientWebSocket socket, int limit)
    {
        _socket = socket;
        _limit = limit;
    }

    public static async Task<NexusWebSocket> ConnectAsync(Uri endpoint,
        Action<ClientWebSocketOptions>? configure = null, int maxMessageBytes = 1024 * 1024,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (!endpoint.IsAbsoluteUri || endpoint.Scheme is not ("ws" or "wss") ||
            endpoint.UserInfo.Length != 0 || endpoint.Fragment.Length != 0)
            throw new ArgumentException("A WebSocket URL without user information or a fragment is required.", nameof(endpoint));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxMessageBytes);
        var socket = new ClientWebSocket();
        try
        {
            configure?.Invoke(socket.Options);
            await socket.ConnectAsync(endpoint, cancellationToken).ConfigureAwait(false);
            return new(socket, maxMessageBytes);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    public Task SendAsync(string text, CancellationToken cancellationToken = default) =>
        SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, cancellationToken);

    public Task SendJsonAsync<T>(T value, JsonTypeInfo<T> json, CancellationToken cancellationToken = default) =>
        SendAsync(JsonSerializer.SerializeToUtf8Bytes(value, json), WebSocketMessageType.Text, cancellationToken);

    public async Task SendAsync(ReadOnlyMemory<byte> bytes, WebSocketMessageType type = WebSocketMessageType.Binary,
        CancellationToken cancellationToken = default)
    {
        if (bytes.Length > _limit)
            throw new InvalidDataException("The WebSocket message exceeds the configured limit.");
        await _send.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _socket.SendAsync(bytes, type, true, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _send.Release();
        }
    }

    public async Task<NexusWebSocketMessage?> ReceiveAsync(CancellationToken cancellationToken = default)
    {
        await _receive.WaitAsync(cancellationToken).ConfigureAwait(false);
        var buffer = ArrayPool<byte>.Shared.Rent(8192);
        try
        {
            using var message = new MemoryStream();
            while (true)
            {
                var frame = await _socket.ReceiveAsync(buffer.AsMemory(0, 8192), cancellationToken).ConfigureAwait(false);
                if (frame.MessageType == WebSocketMessageType.Close)
                    return null;
                if (message.Length + frame.Count > _limit)
                {
                    _socket.Abort();
                    throw new InvalidDataException("The WebSocket message exceeds the configured limit.");
                }
                message.Write(buffer, 0, frame.Count);
                if (frame.EndOfMessage)
                    return new(frame.MessageType, message.ToArray());
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
            _receive.Release();
        }
    }

    public async IAsyncEnumerable<NexusWebSocketMessage> ReadAllAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        while (await ReceiveAsync(cancellationToken).ConfigureAwait(false) is { } message)
            yield return message;
    }

    public static async IAsyncEnumerable<NexusWebSocketMessage> ReadWithReconnectAsync(Uri endpoint,
        int maxReconnectAttempts, TimeSpan reconnectDelay, Action<ClientWebSocketOptions>? configure = null,
        Func<NexusWebSocket, CancellationToken, Task>? onConnected = null, int maxMessageBytes = 1024 * 1024,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (maxReconnectAttempts is < 0 or > 20 || reconnectDelay <= TimeSpan.Zero ||
            reconnectDelay > TimeSpan.FromMinutes(1))
            throw new ArgumentOutOfRangeException(nameof(maxReconnectAttempts));

        for (var attempt = 0; ; attempt++)
        {
            NexusWebSocket? socket = null;
            try
            {
                socket = await ConnectAsync(endpoint, configure, maxMessageBytes, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (attempt < maxReconnectAttempts &&
                !cancellationToken.IsCancellationRequested && exception is WebSocketException or HttpRequestException)
            {
                // Retry only transport failures.
            }

            if (socket is not null)
            {
                await using (socket.ConfigureAwait(false))
                {
                    if (onConnected is not null)
                        await onConnected(socket, cancellationToken).ConfigureAwait(false);
                    while (true)
                    {
                        NexusWebSocketMessage? message;
                        try
                        {
                            message = await socket.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                        }
                        catch (WebSocketException) when (attempt < maxReconnectAttempts && !cancellationToken.IsCancellationRequested)
                        {
                            break;
                        }

                        if (message is null)
                        {
                            var normal = socket._socket.CloseStatus == WebSocketCloseStatus.NormalClosure;
                            await socket.CloseAsync(cancellationToken).ConfigureAwait(false);
                            if (normal)
                                yield break;
                            break;
                        }
                        yield return message;
                    }
                }
            }

            if (attempt >= maxReconnectAttempts)
                yield break;
            await Task.Delay(reconnectDelay, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task CloseAsync(CancellationToken cancellationToken = default)
    {
        await _send.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _send.Release();
        }
    }

    public ValueTask DisposeAsync()
    {
        _socket.Dispose();
        return ValueTask.CompletedTask;
    }
}
