using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sunmeat.Nexus.GraphQL;

public sealed record GraphQlError(string Message, JsonElement? Locations, JsonElement? Path, JsonElement? Extensions);
public sealed record GraphQlResult<T>(T? Data, IReadOnlyList<GraphQlError>? Errors, JsonElement? Extensions)
{
    [JsonIgnore]
    public bool HasErrors => Errors is { Count: > 0 };
}

public sealed class NexusGraphQl(NexusClient client, string endpoint)
{
    public Task<GraphQlResult<T>> ExecuteAsync<T>(string query, object? variables = null,
        string? operationName = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        return client.Request(endpoint).Header("Accept", "application/graphql-response+json, application/json")
            .Json(new { query, variables, operationName }).PostAsync<GraphQlResult<T>>(cancellationToken);
    }

    public Task<GraphQlResult<T>> ExecutePersistedAsync<T>(string sha256Hash, object? variables = null,
        string? operationName = null, CancellationToken cancellationToken = default)
    {
        if (sha256Hash is null || sha256Hash.Length != 64 || !sha256Hash.All(Uri.IsHexDigit))
            throw new ArgumentException("A hexadecimal SHA-256 hash is required.", nameof(sha256Hash));
        return client.Request(endpoint).Header("Accept", "application/graphql-response+json, application/json")
            .Json(new { variables, operationName, extensions = new { persistedQuery = new { version = 1, sha256Hash } } })
            .PostAsync<GraphQlResult<T>>(cancellationToken);
    }
}
