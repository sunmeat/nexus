# Architecture

Nexus builds on the .NET HTTP transport. A reusable NexusClient owns a
SocketsHttpHandler by default, or accepts a configured HttpClient for
factory-managed pooling and delegating handlers. Request builders describe
individual operations. Typed methods process bounded bodies and own the
response lifetime. Streaming methods copy to a caller-owned stream or to a
temporary file in the destination directory.

Nexus uses the platform HTTP stack. The package also includes adapters with dependencies on Prism, Pulse, Vault, and Polly.
The exposed transport configuration and compatibility follow the selected
HttpClient. The built-in retry policy is opt-in and limited to selected status
codes on bodyless safe methods. A retry shares the original operation deadline.

## Design references

| Project | License | Scope |
| --- | --- | --- |
| [HttpClient](https://github.com/dotnet/runtime) | MIT | The platform HTTP stack. Request construction and application-level response handling are the caller's responsibility. |
| [IHttpClientFactory](https://learn.microsoft.com/en-us/dotnet/core/extensions/httpclient-factory) | MIT | Named and typed client configuration, handler pooling and composable delegating handlers. Pooled handlers can share cookie containers. |
| [RestSharp](https://github.com/restsharp/RestSharp) | Apache-2.0 | REST request execution and serialization over HttpClient. Client options control the transport lifecycle. |
| [Flurl.Http](https://github.com/tmenier/Flurl) | MIT | Fluent URL and HTTP API with client caching and test interception. |
| [Refit](https://github.com/reactiveui/refit) | MIT | Attribute-driven interfaces with generated HTTP client implementations. Requires an API contract in C#. |
| [RestEase](https://github.com/canton7/RestEase) | MIT | Attribute-driven client interfaces with source-generation support and customizable serialization. |
| [Kiota](https://github.com/microsoft/kiota) | MIT | OpenAPI-based generated clients with replaceable request adapters. Client surface depends on the input description. |
| [NSwag](https://github.com/RicoSuter/NSwag) | MIT | OpenAPI document tooling and generation of C# and TypeScript clients. |
| [Polly](https://github.com/App-vNext/Polly) | BSD-3-Clause | General resilience pipelines with independently configured strategies. |
| [Microsoft.Extensions.Http.Resilience](https://github.com/dotnet/extensions) | MIT | HTTP resilience integration for IHttpClientBuilder and Polly pipelines. |

## Validation scope

The default transport disables automatic redirects and cookies. Applications
injecting their own HttpClient control its transport policy, middleware and
logging. Nexus diagnostics emit status and duration through their own listener.
HttpClient and host diagnostics are configured independently.

Requests can target HTTP/1.1, HTTP/2 and HTTP/3 via the platform version policy.
The test suite uses a network-free handler and a loopback HTTP/1.1 server.
