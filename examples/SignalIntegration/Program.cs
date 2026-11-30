using System.Net;
using Sunmeat.Nexus;
using Sunmeat.Nexus.Resilience;
using Sunmeat.Nexus.Testing;
using Sunmeat.Signal;

var queue = new InMemoryNotificationQueue();
var notifications = new InMemoryChannel();
var signal = Signal.Create(options => options.AddChannel(notifications));
var origin = new Uri("https://inventory.example.test/");
var clock = TimeProvider.System;
var lastNotice = DateTimeOffset.MinValue;
var gate = new object();
using var breaker = new NexusCircuitBreakerHandler(origin, new()
{
    MinimumThroughput = 2,
    OnOpened = async (incident, cancellationToken) =>
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            if (now - lastNotice < TimeSpan.FromMinutes(5))
                return;
            lastNotice = now;
        }

        var suffix = incident.StatusCode is int status ? $" HTTP status {status}." : "";
        await signal.Message("The inventory API circuit opened after repeated failures." + suffix)
            .Title("Inventory API unavailable")
            .Priority(NotificationPriority.High)
            .EnqueueAsync(queue, cancellationToken: cancellationToken);
    }
})
{
    InnerHandler = new NexusFakeHandler((_, _) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
        {
            Content = new StringContent("Synthetic private response body")
        }))
};
using var http = new HttpClient(breaker, disposeHandler: false) { BaseAddress = origin };
using var nexus = new NexusClient(http);
for (var attempt = 0; attempt < 2; attempt++)
{
    using var response = await nexus.Request("inventory").SendAsync();
    if (response.StatusCode != HttpStatusCode.ServiceUnavailable)
        return 1;
}

await new NotificationWorker(signal, queue).RunOnceAsync(TimeSpan.FromMinutes(1));
var alert = notifications.Snapshot().Single().Message;
Console.WriteLine(alert.Body);
return alert.Body.Contains("Synthetic private", StringComparison.Ordinal) ? 1 : 0;
