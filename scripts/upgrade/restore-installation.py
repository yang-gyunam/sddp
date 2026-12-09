#!/usr/bin/env python3
"""Plan and apply an offline restore to a prepared recovery host."""

import argparse
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import re
import runpy
import shutil
import signal
import subprocess
import sys
import tarfile
import tempfile
from xml.etree import ElementTree


TOOLS = Path(__file__).resolve().parent
ROOT = TOOLS.parent.parent
OFFSITE = runpy.run_path(str(TOOLS / 'offsite-backup.py'))
RECOVERY_EXTENSION = next((path for path in (TOOLS / 'deployment-recovery.py', TOOLS / 'deployment-recovery.pro.py')
                           if path.is_file()), None)
SYSTEM_DATABASES = {'postgres', 'template0', 'template1'}


def json_file(path):
    return json.loads(path.read_text())


def command(*args, capture=False, stdin=None, env=None):
    result = subprocess.run(args, stdin=stdin if stdin is not None else subprocess.DEVNULL,
                            stdout=subprocess.PIPE if capture else sys.stderr, check=True, env=env)
    return result.stdout.decode().strip() if capture else None


def pg_query(container, user, statement):
    return command('docker', 'exec', container, 'psql', '-XAt', '-v', 'ON_ERROR_STOP=1',
                   '-U', user, '-d', 'postgres', '-c', statement, capture=True)


def new_path(value):
    path = Path(value)
    if (not path.is_absolute() or path.resolve() != path or path.exists() or path.is_symlink()
            or not path.parent.is_dir() or ',' in value or '\n' in value or '\r' in value):
        raise ValueError('Expected a new absolute destination in an existing trusted directory')
    return path


def executable(value):
    path = Path(value)
    if not path.is_absolute() or not path.is_file() or not os.access(path, os.X_OK):
        raise ValueError('Expected an absolute executable on the recovery host')
    return str(path)


def deployment_recovery():
    if RECOVERY_EXTENSION is None:
        raise ValueError('Use the recovery tools for the recorded deployment attachment')
    return runpy.run_path(str(RECOVERY_EXTENSION))


def fence_status(fence, container, user, database):
    result = command(fence, container, user, database, capture=True)
    if not re.fullmatch(r'[a-zA-Z0-9_.:-]{1,128}', result):
        raise ValueError('A stable writer fence generation is required')
    return result


def validate_archive(path):
    names = set()
    links = set()
    with tarfile.open(path, 'r:') as archive:
        for member in archive:
            name = PurePosixPath(member.name)
            if (name.is_absolute() or '..' in name.parts or name in names or (member.isfile() and member.mode & 0o6000)
                    or not (member.isfile() or member.isdir() or member.issym() or member.islnk())):
                raise ValueError(f'Unsafe archive member in {path.name}')
            names.add(name)
            if member.issym() or member.islnk():
                target = PurePosixPath(member.linkname)
                if not target.parts or target.is_absolute() or '..' in target.parts:
                    raise ValueError(f'Unsafe archive link in {path.name}')
                links.add(name)
    if any(links.intersection(name.parents) for name in names):
        raise ValueError(f'Archive writes through a link in {path.name}')


def preflight_protections():
    for variable, filename in [('PRIVACY_JOURNAL', 'lifecycle.sqlite'), ('PRIVACY_VAULT', '.sddp-vault-id')]:
        value = os.environ.get(variable)
        if not value or not (Path(value) / filename).is_file() or not (Path(value) / filename).stat().st_size:
            raise ValueError(f'Missing independent recovery input {variable}')
    if not os.environ.get('RESTORED_PRODUCT_SERVICE'):
        raise ValueError('Provide the reviewed RESTORED_PRODUCT_SERVICE')
    executable(os.environ.get('ROLLBACK_SECURITY_REPLAY', ''))


