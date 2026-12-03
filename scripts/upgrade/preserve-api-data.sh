#!/usr/bin/env bash
# Import files from a stopped API container into a new named volume.
set -euo pipefail
umask 077
if [[ $# != 3 ]]; then
  echo 'Usage: preserve-api-data.sh <stopped-api-container> <new-volume> <new-backup-directory>' >&2
  exit 2
fi
source_container="$1"
target_volume="$2"
backup_dir="$3"
[[ "$source_container" =~ ^[a-zA-Z0-9][a-zA-Z0-9_.-]*$ ]] || { echo 'Invalid container name' >&2; exit 2; }
[[ "$target_volume" =~ ^[a-zA-Z0-9][a-zA-Z0-9_.-]*$ ]] || { echo 'Invalid volume name' >&2; exit 2; }
[[ ! -e "$backup_dir" && ! -L "$backup_dir" ]] || { echo 'Backup path already exists' >&2; exit 1; }
state="$(docker inspect --format '{{.State.Status}}' "$source_container")"
[[ "$state" == exited || "$state" == created ]] || { echo 'Source container must be stopped' >&2; exit 1; }
if docker volume inspect "$target_volume" >/dev/null 2>&1; then
  echo 'Target volume already exists; refusing overwrite' >&2; exit 1
fi
source_image="$(docker inspect --format '{{.Image}}' "$source_container")"
mkdir "$backup_dir"
mkdir "$backup_dir/data"
docker cp "$source_container:/app/data/." "$backup_dir/data/"
# Keep the original container and host snapshot even if the import fails.
docker volume create "$target_volume" >/dev/null
helper=""
cleanup() { if [[ -n "$helper" ]]; then docker rm -f "$helper" >/dev/null; fi; }
trap cleanup EXIT
helper="$(docker create --user root --entrypoint /bin/sh --mount "type=volume,source=$target_volume,target=/app/data" "$source_image" -c 'chown -R appuser /app/data')"
docker cp "$backup_dir/data/." "$helper:/app/data/"
docker start -a "$helper"
printf 'Copied %s:/app/data to volume %s; snapshot retained at %s\n' "$source_container" "$target_volume" "$backup_dir"
echo 'Verify file hashes, Git HEAD and the matching database snapshot before removing the old container.'
