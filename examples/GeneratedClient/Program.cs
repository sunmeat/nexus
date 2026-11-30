using System.Net;
using Sunmeat.Nexus;
using Sunmeat.Nexus.Testing;

using var http = new HttpClient(new NexusFakeHandler((request, _) => Task.FromResult(
    new HttpResponseMessage(request.RequestUri?.AbsolutePath == "/users" ? HttpStatusCode.OK : HttpStatusCode.NotFound)
    {
        Content = new StringContent("[{\"name\":\"Olena\"}]")
    })))
{ BaseAddress = new Uri("https://example.test/") };
using var client = new NexusClient(http);
var users = await new IUserApiClient(client).GetUsersAsync();
Console.WriteLine(users.Single().Name);
return users.Single().Name == "Olena" ? 0 : 1;

internal interface IUserApi
{
    [NexusGet("users")]
    Task<User[]> GetUsersAsync(CancellationToken cancellationToken = default);
}

internal sealed record User(string Name);
