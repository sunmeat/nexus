![Sunmeat.Nexus logo](https://raw.githubusercontent.com/sunmeat/nexus/main/docs/nexus.png?v=678bc59)

# Sunmeat.Nexus

**Connect anything. Simplify everything.**

A unified .NET API for HTTP requests and communication with web services.

[![NuGet](https://img.shields.io/nuget/v/Sunmeat.Nexus?label=NuGet)](https://www.nuget.org/packages/Sunmeat.Nexus)
[![CI](https://github.com/sunmeat/nexus/actions/workflows/ci.yml/badge.svg)](https://github.com/sunmeat/nexus/actions/workflows/ci.yml)
[![MIT](https://img.shields.io/badge/license-MIT-blue)](https://github.com/sunmeat/nexus/blob/main/LICENSE)
[![.NET](https://img.shields.io/badge/.NET-8%20%7C%209%20%7C%2010%20%7C%2011-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Support development](https://img.shields.io/badge/Support_development-EA4AAA?logo=githubsponsors&logoColor=white)](https://sunmeat.dev/support)

[Українська](https://github.com/sunmeat/nexus/blob/main/README.uk.md)

## Installation and quick start

The package targets .NET 8, 9, 10, and 11. Version 1.0.0 is available on NuGet.

```sh
dotnet add package Sunmeat.Nexus --version 1.0.0
```

Start the local demonstration API in a separate terminal.

```sh
dotnet run --project examples/LocalApi
```

```csharp
using Sunmeat.Nexus;

var users = await Nexus.GetAsync<User[]>("http://127.0.0.1:5078/users");

using var client = new NexusClient(new Uri("http://127.0.0.1:5078/"));
var activeUsers = await client.Request("users")
    .Query("active", true)
    .Timeout(TimeSpan.FromSeconds(10))
    .Retry(2)
    .GetAsync<User[]>();

Console.WriteLine($"{users.Length} users, {activeUsers.Length} active.");
await client.Request("files/example.txt").DownloadAsync("example.txt", overwrite: true);

internal sealed record User(string Name, bool Active);
```

## HTTP API

`Nexus.Request` and `NexusClient.Request` create mutable request builders.
Reuse the client and create a separate builder for each concurrent operation.

- GET, POST, PUT, PATCH, DELETE, HEAD, OPTIONS, and custom methods through `Method`.
- JSON, text, URL-encoded forms, multipart, and custom `INexusSerializer` support.
- Bearer, Basic, and header-based API key authentication.
- `ReadAsync<T>`, `ReadStringAsync`, and `ReadBytesAsync` enforce a buffer limit.
- `SendAsync` returns a caller-owned response. Its timeout covers headers.
  The caller controls cancellation and limits while reading the content.
- `CopyToAsync` and `DownloadAsync` stream data and report bytes transferred.
  Downloads move the temporary file into place after transfer succeeds.
- `StreamJsonLinesAsync<T>` reads NDJSON incrementally with a per-record size limit.
- `Retry` allows up to five additional attempts for GET, HEAD, and OPTIONS
  without a request body.
- `PaginateAsync` limits pages and tracks repeated URLs. The fetch callback
  is responsible for validating the origin of next-page URLs.
- The default transport validates TLS certificates, pools connections, and
  disables automatic redirects. An injected `HttpClient` uses its own policies.
- `HttpVersion` configures HTTP/1.1, HTTP/2, or HTTP/3 according to platform,
  transport, and server capabilities.


## Cache and integration

`NexusPublicCache` is an opt-in in-memory cache for unauthenticated HTTPS GET
requests without query strings. It accepts explicitly public responses with a
freshness lifetime and skips responses containing Vary or Set-Cookie. Entries
have a 256 KiB limit and a five-minute freshness cap. For custom conditional
requests, use `IfNoneMatch` or `IfModifiedSince` with `SendAsync`.

`NexusRateLimitHandler` rejects excess requests without a queue.
`NexusDiagnosticsHandler` emits status and elapsed time. Register them as
delegating handlers with `IHttpClientFactory`, which also accepts custom
middleware. `NexusFakeHandler` supports network-free HTTP tests.
`Nexus.ForEachAsync` limits concurrency for asynchronous batches.

[Local ASP.NET Core example](https://github.com/sunmeat/nexus/tree/main/examples/LocalApi)

## What's included

The single `Sunmeat.Nexus` package includes the HTTP API, WebSockets, SSE, OAuth 2.0,
GraphQL, client generation from JSON OpenAPI, the C# generator for `[NexusGet]`,
HTML reports, Prism, Pulse and Vault adapters, and a Polly circuit breaker.
NuGet restores the adapters' dependencies automatically. Run the CLI from the repository.

[Module API, CLI, and compatibility](https://github.com/sunmeat/nexus/blob/main/docs/modules.md)

## Build the package

Install a .NET 11 SDK that supports `net11.0` and run from the repository root:

```sh
dotnet pack src/Sunmeat.Nexus/Sunmeat.Nexus.csproj -c Release -o artifacts
```

The library package is `artifacts/Sunmeat.Nexus.1.0.0.nupkg`.
The build also produces `Sunmeat.Nexus.1.0.0.snupkg` with debugging symbols.

## Sunmeat ecosystem

Independent .NET libraries with a shared philosophy: simple APIs, modularity and open source.

| Library | Purpose | NuGet / Status |
| --- | --- | --- |
| [Sunmeat.Prism](https://github.com/sunmeat/prism) | Serialization and format conversion | [NuGet](https://www.nuget.org/packages/Sunmeat.Prism) |
| [Sunmeat.Pulse](https://github.com/sunmeat/pulse) | Structured logging | [NuGet](https://www.nuget.org/packages/Sunmeat.Pulse) |
| [Sunmeat.Nexus](https://github.com/sunmeat/nexus) **(this project)** | HTTP requests and API communication | [NuGet](https://www.nuget.org/packages/Sunmeat.Nexus) |
| [Sunmeat.Lens](https://github.com/sunmeat/lens) | Code analysis and architecture visualization | [NuGet](https://www.nuget.org/packages/Sunmeat.Lens) · [Roslyn](https://www.nuget.org/packages/Sunmeat.Lens.Roslyn) · [Raster](https://www.nuget.org/packages/Sunmeat.Lens.Raster) |
| [Sunmeat.Guard](https://github.com/sunmeat/guard) | Validation and argument checks | [NuGet](https://www.nuget.org/packages/Sunmeat.Guard) |
| [Sunmeat.Diff](https://github.com/sunmeat/diff) | Data comparison and patches | [NuGet](https://www.nuget.org/packages/Sunmeat.Diff) |
| [Sunmeat.Morph](https://github.com/sunmeat/morph) | Object mapping and transformation | [NuGet](https://www.nuget.org/packages/Sunmeat.Morph) |
| [Sunmeat.Forge](https://github.com/sunmeat/forge) | Synthetic data and test fixtures | [NuGet](https://www.nuget.org/packages/Sunmeat.Forge) |
| [Sunmeat.Signal](https://github.com/sunmeat/signal) | Multichannel notifications | [NuGet](https://www.nuget.org/packages/Sunmeat.Signal) · [Extensions.DependencyInjection](https://www.nuget.org/packages/Sunmeat.Signal.Extensions.DependencyInjection) |
| [Sunmeat.Vault](https://github.com/sunmeat/vault) | Cryptography and secret storage | [NuGet](https://www.nuget.org/packages/Sunmeat.Vault) |
| [Sunmeat.Portal](https://github.com/sunmeat/portal) | File systems, storage and backups | [NuGet](https://www.nuget.org/packages/Sunmeat.Portal/) |
| [Sunmeat.Scribe](https://github.com/sunmeat/scribe) | Document generation and processing | [NuGet 1.0.0](https://www.nuget.org/packages/Sunmeat.Scribe/1.0.0) |
| [Sunmeat.Flux](https://github.com/sunmeat/flux) | In-process Mediator, CQRS and Event Bus | [NuGet 1.0.0](https://www.nuget.org/packages/Sunmeat.Flux/) |
| [Sunmeat.Synapse](https://github.com/sunmeat/synapse) | Unified API for cloud and local AI models, routing and cost control | [NuGet 1.0.0](https://www.nuget.org/packages/Sunmeat.Synapse/) |

[All published packages](https://www.nuget.org/profiles/sunmeat) · [Ecosystem website](https://sunmeat.dev/dotnet)


[Architecture and library comparison](https://github.com/sunmeat/nexus/blob/main/docs/architecture.md)

---

## ❤️ Support the project

[![Support development](https://img.shields.io/badge/Support_development-EA4AAA?style=for-the-badge&logo=githubsponsors&logoColor=white)](https://sunmeat.dev/support)
[![Patreon](https://img.shields.io/badge/Patreon-000000?style=for-the-badge&logo=patreon&logoColor=white)](https://www.patreon.com/sunmeat)
[![Monobank](https://img.shields.io/badge/Monobank-181717?style=for-the-badge&logoColor=white)](https://send.monobank.ua/2YRyvEGWAn)
[![Star on GitHub](https://img.shields.io/badge/Star_on_GitHub-181717?style=for-the-badge&logo=github&logoColor=white)](https://github.com/sunmeat/nexus)
[![Developer website](https://img.shields.io/badge/sunmeat.dev-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)](https://sunmeat.dev/)

---

**Built with curiosity. Shared with the community.**

Copyright © 2026 Oleksandr Zahoruiko · [sunmeat.dev](https://sunmeat.dev/)
