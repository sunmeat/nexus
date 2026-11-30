using System.Net;
using Nexus.Generated;
using Sunmeat.Nexus;
using Sunmeat.Nexus.Testing;

using var http = new HttpClient(new NexusFakeHandler((request, _) => Task.FromResult(
    new HttpResponseMessage(request.RequestUri?.AbsolutePath == "/users/42" ? HttpStatusCode.OK : HttpStatusCode.NotFound)
    {
        Content = new StringContent("""{"name":"Olena","active":true}""")
    }))) { BaseAddress = new Uri("https://example.test/") };
using var client = new NexusClient(http);
var user = await new ApiClient(client).GetUserAsync("42");
Console.WriteLine(user.Field_name);
return user.Field_name == "Olena" && user.Field_active is true ? 0 : 1;
