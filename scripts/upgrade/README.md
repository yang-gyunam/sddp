# Host backup and recovery

Run these tools on a host with Docker Compose, Bash, Python 3.11 or later, and a SHA-256 utility.
Encrypted offsite copies also require restic. Keep the installation directory and backup material
private. The backup includes deployment configuration and container metadata that can contain credentials.

## Queue jobs from Settings or the CLI

To enable **Settings → System → Config → Server backup and recovery**, configure one installation
operator who has an active administrator role in the configured tenant. Create a separate host
directory for queue metadata with `requests` and `results` subdirectories. Grant the API account
write access to `requests` and read access to `results`. Grant the host operator read access to
`requests` and write access to `results`. Use a shared group and setgid directories so new records
inherit that group. The host operator must own the queue root and the worker lock. Keep the backup
root separate and accessible only to the host operator.

An opt-in Compose override can mount the queue and set the same operator configuration on every API:

```yaml
services:
  sddp-api:
    environment:
      RecoveryJobs__Directory: /app/recovery-jobs
      RecoveryJobs__OperatorId: ${RECOVERY_OPERATOR_ID:?operator user UUID}
      RecoveryJobs__OperatorTenantId: ${RECOVERY_OPERATOR_TENANT_ID:?operator tenant UUID}
    volumes:
      - ${RECOVERY_QUEUE:?absolute host queue path}/requests:/app/recovery-jobs/requests
      - ${RECOVERY_QUEUE:?absolute host queue path}/results:/app/recovery-jobs/results:ro
```

For applications on multiple hosts, mount the same queue using a filesystem with atomic rename
and working advisory locks. Run the host command from one designated operations host. It processes
one request at a time and can continue with the API offline. After placing the installation in
maintenance mode and checking the writer fence, run:

```sh
python3 scripts/upgrade/recovery-jobs.py run \
  --queue "$RECOVERY_QUEUE" --backup-root "$BACKUP_ROOT" \
  --writer-fence-check "$FENCE_CHECK" --verify-db-container "$ISOLATED_DB_CONTAINER"
python3 scripts/upgrade/recovery-jobs.py jobs --queue "$RECOVERY_QUEUE"
```

Set the installation database options described below in the worker's environment. Give the
verification cluster the matching PostgreSQL role, extensions, and tablespace. Queue requests
contain job and generation IDs. Successful managed backups are eligible for verification. The
worker stores its private logs under `$BACKUP_ROOT/.job-logs`. If a worker stops during a job, the
next run records it as interrupted. Check its logs and the backup generation before submitting a
new job. Retain queue requests and results together for as long as their jobs and generations are needed.

With the API online, run `sddp-cli backup jobs --help` for the shared job view and
`sddp-cli backup create --help` or `sddp-cli backup verify --help` to queue an operation.

## Capture a consistent backup

Put the installation in maintenance mode. Stop the API, Gitea when present, and all worker and other
write processes. Keep every writer stopped until the backup finishes. For a multi-host installation,
fence writes to PostgreSQL, files and Git across hosts, and hold that fence until capture completes.
Pass each additional local writer with `--writer-container` and the site-owned verification executable
with `--writer-fence-check`. The executable receives the Compose file, database container and database
name. It must print the same fence generation ID before and after capture. Back up separately mounted
API or Git paths and external repository services in the same maintenance window.

For an NFS `/app/data` mount using `root_squash`, the API's runtime account must be able to read
every file in that mount. If Docker cannot capture a complete API archive, the tool retries with the
stopped API container's image and runtime account, using a read-only mount and no network. Capture
requires a complete tar before marking the generation ready.

```sh
BACKUP_ROOT=/path/to/private/backups
bash scripts/upgrade/backup.sh --backup-root "$BACKUP_ROOT"
bash scripts/upgrade/restore-check.sh --backup-root "$BACKUP_ROOT"
```

Set `BACKUP_ROOT` to your private backup directory. Use `backup.sh --help` and `restore-check.sh --help`
for the installation defaults and explicit overrides. Set `POSTGRES_USER` and `POSTGRES_DB` in the shell
or pass the corresponding flags for a customized database. For a Compose-managed API, the backup uses
the project name, working directory, ordered Compose files and any explicit environment files recorded
on its container. Supply the same interpolation variables used at startup. A configuration hash mismatch
on an existing service stops the backup before publication. For containers started outside Compose,
use `--compose-file` to identify the deployment configuration.

