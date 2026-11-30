using System.Runtime.CompilerServices;

namespace Sunmeat.Nexus;

public static partial class Nexus
{
    public static Task UploadAsync(string url, string path, string mediaType = "application/octet-stream",
        CancellationToken cancellationToken = default) =>
        Request(url).Method(HttpMethod.Post).Upload(path, mediaType).EnsureSuccessAsync(cancellationToken);

    public static Task DownloadAsync(string url, string path, bool overwrite = false,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default) =>
        Request(url).DownloadAsync(path, overwrite, progress, cancellationToken);

    public static async IAsyncEnumerable<T> PaginateAsync<T>(
        string firstUrl,
        Func<string, CancellationToken, Task<NexusPage<T>>> fetch,
        int maxPages = 100,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(firstUrl);
        ArgumentNullException.ThrowIfNull(fetch);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPages);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? nextUrl = firstUrl;
        while (nextUrl is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (seen.Count == maxPages || !seen.Add(nextUrl))
                throw new InvalidOperationException("Pagination reached its page limit or repeated a URL.");

            var page = await fetch(nextUrl, cancellationToken).ConfigureAwait(false);
            foreach (var item in page.Items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return item;
            }

            nextUrl = page.NextUrl;
        }
    }

    public static Task ForEachAsync<T>(IAsyncEnumerable<T> items, int concurrency,
        Func<T, CancellationToken, ValueTask> operation, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(concurrency);
        return Parallel.ForEachAsync(items, new ParallelOptions
        {
            MaxDegreeOfParallelism = concurrency,
            CancellationToken = cancellationToken
        }, operation);
    }
}

public sealed record NexusPage<T>(IReadOnlyList<T> Items, string? NextUrl);

public sealed partial class NexusRequest
{
    public NexusRequest IfNoneMatch(string entityTag) => Header("If-None-Match", entityTag);

    public NexusRequest IfModifiedSince(DateTimeOffset timestamp) =>
        Header("If-Modified-Since", timestamp.UtcDateTime.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
}
