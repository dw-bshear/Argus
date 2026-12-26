#!/usr/bin/env python3
"""Build a reviewable Windows/IIS package; never include host config or tiles."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import zipfile
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]

def product_version():
    version = ET.parse(ROOT / 'Argus.Web/Argus.Web.csproj').findtext('./PropertyGroup/Version')
    if version is None or not re.fullmatch(r'(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)', version):
        raise ValueError('Declare a MAJOR.MINOR.PATCH product version in Argus.Web.csproj.')
    return version

def run(*args, env=None):
    subprocess.run(args, cwd=ROOT, env=env, check=True)

def copy_distribution_notices(stage: Path, source_root: Path = ROOT):
    notices = ['README.md', 'SECURITY.md', 'THIRD-PARTY-NOTICES.md']
    for name in notices:
        if not (source_root / name).is_file():
            raise FileNotFoundError(f'Required distribution notice missing: {name}')
    if (source_root / 'LICENSE').is_file():
        notices.append('LICENSE')
    for name in notices:
        if name == 'THIRD-PARTY-NOTICES.md':
            index = (source_root / name).read_bytes()
            (stage / name).write_bytes(index.replace(b'](Argus.Web/wwwroot/', b'](app/wwwroot/'))
        else:
            shutil.copy2(source_root / name, stage / name)

def build(output: Path, version: str):
    if version != product_version():
        raise ValueError('Package version must match the MAJOR.MINOR.PATCH version in Argus.Web.csproj.')
    output.mkdir(parents=True, exist_ok=True)
    archive = output / f'Argus-{version}-win-x64.zip'
    if archive.exists():
        raise FileExistsError(f'Refusing to replace {archive}')
    with tempfile.TemporaryDirectory(prefix='argus-package-') as temporary:
        stage = Path(temporary)
        app = stage / 'app'
        run('dotnet', 'restore', 'Argus.Web/Argus.Web.csproj', '-r', 'win-x64', '--locked-mode')
        run('dotnet', 'publish', 'Argus.Web/Argus.Web.csproj', '-c', 'Release', '-r', 'win-x64', '--self-contained', 'false', '--no-restore', '-p:DebugType=None', '-p:DebugSymbols=false', '-o', str(app))
        for path in app.glob('appsettings.*.json'):
            path.unlink()
        shutil.copytree(ROOT / 'docs', stage / 'docs')
        (stage / 'tools').mkdir()
        shutil.copy2(ROOT / 'tools/Import-ArgusMapTiles.ps1', stage / 'tools')
        shutil.copy2(ROOT / 'tools/Initialize-ArgusDatabase.ps1', stage / 'tools')
        copy_distribution_notices(stage)
        env = os.environ.copy()
        # Schema generation does not connect to SQL; use a non-secret model-only string.
        for key in list(env):
            if key.startswith(('ConnectionStrings__', 'SolarWinds__', 'Demo__', 'Database__')):
                env.pop(key)
        env['ASPNETCORE_ENVIRONMENT'] = 'Production'
        env['DOTNET_ENVIRONMENT'] = 'Production'
        env['Demo__SeedData'] = 'false'
        env['Authentication__KeyRingPath'] = str(stage / 'model-only-keyring')
        env['ConnectionStrings__DefaultConnection'] = 'Server=localhost;Database=Argus;Integrated Security=True;Encrypt=True'
        run('dotnet', str(app / 'Argus.Web.dll'), '--write-schema', str(stage / 'docs/Argus-schema.sql'), env=env)
        manifest = {'product': 'Argus', 'version': version, 'platform': 'win-x64', 'deployment': 'IIS framework-dependent', 'source_commit': subprocess.check_output(['git', 'rev-parse', 'HEAD'], cwd=ROOT, text=True).strip(), 'source_dirty': bool(subprocess.check_output(['git', 'status', '--porcelain'], cwd=ROOT)), 'native_iis_validation': 'pending', 'tiles_included': False, 'secrets_included': False}
        (stage / 'package-manifest.json').write_text(json.dumps(manifest, indent=2) + '\n')
        files = sorted(p for p in stage.rglob('*') if p.is_file())
        for path in files:
            relative = path.relative_to(stage).as_posix()
            if path.suffix.lower() in ('.env', '.pfx', '.db', '.log', '.pdb') or '/obj/' in relative or '/bin/' in relative:
                raise ValueError(f'Private/build artifact rejected: {relative}')
            if relative.startswith('app/wwwroot/map-tiles/') and path.name not in ('README.txt', 'README.txt.gz', 'README.txt.br'):
                raise ValueError('Imported tiles leaked into package')
        sums = ''.join(hashlib.sha256(p.read_bytes()).hexdigest() + '  ' + p.relative_to(stage).as_posix() + '\n' for p in files)
        (stage / 'SHA256SUMS.txt').write_text(sums)
        with zipfile.ZipFile(archive, 'w', zipfile.ZIP_DEFLATED) as bundle:
            for path in sorted(p for p in stage.rglob('*') if p.is_file()):
                info = zipfile.ZipInfo(path.relative_to(stage).as_posix(), (1980, 1, 1, 0, 0, 0))
                info.compress_type = zipfile.ZIP_DEFLATED
                info.external_attr = 0o644 << 16
                bundle.writestr(info, path.read_bytes())
        with zipfile.ZipFile(archive) as bundle:
            for line in bundle.read('SHA256SUMS.txt').decode().splitlines():
                expected, name = line.split('  ', 1)
                assert hashlib.sha256(bundle.read(name)).hexdigest() == expected, name
        digest = hashlib.sha256(archive.read_bytes()).hexdigest()
        archive.with_suffix('.zip.sha256').write_text(f'{digest}  {archive.name}\n')
        print(json.dumps({'archive': str(archive.resolve()), 'sha256': digest, 'files': len(files) + 1}, indent=2))

if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--version', default=product_version(), help='Must match Argus.Web.csproj; defaults to its product version.')
    args = parser.parse_args()
    build(args.output.resolve(), args.version)
