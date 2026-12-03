#!/usr/bin/env python3
"""Move an SDDP database from the Bookworm PostgreSQL image to the Ubuntu 24.04 image.

The move is a logical restore of a completed backup.sh generation into a new cluster on new
volumes. The source container and its volumes are only inspected, never written, so rolling back
means starting the old image on the old volumes again. Run once without --confirm to print the
plan, then again with the plan's confirmation value and a new --state-dir to apply it.
"""

import argparse
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import re
import runpy
import signal
import subprocess
import sys


TOOLS = Path(__file__).resolve().parent
OFFSITE = runpy.run_path(str(TOOLS / 'offsite-backup.py'))
SYSTEM_DATABASES = {'postgres', 'template0', 'template1'}
TARGET_BASE = 'ubuntu-24.04'
IDENT = r'(?:"(?:[^"]|"")+"|[A-Za-z_][A-Za-z0-9_$]*)'
BUILTIN_ROLES = {'public', 'pg_database_owner'}


def command(*args, capture=False, stdin=None):
    result = subprocess.run(args, stdin=stdin if stdin is not None else subprocess.DEVNULL,
                            stdout=subprocess.PIPE if capture else sys.stderr, check=True)
    return result.stdout.decode().strip() if capture else None


def inspect(name):
    if not re.fullmatch(r'[a-zA-Z0-9][a-zA-Z0-9_.-]*', name):
        raise ValueError('Invalid Docker container name')
    return json.loads(command('docker', 'container', 'inspect', name, capture=True))[0]


def psql(container, user, database, statement):
    return command('docker', 'exec', container, 'psql', '-XAt', '-v', 'ON_ERROR_STOP=1',
                   '-U', user, '-d', database, '-c', statement, capture=True)


def literal(value):
    return "'" + value.replace("'", "''") + "'"


def quoted(identifier):
    return '"' + identifier.replace('"', '""') + '"'


def unquote(identifier):
    return identifier[1:-1].replace('""', '"') if identifier.startswith('"') else identifier.lower()


def mounts(container):
    return {mount.get('Name') or mount.get('Source') for mount in container.get('Mounts', [])}


def referenced(schema):
    """Roles and tablespaces that the schema dump needs before it can be restored."""
    roles, spaces = set(), set()
    for match in re.finditer(rf'OWNER TO ({IDENT});', schema):
        roles.add(unquote(match.group(1)))
    for match in re.finditer(rf'\bGRANT\b[^;]*?\bTO ({IDENT}(?:\s*,\s*{IDENT})*)', schema):
        roles.update(unquote(role) for role in re.split(r'\s*,\s*', match.group(1)))
    for match in re.finditer(rf'\bFOR ROLE ({IDENT})', schema):
        roles.add(unquote(match.group(1)))
    # pg_dump writes the tablespace as an identifier, or '' for the default.
    for match in re.finditer(rf"^SET default_tablespace = ({IDENT}|'');$", schema, re.M):
        if match.group(1) != "''":
            spaces.add(unquote(match.group(1)))
    return roles - BUILTIN_ROLES, spaces


def dump_schema_version(container, dump):
    """The latest version in the dump's schema_migrations, or None without a ledger."""
    with dump.open('rb') as stream:
        data = command('docker', 'exec', '-i', container, 'pg_restore', '--data-only',
                       '--table=schema_migrations', '-f', '-', stdin=stream, capture=True)
    rows, columns, inside = [], None, False
    for line in data.splitlines():
        if inside:
            if line == '\\.':
                break
            rows.append(line.split('\t'))
        elif match := re.match(r'COPY \S*schema_migrations \(([^)]*)\) FROM stdin;$', line):
            columns, inside = [column.strip() for column in match.group(1).split(',')], True
    if columns is None:
        return None
    index = columns.index('version')
    return max((int(row[index]) for row in rows), default=None)


def free_bytes(container, paths):
    output = command('docker', 'exec', container, 'df', '-Pk', *paths, capture=True)
    return min(int(line.split()[3]) * 1024 for line in output.splitlines()[1:])


def empty_database(container, user, database):
    count = psql(container, user, database, """
        SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname NOT IN ('pg_catalog', 'information_schema') AND n.nspname !~ '^pg_'""")
    schemas = psql(container, user, database, """
        SELECT count(*) FROM pg_namespace
        WHERE nspname NOT IN ('public', 'information_schema') AND nspname !~ '^pg_'""")
    return count == '0' and schemas == '0'


