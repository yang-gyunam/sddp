#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
source "$ROOT_DIR/scripts/upgrade/deployment-defaults.sh"

BACKUP_ROOT="${BACKUP_ROOT:-$ROOT_DIR/backups}"
BACKUP_DIR="${BACKUP_DIR:-}"
DB_CONTAINER="${DB_CONTAINER:-$backup_default_stack-db}"
POSTGRES_USER="${POSTGRES_USER:-$backup_default_user}"
POSTGRES_DB="${POSTGRES_DB:-$backup_default_database}"
TEMP_DB="${TEMP_DB:-sddp_restore_check_$(date -u +%Y%m%d%H%M%S)_${RANDOM}}"
REPORT_FILE="${REPORT_FILE:-}"
check_restored=false

usage() {
  cat <<EOF
Usage: scripts/upgrade/restore-check.sh [options]

Options:
  --backup-root <dir>      Root backup directory (default: ./backups)
  --backup-dir <dir>       Backup directory to verify (default: latest completed backup, or newest for legacy roots)
  --db-container <name>    DB container name (default: $backup_default_stack-db)
  --postgres-user <name>   Postgres user (default: $backup_default_user)
  --postgres-db <name>     Postgres database name (default: $backup_default_database)
  --temp-db <name>         New database name starting with sddp_restore_check_ (must not exist)
  --report-file <path>     Output report path (default: <backup>/reports/restore-check-report.json)
  --check-restored         Check required tables in the already restored database without writing to it
  -h, --help               Show this help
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
    --db-container)
      DB_CONTAINER="$2"
      shift 2
      ;;
    --postgres-user)
      POSTGRES_USER="$2"
      shift 2
      ;;
    --postgres-db)
      POSTGRES_DB="$2"
      shift 2
      ;;
    --temp-db)
      TEMP_DB="$2"
      shift 2
      ;;
    --report-file)
      REPORT_FILE="$2"
      shift 2
      ;;
    --check-restored)
      check_restored=true
      shift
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

