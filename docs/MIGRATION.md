# Migration guide

Review [CHANGELOG](../CHANGELOG.md) and [NuGet](https://www.nuget.org/packages/Sunmeat.Nexus). Pin the previous version, upgrade on a branch, build and run application tests, focusing on cancellation, timeouts, malformed responses, credential redaction and transport failures. Validate persisted data and external contracts where applicable. No specific breaking change is asserted; future breaking releases should include old/new API examples and rollback guidance.
