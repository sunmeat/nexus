using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Sunmeat.Nexus;

public sealed partial class NexusRequest
{
    public NexusRequest Json<T>(T value, JsonTypeInfo<T> json) =>
        Content(() => JsonContent.Create(value, json));

    public async Task<T> ReadJsonAsync<T>(JsonTypeInfo<T> json, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(json);
        using var deadline = CreateDeadline(cancellationToken);
        using var response = await SendCoreAsync(deadline.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var bytes = await BufferAsync(response, deadline.Token).ConfigureAwait(false);
        return JsonSerializer.Deserialize(bytes.AsSpan(), json) ??
            throw new JsonException("The response did not contain a non-null value.");
    }
}
