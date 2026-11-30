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

app.MapGet("/users", () => new[] { new User("Olena"), new User("Taras") });
app.MapGet("/proxy/users", async (NexusClient client, CancellationToken cancellationToken) =>
    await client.Request("users").GetAsync<User[]>(cancellationToken));
app.MapGet("/files/manual.pdf", () => Results.Text("Local file transfer example"));
app.Run("http://127.0.0.1:5078");

internal sealed record User(string Name);
