using System.Diagnostics;
using PulseLog = Sunmeat.Pulse.Pulse;

namespace Sunmeat.Nexus.Pulse;

/// <summary>Logs status and elapsed time without capturing URL, headers or payloads.</summary>
public sealed class NexusPulseHandler : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            Log((int)response.StatusCode, Stopwatch.GetElapsedTime(started));
            return response;
        }
        catch (HttpRequestException)
        {
            Log(null, Stopwatch.GetElapsedTime(started));
            throw;
        }
    }

    private static void Log(int? status, TimeSpan elapsed)
    {
        try
        {
            if (status is int code)
                PulseLog.Info("HTTP status {Status} in {ElapsedMs} ms", code, elapsed.TotalMilliseconds);
            else
                PulseLog.Warning("HTTP transport failed after {ElapsedMs} ms", elapsed.TotalMilliseconds);
        }
        catch (Exception)
        {
            // A third-party logger must not change transport outcomes.
        }
    }
}
