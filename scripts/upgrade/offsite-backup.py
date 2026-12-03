"""Send completed backup.sh generations to restic and recover by verified receipt."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile


def digest(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def inventory(root):
    sums = root / 'checksums.sha256'
    if sums.is_symlink() or not sums.is_file():
        raise ValueError('Missing final checksum file')
    names = set()
    for line in sums.read_text().splitlines():
        match = re.fullmatch(r'([0-9a-f]{64})  \./(.+)', line)
        if not match:
            raise ValueError('Invalid checksum entry')
        expected, name = match.groups()
        path = root / name
        if (name in names or (name != 'backup-manifest.json' and name.split('/')[0] not in
                {'files', 'db', 'docker', 'config'}) or path.resolve() != path
                or not path.is_file() or digest(path) != expected):
            raise ValueError('Unsafe, duplicate or damaged backup member')
        names.add(name)
    for directory in ('db', 'docker', 'config', 'files'):
        folder = root / directory
        if folder.is_symlink():
            raise ValueError('Unexpected linked backup directory')
        for member in folder.rglob('*'):
            if member.is_symlink() or (not member.is_dir() and member.relative_to(root).as_posix() not in names):
                raise ValueError('Unchecksummed or linked backup member')
    if 'backup-manifest.json' not in names:
        raise ValueError('Missing checksummed backup manifest')
    manifest = json.loads((root / 'backup-manifest.json').read_text())
    database = manifest['database']['name']
    if not re.fullmatch(r'[A-Za-z_][A-Za-z0-9_]*', database):
        raise ValueError('Invalid database identifier')
    required = {'backup-manifest.json', f'db/{database}.dump', f'db/{database}-schema.sql',
                'files/api-data.tar', 'docker/docker-compose-resolved.json', 'docker/container-inspect.json',
                'docker/docker-compose-ps.jsonl', 'docker/docker-images.txt', 'docker/docker-compose-resolved.yaml'}
    required.update(manifest['files'].values())
    if 'giteaData' in manifest['files'] or 'giteaConfig' in manifest['files']:
        required.update({'files/gitea-data.tar', 'files/gitea-config.tar'})
    if not required <= names or manifest['writersStopped'] is not True:
        raise ValueError('Incomplete backup generation')
    return sorted(names | {'checksums.sha256'}), manifest['checkpointAt']


def recover(receipt, scratch):
    snapshot, checksum = receipt['snapshot'], receipt['checksumsSha256']
    if not all(re.fullmatch(r'[0-9a-f]{64}', value) for value in (snapshot, checksum)):
        raise ValueError('Invalid snapshot receipt')
    subprocess.run(['restic', '--no-cache', 'restore', snapshot, '--verify', '--target', '.'],
                   cwd=scratch, check=True, stdout=subprocess.DEVNULL)
    if digest(scratch / 'checksums.sha256') != checksum:
        raise ValueError('Restored checksum file does not match receipt')
    _, checkpoint = inventory(scratch)
    if checkpoint != receipt['checkpointAt']:
        raise ValueError('Restored checkpoint does not match receipt')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest='action', required=True)
    sub.add_parser('send').add_argument('generation', type=Path)
    get = sub.add_parser('recover')
    get.add_argument('receipt', type=Path)
    get.add_argument('destination', type=Path)
    args = parser.parse_args()
    os.umask(0o077)
    if args.action == 'send':
        root = args.generation.resolve(strict=True)
        names, checkpoint = inventory(root)
        checksum = digest(root / 'checksums.sha256')
        result = subprocess.run(['restic', '--no-cache', 'backup', '--json', '--files-from-raw', '-'],
                                cwd=root, input=b'\0'.join(map(os.fsencode, names)) + b'\0',
                                stdout=subprocess.PIPE, check=True)
        summary, = (row for row in map(json.loads, result.stdout.splitlines())
                    if row.get('message_type') == 'summary')
        receipt = {'snapshot': summary['snapshot_id'], 'checksumsSha256': checksum, 'checkpointAt': checkpoint}
        with tempfile.TemporaryDirectory() as tmp:
            recover(receipt, Path(tmp).resolve())
        print(json.dumps(receipt))
    else:
        receipt = json.loads(args.receipt.read_text())
        if args.destination.is_symlink():
            raise ValueError('Expected a new recovery directory')
        target = args.destination.resolve()
        target.mkdir(mode=0o700)
        try:
            with tempfile.TemporaryDirectory(dir=target) as tmp:
                scratch = Path(tmp)
                recover(receipt, scratch)
                scratch.rename(target / 'generation')
        except BaseException:
            target.rmdir()
            raise


if __name__ == '__main__':
    try:
        main()
    except (ValueError, KeyError, OSError, subprocess.CalledProcessError) as error:
        raise SystemExit(f'Offsite backup failed: {error}')
