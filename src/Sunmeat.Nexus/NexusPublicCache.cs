using System.Diagnostics;
using System.Net;

namespace Sunmeat.Nexus;

/// <summary>Caches explicitly public HTTPS GET responses for URLs without query strings.</summary>
public sealed class NexusPublicCache : IDisposable
{
    private readonly NexusClient _client = new(maxBufferedBytes: 256 * 1024);
    private readonly Dictionary<Uri, Entry> _entries = new();
    private readonly object _gate = new();
    private readonly int _capacity;

    public NexusPublicCache(int capacity = 32)
    {
        if (capacity is < 1 or > 128)
            throw new ArgumentOutOfRangeException(nameof(capacity));

        _capacity = capacity;
    }

    public async Task<byte[]> GetBytesAsync(Uri url, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri || url.Scheme != "https" || url.Query.Length != 0 ||
            url.UserInfo.Length != 0 || url.Fragment.Length != 0)
            throw new ArgumentException("Use an absolute HTTPS URL without a query, credentials or fragment.", nameof(url));

        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_entries.TryGetValue(url, out var entry))
            {
                if (Stopwatch.GetElapsedTime(entry.Started) < entry.Freshness)
                    return (byte[])entry.Bytes.Clone();

                _entries.Remove(url);
            }
        }

        var request = _client.Request(url.AbsoluteUri);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var started = Stopwatch.GetTimestamp();
        using var response = await request.SendAsync(deadline.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var bytes = await request.BufferAsync(response, deadline.Token).ConfigureAwait(false);
        var headers = response.Headers;
        var control = headers.CacheControl;
        if (response.StatusCode != HttpStatusCode.OK || control is not
            { Public: true, Private: false, NoStore: false, NoCache: false, MaxAge: { } maxAge } ||
            headers.Contains("Set-Cookie") || headers.Contains("Vary"))
            return bytes;

        var age = headers.Age.GetValueOrDefault();
        if (headers.Date is { } date)
        {
            var apparentAge = DateTimeOffset.UtcNow - date;
            if (apparentAge > age)
                age = apparentAge;
        }

        var freshness = maxAge - age;
        if (freshness <= Stopwatch.GetElapsedTime(started))
            return bytes;

        lock (_gate)
        {
            if (_entries.Count == _capacity && !_entries.ContainsKey(url))
                _entries.Remove(_entries.MinBy(pair => pair.Value.Started).Key);

            var maximum = TimeSpan.FromMinutes(5);
            _entries[url] = new((byte[])bytes.Clone(), started, freshness < maximum ? freshness : maximum);
        }

        return bytes;
    }

    public void Clear()
    {
        lock (_gate)
            _entries.Clear();
    }

    public void Dispose()
    {
        _client.Dispose();
        Clear();
    }

    private sealed record Entry(byte[] Bytes, long Started, TimeSpan Freshness);
}
