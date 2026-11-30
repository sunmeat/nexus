using System.Buffers;
using System.Globalization;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Sunmeat.Nexus;

public static partial class Nexus
{
    private static readonly NexusClient Default = new();

    public static NexusRequest Request(string url) => Default.Request(url);
    public static Task<T> GetAsync<T>(string url, CancellationToken cancellationToken = default) =>
        Request(url).GetAsync<T>(cancellationToken);
    public static Task<string> GetStringAsync(string url, CancellationToken cancellationToken = default) =>
        Request(url).ReadStringAsync(cancellationToken);
    public static Task<byte[]> GetBytesAsync(string url, CancellationToken cancellationToken = default) =>
        Request(url).ReadBytesAsync(cancellationToken);
    public static Task<T> PostAsync<T>(string url, object body, CancellationToken cancellationToken = default) =>
        Request(url).Json(body).PostAsync<T>(cancellationToken);
    public static Task PutAsync(string url, object body, CancellationToken cancellationToken = default) =>
        Request(url).Method(HttpMethod.Put).Json(body).EnsureSuccessAsync(cancellationToken);
    public static Task PatchAsync(string url, object body, CancellationToken cancellationToken = default) =>
        Request(url).Method(HttpMethod.Patch).Json(body).EnsureSuccessAsync(cancellationToken);
    public static Task DeleteAsync(string url, CancellationToken cancellationToken = default) =>
        Request(url).Method(HttpMethod.Delete).EnsureSuccessAsync(cancellationToken);
    public static Task<HttpResponseMessage> GetResponseAsync(string url, CancellationToken cancellationToken = default) =>
        Request(url).SendAsync(cancellationToken);
}

public interface INexusSerializer
{
    HttpContent Serialize<T>(T value);
    ValueTask<T?> DeserializeAsync<T>(ReadOnlyMemory<byte> body, CancellationToken cancellationToken);
}

public sealed class NexusJsonSerializer : INexusSerializer
{
    private readonly JsonSerializerOptions _options;

    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "The reflection resolver is reached only when the JSON reflection feature switch is enabled.")]
    [UnconditionalSuppressMessage("AOT", "IL3050",
        Justification = "The reflection resolver is reached only when the JSON reflection feature switch is enabled.")]
    public NexusJsonSerializer(JsonSerializerOptions? options = null)
    {
        _options = options is null ? new(JsonSerializerDefaults.Web) : new(options);
        _options.TypeInfoResolver ??= JsonSerializer.IsReflectionEnabledByDefault
            ? new DefaultJsonTypeInfoResolver()
            : JsonTypeInfoResolver.Combine();
        _options.MakeReadOnly();
    }

    public HttpContent Serialize<T>(T value) =>
        JsonContent.Create(value, _options.GetTypeInfo(typeof(T) == typeof(object) && value is not null ? value.GetType() : typeof(T)));

    public ValueTask<T?> DeserializeAsync<T>(ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(JsonSerializer.Deserialize(body.Span, (JsonTypeInfo<T>)_options.GetTypeInfo(typeof(T))));
    }
}

public sealed class NexusClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public NexusClient(Uri? baseAddress = null, long maxBufferedBytes = 16 * 1024 * 1024,
        INexusSerializer? serializer = null)
        : this(CreateHttpClient(baseAddress), maxBufferedBytes, serializer, true)
    {
    }

    public NexusClient(HttpClient httpClient, long maxBufferedBytes = 16 * 1024 * 1024,
        INexusSerializer? serializer = null, bool disposeHttpClient = false)
    {
        if (maxBufferedBytes is <= 0 or > int.MaxValue)
        {
            if (disposeHttpClient)
                httpClient?.Dispose();
            throw new ArgumentOutOfRangeException(nameof(maxBufferedBytes));
        }

        _http = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _ownsClient = disposeHttpClient;
        MaxBufferedBytes = maxBufferedBytes;
        Serializer = serializer ?? new NexusJsonSerializer();
    }

    public long MaxBufferedBytes { get; }
    public INexusSerializer Serializer { get; }
    public NexusRequest Request(string url) => new(this, url);
    internal Uri Resolve(string url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        if (url.StartsWith("//", StringComparison.Ordinal) || url.Contains('\\'))
            throw new ArgumentException("Use a fully qualified URL or a relative path.", nameof(url));

        var uri = !url.StartsWith('/') && Uri.TryCreate(url, UriKind.Absolute, out var absolute)
            ? absolute
            : _http.BaseAddress is { } baseAddress
                ? new Uri(baseAddress, url)
                : throw new ArgumentException("An absolute URL or a base address is required.", nameof(url));

        if (uri.Scheme is not ("http" or "https") || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
            throw new ArgumentException("Use an HTTP(S) URL without user information or a fragment.", nameof(url));

        return uri;
    }

    internal Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

    public void Dispose()
    {
        if (_ownsClient)
            _http.Dispose();
    }

    private static HttpClient CreateHttpClient(Uri? baseAddress)
    {
        if (baseAddress is not null && (!baseAddress.IsAbsoluteUri ||
            baseAddress.Scheme is not ("http" or "https") || baseAddress.UserInfo.Length != 0 ||
            baseAddress.Fragment.Length != 0))
            throw new ArgumentException("Use an absolute HTTP(S) base address without credentials or a fragment.", nameof(baseAddress));

        return new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(10)
        })
        {
            BaseAddress = baseAddress,
            Timeout = System.Threading.Timeout.InfiniteTimeSpan
        };
    }
}

