#!/bin/sh
set -eu

seed_test=false
if [ "$#" -ne 0 ]; then
    if [ "$#" -ne 1 ] || [ "$1" != --seed-test ]; then
        echo 'Usage: sh scripts/deploy/docker-setup.sh [--seed-test]' >&2
        exit 2
    fi
    seed_test=true
fi

docker compose up -d --wait sddp-db sddp-redis
docker compose build sddp-api sddp-front

docker compose exec -T --user root sddp-db sh -ec '
    if [ ! -d "$SDDP_STORAGE_TABLESPACE_PATH" ]; then
        install -d -o postgres -g postgres "$SDDP_STORAGE_TABLESPACE_PATH"
    fi
'

echo 'Preparing the evaluation database...'
docker compose exec -T sddp-db sh -ec '
    exec psql -X -U "$POSTGRES_USER" -d "$POSTGRES_DB" \
        -v ON_ERROR_STOP=1 -v "storage_tablespace_name=$SDDP_STORAGE_TABLESPACE_NAME" \
        -v "storage_tablespace_path=$SDDP_STORAGE_TABLESPACE_PATH" \
        -v "storage_quota_gb=$SDDP_STORAGE_QUOTA_GB" -v "seed_test=$1" -f -
' sh "$seed_test" <<'SQL'
DO $setup$
BEGIN
    IF NOT pg_try_advisory_lock(hashtext('sddp_schema_migrate')) THEN
        RAISE EXCEPTION 'Another database setup or migration is running.';
    END IF;
    IF current_database() IN ('postgres', 'template0', 'template1') OR EXISTS (
        SELECT FROM pg_namespace n
        WHERE n.nspname NOT IN ('public', 'information_schema') AND n.nspname !~ '^pg_'
    ) OR EXISTS (
        SELECT FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p', 'f', 'v', 'm', 'S')
    ) THEN
        RAISE EXCEPTION 'Docker setup requires an empty application database.'
            USING HINT = 'For an initialized evaluation installation, use docker compose up -d --wait sddp-db sddp-redis sddp-api sddp-front.';
    END IF;
END
$setup$;
\ir /scripts/db/provision-base.sql
\if :seed_test
BEGIN;
\ir /scripts/db/provision-test.sql
COMMIT;
\endif
SQL

docker compose up -d --no-build --wait sddp-api sddp-front
docker compose exec -T sddp-front sh -ec '
    remaining=30
    until wget -q -O /dev/null http://127.0.0.1:8080/readyz; do
        remaining=$((remaining - 1))
        if [ "$remaining" -eq 0 ]; then
            echo "The web proxy did not reach a ready API. Check docker compose logs sddp-api sddp-front." >&2
            exit 1
        fi
        sleep 1
    done
'
echo 'SDDP is ready at http://localhost:9010 (default web port).'
