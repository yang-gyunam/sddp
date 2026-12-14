# Database Provisioning Scripts

This directory contains the tracked public database provisioning files for SDDP.

## Entry Points

For a new Free installation, use the [installation CLI](../../docs/public-guide.md#install-sddp-free).
It checks the target database before provisioning. Use `install --seed-test` for a local trial
or [supply the first administrator password](../../docs/public-guide.md#install-on-a-production-host)
for a production database. The following Make commands run individual database tasks:

```bash
make db-provision
make db-seed-test
make demo-onbrick      # DESTRUCTIVE: deletes all Compose project volumes first
```

## Files

- `provision-base.sql`: schema, indexes, storage setup, and base data
- `provision-test.sql`: shared public test accounts, tenants, and project membership
- `provision.sql`: runs `provision-base.sql` and `provision-test.sql` in order
- `upgrade-0.5.0.sql`: manual additive upgrade from public 0.4.0/0.4.1, including V016/V017 and runtime grants
- `migrations/V016__project_repository_confirmation.sql`, `migrations/V017__git_connections.sql`: included by that upgrade entrypoint
- `scripts/demo/onbrick-seed.sql`: optional OnBrick showcase seed

These files are copied into the generated public output as the release DB entrypoints.
The base bundle includes the editable Knowledge Hub schema and its project-scoped
`knowledge:*` role permissions.

## Notes

- Do not run shared test data in production environments.
- Scenario-specific story content is not part of the default provisioning path.
- The only public showcase scenario is the OnBrick brownfield story.
- `make demo-onbrick` removes all project volumes without confirmation before rebuilding and seeding. Running `onbrick-seed.sql` alone replaces example records in the OnBrick project. Other projects in the same tenant retain their data. Use it only for a newly provisioned, disposable evaluation DB; see [Database Commands](../../docs/public-guide.md#database-commands).
- `make db-reset` destroys the database; `make db-reset-full` destroys all Compose project volumes. Neither is an upgrade procedure.

## Related Files

- [../../docs/public-guide.md](../../docs/public-guide.md)
- [../../README.md](../../README.md)

AI session tables and AI configuration values are not created in this free distribution.
The shared `ai_reports` and `embeddings` storage tables remain because project snapshot,
restore and deletion paths reference them. This does not install AI functionality.

`provision-base.sql` is for a new, empty database only. It has no preflight check that
rejects an existing database before writes: it can change database defaults and existing
storage settings before failing on an already existing table. Do not rely on that error
to protect existing data. `provision.sql` also loads the
public evaluation accounts, so it is an evaluation-only wrapper. None of these entrypoints
is an in-place migration script. An automatic in-place upgrade bundle is not included.
For existing 0.4.0/0.4.1 databases, follow the separate
[manual 0.5.0 upgrade procedure](../../docs/deploy/repository-050.md).

For non-default DB/storage values, export the shared settings before Make commands. See
[Make and Compose settings](../../docs/public-guide.md#shared-make-and-compose-settings). Make does not load `.env`.

Only the reviewed Free database assets are included in this distribution.


## Diagram storage and permissions

Fresh provisioning already includes the diagram and weekly statistics consent schemas. For a standard Free
0.5.0 or 0.5.1 database, stop writers and take a matching database and API file
backup. Rehearse on a restored copy. From the release root, set `DATABASE_URL`
to the target database using its migration owner. Apply V021 through V025 together
so a failure rolls back the transaction:

```sh
psql "$DATABASE_URL" -X -v ON_ERROR_STOP=1 --single-transaction \
  -f scripts/db/migrations/V021__diagram_revisions.sql \
  -f scripts/db/migrations/V022__sync_role_permission_matrix.sql \
  -f scripts/db/migrations/V023__diagram_schema2.sql \
  -f scripts/db/migrations/V024__diagram_model_hash.sql \
  -f scripts/db/migrations/V025__weekly_statistics_consent.sql
```

V021 creates the diagram and revision tables. V022 synchronizes the permissions
of the six built-in Free roles. Review custom roles separately in role administration.
V023 allows schema2 and preserves schema1 documents and revisions. V024 takes a
table lock during the transaction and backfills the SHA-256 fingerprint of each
stored model. V025 creates the table the API uses to read and store weekly statistics consent.

If the API uses a separate database role, check its access to the new tables
before starting it. Where default privileges do not cover newly created tables,
the migration owner can grant the runtime role the usual project-data permissions.
Set `APP_DB_ROLE` to the existing API database role:

```sh
psql "$DATABASE_URL" -X -v ON_ERROR_STOP=1 -v app_role="$APP_DB_ROLE" <<'SQL'
GRANT SELECT, INSERT, UPDATE, DELETE
  ON public.diagrams, public.diagram_versions, public.statistics_consents TO :"app_role";
SQL
```

Start the updated API and frontend together. In a project where you have access,
save a diagram, make and save a second edit, then reopen it and compare the two revisions.

To return to 0.5.x, restore the matching pre-upgrade database and API files with
the previous application. For a rollback of V024 alone to a V023 application,
switch to that application first and apply `R024__drop_diagram_model_hash.sql`
in a transaction. R024 removes the derived fingerprint, including copies in
project snapshots, and preserves diagram bodies and revisions.

## Weekly statistics consent

If you upgraded to Free 0.6.0 by applying only V021 through V024, follow the
same backup and rehearsal steps above and apply V025 on its own. V025 can also
be run on a database that already has the consent table.

Starting with Free 0.6.1, `/health` returns HTTP 503 if the consent table is
missing or the API role lacks a required table privilege. See `database_readiness`
in the response for the reason.

```sh
psql "$DATABASE_URL" -X -v ON_ERROR_STOP=1 --single-transaction \
  -f scripts/db/migrations/V025__weekly_statistics_consent.sql
```

If the API uses a separate role without default privileges on new tables, grant
that role access before starting it:

```sh
psql "$DATABASE_URL" -X -v ON_ERROR_STOP=1 -v app_role="$APP_DB_ROLE" <<'SQL'
GRANT SELECT, INSERT, UPDATE, DELETE ON public.statistics_consents TO :"app_role";
SQL
```

## Project search

For an existing installation, apply V027 as the migration owner before starting the updated API. New installations create the search tables and indexes during provisioning. The first file search indexes the configured project branch.

```sh
psql "$DATABASE_URL" -X -v ON_ERROR_STOP=1 --single-transaction \
  -f scripts/db/migrations/V027__project_search.sql
```

If the API uses a separate role and default privileges do not cover new tables, grant it access to the search cache. Replace `APP_DB_ROLE` with the existing API role. The database readiness check reports missing tables or privileges.

```sh
psql "$DATABASE_URL" -X -v ON_ERROR_STOP=1 -v app_role="$APP_DB_ROLE" <<'SQL'
GRANT SELECT, INSERT, UPDATE ON public.project_search_file_heads TO :"app_role";
GRANT SELECT, INSERT, UPDATE, DELETE ON public.project_search_files TO :"app_role";
SQL
```

## Specification acceptance conditions and review rejection

Starting with Free 0.8.1, specifications store structured acceptance conditions
and the most recent review rejection. For an existing installation, apply V030
and V032 as the migration owner before starting the updated API. Both add one
nullable column to `specs` and can run on a database that already has it. New
installations create the columns during provisioning.

```sh
psql "$DATABASE_URL" -X -v ON_ERROR_STOP=1 --single-transaction \
  -f scripts/db/migrations/V030__spec_acceptance_conditions.sql \
  -f scripts/db/migrations/V032__spec_review_rejection.sql
```

Until both columns exist, `/health` returns HTTP 503 and `database_readiness`
names the missing migration. R030 and R032 are no-op rollback markers: an older
API ignores the columns, and the saved values stay in place for a later upgrade.

## Durable scheduler (0.9.0)

Stop all API instances and independent workers before upgrading from 0.8.x.
Let running work finish and reconcile pending jobs held by the old in-memory scheduler.
Verify the backup and fence any previous PostgreSQL primary before applying the update.
Apply the 0.8.1 upgrade first if starting from an earlier release.

Prepare two non-administrative roles without database ownership. The migration role needs `CREATE` on
`public` and ownership of any existing migration ledger and Quartz objects. If the
database uses a separate default tablespace, grant the migration owner `CREATE ON TABLESPACE`
there. The API
runtime role needs `USAGE` on `public`, the application table and sequence privileges
needed for normal requests, and no schema `CREATE` or membership in the migration role.
Set `SDDP_APP_DB_USER` and `SDDP_APP_DB_PASSWORD` in the candidate Compose configuration.
The upgrade grants scheduler DML and read-only access to migration history.

Set the client connection with `PGHOST`, `PGPORT`, `PGDATABASE`, `PGUSER` (the
migration owner), the installation's TLS settings and a `PGPASSFILE` readable only by
that user. Run from the release root on the single writable PostgreSQL primary:

```sh
PGTARGETSESSIONATTRS=read-write psql -X -w -v app_role="$SDDP_APP_DB_USER" \
  -f scripts/db/upgrade-0.9.0.sql
```

The command acquires a database advisory lock before writing. V034, the role grants and
the ledger entry commit together. If another migration holds the lock, wait for it to
finish and rerun. An interrupted transaction rolls back. A matching V034 entry is kept
on retry. A conflicting checksum or filename requires investigation before reopening
traffic. To confirm the result, query version 34 from `public.schema_migrations` as
the API runtime role.

Set `SDDP_REQUIRED_SCHEMA_VERSION=34` on every candidate API and regenerate any
[approved configuration fingerprint](../../docs/public-guide.md#check-server-configuration-before-startup).
Keep candidates out of traffic until every API returns HTTP 200 from `/health`.
HTTP 503 with `schema_version` pending means the exact committed V034 row is missing.
The `database_readiness` entry reports missing objects or privileges. Keep previous
API instances and independent workers fenced until the migration and recovery checks
are complete. New installations provision the scheduler tables directly and use
the default schema requirement of 0.

Start matching API versions against the same PostgreSQL primary. Each process registers its
own scheduler ID. A surviving scheduler can recover an interrupted execution. Keep clocks
synchronized and include the scheduler tables in the same backup as the application data.
Before reopening a restored installation, reconcile pending jobs and retries against
current permissions and completed work while all writers are stopped. R034 retains the queue.

## Project status writes (0.12.0)

Starting with 0.12.0, content can be added only to Active projects. Earlier versions also
accepted content in Planning projects. Apply V037 as the migration owner when upgrading an
existing installation, so that Planning projects already in use stay writable:

```sh
psql "$DATABASE_URL" -X -v ON_ERROR_STOP=1 --single-transaction \
  -f scripts/db/migrations/V037__activate_planning_projects_with_content.sql
```

V037 moves a Planning project to Active when it has specifications, requirements,
conversations, tasks, glossary terms, Knowledge pages or diagrams. It skips discarded projects
and does not check the limit of 5 Active projects per tenant. A tenant can end up above the
limit; initialize and reopen are then refused until it is below 5 again. Running V037 again
changes nothing. Without V037, an administrator can initialize each of those projects instead.

R037 is a no-op rollback marker: an older API also writes to Active projects, so the moved
projects stay Active.
