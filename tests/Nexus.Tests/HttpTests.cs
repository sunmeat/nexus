using System.Net;
using System.Net.Sockets;
using System.Text;
using Sunmeat.Nexus;
using Sunmeat.Nexus.Testing;
using Xunit;

namespace Nexus.Tests;

public sealed class HttpTests
{
    [Fact]
    public async Task BuildsRelativeUrlAndReadsJson()
    {
        using var http = new HttpClient(new Fake(request =>
        {
            Assert.Equal("https://example.test/api/users/a%2Fb?active=true&search=a%20b",
                request.RequestUri!.AbsoluteUri);
            return new(HttpStatusCode.OK) { Content = new StringContent("42") };
        }))
        { BaseAddress = new("https://example.test/api/") };
        using var client = new NexusClient(http);

        var value = await client.Request("users/{id}").Route("id", "a/b")
            .Query("active", true).Query("search", "a b").GetAsync<int>();

        Assert.Equal(42, value);
    }

    [Fact]
    public async Task ReadsStructuredProblem()
    {
        using var http = new HttpClient(new Fake(_ => new(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{"title":"Invalid","status":400}""",
                Encoding.UTF8, "application/problem+json")
        }));
        using var client = new NexusClient(http);
        var exception = await Assert.ThrowsAsync<NexusHttpException>(() =>
            client.Request("https://example.test").ReadBytesAsync());
        Assert.Equal(HttpStatusCode.BadRequest, exception.StatusCode);
        Assert.Equal("Invalid", exception.Problem!.Title);
    }

    [Fact]
    public async Task RejectsOverLimitBody()
    {
        using var http = new HttpClient(new Fake(_ => new(HttpStatusCode.OK)
        {
            Content = new StringContent("12345")
        }));
        using var client = new NexusClient(http, maxBufferedBytes: 4);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            client.Request("https://example.test").ReadBytesAsync());
    }

    [Fact]
    public async Task RetriesGetAndDoesNotRetryPost()
    {
        var count = 0;
        using var http = new HttpClient(new Fake(_ =>
        {
            count++;
            var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            response.Headers.RetryAfter = new(TimeSpan.Zero);
            return response;
        }));
        using var client = new NexusClient(http);
        using var get = await client.Request("https://example.test").Retry(2).SendAsync();
        Assert.Equal(3, count);
        using var post = await client.Request("https://example.test").Method(HttpMethod.Post).Retry(2).SendAsync();
        Assert.Equal(4, count);
    }

    [Fact]
    public async Task PreservesExistingDownloadOnFailure()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var target = Path.Combine(directory.FullName, "target");
            await File.WriteAllTextAsync(target, "original");
            using var http = new HttpClient(new Fake(_ => new(HttpStatusCode.NotFound)));
            using var client = new NexusClient(http);
            await Assert.ThrowsAsync<NexusHttpException>(() =>
                client.Request("https://example.test").DownloadAsync(target, overwrite: true));
            Assert.Equal("original", await File.ReadAllTextAsync(target));
            Assert.Single(directory.GetFiles());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task PaginationRejectsRepeatedUrl()
    {
        var pages = Sunmeat.Nexus.Nexus.PaginateAsync("first", (url, _) =>
            Task.FromResult(new NexusPage<int>([1], url)));
        await using var enumerator = pages.GetAsyncEnumerator();
        Assert.True(await enumerator.MoveNextAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await enumerator.MoveNextAsync());
    }

    [Fact]
    public void PreviewOmitsCredentials()
    {
        using var client = new NexusClient();
        var preview = client.Request("https://example.test/private?token=url-secret")
            .BearerToken("bearer-secret").ApiKey("X-Key", "key-secret").Query("token", "query-secret").Preview();

        Assert.DoesNotContain("secret", preview);
        Assert.DoesNotContain("private", preview);
    }

    [Fact]
    public async Task CancellationPreventsSending()
    {
        using var http = new HttpClient(new Fake(_ => throw new InvalidOperationException("Unexpected send.")));
        using var client = new NexusClient(http);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.Request("https://example.test").SendAsync(new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task DefaultTransportReturnsRedirectWithoutFollowingIt()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var client = new NexusClient();
        var request = client.Request($"http://127.0.0.1:{port}/redirect")
            .ApiKey("X-Test-Key", "test-value").SendAsync(deadline.Token);

        using var socket = await listener.AcceptTcpClientAsync(deadline.Token);
        await using var stream = socket.GetStream();
        using var reader = new StreamReader(stream, leaveOpen: true);
        while ((await reader.ReadLineAsync(deadline.Token)) is { Length: > 0 })
        {
        }

        await stream.WriteAsync(
            "HTTP/1.1 302 Found\r\nLocation: http://localhost:1/next\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(),
            deadline.Token);
        using var response = await request;
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
    }

    [Fact]
    public async Task CanStreamBeyondTheBufferLimit()
    {
        using var http = new HttpClient(new Fake(_ => new(HttpStatusCode.OK)
        {
            Content = new StringContent("12345")
        }));
        using var client = new NexusClient(http, maxBufferedBytes: 4);
        using var destination = new MemoryStream();

        await client.Request("https://example.test").CopyToAsync(destination);

        Assert.Equal("12345", Encoding.UTF8.GetString(destination.ToArray()));
    }

    [Fact]
    public async Task RateLimiterRejectsRequestsBeyondTheLimit()
    {
        using var rateLimiter = new NexusRateLimitHandler(1, TimeSpan.FromMinutes(1))
        {
            InnerHandler = new Fake(_ => new(HttpStatusCode.OK))
        };
        using var http = new HttpClient(rateLimiter, disposeHandler: false);
        using var client = new NexusClient(http);
        using var response = await client.Request("https://example.test").SendAsync();

        await Assert.ThrowsAsync<NexusRateLimitException>(() =>
            client.Request("https://example.test").SendAsync());
    }

    [Fact]
    public async Task TimeoutCancelsTheHandler()
    {
        using var http = new HttpClient(new NexusFakeHandler(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new(HttpStatusCode.OK);
        }));
        using var client = new NexusClient(http);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.Request("https://example.test").Timeout(TimeSpan.FromMilliseconds(50)).SendAsync());
    }

    [Fact]
    public async Task CacheRefusesUrlsWithQueryParameters()
    {
        using var cache = new NexusPublicCache();
        await Assert.ThrowsAsync<ArgumentException>(() =>
            cache.GetBytesAsync(new Uri("https://example.test/resource?token=example")));
    }

    [Fact]
    public async Task SendsConditionalHeaders()
    {
        using var http = new HttpClient(new Fake(request =>
        {
            Assert.Equal("\"v1\"", Assert.Single(request.Headers.IfNoneMatch).Tag);
            Assert.Equal(DateTimeOffset.UnixEpoch, request.Headers.IfModifiedSince);
            return new(HttpStatusCode.NotModified);
        }));
        using var client = new NexusClient(http);
        using var response = await client.Request("https://example.test")
            .IfNoneMatch("\"v1\"").IfModifiedSince(DateTimeOffset.UnixEpoch).SendAsync();
        Assert.Equal(HttpStatusCode.NotModified, response.StatusCode);
    }

    private sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) => Task.FromResult(respond(request));
    }
}
