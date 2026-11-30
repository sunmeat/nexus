using System.Net;
using Polly;
using Polly.CircuitBreaker;

namespace Sunmeat.Nexus.Resilience;

public sealed record NexusCircuitBreakerOptions
{
    public double FailureRatio { get; init; } = .5;
    public int MinimumThroughput { get; init; } = 10;
    public TimeSpan SamplingDuration { get; init; } = TimeSpan.FromSeconds(30);
    public TimeSpan BreakDuration { get; init; } = TimeSpan.FromSeconds(15);
    public Func<NexusCircuitOpened, CancellationToken, ValueTask>? OnOpened { get; init; }
}

public readonly record struct NexusCircuitOpened(int? StatusCode, TimeSpan BreakDuration);

/// <summary>Counts temporary failures for one HTTPS origin and rejects excess concurrent operations without queuing.</summary>
public sealed class NexusCircuitBreakerHandler : DelegatingHandler
{
    private static readonly ResiliencePropertyKey<TimeSpan> Cooldown = new("Nexus.ProviderCooldown");
    private readonly Uri _origin;
    private readonly TimeProvider _clock;
    private readonly ResiliencePipeline<HttpResponseMessage> _pipeline;
    private readonly SemaphoreSlim _concurrency;

    public NexusCircuitBreakerHandler(Uri origin, NexusCircuitBreakerOptions? options = null, int concurrency = 16,
        TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(origin);
        if (!origin.IsAbsoluteUri || origin.Scheme != "https" || origin.IdnHost.Length == 0 || origin.UserInfo.Length != 0 ||
            origin.AbsolutePath != "/" || origin.Query.Length != 0 || origin.Fragment.Length != 0)
            throw new ArgumentException("An HTTPS origin is required.", nameof(origin));
        if (concurrency is < 1 or > 256)
            throw new ArgumentOutOfRangeException(nameof(concurrency));

        options ??= new();
        _origin = origin;
        _concurrency = new(concurrency, concurrency);
        _clock = clock ?? TimeProvider.System;
        var builder = new ResiliencePipelineBuilder<HttpResponseMessage> { TimeProvider = _clock };
        _pipeline = builder.AddCircuitBreaker(new CircuitBreakerStrategyOptions<HttpResponseMessage>
        {
            FailureRatio = options.FailureRatio,
            MinimumThroughput = options.MinimumThroughput,
            SamplingDuration = options.SamplingDuration,
            BreakDuration = options.BreakDuration,
            ShouldHandle = new PredicateBuilder<HttpResponseMessage>()
                .Handle<HttpRequestException>(error => error is not (NexusRateLimitException or NexusConcurrencyLimitException) &&
                    (error.StatusCode is not { } status || IsTransient(status)))
                .HandleResult(response => IsTransient(response.StatusCode)),
            BreakDurationGenerator = arguments =>
            {
                var delay = arguments.Context.Properties.GetValue(Cooldown, TimeSpan.Zero);
                return ValueTask.FromResult(delay > options.BreakDuration ? delay : options.BreakDuration);
            },
            OnOpened = options.OnOpened is { } notify ? async arguments =>
            {
                var status = arguments.Outcome.Result?.StatusCode;
                try
                {
                    await notify(new((int?)status, arguments.BreakDuration), arguments.Context.CancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    // An outage observer cannot change the HTTP result.
                }
            }
            : null
        }).Build();
    }

    private static bool IsTransient(HttpStatusCode status) => status is HttpStatusCode.TooManyRequests or
        HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request.RequestUri is not { IsAbsoluteUri: true, Scheme: "https" } target || target.UserInfo.Length != 0 ||
            !target.IdnHost.Equals(_origin.IdnHost, StringComparison.OrdinalIgnoreCase) || target.Port != _origin.Port ||
            request.Headers.Host is not null)
            throw new InvalidOperationException("The request origin does not match the configured circuit breaker.");
        if (!_concurrency.Wait(0))
            throw new NexusConcurrencyLimitException();

        try
        {
            var context = ResilienceContextPool.Shared.Get(cancellationToken);
            try
            {
                return await _pipeline.ExecuteAsync(async ctx =>
                {
                    var response = await base.SendAsync(request, ctx.CancellationToken).ConfigureAwait(false);
                    var after = response.Headers.RetryAfter;
                    var delay = after?.Delta ?? (after?.Date is { } date ? date - _clock.GetUtcNow() : TimeSpan.Zero);
                    ctx.Properties.Set(Cooldown, delay > TimeSpan.FromMinutes(5) ? TimeSpan.FromMinutes(5) : delay);
                    return response;
                }, context).ConfigureAwait(false);
            }
            finally
            {
                ResilienceContextPool.Shared.Return(context);
            }
        }
        finally
        {
            _concurrency.Release();
        }
    }
}

public sealed class NexusConcurrencyLimitException() : HttpRequestException("The local request concurrency limit was reached.");
