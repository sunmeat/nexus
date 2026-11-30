using System.Net;
using Polly.CircuitBreaker;
using Sunmeat.Nexus;
using Sunmeat.Nexus.Resilience;
using Sunmeat.Nexus.Testing;
using Sunmeat.Nexus.Vault;
using Sunmeat.Vault;
using Xunit;

namespace Nexus.Tests;

public sealed class ContinuationTests
{
    private static readonly Uri Origin = new("https://example.test/");

    [Fact]
    public async Task VaultReadsTheCurrentCredentialAndRejectsOtherOrigins()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            await using var store = await Vault.OpenAsync(Path.Combine(directory.FullName, "fixture.vault"), "synthetic test password");
            var values = new List<string?>();
            using var handler = new VaultCredentialHandler(Origin, store, "test-token", null)
            {
                InnerHandler = new NexusFakeHandler((request, _) =>
                {
                    values.Add(request.Headers.Authorization?.Parameter);
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
                })
            };
            using var http = new HttpClient(handler, disposeHandler: false) { BaseAddress = Origin };
            using var nexus = new NexusClient(http);
            await store.SetAsync("test-token", "first-test-token");
            using var first = await nexus.Request("user").SendAsync();
            await store.SetAsync("test-token", "second-test-token");
            using var second = await nexus.Request("user").SendAsync();

            await Assert.ThrowsAsync<InvalidOperationException>(() => nexus.Request("https://other.test/user").SendAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(() => nexus.Request("user").Header("Host", "other.test").SendAsync());
            Assert.Equal(new[] { "first-test-token", "second-test-token" }, values);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task VaultApiKeyRejectsUnsafeHeaderValuesBeforeTransport()
    {
        var provider = new TestSecretProvider("test\r\nvalue");
        using var handler = new VaultCredentialHandler(Origin, provider, "api-key", "X-Api-Key")
        {
            InnerHandler = new NexusFakeHandler((_, _) => throw new InvalidOperationException("Unexpected transport invocation."))
        };
        using var http = new HttpClient(handler, disposeHandler: false) { BaseAddress = Origin };
        using var nexus = new NexusClient(http);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => nexus.Request("test").SendAsync());
        Assert.Contains("invalid header value", error.Message);
        Assert.DoesNotContain("test\r\nvalue", error.Message);
    }

    [Fact]
    public async Task CircuitBreakerHonorsCooldownAndRecoversOnSuccessfulProbe()
    {
        var calls = 0;
        var clock = new TestClock();
        var incidents = new List<NexusCircuitOpened>();
        using var handler = new NexusCircuitBreakerHandler(Origin, new()
        {
            MinimumThroughput = 2,
            BreakDuration = TimeSpan.FromSeconds(2),
            OnOpened = (incident, _) =>
            {
                incidents.Add(incident);
                throw new InvalidOperationException("A failed observer must not change the outcome.");
            }
        }, clock: clock)
        {
            InnerHandler = new NexusFakeHandler((_, _) =>
            {
                var response = new HttpResponseMessage(++calls <= 2 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK);
                response.Headers.RetryAfter = new(TimeSpan.FromSeconds(10));
                return Task.FromResult(response);
            })
        };
        using var http = new HttpClient(handler, disposeHandler: false) { BaseAddress = Origin };
        using var nexus = new NexusClient(http);
        using var first = await nexus.Request("test").SendAsync();
        using var second = await nexus.Request("test").SendAsync();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, second.StatusCode);
        Assert.Equal(new NexusCircuitOpened(503, TimeSpan.FromSeconds(10)), Assert.Single(incidents));
        clock.Advance(TimeSpan.FromSeconds(3));
        await Assert.ThrowsAnyAsync<BrokenCircuitException>(() => nexus.Request("test").SendAsync());
        Assert.Equal(2, calls);
        clock.Advance(TimeSpan.FromSeconds(8));
        using var probe = await nexus.Request("test").SendAsync();
        Assert.Equal(HttpStatusCode.OK, probe.StatusCode);
        using var current = await nexus.Request("test").SendAsync();
        Assert.Equal(4, calls);
    }

    [Fact]
    public async Task CircuitRejectsConcurrencyWithoutQueuing()
    {
        var reply = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var breaker = new NexusCircuitBreakerHandler(Origin, concurrency: 1)
        {
            InnerHandler = new NexusFakeHandler((_, _) => reply.Task)
        };
        using var http = new HttpClient(breaker, disposeHandler: false) { BaseAddress = Origin };
        using var nexus = new NexusClient(http);
        var active = nexus.Request("test").SendAsync();
        await Assert.ThrowsAsync<NexusConcurrencyLimitException>(() => nexus.Request("test").SendAsync());
        reply.SetResult(new(HttpStatusCode.OK));
        using var response = await active;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task AnonymousDeduplicationIsolatesCancellationAndResultBuffers()
    {
        var calls = 0;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var http = new HttpClient(new NexusFakeHandler(async (_, token) =>
        {
            Interlocked.Increment(ref calls);
            await release.Task.WaitAsync(token);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([42]) };
        }));
        using var requests = new NexusPublicRequests(new NexusClient(http), 1);
        var url = new Uri(Origin, "public");
        using var canceled = new CancellationTokenSource();
        var first = requests.GetBytesAsync(url, canceled.Token);
        var second = requests.GetBytesAsync(url);
        var third = requests.GetBytesAsync(url);
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        await Assert.ThrowsAsync<NexusRateLimitException>(() => requests.GetBytesAsync(new Uri(Origin, "other")));
        await Assert.ThrowsAsync<ArgumentException>(() => requests.GetBytesAsync(new Uri(Origin, "public?token=fixture")));
        release.SetResult();

        var a = await second;
        var b = await third;
        a[0] = 0;
        Assert.Equal(42, b[0]);
        Assert.Equal(1, calls);
        Assert.Equal(new byte[] { 42 }, await requests.GetBytesAsync(url));
        Assert.Equal(2, calls);
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset _time = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => _time;
        public override long GetTimestamp() => _time.Ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public void Advance(TimeSpan value) => _time += value;
    }

    private sealed class TestSecretProvider(string value) : IVaultSecretProvider
    {
        public Task<T?> GetAsync<T>(string name, CancellationToken cancellationToken = default) =>
            Task.FromResult((T?)(object)value);
    }
}