public sealed class NexusHttpException(HttpStatusCode statusCode, NexusProblem? problem)
    : HttpRequestException($"HTTP request failed with status {(int)statusCode}.", null, statusCode)
{
    public NexusProblem? Problem { get; } = problem;
}

public sealed record NexusProblem(string? Type, string? Title, int? Status, string? Detail, string? Instance);

/// <summary>A mutable request configuration. Use a separate builder for each concurrent operation.</summary>
public sealed partial class NexusRequest
{
    private static readonly NexusJsonSerializer RequestJsonSerializer = new();

    private readonly NexusClient _client;
    private readonly List<KeyValuePair<string, string>> _query = [];
    private readonly Dictionary<string, string> _headers = new(StringComparer.OrdinalIgnoreCase);
    private string _url;
    private HttpMethod _method = HttpMethod.Get;
    private Func<HttpContent>? _body;
    private TimeSpan _timeout = TimeSpan.FromSeconds(30);
    private Version _version = System.Net.HttpVersion.Version11;
    private HttpVersionPolicy _versionPolicy = HttpVersionPolicy.RequestVersionOrLower;
    private int _retries;

    internal NexusRequest(NexusClient client, string url)
    {
        _client = client;
        _url = url;
    }

    public NexusRequest Method(HttpMethod method)
    {
        _method = method ?? throw new ArgumentNullException(nameof(method));
        return this;
    }

    public NexusRequest Route(string name, string value)
    {
        if (value is "." or "..")
            throw new ArgumentException("Dot segments are not valid route values.", nameof(value));

        _url = _url.Replace("{" + name + "}", Uri.EscapeDataString(value), StringComparison.Ordinal);
        return this;
    }

    public NexusRequest Query(string name, object? value)
    {
        if (value is not null)
            _query.Add(new(name, value is bool flag ? (flag ? "true" : "false") :
                Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""));
        return this;
    }

