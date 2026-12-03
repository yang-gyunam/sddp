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
