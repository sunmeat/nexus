namespace Sunmeat.Nexus;

/// <summary>Shares concurrent anonymous HTTPS GETs within this instance, with independent caller cancellation.</summary>
public sealed class NexusPublicRequests : IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, TaskCompletionSource<byte[]>> _active = new(StringComparer.Ordinal);
    private readonly NexusClient _client;
    private readonly int _maxConcurrent;
    private bool _disposed;

    public NexusPublicRequests(int maxConcurrent = 32, long maxBufferedBytes = 256 * 1024)
        : this(new NexusClient(maxBufferedBytes: maxBufferedBytes), maxConcurrent)
    {
    }

    internal NexusPublicRequests(NexusClient client, int maxConcurrent)
    {
        if (maxConcurrent is < 1 or > 256)
        {
            client.Dispose();
            throw new ArgumentOutOfRangeException(nameof(maxConcurrent));
        }
        _client = client;
        _maxConcurrent = maxConcurrent;
    }

    public async Task<byte[]> GetBytesAsync(Uri url, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri || url.Scheme != "https" || url.Query.Length != 0 ||
            url.UserInfo.Length != 0 || url.Fragment.Length != 0)
            throw new ArgumentException("An anonymous HTTPS URL without query parameters is required.", nameof(url));
        cancellationToken.ThrowIfCancellationRequested();

        var key = url.AbsoluteUri;
        TaskCompletionSource<byte[]> pending;
        bool start;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            start = !_active.TryGetValue(key, out var found);
            if (start)
            {
                if (_active.Count >= _maxConcurrent)
                    throw new NexusRateLimitException();
                pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
                _active.Add(key, pending);
            }
            else
            {
                pending = found!;
            }
        }

        if (start)
            _ = CompleteRequestAsync(key, pending);
        return (byte[])(await pending.Task.WaitAsync(cancellationToken).ConfigureAwait(false)).Clone();
    }

    private async Task CompleteRequestAsync(string key, TaskCompletionSource<byte[]> pending)
    {
        try
        {
            var body = await _client.Request(key).ReadBytesAsync().ConfigureAwait(false);
            lock (_gate)
            {
                _active.Remove(key);
                pending.TrySetResult(body);
            }
        }
        catch (Exception exception)
        {
            lock (_gate)
            {
                _active.Remove(key);
                pending.TrySetException(exception);
                _ = pending.Task.Exception;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
        }
        _client.Dispose();
    }
}
