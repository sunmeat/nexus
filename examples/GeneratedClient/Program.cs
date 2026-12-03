using System.Net;
using System.Text;
using Sunmeat.Nexus;
using Sunmeat.Nexus.Testing;

using var http = new HttpClient(new NexusFakeHandler((request, _) => Task.FromResult(
    request.RequestUri?.AbsolutePath switch
    {
        "/users" => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""[{"name":"Olena"}]""")
        },
        "/problem" => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{"title":"Invalid","status":400}""",
                Encoding.UTF8, "application/problem+json")
        },
        "/stream" => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(new string('x', 128))
        },
        _ => new HttpResponseMessage(HttpStatusCode.NotFound)
    })))
{ BaseAddress = new Uri("https://example.test/") };

using var client = new NexusClient(http, maxBufferedBytes: 64);
var users = await new IUserApiClient(client).GetUsersAsync();
if (users.Single().Name != "Olena")
    throw new InvalidOperationException("The generated client returned an unexpected result.");

try
{
    await client.Request("problem").ReadBytesAsync();
    throw new InvalidOperationException("The request should have failed.");
}
catch (NexusHttpException exception) when (exception.Problem?.Title == "Invalid")
{
    Console.WriteLine(exception.Problem.Title);
}

using var destination = new MemoryStream();
await client.Request("stream").CopyToAsync(destination);
if (destination.Length != 128)
    throw new InvalidOperationException("The streamed response was incomplete.");

Console.WriteLine(users.Single().Name);

internal interface IUserApi
{
    [NexusGet("users")]
    Task<User[]> GetUsersAsync(CancellationToken cancellationToken = default);
}

internal sealed record User(string Name);
