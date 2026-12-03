"""Restore and run the generated-client example using only the packed Nexus API."""
import os
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory

repository = Path(__file__).resolve().parent.parent
feed = Path(sys.argv[1]).resolve()
with TemporaryDirectory(prefix='nexus-consumer-') as directory:
    consumer = Path(directory)
    project = consumer / 'Consumer.csproj'
    project.write_text('''<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFrameworks>net8.0;net11.0</TargetFrameworks>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Sunmeat.Nexus" Version="1.0.0" />
  </ItemGroup>
</Project>
''', encoding='utf-8')
    shutil.copyfile(repository / 'examples/GeneratedClient/Program.cs', consumer / 'Program.cs')
    env = {**os.environ, 'NUGET_PACKAGES': str(consumer / 'packages')}
    subprocess.run([
        'dotnet', 'restore', str(project), '--source', str(feed),
        '--source', 'https://api.nuget.org/v3/index.json',
    ], check=True, env=env)

    # Only the local release archive may supply the package under test.
    installed = consumer / 'packages/sunmeat.nexus/1.0.0/sunmeat.nexus.1.0.0.nupkg'
    assert installed.read_bytes() == (feed / 'Sunmeat.Nexus.1.0.0.nupkg').read_bytes()
    for framework in ('net8.0', 'net11.0'):
        subprocess.run([
            'dotnet', 'run', '--project', str(project), '--framework', framework,
            '--configuration', 'Release', '--no-restore',
        ], check=True, env=env)
