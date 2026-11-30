using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Sunmeat.Nexus;

public static partial class Nexus
{
    public static IAsyncEnumerable<T> StreamJsonLinesAsync<T>(string url, int maxLineBytes = 1024 * 1024,
        CancellationToken cancellationToken = default) =>
        Request(url).StreamJsonLinesAsync<T>(maxLineBytes, cancellationToken);
}

public sealed partial class NexusRequest
{
    /// <summary>Reads UTF-8 JSON records separated by newlines. Enumeration owns the response lifetime.</summary>
    public async IAsyncEnumerable<T> StreamJsonLinesAsync<T>(int maxLineBytes = 1024 * 1024,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (maxLineBytes is <= 0 or > 16 * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(maxLineBytes));

        using var deadline = CreateDeadline(cancellationToken);
        using var response = await SendCoreAsync(deadline.Token).ConfigureAwait(false);
        await CheckStatusAsync(response, deadline.Token).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
        using var line = new MemoryStream();
        const int chunkSize = 8192;
        var chunk = ArrayPool<byte>.Shared.Rent(chunkSize);
        try
        {
            int count;
            while ((count = await stream.ReadAsync(chunk.AsMemory(0, chunkSize), deadline.Token)
                .ConfigureAwait(false)) > 0)
            {
                var start = 0;
                while (start < count)
                {
                    deadline.Token.ThrowIfCancellationRequested();
                    var newline = Array.IndexOf(chunk, (byte)'\n', start, count - start);
                    var end = newline < 0 ? count : newline;
                    if (line.Length + end - start > maxLineBytes)
                        throw new InvalidDataException("A JSON record exceeds the configured size limit.");

                    line.Write(chunk, start, end - start);
                    if (newline >= 0 && HasJsonData(line))
                    {
                        yield return await ReadJsonLineAsync<T>(line, deadline.Token).ConfigureAwait(false);
                    }

                    if (newline >= 0)
                        line.SetLength(0);

                    start = end + 1;
                }
            }

            if (HasJsonData(line))
                yield return await ReadJsonLineAsync<T>(line, deadline.Token).ConfigureAwait(false);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk, clearArray: true);
        }
    }

    private static bool HasJsonData(MemoryStream line) =>
        line.Length > 1 || (line.Length == 1 && line.GetBuffer()[0] != '\r');

    private static async ValueTask<T> ReadJsonLineAsync<T>(MemoryStream line, CancellationToken cancellationToken) =>
        (await RequestJsonSerializer.DeserializeAsync<T>(line.GetBuffer().AsMemory(0, (int)line.Length),
            cancellationToken).ConfigureAwait(false)) ?? throw new JsonException("The JSON record was null.");
}
