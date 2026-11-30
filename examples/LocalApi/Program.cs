using Sunmeat.Nexus;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddTransient<NexusDiagnosticsHandler>();
builder.Services.AddTransient(_ => new NexusRateLimitHandler(100, TimeSpan.FromMinutes(1)));
builder.Services.AddHttpClient("NexusDemo", client =>
    client.BaseAddress = new Uri("http://127.0.0.1:5078/"))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    })
    .AddHttpMessageHandler<NexusRateLimitHandler>()
    .AddHttpMessageHandler<NexusDiagnosticsHandler>();
builder.Services.AddScoped(services =>
    new NexusClient(services.GetRequiredService<IHttpClientFactory>().CreateClient("NexusDemo"), disposeHttpClient: true));
var app = builder.Build();

app.MapGet("/users", (bool? active) =>
    new[] { new User("Olena", true), new User("Taras", false) }
        .Where(user => active is null || user.Active == active));
app.MapGet("/proxy/users", async (NexusClient client, CancellationToken cancellationToken) =>
    await client.Request("users").GetAsync<User[]>(cancellationToken));
app.MapGet("/files/example.txt", () => Results.Text("Local file transfer example"));
app.MapGet("/events", async (HttpContext context) =>
{
    context.Response.ContentType = "text/event-stream";
    await context.Response.WriteAsync("id: 1\nevent: notice\ndata: Nexus is ready.\n\n", context.RequestAborted);
});
app.MapPost("/graphql-fixture", () => Results.Json(new { data = new { name = "Olena" } }));
app.Run("http://127.0.0.1:5078");

internal sealed record User(string Name, bool Active);
