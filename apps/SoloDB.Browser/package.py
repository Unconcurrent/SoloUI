"""Build private, self-contained SoloDB Browser desktop archives with the .NET SDK."""
import argparse
import hashlib
import json
import plistlib
import re
import shutil
import subprocess
import tarfile
import tempfile
import zipfile
from pathlib import Path

APP = 'SoloDB Browser'
HOST = 'SoloDB.Browser'
PROJECT = Path(__file__).resolve().parent
OUTPUT = PROJECT.parents[1] / 'artifacts' / HOST
TARGETS = {'win-x64': 'qjs.dll', 'linux-x64': 'libqjs.so', 'osx-arm64': 'libqjs.dylib'}


def bundle(target, stage, version):
    folder = stage / APP
    if target.startswith('osx'):
        contents = stage / (APP + '.app') / 'Contents'
        contents.mkdir(parents=True)
        resources = contents / 'Resources'
        resources.mkdir()
        (resources / 'solodb-browser.icns').write_bytes((PROJECT / 'solodb-browser.icns').read_bytes())
        with (contents / 'Info.plist').open('wb') as stream:
            plistlib.dump(dict(CFBundleExecutable=HOST, CFBundleName=APP, CFBundleDisplayName=APP,
                              CFBundleIdentifier='org.solodb.browser', CFBundlePackageType='APPL',
                              CFBundleVersion=version, CFBundleShortVersionString=version,
                              CFBundleIconFile='solodb-browser.icns', NSHighResolutionCapable=True), stream)
        folder = contents / 'MacOS'
    subprocess.run(['dotnet', 'publish', str(PROJECT / (HOST + '.csproj')), '-c', 'Release',
                    '-r', target, '--self-contained', 'true', '-p:DebugType=None',
                    '-p:BrowserVersion=' + version, '-o', str(folder)], check=True)
    for native in [TARGETS[target], '*e_sqlite3.*', '*pdfium.*']:
        if not any(folder.rglob(native)):
            raise FileNotFoundError(f'{target} missing {native}')
    return folder


def archive(target, stage, folder):
    OUTPUT.mkdir(parents=True, exist_ok=True)
    name = f'{HOST}-{target}'
    if target.startswith('linux'):
        def permissions(info):
            info.mode = 0o755 if info.isdir() or Path(info.name).name == HOST else 0o644
            return info
        with tarfile.open(OUTPUT / (name + '.tar.gz'), 'w:gz') as bundle_file:
            bundle_file.add(folder, arcname=APP, filter=permissions)
    else:
        with zipfile.ZipFile(OUTPUT / (name + '.zip'), 'w', zipfile.ZIP_DEFLATED) as bundle_file:
            for path in stage.rglob('*'):
                if path.is_file():
                    info = zipfile.ZipInfo.from_file(path, path.relative_to(stage))
                    info.create_system = 3
                    info.external_attr = (0o100755 if path.name == HOST else 0o100644) << 16
                    bundle_file.writestr(info, path.read_bytes(), zipfile.ZIP_DEFLATED)


def unix_install(target, version):
    root = OUTPUT / 'solodb-browser'
    release = root / 'releases' / target / version
    release.mkdir(parents=True, exist_ok=True)
    name = HOST + '-' + target + ('.zip' if target.startswith('osx') else '.tar.gz')
    archive_path = release / name
    shutil.copyfile(OUTPUT / name, archive_path)
    with archive_path.open('rb') as source:
        digest = hashlib.file_digest(source, 'sha256').hexdigest()
    (release / (name + '.sha256')).write_text(digest + '\n', encoding='ascii', newline='\n')
    (release.parent / 'current.txt').write_text(version + '\n', encoding='ascii', newline='\n')
    write_installer(root)
    print(archive_path, digest)


def staged_version(root, target):
    directory = root / 'releases' / target
    current = directory / 'current.txt'
    if current.exists():
        version = current.read_text(encoding='ascii').strip()
    else:
        # Earlier staging trees have no pointer. A single complete release is unambiguous.
        versions = [p.name for p in directory.glob('*') if p.is_dir() and re.fullmatch(r'\d+\.\d+\.\d+', p.name)]
        if not versions:
            return ''
        if len(versions) != 1:
            raise ValueError(f'Choose the active {target} version in {current}')
        version = versions[0]
    name = HOST + '-' + target + ('.zip' if target.startswith('osx') else '.tar.gz')
    if not re.fullmatch(r'\d+\.\d+\.\d+', version) or not all(
            (directory / version / (name + suffix)).is_file() for suffix in ('', '.sha256')):
        raise ValueError(f'Incomplete release for {target} {version}')
    return version


def write_installer(root):
    template = (PROJECT / 'install.sh').read_text(encoding='utf-8')
    script = template.replace('@LINUX_VERSION@', staged_version(root, 'linux-x64'))
    script = script.replace('@MAC_VERSION@', staged_version(root, 'osx-arm64'))
    (root / 'install.sh').write_text(script, encoding='utf-8', newline='\n')


def setup(compiler, folder, version):
    # Build the site subtree locally. The feed belongs to this product alone.
    root = OUTPUT / 'solodb-browser'
    release = root / 'releases/windows-x64' / version
    release.mkdir(parents=True, exist_ok=True)
    subprocess.run([compiler, '/Q', '/DPayload=' + str(folder), '/DReleaseVersion=' + version,
                    '/O' + str(release), str(PROJECT / 'Setup.iss')], check=True)
    installer = release / 'SoloDB-Browser-Setup-x64.exe'
    with installer.open('rb') as source:
        digest = hashlib.file_digest(source, 'sha256').hexdigest()
    manifest = root / 'updates/windows-x64.json'
    manifest.parent.mkdir(exist_ok=True)
    manifest.write_text(json.dumps(dict(version=version, sizeBytes=installer.stat().st_size,
                                        sha256=digest), indent=2) + '\n', encoding='utf-8')
    print(installer, manifest, sep='\n')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--target', choices=TARGETS)
    parser.add_argument('--version', default='1.0.0')
    parser.add_argument('--iscc', help='Path to Inno Setup 7 ISCC.exe to also build Windows Setup and its feed')
    options = parser.parse_args()
    if not re.fullmatch(r'(0|[1-9][0-9]{0,4})(\.(0|[1-9][0-9]{0,4})){2}', options.version) or any(
            int(n) > 65534 for n in options.version.split('.')):
        parser.error('Use a three-part version with each number between 0 and 65534')
    if options.iscc and options.target not in (None, 'win-x64'):
        parser.error('--iscc needs a Windows target')
    for rid in [options.target] if options.target else TARGETS:
        with tempfile.TemporaryDirectory(prefix=HOST) as temp:
            staging = Path(temp)
            payload = bundle(rid, staging, options.version)
            archive(rid, staging, payload)
            if rid == 'win-x64' and options.iscc:
                setup(options.iscc, payload, options.version)
            elif rid != 'win-x64':
                unix_install(rid, options.version)
