using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace Sunmeat.Nexus;

public sealed record NexusResumeOptions
{
    public bool RestartOnChange { get; init; }
    public bool Overwrite { get; init; }
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(10);
}

public static partial class Nexus
{
    private static readonly HttpClient ResumeTransport = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    { Timeout = System.Threading.Timeout.InfiniteTimeSpan };

    public static async Task DownloadResumableAsync(Uri url, string path, NexusResumeOptions? options = null,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri || url.Scheme is not ("http" or "https") ||
            url.UserInfo.Length != 0 || url.Fragment.Length != 0)
            throw new ArgumentException("An HTTP(S) URL without credentials or a fragment is required.", nameof(url));
        options ??= new();
        if (options.Timeout <= TimeSpan.Zero || options.Timeout > TimeSpan.FromDays(1))
            throw new ArgumentOutOfRangeException(nameof(options));

        var target = Path.GetFullPath(path);
        var part = target + ".nexus-part";
        var metadata = part + ".etag";
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(options.Timeout);
        var token = deadline.Token;
        using var lease = new FileStream(part + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        if (!options.Overwrite && File.Exists(target))
            throw new IOException("The destination already exists.");

        await using (var output = new FileStream(part, FileMode.OpenOrCreate, FileAccess.ReadWrite,
            FileShare.None, 8192, FileOptions.Asynchronous))
        {
            var offset = output.Length;
            EntityTagHeaderValue? validator = null;
            if (offset > 0)
            {
                var identity = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                    Encoding.UTF8.GetBytes(url.AbsoluteUri)));
                if (File.Exists(metadata) && new FileInfo(metadata).Length <= 8192)
                {
                    var lines = await File.ReadAllLinesAsync(metadata, token).ConfigureAwait(false);
                    if (lines.Length == 2 && lines[0] == identity &&
                        EntityTagHeaderValue.TryParse(lines[1], out var previous) &&
                        !previous.IsWeak && previous.Tag != "*")
                        validator = previous;
                }

                if (validator is null && !options.RestartOnChange)
                    throw new InvalidDataException("The partial download lacks a matching strong ETag.");
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.AcceptEncoding.ParseAdd("identity");
            if (validator is not null)
            {
                request.Headers.Range = new RangeHeaderValue(offset, null);
                request.Headers.IfRange = new RangeConditionHeaderValue(validator);
            }

            using var response = await ResumeTransport
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentEncoding.Any(value =>
                !string.Equals(value, "identity", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("A resumable response must use identity encoding.");

            var etag = response.Headers.ETag;
            long total;
            if (response.StatusCode == HttpStatusCode.PartialContent)
            {
                var range = response.Content.Headers.ContentRange;
                if (validator is null || !validator.Equals(etag) || range is not
                    { Unit: "bytes", From: { } from, To: { } to, Length: { } length } ||
                    from != offset || to != length - 1 || to < from ||
                    (response.Content.Headers.ContentLength is long declared && declared != length - offset))
                    throw new InvalidDataException("The server returned a different resource or an unexpected range.");

                total = length;
                output.Position = offset;
            }
            else if (response.StatusCode == HttpStatusCode.OK && (offset == 0 || options.RestartOnChange))
            {
                total = response.Content.Headers.ContentLength ??
                    throw new InvalidDataException("A resumable download requires a known content length.");
                output.SetLength(0);
                offset = 0;
                File.Delete(metadata);
                if (etag is { IsWeak: false, Tag: not "*" } && etag.ToString().Length < 4096)
                {
                    var identity = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                        Encoding.UTF8.GetBytes(url.AbsoluteUri)));
                    await File.WriteAllLinesAsync(metadata, [identity, etag.ToString()], token).ConfigureAwait(false);
                }
            }
            else
                throw new InvalidDataException("The server did not continue the requested range.");

            await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            var buffer = new byte[8192];
            int count;
            while ((count = await input.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
            {
                if (count > total - offset)
                    throw new InvalidDataException("The response exceeds the declared resource size.");
                await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                offset += count;
                progress?.Report(offset);
            }

            if (offset != total)
                throw new EndOfStreamException("The response ended before the declared resource size.");
        }

        token.ThrowIfCancellationRequested();
        File.Move(part, target, options.Overwrite);
        File.Delete(metadata);
    }
}
