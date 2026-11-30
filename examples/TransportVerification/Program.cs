using System.Net;
using System.Net.Quic;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Sunmeat.Nexus;
using Sunmeat.Nexus.WebSockets;

var requireQuic = args.Contains("--require-quic");
var enableQuic = QuicConnection.IsSupported && QuicListener.IsSupported;
if (requireQuic && !enableQuic)
    throw new PlatformNotSupportedException("QUIC is required for this verification.");

using var key = RSA.Create(2048);
var certificateRequest = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
var names = new SubjectAlternativeNameBuilder();
names.AddDnsName("localhost");
names.AddIpAddress(IPAddress.Loopback);
certificateRequest.CertificateExtensions.Add(names.Build());
using var certificate = certificateRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));

var port = ReservePort();
var plaintextPort = ReservePort();
var quicPort = ReservePort();
var builder = WebApplication.CreateBuilder();
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(server =>
{
    server.Listen(IPAddress.Loopback, port, listen =>
    {
        listen.UseHttps(certificate);
        listen.Protocols = HttpProtocols.Http1AndHttp2;
    });
    if (enableQuic)
    {
        server.Listen(IPAddress.Loopback, quicPort, listen =>
        {
            listen.UseHttps(certificate);
            listen.Protocols = HttpProtocols.Http3;
        });
    }
    server.Listen(IPAddress.Loopback, plaintextPort);
});
await using var app = builder.Build();
app.UseWebSockets();
app.MapGet("/version", (HttpContext context) => context.Request.Protocol);
app.Map("/socket", async (HttpContext context) =>
{
    using var socket = await context.WebSockets.AcceptWebSocketAsync();
    await socket.SendAsync("Hello "u8.ToArray(), WebSocketMessageType.Text, false, context.RequestAborted);
    await socket.SendAsync("Nexus"u8.ToArray(), WebSocketMessageType.Text, true, context.RequestAborted);
    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "", context.RequestAborted);
});

var payload = "sunmeat-nexus"u8.ToArray();
var fileRequests = 0;
app.MapGet("/file", async (HttpContext context) =>
{
    var attempt = Interlocked.Increment(ref fileRequests);
    context.Response.Headers.ETag = attempt == 2 ? "\"other\"" : "\"test\"";
    if (attempt == 1)
    {
        context.Response.ContentLength = payload.Length;
        await context.Response.Body.WriteAsync(payload.AsMemory(0, 7), context.RequestAborted);
        await context.Response.Body.FlushAsync(context.RequestAborted);
        // Finish with an early EOF. The progress observer cancels the test once the prefix is persisted.
        await Task.Delay(TimeSpan.FromSeconds(3), context.RequestAborted);
        return;
    }

    if (context.Request.Headers.Range != "bytes=7-" || context.Request.Headers.IfRange != "\"test\"")
    {
        context.Response.StatusCode = 400;
        return;
    }

    context.Response.StatusCode = 206;
    context.Response.Headers.ContentRange = $"bytes 7-{payload.Length - 1}/{payload.Length}";
    context.Response.ContentLength = payload.Length - 7;
    await context.Response.Body.WriteAsync(payload.AsMemory(7), context.RequestAborted);
});

using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
await app.StartAsync(deadline.Token);
try
{
    using var transport = new SocketsHttpHandler { UseProxy = false };
    transport.SslOptions.CertificateChainPolicy = new()
    {
        TrustMode = X509ChainTrustMode.CustomRootTrust,
        CustomTrustStore = { certificate },
        RevocationMode = X509RevocationMode.NoCheck
    };
    using var http = new HttpClient(transport);
    using var client = new NexusClient(http);
    foreach (var version in enableQuic ? new[] { HttpVersion.Version20, HttpVersion.Version30 } : [HttpVersion.Version20])
    {
        using var response = await client.Request($"https://127.0.0.1:{(version.Major == 3 ? quicPort : port)}/version")
            .HttpVersion(version).SendAsync(deadline.Token);
        response.EnsureSuccessStatusCode();
        if (response.Version != version)
            throw new InvalidOperationException($"Expected HTTP/{version}, received HTTP/{response.Version}.");
        Console.WriteLine($"Negotiated HTTP/{response.Version} over loopback TLS.");
    }

    await using (var socket = await NexusWebSocket.ConnectAsync(new Uri($"ws://127.0.0.1:{plaintextPort}/socket"),
        cancellationToken: deadline.Token))
    {
        if ((await socket.ReceiveAsync(deadline.Token))?.Text != "Hello Nexus" ||
            await socket.ReceiveAsync(deadline.Token) is not null)
            throw new InvalidOperationException("WebSocket fragmentation verification failed.");
        await socket.CloseAsync(deadline.Token);
        Console.WriteLine("WebSocket fragmentation and close verified.");
    }

    var directory = Directory.CreateTempSubdirectory();
    try
    {
        var destination = Path.Combine(directory.FullName, "file.txt");
        var uri = new Uri($"http://127.0.0.1:{plaintextPort}/file");
        using var interruption = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        try
        {
            await Nexus.DownloadResumableAsync(uri, destination, progress: new InlineProgress(_ => interruption.Cancel()),
                cancellationToken: interruption.Token);
            throw new InvalidOperationException("Expected an interrupted download.");
        }
        catch (OperationCanceledException) when (interruption.IsCancellationRequested && !deadline.IsCancellationRequested)
        {
        }
        try
        {
            await Nexus.DownloadResumableAsync(uri, destination, cancellationToken: deadline.Token);
            throw new InvalidOperationException("Expected the mismatched resource to be rejected.");
        }
        catch (InvalidDataException)
        {
        }

        await Nexus.DownloadResumableAsync(uri, destination, cancellationToken: deadline.Token);
        if (!File.ReadAllBytes(destination).AsSpan().SequenceEqual(payload))
            throw new InvalidOperationException("Resumed download did not match the original resource.");
        Console.WriteLine("Interrupted download, changed ETag, and validated range resume verified.");
    }
    finally
    {
        directory.Delete(recursive: true);
    }
}
finally
{
    await app.StopAsync();
}

static int ReservePort()
{
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    return ((IPEndPoint)listener.LocalEndpoint).Port;
}

internal sealed class InlineProgress(Action<long> report) : IProgress<long>
{
    public void Report(long value) => report(value);
}