# Validate before any Docker/SQL calls or cleanup trap can affect a database.
if [[ ! "$TEMP_DB" =~ ^sddp_restore_check_[a-zA-Z0-9_]+$ ]] \
  || [[ ${#TEMP_DB} -gt 63 ]] || [[ "$TEMP_DB" == "$POSTGRES_DB" ]]; then
  echo 'ERROR: use a new sddp_restore_check_ database name, distinct from the source, at most 63 characters.' >&2
  exit 2
fi
if [[ ! "$POSTGRES_USER" =~ ^[a-zA-Z_][a-zA-Z0-9_]*$ ]] \
  || [[ ! "$POSTGRES_DB" =~ ^[a-zA-Z_][a-zA-Z0-9_]*$ ]]; then
  echo 'ERROR: unsafe database/user identifier.' >&2
  exit 2
fi

if [[ -z "$BACKUP_DIR" ]]; then
  if [[ -L "$BACKUP_ROOT/latest" ]]; then
    BACKUP_DIR="$(cd "$BACKUP_ROOT/latest" && pwd -P)" || { echo 'ERROR: latest backup link is broken.' >&2; exit 1; }
  else
    BACKUP_DIR="$(python3 - "$BACKUP_ROOT" <<'PYSELECT'
from pathlib import Path
import sys

root = Path(sys.argv[1])
entries = root.iterdir() if root.is_dir() else ()
candidates = (p for p in entries if not p.name.startswith('.') and (p / 'checksums.sha256').is_file())
latest = max(candidates, key=lambda p: (p.stat().st_mtime_ns, p.name), default=None)
print(latest or '')
PYSELECT
)"
  fi
fi

if [[ -z "$BACKUP_DIR" ]]; then
  echo "ERROR: backup directory not found. Run upgrade-backup first." >&2
  exit 1
fi

BACKUP_DIR="$(cd "$(dirname "$BACKUP_DIR")" && pwd)/$(basename "$BACKUP_DIR")"
DUMP_FILE="$BACKUP_DIR/db/${POSTGRES_DB}.dump"

if [[ ! -f "$DUMP_FILE" ]]; then
  echo "ERROR: dump file not found: $DUMP_FILE" >&2
  exit 1
fi

if [[ ! -f "$BACKUP_DIR/checksums.sha256" ]]; then
  echo 'ERROR: backup checksum manifest is required.' >&2
  exit 1
fi
if ! awk -v dump="./db/${POSTGRES_DB}.dump" '$2 == dump { found = 1 } END { exit !found }' "$BACKUP_DIR/checksums.sha256"; then
  echo 'ERROR: checksum manifest does not cover the selected dump.' >&2
  exit 1
fi
if command -v sha256sum >/dev/null 2>&1; then
  (cd "$BACKUP_DIR" && sha256sum --check --strict checksums.sha256) >/dev/null
elif command -v shasum >/dev/null 2>&1; then
  (cd "$BACKUP_DIR" && shasum -a 256 --check checksums.sha256) >/dev/null
else
  echo 'ERROR: sha256sum or shasum is required.' >&2
  exit 1
fi
for archive in api-data gitea-data gitea-config; do
  path="$BACKUP_DIR/files/$archive.tar"
  if [[ -f "$path" ]]; then verify_backup_tar "$path"; fi
done

has_attachment=no
if [[ -f "$BACKUP_DIR/backup-manifest.json" ]]; then
  has_attachment="$(python3 - "$BACKUP_DIR/backup-manifest.json" <<'PYATTACHMENT'
import json, sys
with open(sys.argv[1]) as manifest:
    print('yes' if json.load(manifest).get('deploymentAttachment') else 'no')
PYATTACHMENT
)"
  deployment_recovery="$ROOT_DIR/scripts/upgrade/deployment-recovery.py"
  if [[ ! -f "$deployment_recovery" ]]; then
    deployment_recovery="$ROOT_DIR/scripts/upgrade/deployment-recovery.pro.py"
  fi
  if [[ -f "$deployment_recovery" ]]; then
    python3 "$deployment_recovery" verify-metadata "$BACKUP_DIR"
  elif [[ "$has_attachment" == yes ]]; then
    echo 'ERROR: use the recovery tools for the recorded deployment attachment.' >&2
    exit 1
  fi
fi

if [[ -z "$REPORT_FILE" ]]; then
  REPORT_FILE="$BACKUP_DIR/reports/restore-check-report.json"
fi
mkdir -p "$(dirname "$REPORT_FILE")"

if [[ "$(docker container inspect --format '{{.State.Running}}' "$DB_CONTAINER")" != true ]]; then
  echo "ERROR: DB container '$DB_CONTAINER' is not running." >&2
  exit 1
fi

started_at="$(date -u +"%Y-%m-%dT%H:%M:%SZ")"
failure_messages=()
table_checks_json=""
temp_db_created=0

cleanup() {
  [[ "$temp_db_created" == 1 ]] || return 0
  docker exec "$DB_CONTAINER" psql -U "$POSTGRES_USER" -d postgres -v ON_ERROR_STOP=1 \
    -c "DROP DATABASE IF EXISTS \"$TEMP_DB\";" >/dev/null || {
      echo "ERROR: could not remove this run's temporary database: $TEMP_DB" >&2
      exit 1
    }
}
trap cleanup EXIT

echo "[upgrade-restore-check] using backup: $BACKUP_DIR"
if [[ "$check_restored" == true ]]; then
  check_db="$POSTGRES_DB"
else
  check_db="$TEMP_DB"
  echo "[upgrade-restore-check] creating temp db: $TEMP_DB"
  docker exec "$DB_CONTAINER" psql -U "$POSTGRES_USER" -d postgres -v ON_ERROR_STOP=1 \
    -c "CREATE DATABASE \"$TEMP_DB\" OWNER \"$POSTGRES_USER\";" >/dev/null
  temp_db_created=1
  echo "[upgrade-restore-check] restoring dump"
  if ! docker exec -i "$DB_CONTAINER" pg_restore -U "$POSTGRES_USER" -d "$TEMP_DB" --no-owner --no-privileges --exit-on-error < "$DUMP_FILE"; then
    failure_messages+=("pg_restore failed")
  fi
fi

required_tables=(users roles permissions system_configs projects specs requirements conversations)
required_nonempty=(users roles permissions system_configs)

for table in "${required_tables[@]}"; do
  row_count="null"
  exists_json="false"
  if ! exists="$(docker exec "$DB_CONTAINER" psql -X -U "$POSTGRES_USER" -d "$check_db" -v ON_ERROR_STOP=1 -Atc \
    "SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = '$table');")"; then
    failure_messages+=("required table existence query failed: $table")
  elif [[ "$exists" == "t" ]]; then
    exists_json="true"
    if ! count="$(docker exec "$DB_CONTAINER" psql -X -U "$POSTGRES_USER" -d "$check_db" -v ON_ERROR_STOP=1 -Atc \
      "SELECT COUNT(*) FROM public.\"$table\";")"; then
      failure_messages+=("required table row count query failed: $table")
    elif [[ "$count" =~ ^(0|[1-9][0-9]*)$ ]]; then
      row_count="$count"
    else
      failure_messages+=("required table row count is invalid: $table")
    fi
  elif [[ "$exists" == "f" ]]; then
    failure_messages+=("required table missing: $table")
  else
    failure_messages+=("required table existence result is invalid: $table")
  fi

  if [[ "$row_count" == "0" ]]; then
    for nonempty_table in "${required_nonempty[@]}"; do
      if [[ "$table" == "$nonempty_table" ]]; then
        failure_messages+=("required table is empty: $table")
      fi
    done
  fi

  table_checks_json+="{\"table\":\"$table\",\"exists\":$exists_json,\"rowCount\":$row_count},"
done

table_checks_json="[${table_checks_json%,}]"

if [[ "$check_restored" == false && "$has_attachment" == yes ]]; then
  if ! python3 "$deployment_recovery" verify "$BACKUP_DIR" "$DB_CONTAINER" "$POSTGRES_USER" "$check_db"; then
    failure_messages+=("deployment attachment restore verification failed")
  fi
fi

if [[ -z "${failure_messages[*]-}" ]]; then
  overall="PASS"
  failures_json="[]"
else
  overall="FAIL"
  failures_json="$(printf '%s\n' "${failure_messages[@]}" \
    | sed 's/"/\\"/g' \
    | sed 's/^/"/;s/$/"/' \
    | paste -sd, -)"
  failures_json="[${failures_json}]"
fi

finished_at="$(date -u +"%Y-%m-%dT%H:%M:%SZ")"

cat > "$REPORT_FILE" <<EOF
{
  "overall": "$overall",
  "startedAt": "$started_at",
  "finishedAt": "$finished_at",
  "backupDir": "$BACKUP_DIR",
  "dumpFile": "$DUMP_FILE",
  "database": {
    "container": "$DB_CONTAINER",
    "tempDb": "$([[ "$check_restored" == true ]] || printf '%s' "$TEMP_DB")",
    "checkedDb": "$check_db"
  },
  "checks": $table_checks_json,
  "failures": $failures_json
}
EOF

echo "[upgrade-restore-check] completed: $overall"
echo "  report: $REPORT_FILE"

if [[ "$overall" == "FAIL" ]]; then
  exit 1
fi
