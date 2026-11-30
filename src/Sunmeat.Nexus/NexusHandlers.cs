using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace Sunmeat.Nexus;

/// <summary>Rejects excess requests without queuing. Register one handler per rate limit scope.</summary>
public sealed class NexusRateLimitHandler : DelegatingHandler
{
    private readonly object _gate = new();
    private readonly int _requestLimit;
    private readonly long _windowTicks;
    private long _windowStart = Stopwatch.GetTimestamp();
    private int _requests;

    public NexusRateLimitHandler(int requestLimit, TimeSpan window)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(requestLimit);
        if (window <= TimeSpan.Zero || window > TimeSpan.FromDays(1))
            throw new ArgumentOutOfRangeException(nameof(window));

        _requestLimit = requestLimit;
        _windowTicks = Math.Max(1, (long)(window.TotalSeconds * Stopwatch.Frequency));
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var now = Stopwatch.GetTimestamp();
            if (now - _windowStart >= _windowTicks)
            {
                _windowStart = now;
                _requests = 0;
            }

            if (_requests >= _requestLimit)
                throw new NexusRateLimitException();

            _requests++;
        }

        return base.SendAsync(request, cancellationToken);
    }
}

public sealed class NexusRateLimitException() : HttpRequestException("The local request rate limit was reached.");

/// <summary>Emits elapsed time and status without URL, headers, or request and response content.</summary>
public sealed class NexusDiagnosticsHandler : DelegatingHandler
{
    private static readonly DiagnosticListener Listener = new("Sunmeat.Nexus");

    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "This event payload has only public scalar properties preserved by the generic Write overload.")]
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        try
        {
            if (Listener.IsEnabled("Sunmeat.Nexus.Response"))
                Listener.Write("Sunmeat.Nexus.Response",
                    new NexusResponseDiagnostic((int)response.StatusCode, Stopwatch.GetElapsedTime(started)));
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }
}

public readonly record struct NexusResponseDiagnostic(int StatusCode, TimeSpan Elapsed);
