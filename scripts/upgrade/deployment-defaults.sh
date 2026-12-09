# shellcheck shell=bash
# Read the base project and the checked-in PostgreSQL fallbacks without evaluating dotenv.
backup_base_compose="$ROOT_DIR/docker-compose.yml"
backup_default_stack="$(awk '/^name: [A-Za-z0-9_-]+$/ { print $2; exit }' "$backup_base_compose")"
if [[ -z "$backup_default_stack" ]]; then
  echo 'ERROR: expected a base project name in the installation Compose file.' >&2
  exit 1
fi
read_backup_database_default() {
  sed -nE 's/^[[:space:]]+'"$1"': (\$\{'"$1"':-)?([A-Za-z_][A-Za-z0-9_]*)(\})?[[:space:]]*$/\2/p' \
    "$backup_base_compose" | sed -n '1p'
}
backup_default_user="$(read_backup_database_default POSTGRES_USER)"
backup_default_database="$(read_backup_database_default POSTGRES_DB)"
backup_default_user="${backup_default_user:-sddp}"
backup_default_database="${backup_default_database:-sddp}"

verify_backup_compose_hashes() {
  local project="$1" hashes="$2" ids id
  local containers=()
  ids="$(docker ps -aq --no-trunc --filter "label=com.docker.compose.project=$project")" || return 1
  while IFS= read -r id; do
    if [[ -n "$id" ]]; then containers+=("$id"); fi
  done <<< "$ids"
  if (( ${#containers[@]} == 0 )); then
    echo 'ERROR: could not find the recorded Compose project.' >&2
    return 1
  fi
  docker inspect --format '{{json .Config.Labels}}' "${containers[@]}" | python3 -c '
import json
import sys

expected = dict(line.split() for line in sys.argv[1].splitlines())
for line in sys.stdin:
    labels = json.loads(line) or {}
    actual = labels.get("com.docker.compose.config-hash")
    if not actual or labels.get("com.docker.compose.oneoff", "").lower() == "true":
        continue
    service = labels.get("com.docker.compose.service")
    if expected.get(service) != actual:
        sys.exit(f"ERROR: Compose configuration does not match the deployed service {service!r}. Use the installation files and interpolation environment.")
' "$hashes"
}

verify_backup_tar() {
  python3 - "$1" <<'PY'
import sys
import tarfile

path = sys.argv[1]
try:
    with open(path, 'rb') as stream, tarfile.open(fileobj=stream, mode='r:') as archive:
        for member in archive:
            pass
        # A copy can end at a member boundary without tarfile reporting a truncated archive.
        stream.seek(archive.offset)
        if stream.read(1024) != bytes(1024):
            raise ValueError('missing tar end-of-archive blocks')
except (OSError, ValueError, tarfile.TarError) as error:
    sys.exit(f'ERROR: invalid backup tar {path}: {error}')
PY
}
