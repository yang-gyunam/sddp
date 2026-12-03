#!/bin/sh
# Installed as /usr/local/bin/postgres, ahead of the server binary on PATH, so the official
# entrypoint and the high-availability script both pass through it. A data directory created by
# another C library sorts text differently, and its indexes would silently disagree with this
# server. Such a directory must be restored logically into a new volume instead of being opened.
set -eu
server=/usr/lib/postgresql/16/bin/postgres
case "${1:-}" in
  --version|-V|--help|-\?|--describe-config) exec "$server" "$@" ;;
esac
# Ask PostgreSQL to resolve -D, its configuration file and data_directory exactly
# as it will for startup. The entrypoint also calls this wrapper with -C before
# starting its temporary server, so reject a conflicting path there as well.
data="$("$server" "$@" -C data_directory)"
configured="${PGDATA:-/var/lib/postgresql/data}"
if [ "$(readlink -f -- "$data")" != "$(readlink -f -- "$configured")" ]; then
  echo "SDDP: PostgreSQL data_directory must match PGDATA ($configured); refusing $data." >&2
  exit 78
fi
expected="$(cat /usr/share/sddp/postgres-base)"
if [ -f "$data/PG_VERSION" ] && [ "$(cat "$data/sddp-postgres-base" 2>/dev/null || true)" != "$expected" ]; then
  echo "SDDP: $data was not initialized by the $expected PostgreSQL image. Its text indexes depend on a different C library." >&2
  echo "SDDP: Keep this volume unchanged, start this image on a new volume and restore a logical backup into it (see the 0.9.0 upgrade guide)." >&2
  exit 78
fi
exec "$server" "$@"
