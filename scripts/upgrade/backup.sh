#!/usr/bin/env bash
set -euo pipefail
umask 077

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
source "$ROOT_DIR/scripts/upgrade/deployment-defaults.sh"

BACKUP_ROOT="${BACKUP_ROOT:-$ROOT_DIR/backups}"
BACKUP_DIR="${BACKUP_DIR:-}"
TIMESTAMP="${TIMESTAMP:-$(date -u +%Y%m%dT%H%M%SZ)}"

DB_CONTAINER="${DB_CONTAINER:-$backup_default_stack-db}"
API_CONTAINER="${API_CONTAINER:-$backup_default_stack-api}"
FRONT_CONTAINER="${FRONT_CONTAINER:-$backup_default_stack-front}"

gitea_override="${GITEA_CONTAINER:-}"
GITEA_CONFIG_PATH="${GITEA_CONFIG_PATH:-/data/gitea/conf}"
COMPOSE_FILE="${COMPOSE_FILE:-$ROOT_DIR/docker-compose.yml}"

POSTGRES_USER="${POSTGRES_USER:-$backup_default_user}"
POSTGRES_DB="${POSTGRES_DB:-$backup_default_database}"

additional_writers=()
if [[ "${BACKUP_WRITER_CONTAINERS:-}" == *$'\n'* ]]; then
  echo 'ERROR: put writer container names on one space-separated line.' >&2; exit 2
fi
read -r -a additional_writers <<< "${BACKUP_WRITER_CONTAINERS:-}"
writer_fence_check="${BACKUP_WRITER_FENCE_CHECK:-}"

usage() {
  cat <<EOF
Usage: scripts/upgrade/backup.sh [options]

Options:
  --backup-root <dir>     Root backup directory (default: ./backups)
  --backup-dir <dir>      Explicit backup directory path
  --timestamp <value>     Backup timestamp label (UTC, default: now)
  --db-container <name>   DB container name (default: $backup_default_stack-db)
  --api-container <name>  API container name (default: $backup_default_stack-api)
  --writer-fence-check <path>  Verify an externally held write fence and print its stable generation ID
  --writer-container <n>  Additional local writer to check, repeat for workers or Git writers
  --front-container <n>   Front container name (default: $backup_default_stack-front)
  --gitea-container <n>   Optional Gitea container (default: API name with -gitea suffix)
  --gitea-config-path <p> Gitea configuration directory (default: /data/gitea/conf)
  --compose-file <path>   Base Compose file for manually created containers
  --postgres-user <name>  Postgres user (default: $backup_default_user)
  --postgres-db <name>    Postgres database (default: $backup_default_database)
  -h, --help              Show this help
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --backup-root)
      BACKUP_ROOT="$2"
      shift 2
      ;;
    --backup-dir)
      BACKUP_DIR="$2"
      shift 2
      ;;
    --timestamp)
      TIMESTAMP="$2"
      shift 2
      ;;
    --db-container)
      DB_CONTAINER="$2"
      shift 2
      ;;
    --api-container)
      API_CONTAINER="$2"
      shift 2
      ;;
    --writer-fence-check) writer_fence_check="${2:?expected fence check executable}"; shift 2 ;;
    --writer-container) additional_writers+=("${2:?expected writer container}"); shift 2 ;;
    --front-container)
      FRONT_CONTAINER="$2"
      shift 2
      ;;
    --gitea-config-path) GITEA_CONFIG_PATH="$2"; shift 2 ;;
    --gitea-container) GITEA_CONTAINER="$2"; gitea_override="$2"; shift 2 ;;
    --compose-file) COMPOSE_FILE="$2"; shift 2 ;;
    --postgres-user)
      POSTGRES_USER="$2"
      shift 2
      ;;
    --postgres-db)
      POSTGRES_DB="$2"
      shift 2
      ;;
    -h|--help)
      usage
      exit 0
      ;;
    *)
      echo "Unknown option: $1" >&2
      usage
      exit 1
      ;;
  esac
