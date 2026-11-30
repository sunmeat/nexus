import pathlib
import sys
import xml.etree.ElementTree as ET
import zipfile
path = pathlib.Path(sys.argv[1]) / 'Sunmeat.Nexus.1.0.0.nupkg'
with zipfile.ZipFile(path) as package:
    expected = {'README.md', 'README.uk.md', 'nexus.png'}
    expected.update(f'lib/net{version}.0/Sunmeat.Nexus.dll' for version in (8, 9, 10, 11))
    assert expected <= set(package.namelist()), expected - set(package.namelist())
    root = ET.fromstring(package.read('Sunmeat.Nexus.nuspec'))
    metadata = root.find('{*}metadata')
    for key, value in {'id': 'Sunmeat.Nexus', 'version': '1.0.0', 'readme': 'README.md',
                       'license': 'MIT', 'icon': 'nexus.png', 'authors': 'Олександр Загоруйко'}.items():
        assert metadata.findtext('{*}' + key) == value, key
    assert not root.findall('.//{*}dependency')
    assert package.testzip() is None
print(f'{path}: verified')

symbols_path = path.with_suffix('.snupkg')
with zipfile.ZipFile(symbols_path) as symbols:
    for version in (8, 9, 10, 11):
        assert f'lib/net{version}.0/Sunmeat.Nexus.pdb' in symbols.namelist()
    assert symbols.testzip() is None
print(f'{symbols_path}: verified')

for module in ('WebSockets', 'Sse', 'OAuth', 'GraphQL', 'OpenApi', 'Reports', 'Prism', 'Pulse', 'Vault', 'Resilience', 'Generators', 'Cli'):
    name = f'Sunmeat.Nexus.{module}'
    module_path = path.parent / f'{name}.1.0.0.nupkg'
    with zipfile.ZipFile(module_path) as package:
        root = ET.fromstring(package.read(f'{name}.nuspec'))
        metadata = root.find('{*}metadata')
        assert metadata.findtext('{*}id') == name
        assert metadata.findtext('{*}version') == '1.0.0'
        assert metadata.findtext('{*}readme') == 'modules.md'
        assert {'modules.md', 'nexus.png'} <= set(package.namelist())
        if module == 'Generators':
            assert f'analyzers/dotnet/cs/{name}.dll' in package.namelist()
        elif module == 'Cli':
            assert 'tools/net10.0/any/DotnetToolSettings.xml' in package.namelist()
        else:
            assert all(f'lib/net{version}.0/{name}.dll' in package.namelist() for version in (8, 9, 10, 11))
        assert package.testzip() is None
    print(f'{module_path}: verified')