    public NexusRequest Header(string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);
        if (value.AsSpan().IndexOfAny('\r', '\n', '\0') >= 0)
            throw new ArgumentException("Header values cannot contain CR, LF or NUL.", nameof(value));
        _headers[name] = value;
        return this;
    }

    public NexusRequest BearerToken(string token) => Header("Authorization", new AuthenticationHeaderValue("Bearer", token).ToString());
    public NexusRequest BasicAuth(string username, string password)
    {
        if (username.Contains(':'))
            throw new ArgumentException("The username cannot contain a colon.", nameof(username));
        return Header("Authorization", "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(username + ":" + password)));
    }

    public NexusRequest ApiKey(string name, string value) => Header(name, value);

    public NexusRequest Timeout(TimeSpan timeout)
    {
        if (timeout <= TimeSpan.Zero || timeout.TotalMilliseconds > uint.MaxValue - 1)
            throw new ArgumentOutOfRangeException(nameof(timeout));
        _timeout = timeout;
        return this;
    }

    public NexusRequest HttpVersion(Version version, HttpVersionPolicy policy = HttpVersionPolicy.RequestVersionExact)
    {
        _version = version;
        _versionPolicy = policy;
        return this;
    }

    public NexusRequest Retry(int additionalAttempts)
    {
        if (additionalAttempts is < 0 or > 5)
            throw new ArgumentOutOfRangeException(nameof(additionalAttempts));
        _retries = additionalAttempts;
        return this;
    }

    public NexusRequest Content(Func<HttpContent> factory)
    {
        _body = factory ?? throw new ArgumentNullException(nameof(factory));
        return this;
    }

    public NexusRequest Json<T>(T value) => Content(() => RequestJsonSerializer.Serialize(value));
    public NexusRequest Body<T>(T value) => Content(() => _client.Serializer.Serialize(value));
    public NexusRequest Text(string text, string mediaType = "text/plain") =>
        Content(() => new StringContent(text, Encoding.UTF8, mediaType));
    public NexusRequest Form(IEnumerable<KeyValuePair<string, string>> fields)
    {
        var snapshot = fields.ToArray();
        return Content(() => new FormUrlEncodedContent(snapshot));
    }

    public NexusRequest Upload(string path, string mediaType = "application/octet-stream") =>
        Content(() => OpenFileContent(path, mediaType));

    public NexusRequest UploadWithProgress(string path, IProgress<long> progress, string mediaType = "application/octet-stream")
    {
        ArgumentNullException.ThrowIfNull(progress);
        return Content(() => new ProgressFileContent(path, mediaType, progress));
    }

    public NexusRequest Multipart(Action<MultipartFormDataContent> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        return Content(() =>
        {
            var multipart = new MultipartFormDataContent();
            try
            {
                configure(multipart);
                return multipart;
            }
            catch
            {
                multipart.Dispose();
                throw;
            }
        });
    }

    public NexusRequest MultipartFile(string path, string fieldName, string mediaType = "application/octet-stream") =>
        Multipart(multipart =>
        {
            var file = OpenFileContent(path, mediaType);
            try
            {
                multipart.Add(file, fieldName, Path.GetFileName(path));
            }
            catch
            {
                file.Dispose();
                throw;
            }
        });

    private static HttpContent OpenFileContent(string path, string mediaType)
    {
        var contentType = MediaTypeHeaderValue.Parse(mediaType);
        return new StreamContent(File.OpenRead(path)) { Headers = { ContentType = contentType } };
    }

    public string Preview() => $"{_method.Method} <url redacted> ({_headers.Count} headers)";

    private Uri BuildUri()
    {
        var uri = _client.Resolve(_url);
        if (_query.Count == 0)
            return uri;

        var builder = new UriBuilder(uri);
        var encoded = string.Join("&", _query.Select(pair =>
            Uri.EscapeDataString(pair.Key) + "=" + Uri.EscapeDataString(pair.Value)));
        builder.Query = builder.Query.Length > 1 ? builder.Query[1..] + "&" + encoded : encoded;
        return builder.Uri;
    }

    public async Task<HttpResponseMessage> SendAsync(CancellationToken cancellationToken = default)
    {
        using var deadline = CreateDeadline(cancellationToken);
        return await SendCoreAsync(deadline.Token).ConfigureAwait(false);
    }

    private CancellationTokenSource CreateDeadline(CancellationToken cancellationToken)
    {
        var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_timeout);
        return deadline;
    }

    private async Task<HttpResponseMessage> SendCoreAsync(CancellationToken cancellationToken)
    {
        var uri = BuildUri();
        var retries = _body is null && (_method == HttpMethod.Get || _method == HttpMethod.Head ||
            _method == HttpMethod.Options) ? _retries : 0;

        for (var attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var request = new HttpRequestMessage(_method, uri)
            {
                Version = _version,
                VersionPolicy = _versionPolicy,
                Content = _body?.Invoke()
            };

            foreach (var pair in _headers)
                request.Headers.Add(pair.Key, pair.Value);

            var response = await _client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (attempt >= retries || response.StatusCode is not
                (HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout
                or HttpStatusCode.TooManyRequests))
                return response;

            var retryAfter = response.Headers.RetryAfter;
            var delay = retryAfter?.Delta ?? (retryAfter?.Date is { } date
                ? date - DateTimeOffset.UtcNow
                : TimeSpan.FromMilliseconds(200 * (1 << attempt) + Random.Shared.Next(100)));
            if (delay > TimeSpan.FromSeconds(30))
                return response;

            response.Dispose();
            if (delay > TimeSpan.Zero)
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }
    }

    public Task<T> GetAsync<T>(CancellationToken cancellationToken = default) =>
        Method(HttpMethod.Get).ReadAsync<T>(cancellationToken);
    public Task<T> PostAsync<T>(CancellationToken cancellationToken = default) =>
        Method(HttpMethod.Post).ReadAsync<T>(cancellationToken);

    public async Task<T> ReadAsync<T>(CancellationToken cancellationToken = default)
    {
        using var deadline = CreateDeadline(cancellationToken);
        using var response = await SendCoreAsync(deadline.Token).ConfigureAwait(false);
        await CheckStatusAsync(response, deadline.Token).ConfigureAwait(false);
        var bytes = await BufferAsync(response, deadline.Token).ConfigureAwait(false);
        return (await _client.Serializer.DeserializeAsync<T>(bytes, deadline.Token).ConfigureAwait(false))
            ?? throw new JsonException("The response did not contain a non-null value.");
    }

    public async Task<byte[]> ReadBytesAsync(CancellationToken cancellationToken = default)
    {
        using var deadline = CreateDeadline(cancellationToken);
        using var response = await SendCoreAsync(deadline.Token).ConfigureAwait(false);
        await CheckStatusAsync(response, deadline.Token).ConfigureAwait(false);
        return await BufferAsync(response, deadline.Token).ConfigureAwait(false);
    }

    public async Task<string> ReadStringAsync(CancellationToken cancellationToken = default)
    {
        using var deadline = CreateDeadline(cancellationToken);
        using var response = await SendCoreAsync(deadline.Token).ConfigureAwait(false);
        await CheckStatusAsync(response, deadline.Token).ConfigureAwait(false);
        var bytes = await BufferAsync(response, deadline.Token).ConfigureAwait(false);
        var charset = response.Content.Headers.ContentType?.CharSet?.Trim('"');
        using var reader = new StreamReader(new MemoryStream(bytes),
            charset is null ? Encoding.UTF8 : Encoding.GetEncoding(charset));
        return await reader.ReadToEndAsync(deadline.Token).ConfigureAwait(false);
    }

    public async Task EnsureSuccessAsync(CancellationToken cancellationToken = default)
    {
        using var deadline = CreateDeadline(cancellationToken);
        using var response = await SendCoreAsync(deadline.Token).ConfigureAwait(false);
        await CheckStatusAsync(response, deadline.Token).ConfigureAwait(false);
    }

    public async Task CopyToAsync(Stream destination, IProgress<long>? progress = null,
        CancellationToken cancellationToken = default)
    {
        using var deadline = CreateDeadline(cancellationToken);
        using var response = await SendCoreAsync(deadline.Token).ConfigureAwait(false);
        await CheckStatusAsync(response, deadline.Token).ConfigureAwait(false);
        await CopyContentAsync(response, destination, null, progress, deadline.Token).ConfigureAwait(false);
    }

    public async Task DownloadAsync(string path, bool overwrite = false, IProgress<long>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var fullPath = Path.GetFullPath(path);
        var temporary = Path.Combine(Path.GetDirectoryName(fullPath)!, $".nexus-{Guid.NewGuid():N}.tmp");
        var created = false;
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                created = true;
                await CopyToAsync(output, progress, cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, fullPath, overwrite);
            created = false;
        }
        finally
        {
            if (created)
                File.Delete(temporary);
        }
    }

    private async Task CheckStatusAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
            return;

        NexusProblem? problem = null;
        if (response.Content.Headers.ContentType?.MediaType == "application/problem+json")
        {
            try
            {
                var bytes = await BufferAsync(response, cancellationToken).ConfigureAwait(false);
                problem = JsonSerializer.Deserialize(bytes, NexusJsonContext.Default.NexusProblem);
            }
            catch (Exception exception) when (exception is JsonException or InvalidDataException)
            {
                // Preserve the HTTP status when the problem body cannot be read.
            }
        }

        throw new NexusHttpException(response.StatusCode, problem);
    }

    internal async Task<byte[]> BufferAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await CopyContentAsync(response, buffer, _client.MaxBufferedBytes, null, cancellationToken).ConfigureAwait(false);
        return buffer.ToArray();
    }

    private static async Task CopyContentAsync(HttpResponseMessage response, Stream output, long? limit,
        IProgress<long>? progress, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength > limit)
            throw new InvalidDataException("The response exceeds the configured size limit.");

        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        const int chunkSize = 16 * 1024;
        var buffer = ArrayPool<byte>.Shared.Rent(chunkSize);
        try
        {
            long transferred = 0;
            int count;
            while ((count = await input.ReadAsync(buffer.AsMemory(0, chunkSize), cancellationToken)
                .ConfigureAwait(false)) != 0)
            {
                transferred += count;
                if (transferred > limit)
                    throw new InvalidDataException("The response exceeds the configured size limit.");
                await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                progress?.Report(transferred);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(NexusProblem))]
internal sealed partial class NexusJsonContext : JsonSerializerContext;
