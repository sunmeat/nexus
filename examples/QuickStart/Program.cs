using Sunmeat.Nexus;

using var client = new NexusClient(new Uri("https://api.example.com/"));
string users = await client.Request("users")
    .Query("active", true)
    .Timeout(TimeSpan.FromSeconds(10))
    .Retry(2)
    .ReadStringAsync();

await client.Request("files/manual.pdf").DownloadAsync("manual.pdf");
