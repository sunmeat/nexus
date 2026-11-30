using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Sunmeat.Nexus.Sse;

public sealed record NexusSseEvent(string Event, string Data, string Id);

public sealed record NexusSseOptions
{
    public int MaxEventCharacters { get; init; } = 1024 * 1024;
    public int MaxReconnectAttempts { get; init; }
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromSeconds(45);
    public string InitialEventId { get; init; } = "";
}

public sealed class NexusSse(NexusClient client)
{
    public async IAsyncEnumerable<NexusSseEvent> ConnectAsync(string url, NexusSseOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        options ??= new();
        if (options.MaxEventCharacters is <= 0 or > 16 * 1024 * 1024 ||
            options.MaxReconnectAttempts is < 0 or > 20 ||
            options.IdleTimeout <= TimeSpan.Zero || options.IdleTimeout > TimeSpan.FromDays(1) ||
            options.InitialEventId.AsSpan().IndexOfAny('\r', '\n', '\0') >= 0)
            throw new ArgumentOutOfRangeException(nameof(options));

        var state = new ReaderState { Id = options.InitialEventId };
        for (var attempt = 0; ; attempt++)
        {
            {
                await using var events = ReadConnectionAsync(url, state, options, cancellationToken).GetAsyncEnumerator();
                while (true)
                {
                    bool hasEvent;
                    try
                    {
                        hasEvent = await events.MoveNextAsync().ConfigureAwait(false);
                    }
                    catch (Exception exception) when (attempt < options.MaxReconnectAttempts &&
                        !cancellationToken.IsCancellationRequested &&
                        (exception is OperationCanceledException ||
                        exception is HttpRequestException { StatusCode: null } ||
                        exception is IOException))
                    {
                        break;
                    }

                    if (!hasEvent)
                        break;
                    yield return events.Current;
                }
            }

            if (state.Stop || attempt >= options.MaxReconnectAttempts)
                yield break;
            await Task.Delay(state.Retry, cancellationToken).ConfigureAwait(false);
        }
    }

    public async IAsyncEnumerable<T?> ReadJsonAsync<T>(string url, JsonTypeInfo<T> json,
        NexusSseOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var item in ConnectAsync(url, options, cancellationToken).ConfigureAwait(false))
            yield return JsonSerializer.Deserialize(item.Data, json);
    }

    private async IAsyncEnumerable<NexusSseEvent> ReadConnectionAsync(string url, ReaderState state,
        NexusSseOptions options, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var request = client.Request(url).Header("Accept", "text/event-stream").Timeout(options.IdleTimeout);
        if (state.Id.Length > 0)
            request.Header("Last-Event-ID", state.Id);
        using var response = await request.SendAsync(cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NoContent)
        {
            state.Stop = true;
            yield break;
        }
        response.EnsureSuccessStatusCode();
        if (!string.Equals(response.Content.Headers.ContentType?.MediaType, "text/event-stream",
            StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Expected a text/event-stream response.");

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false);
        var buffer = new char[4096];
        var line = new StringBuilder();
        var data = new StringBuilder();
        var eventType = "";
        var pendingId = state.Id;
        var skipLf = false;
        var first = true;
        while (true)
        {
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            idle.CancelAfter(options.IdleTimeout);
            var count = await reader.ReadAsync(buffer.AsMemory(), idle.Token).ConfigureAwait(false);
            if (count == 0)
                yield break;
            for (var i = 0; i < count; i++)
            {
                var character = buffer[i];
                if (first)
                {
                    first = false;
                    if (character == '\uFEFF')
                        continue;
                }

                var ignore = skipLf && character == '\n';
                skipLf = character == '\r';
                if (ignore)
                    continue;
                if (character is not ('\r' or '\n'))
                {
                    if (line.Length >= options.MaxEventCharacters)
                        throw new InvalidDataException("An SSE line exceeds the configured limit.");
                    line.Append(character);
                    continue;
                }

                if (line.Length == 0)
                {
                    state.Id = pendingId;
                    if (data.Length > 0)
                        yield return new(eventType.Length == 0 ? "message" : eventType,
                            data.ToString(0, data.Length - 1), state.Id);
                    data.Clear();
                    eventType = "";
                    continue;
                }

                var fieldLine = line.ToString();
                line.Clear();
                var colon = fieldLine.IndexOf(':');
                var field = colon < 0 ? fieldLine : fieldLine[..colon];
                var value = colon < 0 ? "" : fieldLine[(colon + 1)..];
                if (value.StartsWith(' '))
                    value = value[1..];
                switch (field)
                {
                    case "data":
                        if (data.Length + value.Length + 1 > options.MaxEventCharacters)
                            throw new InvalidDataException("An SSE event exceeds the configured limit.");
                        data.Append(value).Append('\n');
                        break;
                    case "event":
                        eventType = value;
                        break;
                    case "id" when value.AsSpan().IndexOfAny('\0', '\r', '\n') < 0:
                        pendingId = value;
                        break;
                    case "retry" when value.Length > 0 && value.All(char.IsAsciiDigit) &&
                        int.TryParse(value, out var delay):
                        state.Retry = TimeSpan.FromMilliseconds(Math.Clamp(delay, 100, 30000));
                        break;
                }
            }
        }
    }

    private sealed class ReaderState
    {
        public string Id { get; set; } = "";
        public TimeSpan Retry { get; set; } = TimeSpan.FromSeconds(1);
        public bool Stop { get; set; }
    }
}
