# Testing

Test projects: Nexus.Tests. Run `dotnet test -c Release` from the solution root. Review [CI](../.github/workflows/ci.yml) for the actual matrix. Regression priorities: cancellation, timeouts, malformed responses, credential redaction and transport failures. Use deterministic fixtures, isolated temporary resources and sanitized data. Record environment, commands and failures; keep performance tests separate in `Nexus.Benchmarks`.
