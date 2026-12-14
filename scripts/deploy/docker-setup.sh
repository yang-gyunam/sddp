#!/bin/sh
set -eu

usage() {
    cat <<'USAGE'
Usage: sh scripts/deploy/docker-setup.sh [--seed-test] [--admin-password-stdin]

This helper prepares an empty application database and starts the web and API.
For a new deployment, start in the release directory with sddp-cli install --help.
  --seed-test              Load local examples if this distribution includes scripts/db/provision-test.sql.
  --admin-password-stdin   Read the initial administrator password from redirected input.
  -h, --help               Show this help before contacting Docker.
USAGE
}

seed_test=false
read_admin_password=false
for option in "$@"; do
    case "$option" in
        -h|--help) usage; exit 0 ;;
        --seed-test) seed_test=true ;;
        --admin-password-stdin) read_admin_password=true ;;
        *)
            usage >&2
            exit 2
            ;;
    esac
done
if "$seed_test" && [ ! -r scripts/db/provision-test.sql ]; then
    echo 'This distribution does not include scripts/db/provision-test.sql. Run the installation without --seed-test.' >&2
    exit 2
fi
if "$read_admin_password" && [ -t 0 ]; then
    echo 'Supply the administrator password with redirected standard input.' >&2
    exit 2
fi

echo 'Building the API and web images and preparing the first administrator...'
docker compose build sddp-api sddp-front </dev/null
# Use the exact API environment. Exec output stays out of the container log stream.
preparer=$(docker compose run --rm --detach --no-deps --entrypoint sleep sddp-api infinity)
cleanup_preparer() {
    docker rm -f "$preparer" >/dev/null
}
trap cleanup_preparer EXIT
set -- --prepare-initial-admin-password
if "$seed_test"; then
    set -- "$@" --seed-test
fi
if "$read_admin_password"; then
    initial_admin_hash=$(docker exec -i "$preparer" dotnet Sddp.Api.dll "$@" --admin-password-stdin)
else
    initial_admin_hash=$(docker exec "$preparer" dotnet Sddp.Api.dll "$@" </dev/null)
fi
cleanup_preparer
trap - EXIT
if [ -n "$initial_admin_hash" ] && { [ "${#initial_admin_hash}" -ne 60 ] ||
    ! printf '%s\n' "$initial_admin_hash" | LC_ALL=C grep -Eq '^\$2a\$12\$[./A-Za-z0-9]{53}$'; }; then
    echo 'Could not prepare the initial administrator password hash.' >&2
    exit 1
fi
echo 'Starting PostgreSQL and Redis...'
docker compose up -d --wait sddp-db sddp-redis

docker compose exec -T --user root sddp-db sh -ec '
    if [ ! -d "$SDDP_STORAGE_TABLESPACE_PATH" ]; then
        install -d -o postgres -g postgres "$SDDP_STORAGE_TABLESPACE_PATH"
    fi
'

echo 'Preparing the empty application database...'
if "$seed_test"; then
    echo 'Local evaluation data was requested. Setup will also load example users and projects.'
fi
{
    if [ -n "$initial_admin_hash" ]; then
        printf "\\\\set sddp_initial_admin_hash '%s'\n" "$initial_admin_hash"
    fi
    cat <<'SQL'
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
            USING HINT = 'For an initialized installation, use docker compose up -d --wait sddp-db sddp-redis sddp-api sddp-front.';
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
} | docker compose exec -T sddp-db sh -ec '
    exec psql -X -U "$POSTGRES_USER" -d "$POSTGRES_DB" \
        -v ON_ERROR_STOP=1 -v "storage_tablespace_name=$SDDP_STORAGE_TABLESPACE_NAME" \
        -v "storage_tablespace_path=$SDDP_STORAGE_TABLESPACE_PATH" \
        -v "storage_quota_gb=$SDDP_STORAGE_QUOTA_GB" -v "seed_test=$1" -f -
' sh "$seed_test"

echo 'Starting the API and web services and checking readiness through the web proxy...'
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
echo 'SDDP is ready. Open the configured web address to sign in.'
if "$seed_test"; then
    echo 'The default local evaluation address is http://localhost:9010.'
    echo 'To explore the examples, sign in as minjun.park with password Test@123!'
fi
