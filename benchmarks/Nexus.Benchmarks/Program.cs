using System.Net;
using System.Text;
using System.Text.Json;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using Sunmeat.Nexus;
using Sunmeat.Nexus.Testing;

BenchmarkSwitcher.FromAssembly(typeof(HttpBenchmarks).Assembly).Run(args);

[MemoryDiagnoser]
public class HttpBenchmarks
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private HttpClient _http = null!;
    private NexusClient _nexus = null!;

    [GlobalSetup]
    public void Setup()
    {
        _http = new HttpClient(new NexusFakeHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("42", Encoding.UTF8, "application/json")
            })))
        { BaseAddress = new Uri("https://example.test/") };
        _nexus = new NexusClient(_http);
    }

    [Benchmark(Baseline = true)]
    public async Task<int> HttpClientJson()
    {
        using var response = await _http.GetAsync("test", HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsByteArrayAsync();
        return JsonSerializer.Deserialize<int>(body, JsonOptions);
    }

    [Benchmark]
    public Task<int> NexusJson() => _nexus.Request("test").GetAsync<int>();

    [GlobalCleanup]
    public void Cleanup()
    {
        _nexus.Dispose();
        _http.Dispose();
    }
}