A bundled identity deployment must include its configuration and database in the same generation.
Capture stops if the deployed services or installed configuration indicate a bundled deployment and
the generated state is incomplete. Restore verification also checks that the identity attachment
matches the captured deployment.

`restore-check.sh` verifies checksums and
the structure of any API and Git tar files. It restores to a new temporary database and records its
verdict under the generation's `reports` directory. Verify file contents, Git revisions, permissions,
and service startup in the recovery environment.

The manifest's `release` is the version of these tools. `installedRelease.schemaVersion` is the latest
migration recorded in the backed-up database, and `database.sizeBytes` is its size at capture.

## Move PostgreSQL to the Ubuntu 24.04 image

The 0.9.0 PostgreSQL image is based on Ubuntu 24.04. Its C library sorts text differently from the
Debian Bookworm image of earlier releases, so text indexes built by the old image cannot be reused. The
new image refuses to start on a data directory that it did not initialize. Move the database with a
logical restore into new volumes and keep the old volumes unchanged for rollback.

1. With every writer stopped, capture a new generation using `backup.sh --writer-fence-check
   "$FENCE_CHECK" --compose-file "$OLD_COMPOSE" --db-container "$OLD_DB"` and the installation's other
   backup options. Set `FENCE_CHECK` to the absolute path of your checker. For a Free minimum
   installation with no external writers, use the [single-host fence](#fence-a-free-minimum-installation-on-one-host).
   Keep the same fence active throughout capture, shutdown, and the transition. The checker must also work while
   the source database is stopped. It must fail while the fence is open and issue a new generation
   ID every time the fence is renewed after writes could have been accepted. Replace any generation
   captured without this fence or before its latest activation with a new backup.
2. Stop the old PostgreSQL container with `docker stop "$OLD_DB"`. Keep the container and volumes
   until the transition check completes. The new Compose service uses the same service and container
   name as the old one, so bringing it up at this point would remove the source container.
3. Set `NEW_COMPOSE` to the absolute path to the 0.9.0 Compose file. Use the deployment's Compose
   project name in `PROJECT` and a distinct standalone name in `NEW_DB`. The example below assumes
   the two default Ubuntu volumes. When using overrides, use the volume names and mounts from the
   resolved Compose configuration and keep the overrides for handoff. Set `TARGET_DB_ENV` to a
   private Docker env file with `POSTGRES_USER`, `POSTGRES_PASSWORD` and `POSTGRES_DB` for the new
   primary. Ensure the Ubuntu volumes are new before starting. For default local Compose volumes:

   ```sh
   new_compose() { docker compose -p "$PROJECT" -f "$NEW_COMPOSE" "$@"; }
   new_compose build sddp-db
   IMAGE=sddp-postgres:0.8.7-pg16-noble-sddp.1
   DATA_VOLUME="${PROJECT}_postgres_ubuntu_data"
   TABLESPACE_VOLUME="${PROJECT}_postgres_ubuntu_tablespace"
   ! docker volume inspect "$DATA_VOLUME" >/dev/null 2>&1 || exit 1
   ! docker volume inspect "$TABLESPACE_VOLUME" >/dev/null 2>&1 || exit 1
   ```

   Create the volumes and start the standalone target. This keeps the database private during restore:

   ```sh
   docker volume create --label "com.docker.compose.project=$PROJECT" \
     --label com.docker.compose.volume=postgres_ubuntu_data "$DATA_VOLUME"
   docker volume create --label "com.docker.compose.project=$PROJECT" \
     --label com.docker.compose.volume=postgres_ubuntu_tablespace "$TABLESPACE_VOLUME"
   docker run -d --name "$NEW_DB" --network none --env-file "$TARGET_DB_ENV" \
     --mount "type=volume,src=$DATA_VOLUME,dst=/var/lib/postgresql/data" \
     --mount "type=volume,src=$TABLESPACE_VOLUME,dst=/var/lib/postgresql/tablespaces" "$IMAGE"
   ```

   Recreate the roles, tablespace owners, and tablespace privileges from the saved installation
   definitions on the target cluster. Confirm that the dedicated migration role has `CREATE`
   permission on the database's default tablespace before applying schema migrations.
   The plan lists any that are missing. Keep the target isolated from application writers.
4. Print the plan, review it, then apply it with the printed confirmation value and a new state directory:

   ```sh
   transition() {
     python3 scripts/upgrade/transition-postgres.py --generation "$BACKUP" --source "$OLD_DB" \
       --target "$NEW_DB" --source-compose-file "$OLD_COMPOSE" --writer-fence-check "$FENCE_CHECK" "$@"
   }
   transition
   transition --confirm "$CONFIRMATION" --state-dir /path/to/new/state
   ```

The target needs free space for the restored database. The tool restores the dump, runs the backup
restore check, compares the collation version and checks every B-tree index with `amcheck` inside a
rolled-back transaction. After it records `awaiting-migration`, hand the restored volumes to Compose:

```sh
docker stop "$NEW_DB"
docker rm "$NEW_DB"
new_compose up -d --no-deps --no-build --pull never sddp-db
```

Compose can now replace the stopped source container. Verify that it mounted the restored Ubuntu
volumes before applying the release migration and startup checks. Preserve the old Compose file,
image, and volume mappings for rollback. Before candidate writes, stop the candidate and use the
old Compose file and recorded configuration to recreate the database service on its old volumes.
Keep writes fenced and follow the release's rollback checks before reopening traffic.

### Fence a Free minimum installation on one host

Use the supplied checker when all writes come from the local Compose deployment. Put the old
installation into maintenance mode and stop the old API, web, optional Gitea and every other
writer first. Keep host SQL clients, scheduled jobs and anyone with Docker write access from
writing through `docker exec`, shared PostgreSQL sockets or mounted data directories throughout
the window. For sites with external writers or shared writable storage, verify those fences with
a site-owned checker.

Run the following from the extracted 0.9.0 release root. Set `OLD_COMPOSE` to the absolute path
of the **0.8.1** Compose file, and use its original project name, environment and deployment
overrides. The example uses the default Free project and container name. Use Docker Compose v2
with support for the `!reset` merge tag.

```sh
OLD_COMPOSE=/path/to/0.8.1/docker-compose.yml
PROJECT=sddp-public
OLD_DB=sddp-public-db
FENCE_OVERRIDE="$PWD/scripts/upgrade/single-host-postgres-fence.yml"
FENCE_CHECK="$PWD/scripts/upgrade/check-single-host-postgres-fence.sh"

old_image_id=$(docker inspect -f '{{.Image}}' "$OLD_DB")
export SDDP_FENCE_IMAGE="sddp-postgres-fence:${old_image_id#sha256:}"
docker image tag "$old_image_id" "$SDDP_FENCE_IMAGE"

fenced_source() (
  cd "$(dirname "$OLD_COMPOSE")" || exit
  docker compose -p "$PROJECT" -f "$OLD_COMPOSE" -f "$FENCE_OVERRIDE" "$@"
)
```

If the old installation uses additional Compose files, add their `-f` flags before the fence
override. Record the old volume mounts with `docker inspect -f '{{json .Mounts}}' "$OLD_DB"`.
Then recreate **only the old database service**, before taking the backup:

```sh
fenced_source up -d --no-deps --force-recreate --no-build --pull never sddp-db
docker inspect -f '{{json .Mounts}}' "$OLD_DB"
"$FENCE_CHECK" "$OLD_COMPOSE" "$OLD_DB" sddp
```

Compare the mounts with the recorded ones and wait for the old DB to accept connections through
`docker exec "$OLD_DB" pg_isready` before capturing the backup. Use your configured database
name in place of `sddp`. The override reuses the old image and volumes, removes the Compose
networks and published ports, and disables automatic restarts. The backup still reaches PostgreSQL
from inside the container. Use the same `FENCE_CHECK` for backup and transition. After capture,
stop the source as directed above and preserve it until the transition completes.

The checker prints an ID tied to the database container and its current start time. Stopping it
for the transition preserves that ID. If you open the fence again, stop all writers, recreate
the fenced source with the override, and capture a new backup. Repeat this even if a writer
briefly returned or you are unsure whether it wrote. Restarting or replacing the database also
invalidates the previous generation. For rollback, use the saved old Compose configuration with
the fence override omitted and keep writers fenced until the rollback checks pass.

## Recover on a separate host

On the recovery host, use the `sddp-cli` package for the edition of the recovery installation.
Run `sddp-cli backup restore` with the installation directory and host tools for the backup's release.
Prepare a fresh PostgreSQL primary containing
only the PostgreSQL system databases. Prepare the required roles, extensions and tablespaces
for the dump. Keep application traffic, writers and outbound workers fenced. Use an approved
read-only fence checker that takes the Docker container ID, PostgreSQL role and database name
and prints the same fence generation throughout the restore.

Create a private target file with the database container and new absolute directories for
the restored mounts. For a backup with Gitea, include both `giteaData` and `giteaConfig`.
Their parent directories must already exist. Example for an installation with Gitea:

```json
{
  "dbContainer": "recovery-postgres",
  "postgresUser": "postgres",
  "directories": {
    "apiData": "/srv/sddp-recovery/api-data",
    "giteaData": "/srv/sddp-recovery/gitea-data",
    "giteaConfig": "/srv/sddp-recovery/gitea-config"
  },
  "writerFenceCheck": "/srv/ops/check-recovery-fence"
}
```

Print the plan from a receipt or pass `--generation /path/to/completed-generation` for a local
backup. Configure the storage credentials in the host environment. For remote recovery,
the command retrieves the encrypted generation in a private temporary directory on each
invocation. Local apply also stages a private copy before restoring. Allow space for that
copy, the restored files and the fresh database.

```sh
sddp-cli backup restore --installation /opt/sddp --target recovery.json --receipt receipt.json
```

Review the edition, release, generation, checkpoint and destinations. Set the independently
retained privacy inputs and site revocation command described below. Repeat the same command
with the printed `--confirm <sha256>` and a new absolute `--state-dir`. The command stores
`restore.json` and the database check report there. A successful apply reaches
`awaiting-reopen`. Mount the restored directories, perform the service checks below and
approve reopening separately. After failure or interruption, keep the target fenced and
inspect the recorded state before deciding how to continue.

For a replicated installation, start the fresh primary with `POSTGRES_DB=postgres` during
recovery preparation. Keep the application connection configured for the database named in
the plan. After `awaiting-reopen`, mount the same restored API data on each API and place
the restored Git configuration at the plan's `mountAt` path. Seed a fresh standby from the
restored primary, confirm synchronous replication and Redis Sentinel quorum, then start the
API replicas and entrypoints while public traffic remains fenced.

### Manual recovery procedure

Use this procedure for generations captured before edition and release metadata were recorded.

1. Provision a private recovery host with the matching edition, release and trusted images. Restore the
   PostgreSQL roles, extensions and tablespace definitions required by the source installation. Keep
   the app and all outbound workers stopped and leave public traffic fenced.
2. Configure restic using the storage endpoint and separately held recovery credentials. If preparing
   a backup for storage, record the receipt outside the backup directory and retain it separately from
   the source host. Use the receipt to recover into a new, private destination.

   ```sh
   python3 scripts/upgrade/offsite-backup.py send "$COMPLETED_GENERATION" > "$RECEIPT"
   python3 scripts/upgrade/offsite-backup.py recover "$RECEIPT" "$RECOVERY_DIR"
   ```

3. Verify the recovered generation under `$RECOVERY_DIR/generation` and restore the dump into the new
   PostgreSQL cluster. Restore the matching API and Gitea file archives into new volumes with the
   expected ownership and mount paths.
   The generation manifest records the expected database name, images and included file sources.
4. Reapply independent privacy and revocation records before reopening. Set `ROLLBACK_EDITION` to the
   restored edition (`free` or `ai` for Pro). Set `PRIVACY_JOURNAL` and `PRIVACY_VAULT` to the latest matching
   copies and `RESTORED_PRODUCT_SERVICE` to a libpq service for the new database. Set `ROLLBACK_SECURITY_REPLAY`
   to a reviewed absolute path to the site revocation executable. Invalidate pre-recovery access tokens
   and refresh sessions as part of the recovery. The replay command checks the target database identity
   and requires successful privacy replay before it runs the site executable.

   ```sh
   bash scripts/upgrade/replay-rollback-protections.sh "$DB_CONTAINER" "$DB_USER" "$DB_NAME"
   ```

5. Keep traffic fenced if checksum, replay or revocation checks fail. After the checks pass, start the
   services and verify readiness, fresh login, access denial for revoked members, representative
   reads and writes, and the expected Git revisions before reopening.

`prepare-rollback.py --help` prepares a reviewable Compose plan for a same-host rollback with the
original deployment directory and immutable images available.
`preserve-api-data.sh` copies files from a stopped API container to a new volume and retains a host copy.