def require_writer_fence(fence):
    current = command(fence['checker'], fence['composeFile'], fence['container'],
                      fence['database'], capture=True)
    if current != fence['generation']:
        raise ValueError('The source writer fence changed after backup; capture a new generation')


def require_stopped_writers(writers):
    for writer in writers:
        container = inspect(writer['name'].removeprefix('/'))
        state = container['State']
        if (container['Id'], state['Status'], state['StartedAt'], state['FinishedAt']) != (
                writer['id'], writer['state'], writer['startedAt'], writer['finishedAt']):
            raise ValueError(f"Source writer {writer['name']} changed after backup; capture a new generation")


def prepare(generation, source_name, target_name, fence_checker, source_compose):
    OFFSITE['inventory'](generation)
    manifest = json.loads((generation / 'backup-manifest.json').read_text())
    database, user = manifest['database']['name'], manifest['database']['user']
    backup_container = manifest['database']['container']
    if database in SYSTEM_DATABASES or not re.fullmatch(r'[a-zA-Z_][a-zA-Z0-9_]{0,62}', user):
        raise ValueError('Expected an application database and role in the backup')
    dump = generation / f'db/{database}.dump'
    schema = (generation / f'db/{database}-schema.sql').read_text()

    source = inspect(source_name)
    backed_up = json.loads((generation / 'docker/container-inspect.json').read_text())
    backup_source = next((entry for entry in backed_up if entry['Name'] == f'/{backup_container}'), None)
    if backup_source is None or backup_source['Id'] != source['Id']:
        raise ValueError('The source container is not the database this backup was taken from')
    if source['State']['Running']:
        raise ValueError('Stop the source PostgreSQL container first; it stays unchanged for rollback')
    if source['State']['StartedAt'] != backup_source['State']['StartedAt']:
        raise ValueError('The source PostgreSQL container restarted after backup; capture a new generation')
    fence_generation = manifest.get('writerFenceGeneration')
    if not isinstance(fence_generation, str) or not re.fullmatch(r'[a-zA-Z0-9._-]{1,128}', fence_generation):
        raise ValueError('The backup has no verified source writer fence; capture a new generation')
    fence = {'generation': fence_generation, 'checker': str(fence_checker),
             'composeFile': str(source_compose), 'container': backup_container, 'database': database}
    require_writer_fence(fence)
    writers = manifest['checkedWriters']
    require_stopped_writers(writers)

    target = inspect(target_name)
    identity = target['Id']
    if identity == source['Id'] or not target['State']['Running']:
        raise ValueError('Expected a separate, running target PostgreSQL container')
    if mounts(source) & mounts(target):
        raise ValueError('The target must use new volumes; the source volumes stay unchanged for rollback')
    release = command('docker', 'exec', identity, 'sh', '-c', '. /etc/os-release; echo "$ID-$VERSION_ID"', capture=True)
    marker = command('docker', 'exec', identity, 'sh', '-c', 'cat "$PGDATA/sddp-postgres-base"', capture=True)
    if release != TARGET_BASE or marker != TARGET_BASE:
        raise ValueError(f'Expected a target cluster initialized by the {TARGET_BASE} SDDP PostgreSQL image')
    if psql(identity, user, 'postgres', 'SELECT pg_is_in_recovery()') != 'f':
        raise ValueError('Expected a target primary')
    source_major = re.search(r'^-- Dumped from database version (\d+)', schema, re.M)
    target_major = int(psql(identity, user, 'postgres', 'SHOW server_version_num')) // 10000
    if not source_major or int(source_major.group(1)) != target_major:
        raise ValueError('The target must run the same PostgreSQL major version as the backup')

    extra = set(psql(identity, user, 'postgres', 'SELECT datname FROM pg_database').splitlines()) - SYSTEM_DATABASES
    if extra - {database} or (database in extra and not empty_database(identity, user, database)):
        raise ValueError('The target cluster must not hold application data')
    roles, spaces = referenced(schema)
    missing_roles = roles - set(psql(identity, user, 'postgres', 'SELECT rolname FROM pg_roles').splitlines())
    missing_spaces = spaces - set(psql(identity, user, 'postgres', 'SELECT spcname FROM pg_tablespace').splitlines())
    if missing_roles or missing_spaces:
        raise ValueError('Create these on the target first. Roles: ' + (', '.join(sorted(missing_roles)) or 'none')
                         + '. Tablespaces: ' + (', '.join(sorted(missing_spaces)) or 'none'))

    schema_version = dump_schema_version(identity, dump)
    recorded = (manifest.get('installedRelease') or {}).get('schemaVersion')
    if recorded is not None and recorded != schema_version:
        raise ValueError('The dump schema version differs from the backup manifest')
    size = manifest['database'].get('sizeBytes') or dump.stat().st_size * 4
    locations = [location for location in psql(identity, user, 'postgres',
                 "SELECT pg_tablespace_location(oid) FROM pg_tablespace WHERE pg_tablespace_location(oid) <> ''"
                 ).splitlines() if location]
    needed = int(size * 1.2)
    available = free_bytes(identity, [command('docker', 'exec', identity, 'sh', '-c', 'echo "$PGDATA"', capture=True), *locations])
    if available < needed:
        raise ValueError(f'The target needs {needed} free bytes; it has {available}')
    return {
        'generation': Path(manifest['backupDir']).name, 'checkpointAt': manifest['checkpointAt'],
        'manifestSha256': OFFSITE['digest'](generation / 'backup-manifest.json'),
        'checksumsSha256': OFFSITE['digest'](generation / 'checksums.sha256'),
        'database': database, 'postgresUser': user, 'schemaVersion': schema_version,
        'source': {'container': source['Id'], 'image': source['Image'], 'volumes': sorted(mounts(source)),
                   'startedAt': source['State']['StartedAt'], 'finishedAt': source['State']['FinishedAt']},
        'writerFence': fence, 'checkedWriters': writers,
        'target': {'container': identity, 'image': target['Image'], 'startedAt': target['State']['StartedAt'],
                   'volumes': sorted(mounts(target))},
        'dropEmptyTargetDatabase': database in extra, 'requiredFreeBytes': needed,
    }


