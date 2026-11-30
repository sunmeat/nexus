namespace Sunmeat.Nexus.Testing;

/// <summary>Runs a caller-provided HTTP response function without a network transport.</summary>
public sealed class NexusFakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
    : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _respond =
        respond ?? throw new ArgumentNullException(nameof(respond));

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return _respond(request, cancellationToken);
    }
}
