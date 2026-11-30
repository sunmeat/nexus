using System.Net;
using System.Text;
using System.Text.Json;
using Sunmeat.Nexus;
using Sunmeat.Nexus.GraphQL;
using Sunmeat.Nexus.OAuth;
using Sunmeat.Nexus.OpenApi;
using Sunmeat.Nexus.Prism;
using Sunmeat.Nexus.Reports;
using Sunmeat.Nexus.Sse;
using Sunmeat.Nexus.Testing;
using Sunmeat.Prism;
using Xunit;

namespace Nexus.Tests;

public sealed class ModuleTests
{
    [Fact]
    public async Task SseJoinsDataAndSendsLastDeliveredEventIdOnReconnect()
    {
        var calls = 0;
        using var http = new HttpClient(new NexusFakeHandler((request, _) =>
        {
            calls++;
            if (calls > 1)
            {
                Assert.Equal("42", Assert.Single(request.Headers.GetValues("Last-Event-ID")));
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("\uFEFF: heartbeat\rretry: 100\r\nid: 42\nevent: stock\ndata: one\r\ndata: two\r\n\r\nid: incomplete",
                    Encoding.UTF8, "text/event-stream")
            });
        }));
        using var client = new NexusClient(http);
        var events = new List<NexusSseEvent>();
        await foreach (var item in new NexusSse(client).ConnectAsync("https://example.test/events",
            new() { MaxReconnectAttempts = 2 }))
            events.Add(item);
        Assert.Equal(new NexusSseEvent("stock", "one\ntwo", "42"), Assert.Single(events));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task SseRejectsOversizedEvents()
    {
        using var http = new HttpClient(new NexusFakeHandler((_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("data: 1234567890\n\n", Encoding.UTF8, "text/event-stream")
            })));
        using var client = new NexusClient(http);
        await using var events = new NexusSse(client).ConnectAsync("https://example.test/events",
            new() { MaxEventCharacters = 8 }).GetAsyncEnumerator();
        await Assert.ThrowsAsync<InvalidDataException>(async () => await events.MoveNextAsync());
    }

    [Fact]
    public async Task OAuthCoordinatesConcurrentTokenRequests()
    {
        var calls = 0;
        using var http = new HttpClient(new NexusFakeHandler(async (request, token) =>
        {
            Interlocked.Increment(ref calls);
            Assert.Equal("Basic", request.Headers.Authorization!.Scheme);
            var form = await request.Content!.ReadAsStringAsync(token);
            Assert.Contains("grant_type=client_credentials", form);
            Assert.Contains("scope=api.read", form);
            await Task.Delay(10, token);
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"access_token":"test","token_type":"Bearer","expires_in":300}""")
            };
        }));
        using var client = new NexusClient(http);
        var provider = new OAuthTokenProvider(client, new("https://identity.example.test/token"), "id", "secret", "api.read");
        var tokens = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => provider.GetTokenAsync()));
        Assert.All(tokens, value => Assert.Equal("test", value));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void OAuthPkceMatchesTheRfc7636Vector() =>
        Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
            OAuthTokenProvider.CreateCodeChallenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));

    [Fact]
    public async Task OAuthRefreshUsesTheRefreshTokenAfterCodeExchange()
    {
        var calls = 0;
        using var http = new HttpClient(new NexusFakeHandler(async (request, token) =>
        {
            var body = await request.Content!.ReadAsStringAsync(token);
            var call = ++calls;
            if (call == 1)
            {
                Assert.Contains("grant_type=authorization_code", body);
                Assert.Contains("code_verifier=", body);
                return new(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"access_token":"one","token_type":"Bearer","expires_in":0,"refresh_token":"rotate"}""")
                };
            }
            Assert.Contains("grant_type=refresh_token", body);
            Assert.Contains("refresh_token=rotate", body);
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"access_token":"two","token_type":"Bearer","expires_in":600}""")
            };
        }));
        using var client = new NexusClient(http);
        var provider = new OAuthTokenProvider(client, new("https://identity.example.test/token"), "id");
        Assert.Equal("one", await provider.ExchangeAuthorizationCodeAsync("code", new Uri("http://127.0.0.1/cb"),
            OAuthTokenProvider.CreateCodeVerifier()));
        Assert.Equal("two", await provider.GetTokenAsync());
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task OAuthDoesNotSubstituteServiceCredentialsForAnExpiredUserToken()
    {
        var calls = 0;
        using var http = new HttpClient(new NexusFakeHandler((_, _) =>
        {
            calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"access_token":"user","token_type":"Bearer","expires_in":0}""")
            });
        }));
        using var client = new NexusClient(http);
        var provider = new OAuthTokenProvider(client, new("https://identity.example.test/token"), "id", "secret");
        await provider.ExchangeAuthorizationCodeAsync("code", new Uri("http://127.0.0.1/cb"),
            OAuthTokenProvider.CreateCodeVerifier());

        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetTokenAsync());
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task GraphQlPreservesPartialDataAndUsesVariables()
    {
        using var http = new HttpClient(new NexusFakeHandler(async (request, token) =>
        {
            using var document = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Assert.Equal(17, document.RootElement.GetProperty("variables").GetProperty("id").GetInt32());
            Assert.Equal(HttpMethod.Post, request.Method);
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"data":{"name":"Olena"},"errors":[{"message":"Restricted"}]}""")
            };
        }));
        using var client = new NexusClient(http);
        var result = await new NexusGraphQl(client, "https://example.test/graphql")
            .ExecuteAsync<JsonElement>("query Name($id: ID!) { name(id: $id) }", new { id = 17 });
        Assert.Equal("Olena", result.Data.GetProperty("name").GetString());
        Assert.True(result.HasErrors);
        Assert.Equal("Restricted", Assert.Single(result.Errors!).Message);
    }

    [Fact]
    public void OpenApiRejectsExternalReferences()
    {
        var document = """{"openapi":"3.1.0","paths":{},"components":{"schemas":{"User":{"$ref":"https://example.test/model.json"}}}}""";
        Assert.Throws<InvalidDataException>(() => OpenApiClientGenerator.Generate(document));
    }

    [Fact]
    public void ReportEncodesOperationNames()
    {
        var report = NexusHtmlReport.Render([new("<img src=x>", 200, TimeSpan.FromMilliseconds(10))]);
        Assert.Contains("&lt;img src=x&gt;", report);
        Assert.DoesNotContain("<img src=x>", report);
    }

    [Fact]
    public async Task ProgressUploadStreamsTheFileAndReportsBytes()
    {
        var path = Path.GetTempFileName();
        try
        {
            var payload = new string('x', 20_000);
            await File.WriteAllTextAsync(path, payload);
            var received = new List<long>();
            using var http = new HttpClient(new NexusFakeHandler(async (request, token) =>
            {
                using var output = new MemoryStream();
                await request.Content!.CopyToAsync(output, token);
                Assert.Equal(payload, Encoding.UTF8.GetString(output.ToArray()));
                return new(HttpStatusCode.OK);
            }));
            using var client = new NexusClient(http);
            await client.Request("https://example.test/upload").Method(HttpMethod.Post)
                .UploadWithProgress(path, new InlineProgress(received.Add)).EnsureSuccessAsync();
            Assert.Equal(payload.Length, received.Last());
            Assert.True(received.Count > 1);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(PrismFormat.Json)]
    [InlineData(PrismFormat.Xml)]
    [InlineData(PrismFormat.Yaml)]
    [InlineData(PrismFormat.Toml)]
    [InlineData(PrismFormat.Cbor)]
    [InlineData(PrismFormat.Binary)]
    public async Task PrismSerializerRoundTripsSupportedFormats(PrismFormat format)
    {
        var serializer = new NexusPrismSerializer(format);
        using var serialized = serializer.Serialize(new FormatFixture { Name = "Nexus" });
        Assert.Equal(serializer.MediaType, serialized.Headers.ContentType!.MediaType);
        var result = await serializer.DeserializeAsync<FormatFixture>(await serialized.ReadAsByteArrayAsync(), default);
        Assert.Equal("Nexus", result!.Name);
    }

    private sealed class InlineProgress(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }

    public sealed class FormatFixture
    {
        public string Name { get; set; } = "";
    }
}