def prepare(generation, target):
    OFFSITE['inventory'](generation)
    manifest = json_file(generation / 'backup-manifest.json')
    edition = json_file(ROOT / 'sddp.config.json')['edition']
    release = ElementTree.parse(ROOT / 'src/backend/Directory.Build.props').findtext('./PropertyGroup/Version')
    if not manifest.get('edition') or not manifest.get('release'):
        raise ValueError('Backup predates edition and release recording. Use the documented host recovery procedure.')
    if edition != manifest['edition'] or release != manifest['release']:
        raise ValueError('Backup edition and release must match the recovery installation')
    recovery = deployment_recovery() if RECOVERY_EXTENSION is not None or manifest.get('deploymentAttachment') else None
    attachment = recovery['backup_attachment'](generation, manifest) if recovery is not None else None
    database = manifest['database']['name']
    if database in SYSTEM_DATABASES or len(database) > 63:
        raise ValueError('Expected an application database in the backup')
    user, name = target['postgresUser'], target['dbContainer']
    if not re.fullmatch(r'[a-zA-Z_][a-zA-Z0-9_]{0,62}', user) or not re.fullmatch(r'[a-zA-Z0-9][a-zA-Z0-9_.-]*', name):
        raise ValueError('Invalid recovery database role or Docker container name')

    container = json.loads(command('docker', 'container', 'inspect', name, capture=True))[0]
    identity = container['Id']
    backed_up = json_file(generation / 'docker/container-inspect.json')
    if any(entry['Id'] == identity for entry in backed_up):
        raise ValueError('The recovery container must be separate from the original installation')
    if not container['State']['Running'] or pg_query(container['Id'], user, 'SELECT pg_is_in_recovery()') != 'f':
        raise ValueError('Expected a running recovery primary')
    databases = pg_query(container['Id'], user, 'SELECT datname FROM pg_database')
    if set(databases.splitlines()) != SYSTEM_DATABASES:
        raise ValueError('The recovery PostgreSQL cluster must contain only the three system databases')
    if not re.fullmatch(r'sha256:[0-9a-f]{64}', container['Image']):
        raise ValueError('Expected an immutable local image for recovery file extraction')

    assets = {}
    expected_files = {'apiData': 'files/api-data.tar'}
    if 'giteaData' in manifest['files']:
        expected_files.update(giteaData='files/gitea-data.tar', giteaConfig='files/gitea-config.tar')
    if manifest['files'] != expected_files or set(target['directories']) != set(expected_files):
        raise ValueError('Recovery destinations must match the recorded API and Git file sources')
    destinations = []
    for key, archive in expected_files.items():
        output = new_path(target['directories'][key])
        if any(output == prior or output in prior.parents or prior in output.parents for prior in destinations):
            raise ValueError('Recovery volume paths must be distinct')
        destinations.append(output)
        validate_archive(generation / archive)
        assets[key] = {'archive': archive, 'destination': str(output)}
    if 'giteaConfig' in assets:
        assets['giteaConfig']['mountAt'] = manifest['fileSources']['giteaConfig']

    fence = executable(target['writerFenceCheck'])
    fence_generation = fence_status(fence, identity, user, database)
    dump = generation / f'db/{database}.dump'
    with dump.open('rb') as stream:
        listing = command('docker', 'exec', '-i', identity, 'pg_restore', '--list', stdin=stream, capture=True)
    if not re.search(rf'^;[ \t]+dbname:[ \t]+{re.escape(database)}$', listing, re.M):
        raise ValueError('Dump database name does not match the backup manifest')
    plan = {
        'edition': edition, 'release': release, 'checkpointAt': manifest['checkpointAt'],
        'generation': Path(manifest['backupDir']).name,
        'manifestSha256': OFFSITE['digest'](generation / 'backup-manifest.json'),
        'checksumsSha256': OFFSITE['digest'](generation / 'checksums.sha256'),
        'dbContainer': identity, 'dbContainerStartedAt': container['State']['StartedAt'],
        'dbImage': container['Image'], 'postgresUser': user, 'database': database,
        'assets': assets, 'writerFenceCheck': fence, 'writerFenceGeneration': fence_generation,
    }
    if attachment is not None:
        plan['deploymentAttachment'] = recovery['restore_plan'](
            generation, target.get('deploymentAttachment'), attachment, ROOT, identity, backed_up,
            fence_status, executable, pg_query, command)
        destination = Path(plan['deploymentAttachment']['destination'])
        if any(destination == asset or destination in asset.parents or asset in destination.parents
               for asset in destinations):
            raise ValueError('Deployment attachment and application volume paths must be distinct')
    elif 'deploymentAttachment' in target:
        raise ValueError('This backup has no deployment attachment to restore')
    return plan


