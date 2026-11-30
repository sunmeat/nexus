#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p artifacts
example="$(mktemp -d artifacts/openapi-client.XXXXXX)"
trap 'rm -rf "$example"' EXIT
cp examples/OpenApiClient/Program.cs "$example/"
dotnet run --no-build -c Release --project tools/Sunmeat.Nexus.Cli --   generate examples/OpenApiClient/openapi.json --output "$example/ApiClient.g.cs"
cat > "$example/Consumer.csproj" <<'XML'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../../src/Sunmeat.Nexus/Sunmeat.Nexus.csproj" />
  </ItemGroup>
</Project>
XML
dotnet run -c Release --project "$example/Consumer.csproj"
