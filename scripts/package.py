"""Build a self-contained Windows x64 ZIP, with dependency licenses and SHA-256."""
import argparse
import hashlib
import json
import os
import pathlib
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET
import zipfile

p = argparse.ArgumentParser()
p.add_argument('--dotnet', default='dotnet')
p.add_argument('--output', default='artifacts/release')
a = p.parse_args()
root = pathlib.Path(__file__).resolve().parents[1]
out = (root / a.output).resolve()
out.mkdir(parents=True, exist_ok=True)
flags = subprocess.CREATE_NO_WINDOW if hasattr(subprocess, 'CREATE_NO_WINDOW') else 0
def run(args):
    result = subprocess.run([str(x) for x in args], cwd=root, capture_output=True, text=True, timeout=600, creationflags=flags)
    print(result.stdout, end='')
    if result.stderr: print(result.stderr, end='')
    result.check_returncode()

with tempfile.TemporaryDirectory(prefix='heaptrail-package-', dir=out) as temp:
    temp = pathlib.Path(temp)
    stage = temp / 'HeapTrail-win-x64'
    for project in ['src/HeapTrail.App', 'src/HeapTrail.Worker']:
        run([a.dotnet, 'publish', project, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-p:RestoreLockedMode=true',
             '-p:DebugType=None', '-p:DebugSymbols=false', '-p:PublishSingleFile=false', '-p:PublishTrimmed=false', '-o', stage])
    for filename in ['README.md', 'LICENSE', 'THIRD-PARTY-NOTICES.md']:
        shutil.copy2(root / filename, stage / filename)
    shutil.copytree(root / 'docs', stage / 'docs')
    shutil.copytree(root / 'licenses', stage / 'licenses')
    # Preserve each restored package's own license/notice files and provenance.
    config = subprocess.run([a.dotnet, 'nuget', 'locals', 'global-packages', '--list'], cwd=root, check=True, capture_output=True, text=True, creationflags=flags).stdout
    cache = pathlib.Path(config.strip().split(': ', 1)[1])
    packages = {}
    for deps in stage.glob('*.deps.json'):
        for name, meta in json.loads(deps.read_text())['libraries'].items():
            if meta['type'] in ('package', 'runtimepack'):
                packages[name.removeprefix('runtimepack.')] = meta
    inventory = []
    for name in sorted(packages):
        package, version = name.rsplit('/', 1)
        directory = cache / package.lower() / version.lower()
        spec = next(directory.glob('*.nuspec'))
        document = ET.parse(spec)
        metadata = next(e for e in document.getroot() if e.tag.split('}')[-1] == 'metadata')
        fields = {e.tag.split('}')[-1]: (e.text or '') for e in metadata}
        repo = next((e.attrib for e in metadata if e.tag.split('}')[-1] == 'repository'), {})
        inventory.append({'package': package, 'version': version, 'license': fields.get('license', fields.get('licenseUrl', 'See packaged notices')), 'copyright': fields.get('copyright', ''), 'repository': repo})
        destination = stage / 'licenses' / (package + '-' + version)
        destination.mkdir()
        shutil.copy2(spec, destination / spec.name)
        nupkg = next(directory.glob('*.nupkg'))
        with zipfile.ZipFile(nupkg) as archive:
            for item in archive.infolist():
                basename = pathlib.PurePosixPath(item.filename).name
                if not item.is_dir() and ('license' in basename.lower() or 'notice' in basename.lower()):
                    # Flatten known metadata only; never extract arbitrary archive paths.
                    (destination / basename).write_bytes(archive.read(item))
    (stage / 'licenses' / 'dependency-inventory.json').write_text(json.dumps(inventory, indent=2) + '\n', encoding='utf-8')
    # Check app and worker are both executable without an external runtime.
    for name in ['HeapTrail', 'HeapTrail.Worker']:
        options = json.loads((stage / (name + '.runtimeconfig.json')).read_text())['runtimeOptions']
        assert 'includedFrameworks' in options and 'framework' not in options and 'frameworks' not in options, name
        assert (stage / (name + '.exe')).is_file()
    assert (stage / 'coreclr.dll').is_file() and (stage / 'PresentationFramework.dll').is_file()
    (stage / 'BUILD.txt').write_text('HeapTrail for .NET 0.1.0 preview 2\nWindows x64, self-contained\nSource commit: ' + subprocess.run(['git', 'rev-parse', 'HEAD'], cwd=root, capture_output=True, text=True).stdout.strip() + '\n', encoding='utf-8')
    capture = root / 'artifacts/integration/growth.gcdump'
    if capture.exists():
        run([stage / 'HeapTrail.Worker.exe', capture, temp / 'smoke.htgraph'])
        run([a.dotnet, root/'tests/HeapTrail.Tests/bin/Release/net10.0/HeapTrail.Tests.dll', root/'artifacts/integration/baseline.htgraph', temp/'smoke.htgraph', root/'artifacts/integration/fixed.htgraph'])
    else:
        raise RuntimeError('Run scripts/integration.py first; packaging requires a real fixture smoke test')
    archive = out / 'HeapTrail-0.1.0-preview.2-win-x64.zip'
    with zipfile.ZipFile(archive, 'w', compression=zipfile.ZIP_DEFLATED, compresslevel=6) as z:
        for file in sorted(stage.rglob('*')):
            if file.is_file(): z.write(file, file.relative_to(temp))
    digest = hashlib.file_digest(archive.open('rb'), 'sha256').hexdigest()
    (out / (archive.name + '.sha256')).write_text(digest + '  ' + archive.name + '\n', encoding='ascii')
    print(f'Packaged {archive.name}: {archive.stat().st_size:,} bytes; SHA-256 {digest}')


