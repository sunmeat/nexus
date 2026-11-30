# Nexus modules

[Українська](https://github.com/sunmeat/nexus/blob/main/docs/uk/modules.md)

Each optional NuGet package targets version 1.0.0. The core remains dependency-free.

| Package or feature | API and behavior |
| --- | --- |
| WebSockets | `NexusWebSocket.ConnectAsync`, `SendAsync`, `SendJsonAsync`, `ReceiveAsync`, `ReadAllAsync`, and `CloseAsync`. The size limit applies across fragmented frames. `ReadWithReconnectAsync` has a bounded retry count and can invoke an explicit subscription callback. |
| SSE | `NexusSse.ConnectAsync` and `ReadJsonAsync` support UTF-8, multiline events, event IDs, server retry hints, idle timeout and bounded retries. Set `MaxReconnectAttempts` to enable reconnection. Replay depends on the server. |
| OAuth | `OAuthTokenProvider` handles client credentials, authorization-code exchange with PKCE S256, refresh-token rotation, and synchronized token caching. `OAuthBearerHandler` limits tokens to a configured HTTPS origin. Use a vetted identity client or platform flow for authorization UI, callback handling and state validation. Keep automatic redirects disabled in an injected transport. |
| GraphQL | `NexusGraphQl.ExecuteAsync<T>` supports queries, mutations, variables, operation names, partial data and GraphQL errors in successful HTTP responses. `ExecutePersistedAsync<T>` sends a server-registered SHA-256 hash. HTTP failures throw, and subscriptions need a separate GraphQL WebSocket protocol. |
| OpenAPI | `OpenApiClientGenerator` and `sunmeat-nexus generate` handle JSON OpenAPI 3.0 and 3.1 with named operations, string path/query/header parameters, JSON request bodies, local object schema references, and typed JSON 200 responses. Raw methods expose the status and body for other responses. YAML, composition, enum generation, multipart generation and remote references are outside the supported subset. |
| Source Generator | `Sunmeat.Nexus.Generators` emits clients for top-level non-generic interfaces with `[NexusGet]` methods returning `Task<T>` and taking a `CancellationToken`. |
| File transfer | `Nexus.DownloadResumableAsync` retains a partial file and ETag metadata. Resuming requires a matching strong ETag, valid `Content-Range` and identity encoding. Opt into `RestartOnChange` to accept a full 200 response. Use an application-owned destination directory. `UploadWithProgress` reports streamed file payload bytes. |
| Reports | `NexusHtmlReport.Render` generates a localized, self-contained HTML report with expandable details and encoded operation names. Include only public operation labels, status and timing. |

Validate generated code using the repository examples. The Native AOT example exercises both request and response JSON using `JsonTypeInfo<T>`. It publishes and executes with JSON reflection disabled. The generic reflection-based serialization mode requires runtime-compatible metadata.

- [OpenAPI example](https://github.com/sunmeat/nexus/tree/main/examples/OpenApiClient)
- [Source Generator example](https://github.com/sunmeat/nexus/tree/main/examples/GeneratedClient)
- [Native AOT example](https://github.com/sunmeat/nexus/tree/main/examples/NativeAot)
- [TLS loopback and QUIC verification](https://github.com/sunmeat/nexus/tree/main/examples/TransportVerification)

## CLI and Playground

Build the solution first. Run the local demonstration API in a separate terminal with
`dotnet run --project examples/LocalApi`.

```sh
dotnet run --project tools/Sunmeat.Nexus.Cli -- --help
dotnet run --project tools/Sunmeat.Nexus.Cli -- demo --uk
```

The console Playground uses the local API for GET, filtering, SSE and a GraphQL-shaped fixture.
The CLI has English and Ukrainian prompts, network previews with `--dry-run`, Ctrl+C cancellation,
and exit codes 0 for success, 1 for an operation failure, 2 for invalid arguments, and 130 for cancellation.

## Sunmeat integrations

The Prism serializer supports JSON, XML, YAML, TOML, CBOR and Prism Binary. Set the media type and use
a matching server format. The Pulse handler emits status and duration without forwarding network
metadata or bodies. A runnable example also uses Guard for validation, Forge for fixtures, Morph
for DTO mapping, Diff for comparison, and Lens for API model inspection.

### Vault credentials

Install `Sunmeat.Nexus.Vault` to use an unlocked `IVaultSecretProvider`. Pass a
bare HTTPS origin and a Vault secret name to `NexusVaultCredentials.CreateBearerClient`
or `CreateApiKeyClient`. The API-key variant accepts a custom `X-` header.
Nexus reads the current secret before each send and rejects a different origin
or an explicit Host override. The factory disables automatic redirects.
Vault 1.0.0 decrypts its store on open, so keep the caller-owned store open for
the client lifetime. For an OAuth client secret, use `GetRequiredSecretAsync`
when constructing a provider and rebuild that provider when its secret changes.

### Circuit breaker and Signal alerts

The optional `Sunmeat.Nexus.Resilience` package uses Polly to scope a circuit
breaker to a single HTTPS origin. It counts transport errors, 429, 502, 503,
and 504. It honors Retry-After on the triggering response up to five minutes
and limits concurrent in-flight requests through the response headers.
Disable automatic redirects on the inner transport to keep its requests within the same scope.
`NexusCircuitBreakerOptions.OnOpened` receives only the trigger status and
cooldown. Keep observers fast and enqueue alerts for a separate worker.
The Signal example queues one local alert on opening and suppresses repeated
alerts for five minutes. CI runs it using a pinned checkout of Signal.

### Concurrent anonymous GETs

`NexusPublicRequests.GetBytesAsync` shares in-flight requests within an
instance. It uses an owned client without caller-supplied credentials,
cookies, or query parameters. Each caller can cancel its own wait and gets
its own copy of the bytes. The underlying request has the standard Nexus
timeout and completes independently of any individual caller. Results are
discarded after completion. Use this API only for public resources.

[Signal example](https://github.com/sunmeat/nexus/tree/main/examples/SignalIntegration) ·
[Runnable ecosystem example](https://github.com/sunmeat/nexus/tree/main/examples/Ecosystem)