def apply(plan, generation, state_dir):
    identity, user, database = plan['target']['container'], plan['postgresUser'], plan['database']
    state_dir.mkdir(mode=0o700)
    state_file = state_dir / 'transition.json'
    temporary = state_file.with_suffix('.tmp')
    started = datetime.now(timezone.utc).isoformat()

    def status(state, reason=None, **details):
        record = {'state': state, 'plan': plan, 'startedAt': started,
                  'updatedAt': datetime.now(timezone.utc).isoformat(), **details}
        if reason:
            record['reason'] = reason
        temporary.write_text(json.dumps(record, indent=2) + '\n')
        temporary.replace(state_file)
        return record

    def unchanged():
        target = inspect(identity)
        if target['State']['StartedAt'] != plan['target']['startedAt'] or not target['State']['Running']:
            raise ValueError('The target container restarted or stopped during the transition')
        source = plan['source']
        source_state = inspect(source['container'])['State']
        if (source_state['Running'] or source_state['StartedAt'] != source['startedAt']
                or source_state['FinishedAt'] != source['finishedAt']):
            raise ValueError('The source container was started during the transition; capture a new generation')
        require_writer_fence(plan['writerFence'])
        require_stopped_writers(plan['checkedWriters'])

    status('running')
    try:
        if (OFFSITE['digest'](generation / 'checksums.sha256') != plan['checksumsSha256']
                or OFFSITE['digest'](generation / 'backup-manifest.json') != plan['manifestSha256']):
            raise ValueError('The backup generation changed after planning')
        OFFSITE['inventory'](generation)
        unchanged()
        if plan['dropEmptyTargetDatabase']:
            if not empty_database(identity, user, database):
                raise ValueError('The target application database received data after planning')
            psql(identity, user, 'postgres', f'DROP DATABASE {quoted(database)}')
        with (generation / f'db/{database}.dump').open('rb') as stream:
            command('docker', 'exec', '-i', identity, 'pg_restore', '-U', user,
                    '--create', '-d', 'postgres', '--exit-on-error', stdin=stream)
        unchanged()
        command('bash', str(TOOLS / 'restore-check.sh'), '--backup-dir', str(generation),
                '--db-container', identity, '--postgres-user', user, '--postgres-db', database,
                '--check-restored', '--report-file', str(state_dir / 'restore-check-report.json'))
        recorded, actual = psql(identity, user, 'postgres',
                                'SELECT datcollversion || \'|\' || pg_database_collation_actual_version(oid) '
                                f'FROM pg_database WHERE datname = {literal(database)}').split('|')
        if recorded != actual:
            raise ValueError('The restored database records a different collation version')
        restored_version = (psql(identity, user, database,
                                 'SELECT max(version) FROM public.schema_migrations')
                            if psql(identity, user, database,
                                    "SELECT to_regclass('public.schema_migrations') IS NOT NULL") == 't' else '')
        if (int(restored_version) if restored_version else None) != plan['schemaVersion']:
            raise ValueError('The restored schema version differs from the plan')
        with subprocess.Popen(['docker', 'exec', '-i', identity, 'psql', '-XAtq', '-v', 'ON_ERROR_STOP=1',
                               '-U', user, '-d', database], stdin=subprocess.PIPE,
                              stdout=subprocess.PIPE) as checker:
            checked, _ = checker.communicate(b"""
                BEGIN;
                CREATE EXTENSION IF NOT EXISTS amcheck;
                SELECT count(bt_index_check(c.oid, false)) FROM pg_index i
                  JOIN pg_class c ON c.oid = i.indexrelid JOIN pg_am a ON a.oid = c.relam
                  WHERE a.amname = 'btree' AND i.indisvalid AND i.indisready AND c.relpersistence <> 't';
                ROLLBACK;
            """)
            if checker.returncode != 0:
                raise ValueError('An index of the restored database failed amcheck')
        unchanged()
        return status('awaiting-migration', collationVersion=actual,
                      checkedIndexes=int(checked.decode().strip().splitlines()[-1]))
    except KeyboardInterrupt:
        status('interrupted', 'Transition interrupted. Keep the source stopped and inspect the target before retrying.')
        raise
    except (OSError, ValueError, subprocess.CalledProcessError) as error:
        status('failed', str(error))
        raise


