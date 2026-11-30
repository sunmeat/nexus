using System.Net;
using Sunmeat.Diff;
using Sunmeat.Forge;
using Sunmeat.Guard;
using Sunmeat.Lens;
using Sunmeat.Morph;
using Sunmeat.Nexus;
using Sunmeat.Nexus.Prism;
using Sunmeat.Nexus.Pulse;
using Sunmeat.Nexus.Testing;
using Sunmeat.Prism;

var serializer = new NexusPrismSerializer(PrismFormat.Yaml);
var fixture = new ApiUser { Name = Forge.FirstName("uk-UA") };
using var logging = new NexusPulseHandler
{
    InnerHandler = new NexusFakeHandler((_, _) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = serializer.Serialize(fixture) }))
};
using var http = new HttpClient(logging, disposeHandler: false);
using var client = new NexusClient(http, serializer: serializer);
var user = await client.Request("https://api.example.test/users/1")
    .Header("Accept", serializer.MediaType).GetAsync<ApiUser>();
Guard.NotWhiteSpace(user.Name);
var view = Morph.Map<UserView>(user);
var comparison = Diff.CompareText(fixture.Name, view.Name);
var contract = Lens.Inspect<ApiUser>();
Console.WriteLine($"{view.Name}: {comparison}, {contract.Name}");
return view.Name == fixture.Name ? 0 : 1;

public sealed class ApiUser
{
    public string Name { get; set; } = "";
}

public sealed class UserView
{
    public string Name { get; set; } = "";
}
