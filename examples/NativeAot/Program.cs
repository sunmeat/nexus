using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Sunmeat.Nexus;
using Sunmeat.Nexus.Testing;

using var http = new HttpClient(new NexusFakeHandler(async (request, token) =>
{
    var value = await request.Content!.ReadFromJsonAsync(DemoJson.Default.Message, token);
    return new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = JsonContent.Create(value! with { Text = value.Text + "!" }, DemoJson.Default.Message)
    };
}));
using var client = new NexusClient(http);
var result = await client.Request("https://example.test/messages").Method(HttpMethod.Post)
    .Json(new Message("Nexus"), DemoJson.Default.Message).ReadJsonAsync(DemoJson.Default.Message);
Console.WriteLine(result.Text);
return result.Text == "Nexus!" ? 0 : 1;

internal sealed record Message(string Text);

[JsonSerializable(typeof(Message))]
internal sealed partial class DemoJson : JsonSerializerContext;