def apply(plan, generation, state_dir):
    identity, user, database = (plan[key] for key in ('dbContainer', 'postgresUser', 'database'))
    fence = plan['writerFenceCheck']
    state_dir.mkdir(mode=0o700)
    state_file = state_dir / 'restore.json'
    temporary = state_file.with_suffix('.tmp')
    started = datetime.now(timezone.utc).isoformat()
    attachment = plan.get('deploymentAttachment')
    extension = deployment_recovery() if attachment else None

    def status(state, reason=None):
        record = {'state': state, 'plan': plan, 'startedAt': started,
                  'updatedAt': datetime.now(timezone.utc).isoformat()}
        if reason:
            record['reason'] = reason
        temporary.write_text(json.dumps(record, indent=2) + '\n')
        temporary.replace(state_file)
        return record

    def require_fence():
        started = command('docker', 'container', 'inspect', '--format', '{{.State.StartedAt}}',
                          identity, capture=True)
        if started != plan['dbContainerStartedAt']:
            raise ValueError('Recovery database container restarted during the restore')
        if fence_status(fence, identity, user, database) != plan['writerFenceGeneration']:
            raise ValueError('Writer fence generation changed during the restore')
        if extension is not None:
            extension['require_fence'](attachment, fence_status)

    status('running')
    try:
        require_fence()
        if set(pg_query(identity, user, 'SELECT datname FROM pg_database').splitlines()) != SYSTEM_DATABASES:
            raise ValueError('Recovery PostgreSQL cluster changed after planning')
        with (generation / f'db/{database}.dump').open('rb') as stream:
            command('docker', 'exec', '-i', identity, 'pg_restore', '-U', user,
                    '--create', '-d', 'postgres', '--exit-on-error', stdin=stream)
        if extension is not None:
            require_fence()
            metadata = json_file(generation / 'backup-manifest.json')['deploymentAttachment']
            extension['restore_apply'](attachment, generation, metadata, identity, user, database,
                                       fence_status, pg_query, command)
        for asset in plan['assets'].values():
            require_fence()
            output = new_path(asset['destination'])
            output.mkdir(mode=0o700)
            base = ('docker', 'run', '--rm', '-i', '--pull', 'never', '--network', 'none', '--read-only',
                    '--user', '0', '--mount', f'type=bind,source={output},target=/restore',
                    '--entrypoint', 'tar', plan['dbImage'])
            archive = generation / asset['archive']
            with archive.open('rb') as stream:
                command(*base, '-xpf', '-', '--numeric-owner', '-C', '/restore', stdin=stream)
            with archive.open('rb') as stream:
                command(*base, '--compare', '-f', '-', '--numeric-owner', '-C', '/restore', stdin=stream)
        require_fence()
        command('bash', str(TOOLS / 'restore-check.sh'), '--backup-dir', str(generation),
                '--db-container', identity, '--postgres-user', user, '--postgres-db', database,
                '--check-restored', '--report-file', str(state_dir / 'restore-check-report.json'))
        command('bash', str(TOOLS / 'replay-rollback-protections.sh'), identity, user, database,
                env={**os.environ, 'ROLLBACK_EDITION': plan['edition']})
        require_fence()
        return status('awaiting-reopen')
    except KeyboardInterrupt:
        status('interrupted', 'Recovery interrupted. Keep the target fenced and inspect the recorded plan.')
        raise
    except (OSError, ValueError, subprocess.CalledProcessError) as error:
        status('failed', str(error))
        raise


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument('--generation', type=Path)
    source.add_argument('--receipt', type=Path)
    parser.add_argument('--target', type=Path, required=True)
    parser.add_argument('--confirm')
    parser.add_argument('--state-dir')
    args = parser.parse_args()
    if bool(args.confirm) != bool(args.state_dir):
        parser.error('--confirm and --state-dir must be used together')
    os.umask(0o077)

    def interrupt(_signal, _frame):
        raise KeyboardInterrupt

    signal.signal(signal.SIGTERM, interrupt)
    target = json_file(args.target)
    with tempfile.TemporaryDirectory(prefix='sddp-recovery-') as scratch:
        if args.receipt:
            generation = Path(scratch).resolve()
            OFFSITE['recover'](json_file(args.receipt), generation)
        else:
            generation = args.generation.resolve(strict=True)
            if args.confirm:
                names, _ = OFFSITE['inventory'](generation)
                verified = Path(scratch).resolve()
                for name in names:
                    destination = verified / name
                    destination.parent.mkdir(parents=True, exist_ok=True)
                    shutil.copyfile(generation / name, destination)
                generation = verified
        plan = prepare(generation, target)
        plan['source'] = str((args.receipt or args.generation).resolve())
        plan['confirmation'] = hashlib.sha256(json.dumps(plan, sort_keys=True).encode()).hexdigest()
        if not args.confirm:
            print(json.dumps(plan, indent=2))
            return
        if args.confirm != plan['confirmation']:
            raise ValueError('Restore confirmation does not match the current plan')
        preflight_protections()
        state = new_path(args.state_dir)
        protected = args.generation.resolve() if args.generation else None
        if protected and protected in state.parents:
            raise ValueError('Recovery state must stay outside the backup generation')
        outputs = [Path(asset['destination']) for asset in plan['assets'].values()]
        if attachment := plan.get('deploymentAttachment'):
            outputs.append(Path(attachment['destination']))
        for output in outputs:
            if output == state or output in state.parents or state in output.parents:
                raise ValueError('Recovery state and restored volume paths must be distinct')
            if protected and protected in output.parents:
                raise ValueError('Recovery volumes must stay outside the backup generation')
        print(json.dumps(apply(plan, generation, state), indent=2))


if __name__ == '__main__':
    try:
        main()
    except KeyboardInterrupt:
        raise SystemExit(130)
    except (OSError, ValueError, KeyError, TypeError, tarfile.TarError, subprocess.CalledProcessError) as error:
        raise SystemExit(f'Restore failed: {error}')
