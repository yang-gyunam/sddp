#!/usr/bin/env python3
"""Prepare a reviewed manual recovery plan; never execute Docker or database writes."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shlex
import uuid


def prepare(backup, output):
    backup = backup.resolve()
    if output.exists():
        raise ValueError('Output already exists; preserve the previous plan')
    checked = set()
    for line in (backup / 'checksums.sha256').read_text().splitlines():
        digest, relative = line.split(None, 1)
        relative = relative.lstrip('*')
        path = backup / relative
        if (not re.fullmatch(r'[0-9a-f]{64}', digest) or path.is_symlink()
                or not path.resolve().is_relative_to(backup) or not path.is_file()):
            raise ValueError('Unsafe/missing checksum entry')
        computed = hashlib.sha256()
        with path.open('rb') as stream:
            for chunk in iter(lambda: stream.read(1024 * 1024), b''):
                computed.update(chunk)
        if computed.hexdigest() != digest:
            raise ValueError(f'Checksum mismatch: {relative}')
        checked.add(path.resolve())

    def read(relative, json_value=False):
        path = backup / relative
        if path.resolve() not in checked:
            raise ValueError(f'Required backup file not checksummed: {relative}')
        return json.loads(path.read_text()) if json_value else path

    manifest = read('backup-manifest.json', True)
    if manifest.get('writersStopped') is not True:
        raise ValueError('Consistent stopped-writer backup required')
    compose = read('docker/docker-compose-resolved.json', True)
    containers = read('docker/container-inspect.json', True)
    project = compose['name']
    deployment = Path(manifest['deploymentDir'])
    if not deployment.is_absolute() or not deployment.is_dir():
        raise ValueError('Original deployment directory required')
    db = manifest['database']
    for value in (db['name'], db['user']):
        if not re.fullmatch(r'[A-Za-z_][A-Za-z0-9_]{0,62}', value):
            raise ValueError('Unsafe database identifier')
    if db['name'] in {'postgres', 'template0', 'template1'}:
        raise ValueError('Maintenance database cannot be replaced')
    dump = read(db['dumpFile'])
    read('files/api-data.tar')
    token = uuid.uuid4().hex[:12]
    selected, images, env = [], [], {}
    source_images = manifest['images']
    for role, destination in (('api', '/app/data'), ('front', None), ('gitea', '/data')):
        if role == 'gitea' and 'giteaData' not in manifest['files']:
            continue
        name = manifest['containers'][role]
        matches = [(key, value) for key, value in compose['services'].items()
                   if value.get('container_name') == name]
        if len(matches) != 1:
            raise ValueError(f'Expected one Compose service for {name}')
        service_name, service = matches[0]
        metadata = next(c for c in containers if c['Name'].lstrip('/') == name)
        image = metadata['Image']
        if not re.fullmatch(r'sha256:[0-9a-f]{64}', image):
            raise ValueError('Immutable old image ID required')
        if role != 'gitea' and image != source_images[role]['id']:
            raise ValueError('Manifest and container image IDs differ')
        service.update(image=image, pull_policy='never')
        service.pop('build', None)
        selected.append(service_name)
        images.append(image)
        env[f'{role.upper()}_CONTAINER'] = name
        if destination:
            destinations = [destination]
            if role == 'gitea':
                read('files/gitea-data.tar')
                read('files/gitea-config.tar')
                config_path = manifest['fileSources']['giteaConfig']
                if not config_path.startswith('/') or '..' in Path(config_path).parts or config_path == '/':
                    raise ValueError('Unsafe Gitea config path')
                env['GITEA_CONFIG_PATH'] = config_path
                if config_path != '/data' and not config_path.startswith('/data/'):
                    destinations.append(config_path)
            # Replace nested mounts too; otherwise an old config mount can hide restored bytes.
            mounts = service.setdefault('volumes', [])
            for mount in mounts:
                if any(mount['target'].startswith(d + '/') for d in destinations):
                    destinations.append(mount['target'])
            for index, target in enumerate(dict.fromkeys(destinations)):
                volume = f'rollback-{role}-{index}'
                compose.setdefault('volumes', {})[volume] = {'name': f'{project}-recovery-{token}-{role}-{index}'}
                mounts[:] = [m for m in mounts if m['target'] != target]
                mounts.append({'type': 'volume', 'source': volume, 'target': target, 'volume': {'nocopy': True}})
    db_metadata = next(c for c in containers if c['Name'].lstrip('/') == db['container'])
    if db_metadata['Image'] != source_images['db']['id']:
        raise ValueError('DB image metadata mismatch')
    env.update(BACKUP_DIR=str(backup), PROJECT=project, DEPLOYMENT_DIR=str(deployment),
               DB_CONTAINER=db['container'], DB_USER=db['user'], DB_NAME=db['name'],
               DB_IMAGE=source_images['db']['id'], DB_DUMP=str(dump), RECOVERY_DB=f'sddp_recovery_{token}')
    env.setdefault('GITEA_CONTAINER', '')
    env.setdefault('GITEA_CONFIG_PATH', '')
    # `docker compose config --format json` already escapes literal dollars for reuse.
    # Escaping a second time would change passwords and command arguments on restart.
    os.umask(0o077)
    output.mkdir(parents=True)
    (output / 'compose.json').write_text(json.dumps(compose, indent=2) + '\n')
    shell = ''.join(f'{key}={shlex.quote(value)}\n' for key, value in env.items())
    shell += 'SERVICES=(' + ' '.join(map(shlex.quote, selected)) + ')\n'
    shell += 'OLD_IMAGES=(' + ' '.join(map(shlex.quote, images)) + ')\n'
    (output / 'environment.sh').write_text(shell)
    return output


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--backup-dir', required=True, type=Path)
    parser.add_argument('--output', required=True, type=Path)
    args = parser.parse_args()
    try:
        print(prepare(args.backup_dir, args.output))
        print('Review the plan and the release recovery instructions before applying it.')
    except (ValueError, KeyError, StopIteration, OSError) as error:
        parser.exit(2, f'Cannot prepare recovery plan: {error}\n')
