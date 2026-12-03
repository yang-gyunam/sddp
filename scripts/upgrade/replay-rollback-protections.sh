#!/usr/bin/env bash
# Run after restoring the database, while all application writers remain stopped.
set -euo pipefail
container="${1:?restored DB container}"
db_user="${2:?maintenance role}"
database="${3:?restored database}"
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"

edition="${ROLLBACK_EDITION:?restored edition (free or ai)}"
if [[ -f "$root/ai-deployment.json" && "$edition" != ai ]]; then
  echo 'The restored edition must match this recovery distribution.' >&2
  exit 1
fi
args=()
case "$edition" in
  free) tool="$root/scripts/privacy/lifecycle.py" ;;
  ai) tool="$root/scripts/privacy/lifecycle_pro.py"
      if [[ -n "${RESTORED_REPORTER_SERVICE:-}" ]]; then args+=(--reporter-service "$RESTORED_REPORTER_SERVICE"); fi ;;
  *) echo 'Unknown rollback edition.' >&2; exit 1 ;;
esac
[[ -f "$tool" ]] || { echo 'Install the recovery tools for the restored edition.' >&2; exit 1; }
: "${PRIVACY_JOURNAL:?latest independent journal}" "${PRIVACY_VAULT:?matching vault}"
: "${RESTORED_PRODUCT_SERVICE:?reviewed libpq service}" "${ROLLBACK_SECURITY_REPLAY:?site revocation command}"
[[ -s "$PRIVACY_JOURNAL/lifecycle.sqlite" && -s "$PRIVACY_VAULT/.sddp-vault-id" ]] || {
  echo 'Missing privacy journal or vault identity.' >&2
  exit 1
}
[[ "$ROLLBACK_SECURITY_REPLAY" == /* && -f "$ROLLBACK_SECURITY_REPLAY" && -x "$ROLLBACK_SECURITY_REPLAY" ]] || {
  echo 'Expected an absolute executable path for revocation reconciliation.' >&2
  exit 1
}
# Check that the operator's service reaches this running postmaster and database.
identity='SELECT oid, current_database(), extract(epoch FROM pg_postmaster_start_time()) FROM pg_database WHERE datname=current_database()'
expected="$(docker exec "$container" psql -XAt -v ON_ERROR_STOP=1 -U "$db_user" -d "$database" -c "$identity")"
actual="$(PGSERVICE="$RESTORED_PRODUCT_SERVICE" PGCONNECT_TIMEOUT=5 psql -XAt -v ON_ERROR_STOP=1 -c "$identity")"
[[ -n "$expected" && "$actual" == "$expected" ]] || { echo 'Privacy replay database mismatch.' >&2; exit 1; }
python3 "$tool" --journal "$PRIVACY_JOURNAL" --vault "$PRIVACY_VAULT" \
  --product-service "$RESTORED_PRODUCT_SERVICE" ${args[@]+"${args[@]}"} restore-replay |
  python3 -c 'import json, sys; sys.exit(0 if json.load(sys.stdin).get("sharingRequiresFreshConsent") is True else 1)'
"$ROLLBACK_SECURITY_REPLAY" "$container" "$db_user" "$database"