done

if [[ -z "$gitea_override" ]]; then GITEA_CONTAINER="${API_CONTAINER%-api}-gitea"; fi
labels="$(docker container inspect --format '{{index .Config.Labels "com.docker.compose.project"}}{{"\n"}}{{index .Config.Labels "com.docker.compose.project.working_dir"}}{{"\n"}}{{index .Config.Labels "com.docker.compose.project.config_files"}}{{"\n"}}{{index .Config.Labels "com.docker.compose.project.environment_file"}}{{"\n"}}.' "$API_CONTAINER")"
{
  IFS= read -r compose_project
  IFS= read -r deployment_dir
  IFS= read -r compose_files
  IFS= read -r compose_env_files
} <<< "$labels"
if [[ -n "$compose_files" || -n "$deployment_dir" ]]; then
  if [[ -z "$compose_project" || -z "$compose_files" || ! -d "$deployment_dir" ]]; then
    echo 'ERROR: the API container has incomplete Compose deployment labels.' >&2
    exit 1
  fi
  compose_command=(docker compose --project-name "$compose_project" --project-directory "$deployment_dir" --profile '*')
  if [[ -n "$compose_env_files" ]]; then
    IFS=, read -r -a env_files <<< "$compose_env_files"
    for file in "${env_files[@]}"; do compose_command+=(--env-file "$file"); done
  fi
  IFS=, read -r -a files <<< "$compose_files"
  COMPOSE_FILE="${files[0]}"
  for file in "${files[@]}"; do compose_command+=(-f "$file"); done
  compose_hashes="$("${compose_command[@]}" config --hash '*')"
  verify_backup_compose_hashes "$compose_project" "$compose_hashes"
else
  compose_project=""
  deployment_dir="$(cd "$(dirname "$COMPOSE_FILE")" && pwd)"
  COMPOSE_FILE="$deployment_dir/$(basename "$COMPOSE_FILE")"
  [[ -f "$COMPOSE_FILE" ]] || { echo 'ERROR: deployment Compose file not found.' >&2; exit 1; }
  compose_command=(docker compose -f "$COMPOSE_FILE")
fi
compose_config="$("${compose_command[@]}" config --format json)"
writer_roots=("$API_CONTAINER")
deployment_recovery="$ROOT_DIR/scripts/upgrade/deployment-recovery.py"
if [[ ! -f "$deployment_recovery" ]]; then
  deployment_recovery="$ROOT_DIR/scripts/upgrade/deployment-recovery.pro.py"
fi
attachment_writer=""
attachment_database=""
if [[ -f "$deployment_recovery" ]]; then
  attachment="$(python3 "$deployment_recovery" describe "$deployment_dir" "$API_CONTAINER" --resolved-compose <<< "$compose_config")"
  if [[ -n "$attachment" ]]; then
    read -r attachment_writer attachment_database <<< "$attachment"
    writer_roots+=("$attachment_writer")
  fi
fi
gitea_present=false
if [[ -n "$gitea_override" ]] || docker inspect "$GITEA_CONTAINER" >/dev/null 2>&1; then
  gitea_present=true
  writer_roots+=("$GITEA_CONTAINER")
