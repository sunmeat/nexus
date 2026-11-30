using Sunmeat.Nexus;

var users = await Nexus.GetAsync<User[]>("http://127.0.0.1:5078/users");

using var client = new NexusClient(new Uri("http://127.0.0.1:5078/"));
var activeUsers = await client.Request("users")
    .Query("active", true)
    .Timeout(TimeSpan.FromSeconds(10))
    .Retry(2)
    .GetAsync<User[]>();

Console.WriteLine($"{users.Length} users, {activeUsers.Length} active.");
await client.Request("files/example.txt").DownloadAsync("example.txt", overwrite: true);

internal sealed record User(string Name, bool Active);
