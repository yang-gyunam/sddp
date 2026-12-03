#!/bin/sh
# Installed as /usr/local/bin/initdb. The entrypoint starts a temporary server right after
# initdb, before /docker-entrypoint-initdb.d runs, so the marker that postgres-guard.sh checks
# must exist by then. It is written only when this call created the data directory, so running
# initdb against an existing directory can never mark it. Standbys copy it with pg_basebackup.
set -eu
data="${PGDATA:-}"
previous=""
for argument in "$@"; do
  case "$previous" in -D|--pgdata) data="$argument" ;; esac
  case "$argument" in --pgdata=*) data="${argument#--pgdata=}" ;; -D?*) data="${argument#-D}" ;; esac
  previous="$argument"
done
existed=false
if [ -n "$data" ] && [ -e "$data/PG_VERSION" ]; then existed=true; fi
/usr/lib/postgresql/16/bin/initdb "$@"
if [ "$existed" = false ] && [ -n "$data" ] && [ -f "$data/PG_VERSION" ]; then
  cp /usr/share/sddp/postgres-base "$data/sddp-postgres-base"
  chmod 0600 "$data/sddp-postgres-base"
fi