fi
if (( ${#additional_writers[@]} )); then writer_roots+=("${additional_writers[@]}"); fi

# Include stopped siblings too, so a restart or replacement changes the snapshot.
writer_snapshot() {
  local root labels project service siblings writer record
  local writers=("${writer_roots[@]}")
  for root in "${writer_roots[@]}"; do
    labels="$(docker container inspect --format '{{index .Config.Labels "com.docker.compose.project"}}|{{index .Config.Labels "com.docker.compose.service"}}' "$root")" || return 1
    IFS='|' read -r project service <<< "$labels"
    if [[ -n "$project" && -n "$service" ]]; then
      siblings="$(docker ps -aq --no-trunc --filter "label=com.docker.compose.project=$project" --filter "label=com.docker.compose.service=$service")" || return 1
      while IFS= read -r writer; do
        if [[ -n "$writer" ]]; then writers+=("$writer"); fi
      done <<< "$siblings"
    fi
  done
  for writer in "${writers[@]}"; do
    record="$(docker container inspect --format '{{.State.Status}} {{.Name}} {{.Id}} {{.State.StartedAt}} {{.State.FinishedAt}}' "$writer")" || return 1
    case "$record" in
      exited\ *|created\ *) printf '%s\n' "$record" ;;
      *) echo "ERROR: stop writer before backup: $record" >&2; return 1 ;;
    esac
  done
}
read_fence_generation() {
  local generation
  [[ "$writer_fence_check" == /* && -f "$writer_fence_check" && -x "$writer_fence_check" ]] || {
    echo 'ERROR: expected absolute path to writer fence check executable.' >&2; return 1
  }
  generation="$("$writer_fence_check" "$COMPOSE_FILE" "$DB_CONTAINER" "$POSTGRES_DB" 9<&-)" || return 1
  [[ "$generation" =~ ^[a-zA-Z0-9._-]{1,128}$ ]] || { echo 'ERROR: invalid writer fence generation.' >&2; return 1; }
  printf '%s\n' "$generation"
}
fence_generation=""
if [[ -n "$writer_fence_check" ]]; then fence_generation="$(read_fence_generation)"; fi
writers_before="$(writer_snapshot | LC_ALL=C sort -u)"
checkpoint_at="$(date -u +"%Y-%m-%dT%H:%M:%SZ")"
[[ "$POSTGRES_DB" =~ ^[a-zA-Z_][a-zA-Z0-9_]*$ ]] || { echo 'Unsafe database name' >&2; exit 2; }
command -v python3 >/dev/null
if [[ -z "$BACKUP_DIR" ]]; then
  BACKUP_DIR="$BACKUP_ROOT/$TIMESTAMP"
fi

backup_parent_dir="$(dirname "$BACKUP_DIR")"
mkdir -p "$backup_parent_dir"
BACKUP_DIR="$(cd "$backup_parent_dir" && pwd)/$(basename "$BACKUP_DIR")"
backup_root_parent="$(dirname "$BACKUP_ROOT")"
mkdir -p "$backup_root_parent"
BACKUP_ROOT="$(cd "$backup_root_parent" && pwd)/$(basename "$BACKUP_ROOT")"
mkdir -p "$BACKUP_ROOT"

# flock follows this open file description until the shell and its writers exit.
# Lock the directory inode so no stale lock file has to be removed on retry.
exec 9<"$BACKUP_ROOT"
python3 - <<'PYLOCK'
import fcntl
try:
    fcntl.flock(9, fcntl.LOCK_EX | fcntl.LOCK_NB)
except BlockingIOError:
    raise SystemExit('ERROR: another backup is writing to this backup root.')
PYLOCK
if [[ -e "$BACKUP_ROOT/latest" && ! -L "$BACKUP_ROOT/latest" ]]; then
  echo 'ERROR: expected latest to be a backup symlink.' >&2; exit 1
fi

if [[ -e "$BACKUP_DIR/db" || -e "$BACKUP_DIR/files" || -e "$BACKUP_DIR/backup-manifest.json" || -e "$BACKUP_DIR/checksums.sha256" ]]; then
  echo 'ERROR: backup artifacts already exist; refusing overwrite.' >&2; exit 1
fi
mkdir -p "$BACKUP_DIR"
# Reserve the generation even when different backup roots point at the same target.
mkdir "$BACKUP_DIR/files"
mkdir -p "$BACKUP_DIR/db" "$BACKUP_DIR/docker" "$BACKUP_DIR/config" "$BACKUP_DIR/reports"

if ! docker ps --format '{{.Names}}' | grep -Fxq -- "$DB_CONTAINER"; then
  echo "ERROR: DB container '$DB_CONTAINER' is not running." >&2
  exit 1
fi

copy_if_exists() {
  local source_path="$1"
  local target_name="$2"
  if [[ -f "$source_path" ]]; then
    cp "$source_path" "$BACKUP_DIR/config/$target_name"
  fi
}

checksum_bin() {
  if command -v sha256sum >/dev/null 2>&1; then
    echo "sha256sum"
  elif command -v shasum >/dev/null 2>&1; then
    echo "shasum"
  else
    echo ""
  fi
}

archive_api_data() {
  local archive="$1" api_image api_user data_mount group groups
  local args=(--rm --pull never --network none --read-only --cap-drop ALL --volumes-from "$API_CONTAINER:ro")
  if docker cp "$API_CONTAINER:/app/data/." - > "$archive" && verify_backup_tar "$archive"; then
    return 0
  fi

  # An NFS export can squash the daemon's root access while allowing the API's runtime UID.
  data_mount="$(docker inspect -f '{{range .Mounts}}{{if eq .Destination "/app/data"}}{{.Type}}{{end}}{{end}}' "$API_CONTAINER")"
  if [[ "$data_mount" != bind && "$data_mount" != volume ]]; then
    echo 'ERROR: could not archive API data from the stopped container.' >&2
    return 1
  fi
  api_image="$(docker inspect -f '{{.Image}}' "$API_CONTAINER")"
  api_user="$(docker inspect -f '{{.Config.User}}' "$API_CONTAINER")"
  if [[ -n "$api_user" ]]; then args+=(--user "$api_user"); fi
  groups="$(docker inspect -f '{{range .HostConfig.GroupAdd}}{{println .}}{{end}}' "$API_CONTAINER")"
  while IFS= read -r group; do
    if [[ -n "$group" ]]; then args+=(--group-add "$group"); fi
  done <<< "$groups"

  echo '[upgrade-backup] retrying API data archive as the API account with read-only mounts'
  docker run "${args[@]}" --entrypoint tar "$api_image" -C /app/data -cf - . > "$archive" || return 1
  verify_backup_tar "$archive"
}

echo "[upgrade-backup] backup dir: $BACKUP_DIR"
echo "[upgrade-backup] dumping PostgreSQL database: $POSTGRES_DB"
docker exec "$DB_CONTAINER" pg_dump -U "$POSTGRES_USER" -d "$POSTGRES_DB" -F c > "$BACKUP_DIR/db/${POSTGRES_DB}.dump"
docker exec "$DB_CONTAINER" pg_dump -U "$POSTGRES_USER" -d "$POSTGRES_DB" --schema-only > "$BACKUP_DIR/db/${POSTGRES_DB}-schema.sql"
# The installed schema and database size, read from the database itself. The manifest's
# "release" is the version of these tools, which can be newer than the installation.
db_query() { docker exec "$DB_CONTAINER" psql -XAt -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB" -c "$1"; }
installed_schema_version=""
if [[ "$(db_query "SELECT to_regclass('public.schema_migrations') IS NOT NULL")" == t ]]; then
  installed_schema_version="$(db_query "SELECT COALESCE(max(version)::text, '') FROM public.schema_migrations")"
fi
database_size_bytes="$(db_query "SELECT pg_database_size(current_database())")"
deployment_attachment=""
if [[ -n "$attachment_writer" ]]; then
  deployment_attachment="$(python3 "$deployment_recovery" capture "$deployment_dir" "$BACKUP_DIR" "$API_CONTAINER" \
    "$attachment_writer" "$attachment_database")"
fi

echo "[upgrade-backup] archiving stopped service files"
archive_api_data "$BACKUP_DIR/files/api-data.tar"
if [[ "$gitea_present" == true ]]; then
  docker cp "$GITEA_CONTAINER:/data/." - > "$BACKUP_DIR/files/gitea-data.tar"
  verify_backup_tar "$BACKUP_DIR/files/gitea-data.tar"
  docker cp "$GITEA_CONTAINER:$GITEA_CONFIG_PATH/." - > "$BACKUP_DIR/files/gitea-config.tar"
  verify_backup_tar "$BACKUP_DIR/files/gitea-config.tar"
fi
if [[ -n "$writer_fence_check" ]]; then
  current_fence="$(read_fence_generation)"
  [[ "$current_fence" == "$fence_generation" ]] || { echo 'ERROR: writer fence generation changed.' >&2; exit 1; }
fi
writers_after="$(writer_snapshot | LC_ALL=C sort -u)"
[[ "$writers_before" == "$writers_after" ]] || {
  echo 'ERROR: writer set or start/stop timestamps changed during backup.' >&2
  exit 1
}

echo "[upgrade-backup] collecting docker metadata"
"${compose_command[@]}" ps --format json > "$BACKUP_DIR/docker/docker-compose-ps.jsonl"
"${compose_command[@]}" images > "$BACKUP_DIR/docker/docker-images.txt"
"${compose_command[@]}" config > "$BACKUP_DIR/docker/docker-compose-resolved.yaml"
final_compose_config="$("${compose_command[@]}" config --format json)"
if [[ "$final_compose_config" != "$compose_config" ]]; then
  echo 'ERROR: Compose configuration changed during backup.' >&2
  exit 1
fi
if [[ -n "$compose_project" ]]; then
  verify_backup_compose_hashes "$compose_project" "$compose_hashes"
fi
printf '%s\n' "$compose_config" > "$BACKUP_DIR/docker/docker-compose-resolved.json"

inspect_containers=("$DB_CONTAINER" "$API_CONTAINER")
if [[ -n "$attachment_writer" ]]; then inspect_containers+=("$attachment_writer" "$attachment_database"); fi
if [[ "$gitea_present" == true ]]; then inspect_containers+=("$GITEA_CONTAINER"); fi
if docker inspect "$FRONT_CONTAINER" >/dev/null 2>&1; then
  inspect_containers+=("$FRONT_CONTAINER")
fi
docker inspect "${inspect_containers[@]}" > "$BACKUP_DIR/docker/container-inspect.json"

echo "[upgrade-backup] collecting config files"
copy_if_exists "$deployment_dir/.env" ".env"
copy_if_exists "$deployment_dir/.env.example" ".env.example"
copy_if_exists "$deployment_dir/src/backend/Sddp.Api/appsettings.json" "appsettings.json"
copy_if_exists "$deployment_dir/src/backend/Sddp.Api/appsettings.Development.json" "appsettings.Development.json"

api_image="$(docker inspect -f '{{.Config.Image}}' "$API_CONTAINER" 2>/dev/null || echo '')"
api_image_id="$(docker inspect -f '{{.Image}}' "$API_CONTAINER" 2>/dev/null || echo '')"
front_image="$(docker inspect -f '{{.Config.Image}}' "$FRONT_CONTAINER" 2>/dev/null || echo '')"
front_image_id="$(docker inspect -f '{{.Image}}' "$FRONT_CONTAINER" 2>/dev/null || echo '')"
db_image="$(docker inspect -f '{{.Config.Image}}' "$DB_CONTAINER" 2>/dev/null || echo '')"
db_image_id="$(docker inspect -f '{{.Image}}' "$DB_CONTAINER" 2>/dev/null || echo '')"
git_commit="$(git -C "$ROOT_DIR" rev-parse --short HEAD 2>/dev/null || echo unknown)"
created_at="$(date -u +"%Y-%m-%dT%H:%M:%SZ")"

python3 - "$BACKUP_DIR/backup-manifest.json" "$created_at" "$BACKUP_DIR" "$git_commit" "$ROOT_DIR" \
  "$DB_CONTAINER" "$POSTGRES_DB" "$POSTGRES_USER" "$db_image" "$db_image_id" \
  "$api_image" "$api_image_id" "$front_image" "$front_image_id" "$gitea_present" "$GITEA_CONFIG_PATH" "$deployment_dir" "$API_CONTAINER" "$FRONT_CONTAINER" "$GITEA_CONTAINER" "$checkpoint_at" "$writers_before" "$fence_generation" "$installed_schema_version" "$database_size_bytes" "$deployment_attachment" <<'PYJSON'
import json, sys
from pathlib import Path
from xml.etree import ElementTree
(path, created, backup, commit, root, container, db, user, db_image, db_id,
 api_image, api_id, front_image, front_id, gitea, gitea_config_path, deployment_dir, api_container, front_container, gitea_container, checkpoint, writer_rows, fence_generation,
 schema_version, database_size, deployment_attachment) = sys.argv[1:]
writers = [dict(zip(('state', 'name', 'id', 'startedAt', 'finishedAt'), row.split())) for row in writer_rows.splitlines()]
files = {'apiData': 'files/api-data.tar'}
if gitea == 'true':
    files.update(giteaData='files/gitea-data.tar', giteaConfig='files/gitea-config.tar')
root = Path(root)
edition_file = root / 'sddp.config.json'
build_props = root / 'src/backend/Directory.Build.props'
edition = json.loads(edition_file.read_text())['edition'] if edition_file.is_file() else None
release = ElementTree.parse(build_props).findtext('./PropertyGroup/Version') if build_props.is_file() else None
with open(path, 'w') as output:
    manifest = dict(edition=edition, release=release, checkpointAt=checkpoint, writerFenceGeneration=fence_generation or None, checkedWriters=writers, createdAt=created, backupDir=backup, gitCommit=commit,
        deploymentDir=deployment_dir, containers=dict(api=api_container,front=front_container,gitea=gitea_container), database=dict(container=container, name=db, user=user, dumpFile=f'db/{db}.dump', schemaFile=f'db/{db}-schema.sql', sizeBytes=int(database_size)),
        installedRelease=dict(schemaVersion=int(schema_version) if schema_version else None, apiImageId=api_id or None),
        files=files, fileSources=dict(giteaConfig=gitea_config_path) if gitea == 'true' else {}, writersStopped=True,
        images=dict(db=dict(name=db_image,id=db_id),api=dict(name=api_image,id=api_id),front=dict(name=front_image,id=front_id)))
    if deployment_attachment:
        manifest['deploymentAttachment'] = json.loads(deployment_attachment)
    json.dump(manifest, output, indent=2)
PYJSON

checksum_cmd="$(checksum_bin)"
if [[ -n "$checksum_cmd" ]]; then
  echo "[upgrade-backup] generating checksums"
  (
    cd "$BACKUP_DIR"
    find ./db ./files ./docker ./config ./backup-manifest.json -type f -print0 \
      | sort -z \
      | while IFS= read -r -d '' file; do
          if [[ "$checksum_cmd" == "sha256sum" ]]; then
            sha256sum "$file"
          else
            shasum -a 256 "$file"
          fi
        done > checksums.sha256.partial
    mv checksums.sha256.partial checksums.sha256
  )
else
  echo "ERROR: checksum tool not found (sha256sum/shasum)." >&2
  exit 1
fi

python3 - "$BACKUP_ROOT" "$BACKUP_DIR" <<'PYPUBLISH'
import os
from pathlib import Path
import sys
import tempfile

root, generation = map(Path, sys.argv[1:])
with tempfile.TemporaryDirectory(prefix='.publish-', dir=root) as temporary:
    link = Path(temporary) / 'latest'
    link.symlink_to(generation)
    os.replace(link, root / 'latest')
PYPUBLISH

echo "[upgrade-backup] completed"
echo "  manifest: $BACKUP_DIR/backup-manifest.json"
echo "  dump:     $BACKUP_DIR/db/${POSTGRES_DB}.dump"
