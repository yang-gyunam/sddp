#!/usr/bin/env python3
"""Inspect or process durable SDDP backup requests on the operations host."""
import argparse
from datetime import datetime, timezone
import fcntl
import json
import os
from pathlib import Path
import stat
import subprocess
import sys
import tempfile
import uuid


def utcnow():
    return datetime.now(timezone.utc).isoformat()


def valid_id(value):
    try:
        identifier = uuid.UUID(value)
        return identifier.int != 0 and str(identifier) == value
    except (AttributeError, TypeError, ValueError):
        return False


def read_record(path):
    descriptor = os.open(path, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK)
    with os.fdopen(descriptor, 'rb') as stream:
        info = os.fstat(stream.fileno())
        if not stat.S_ISREG(info.st_mode) or not 0 < info.st_size <= 4096:
            raise ValueError('Expected a small regular job record.')
        data = json.loads(stream.read(4097))
        if not isinstance(data, dict):
            raise ValueError('Expected a job object.')
        return data


def requests(queue):
    for path in sorted((queue / 'requests').glob('*.json')):
        if not valid_id(path.stem):
            continue
        try:
            fields = read_record(path)
            kind, generation, requested = (fields[key] for key in ('kind', 'generationId', 'requestedAt'))
            if (fields['id'] != path.stem or fields['state'] != 'queued' or not valid_id(generation)
                    or kind not in ('backup', 'verify') or (kind == 'backup' and generation != path.stem)
                    or datetime.fromisoformat(requested).tzinfo is None):
                raise ValueError('Invalid recovery job.')
        except (KeyError, TypeError, ValueError, OSError) as error:
            print(f'Skipping invalid request {path.stem}: {type(error).__name__}', file=sys.stderr)
            continue
        yield dict(id=path.stem, kind=kind, generationId=generation, requestedAt=requested, state='queued')


def status_path(queue, job):
    return queue / 'results' / f"{job['id']}.json"


def status(queue, job):
    try:
        return read_record(status_path(queue, job))
    except FileNotFoundError:
        return job


def publish(queue, job, **changes):
    destination = status_path(queue, job)
    fd, name = tempfile.mkstemp(prefix='.result-', dir=destination.parent)
    try:
        with os.fdopen(fd, 'w') as stream:
            # The API may read status through a shared operations group.
            os.fchmod(stream.fileno(), 0o640)
            json.dump(job | changes, stream, separators=(',', ':'))
            stream.flush()
            os.fsync(stream.fileno())
        os.replace(name, destination)
    finally:
        Path(name).unlink(missing_ok=True)


def execute(args, job, lock):
    tool = Path(__file__).resolve().parent
    generation = args.backup_root / job['generationId']
    if job['kind'] == 'backup':
        if args.writer_fence_check is None:
            return 'writerFenceRequired'
        command = ['bash', tool / 'backup.sh', '--backup-root', args.backup_root,
                   '--backup-dir', generation, '--writer-fence-check', args.writer_fence_check]
    else:
        if not args.verify_db_container:
            return 'verificationDatabaseRequired'
        source = status(args.queue, {'id': job['generationId']})
        if (source.get('kind') != 'backup' or source.get('state') != 'succeeded'
                or generation.is_symlink() or not (generation / 'checksums.sha256').is_file()):
            return 'generationUnavailable'
        command = ['bash', tool / 'restore-check.sh', '--backup-dir', generation,
                   '--db-container', args.verify_db_container,
                   '--report-file', generation / 'reports' / (job['id'] + '.json')]
    # All paths, container settings and credentials come from the local operator.
    with (args.backup_root / '.job-logs' / f"{job['id']}.log").open('xb') as log:
        result = subprocess.run(command, stdout=log, stderr=subprocess.STDOUT, pass_fds=(lock.fileno(),),
                                cwd=tool.parents[1], check=False)
    return None if result.returncode == 0 else 'hostToolFailed'


def run(args):
    args.backup_root.mkdir(mode=0o700, parents=True, exist_ok=True)
    (args.backup_root / '.job-logs').mkdir(mode=0o700, exist_ok=True)
    with (args.queue / 'worker.lock').open('a') as lock:
        try:
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except BlockingIOError:
            raise SystemExit('Another recovery worker is active.')
        jobs = sorted(requests(args.queue), key=lambda job: datetime.fromisoformat(job['requestedAt']))
        next_job = None
        for job in jobs:
            current = status(args.queue, job)
            if current['state'] == 'running':
                publish(args.queue, job, state='interrupted', startedAt=current.get('startedAt'),
                        finishedAt=utcnow(), failure='workerInterrupted')
            if current['state'] == 'queued' and next_job is None:
                next_job = job
        if next_job is None:
            return
        started = utcnow()
        publish(args.queue, next_job, state='running', startedAt=started)
        try:
            failure = execute(args, next_job, lock)
        except OSError:
            failure = 'hostToolUnavailable'
        publish(args.queue, next_job, state='failed' if failure else 'succeeded',
                startedAt=started, finishedAt=utcnow(), failure=failure)
        if failure:
            raise SystemExit(f"Recovery job {next_job['id']} failed: {failure}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    actions = parser.add_subparsers(dest='action', required=True)
    for action in ('jobs', 'run'):
        sub = actions.add_parser(action, help={'jobs': 'Read job status while the API is stopped.',
                                              'run': 'Process one queued job.'}[action])
        sub.add_argument('--queue', type=Path, required=True, help='Host directory mounted for API job metadata')
        if action == 'run':
            sub.add_argument('--backup-root', type=Path, required=True, help='Private directory for backup generations')
            sub.add_argument('--writer-fence-check', type=Path, help='Absolute path to the site fence verification executable')
            sub.add_argument('--verify-db-container', help='Isolated PostgreSQL container for restoration rehearsal')
    args = parser.parse_args()
    try:
        args.queue = args.queue.resolve(strict=True)
        if not all((args.queue / name).is_dir() for name in ('requests', 'results')):
            raise ValueError('Recovery queue must contain requests and results directories.')
        if args.action == 'jobs':
            jobs = sorted(requests(args.queue), key=lambda job: datetime.fromisoformat(job['requestedAt']), reverse=True)
            print(json.dumps([status(args.queue, job) for job in jobs[:100]]))
        else:
            args.backup_root = args.backup_root.resolve()
            if args.backup_root.is_relative_to(args.queue) or args.queue.is_relative_to(args.backup_root):
                raise ValueError('Keep the queue and private backup directories separate.')
            os.umask(0o027)
            run(args)
    except (OSError, ValueError) as error:
        parser.exit(1, f'Recovery jobs: {error}\n')


if __name__ == '__main__':
    main()