def new_path(value):
    path = Path(value)
    if not path.is_absolute() or path.resolve() != path or path.exists() or not path.parent.is_dir():
        raise ValueError('Expected a new absolute state directory in an existing directory')
    return path


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--generation', type=Path, required=True, help='Completed backup.sh generation')
    parser.add_argument('--source', required=True, help='Stopped Bookworm PostgreSQL container')
    parser.add_argument('--target', required=True, help='Running Ubuntu PostgreSQL container on new volumes')
    parser.add_argument('--source-compose-file', type=Path, required=True, help='Compose file passed to backup.sh')
    parser.add_argument('--writer-fence-check', type=Path, required=True, help='Absolute path to the source backup fence checker')
    parser.add_argument('--confirm', help='Confirmation value printed by the plan')
    parser.add_argument('--state-dir', help='New directory for the transition record')
    args = parser.parse_args()
    if bool(args.confirm) != bool(args.state_dir):
        parser.error('--confirm and --state-dir must be used together')
    os.umask(0o077)
    signal.signal(signal.SIGTERM, lambda *_: (_ for _ in ()).throw(KeyboardInterrupt()))
    generation = args.generation.resolve(strict=True)
    checker = args.writer_fence_check
    if not checker.is_absolute() or not checker.is_file() or not os.access(checker, os.X_OK):
        raise ValueError('Expected an absolute path to the source writer fence check executable')
    compose = args.source_compose_file
    compose = compose.parent.resolve(strict=True) / compose.name
    if not compose.is_file():
        raise ValueError('Expected the original source Compose file used for backup')
    plan = prepare(generation, args.source, args.target, checker, compose)
    plan['confirmation'] = hashlib.sha256(json.dumps(plan, sort_keys=True).encode()).hexdigest()
    if not args.confirm:
        print(json.dumps(plan, indent=2))
        return
    if args.confirm != plan['confirmation']:
        raise ValueError('Transition confirmation does not match the current plan')
    state = new_path(args.state_dir)
    if generation in state.parents:
        raise ValueError('Keep the transition record outside the backup generation')
    print(json.dumps(apply(plan, generation, state), indent=2))


if __name__ == '__main__':
    try:
        main()
    except KeyboardInterrupt:
        raise SystemExit(130)
    except (OSError, ValueError, KeyError, TypeError, subprocess.CalledProcessError) as error:
        raise SystemExit(f'Transition failed: {error}')
