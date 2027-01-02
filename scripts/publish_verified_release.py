"""Publish only an existing draft from a successful main-branch build of its exact source."""
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys

repo = os.environ['GITHUB_REPOSITORY']
run_id = os.environ['BUILD_RUN_ID']
tag = os.environ['RELEASE_TAG']
assert run_id.isdigit() and re.fullmatch(r'v\d+\.\d+\.\d+', tag)

def api(path):
    return json.loads(subprocess.check_output(['gh', 'api', f'repos/{repo}/{path}'], text=True))

run = api('actions/runs/' + run_id)
assert run['conclusion'] == 'success' and run['event'] in ('push', 'workflow_dispatch') and run['head_branch'] == 'main'
assert run['path'] == '.github/workflows/build.yml'
release = next(r for r in api('releases') if r['tag_name'] == tag)
assert release['draft'], 'Only an unpublished draft may be modified'
target = release['target_commitish']
assert api('commits/' + target)['sha'] == run['head_sha'], 'Release source differs from the tested build'
print('Verified successful build and matching draft source:', run['head_sha'], flush=True)
if sys.argv[1] == 'check':
    sys.exit(0)
assert sys.argv[1] == 'publish'

version = tag[1:]
expected = {
    f'AI-Pulse-{version}-win-x64-portable.zip', f'AI-Pulse-Setup-{version}-x64.exe',
    f'ai-pulse_{version}_amd64.deb', f'AI-Pulse-{version}-x86_64.AppImage', f'ai-pulse-{version}-1.x86_64.rpm',
    f'ai-pulse-{version}.tgz', 'SHA256SUMS-windows.txt', 'SHA256SUMS-linux.txt', 'SHA256SUMS-server.txt'
}
require_signed = os.environ.get('REQUIRE_SIGNED_WINDOWS', 'true') == 'true'
if require_signed:
    expected.add('SIGNING-VERIFICATION.json')
files = list(Path('build/release-upload').glob('*-release/*'))
assert len(files) == len(expected) and {p.name for p in files} == expected and all(p.is_file() for p in files)
assert {a['name'] for a in release['assets']} <= expected, 'Unexpected draft assets'
digests = {p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in files}
for manifest in (p for p in files if p.name.startswith('SHA256SUMS-')):
    entries = manifest.read_text(encoding='utf-8-sig').splitlines()
    assert len(entries) == {'SHA256SUMS-server.txt': 1, 'SHA256SUMS-linux.txt': 3}.get(manifest.name, 3 if require_signed else 2)
    for line in entries:
        digest, name = line.split(maxsplit=1)
        name = name.lstrip('*')
        assert name in expected and digests[name] == digest.lower()
if require_signed:
    receipt = json.loads(next(p for p in files if p.name == 'SIGNING-VERIFICATION.json').read_text(encoding='utf-8-sig'))
    thumbprint = os.environ.get('SIGNPATH_CERTIFICATE_THUMBPRINT', '')
    assert re.fullmatch(r'[A-Fa-f0-9]{40}', thumbprint), 'Approved signing identity is not configured'
    assert receipt['Schema'] == 1 and receipt['Provider'] == 'SignPath'
    assert receipt['Repository'] == repo and receipt['Source'] == run['head_sha']
    assert str(receipt['BuildRunId']) == run_id and receipt['Version'] == version
    assert receipt['CertificateThumbprint'].lower() == thumbprint.lower()
    assert set(receipt['Files']) == {'app', 'uninstaller', 'installer'}
    for role, names in {'app': {'AiPulse.exe', 'AiPulse.dll'}, 'uninstaller': {'uninstaller.exe'}, 'installer': {'installer.exe'}}.items():
        entries = receipt['Files'][role]
        entries = entries if isinstance(entries, list) else [entries]
        assert {entry['Name'] for entry in entries} == names
        assert all(entry['Thumbprint'].lower() == thumbprint.lower() and entry['TimestampSigner'] for entry in entries)
    package_names = {f'AI-Pulse-Setup-{version}-x64.exe', f'AI-Pulse-{version}-win-x64-portable.zip'}
    assert set(receipt['Packages']) == package_names
    assert all(receipt['Packages'][name] == digests[name] for name in package_names)
# One list of every checksum, beside the two per system that Command Center reads.
combined = Path('build/release-upload/SHA256SUMS.txt')
combined.write_text(''.join(f'{digests[p.name]}  {p.name}\n' for p in sorted(files, key=lambda p: p.name) if not p.name.startswith('SHA256SUMS-')), encoding='utf-8', newline='\n')
digests[combined.name] = hashlib.sha256(combined.read_bytes()).hexdigest()
files.append(combined)
expected.add(combined.name)
subprocess.run(['gh', 'release', 'upload', tag, '--clobber', *map(str, files)], check=True)
uploaded = api('releases/' + str(release['id']))
assert len(uploaded['assets']) == len(expected)
for asset in uploaded['assets']:
    assert asset['state'] == 'uploaded' and asset['digest'] == 'sha256:' + digests[asset['name']]
subprocess.run(['gh', 'release', 'edit', tag, '--draft=false', '--prerelease=false', '--latest'], check=True)
print('Published verified release files:', uploaded['html_url'], flush=True)
