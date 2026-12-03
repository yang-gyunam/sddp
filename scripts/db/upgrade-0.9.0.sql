-- Apply only the 0.8.1 to 0.9.0 scheduler upgrade. Run via psql -X -v app_role=... -f.
\set ON_ERROR_STOP on
\set v034_sha256 0f210a0a4a2a01e41732ad42f5b39f36ff609db545a54823b5efd1219a1e65f5

BEGIN ISOLATION LEVEL READ COMMITTED;
SET LOCAL search_path = public;
SET LOCAL lock_timeout = '30s';
SET LOCAL statement_timeout = '300s';
DO $$
BEGIN
    IF NOT pg_try_advisory_xact_lock(hashtext('sddp_schema_migrate')) THEN
        RAISE EXCEPTION 'Could not acquire migration lock. Another migration may be running.';
    END IF;
END $$;

SELECT EXISTS (
    SELECT 1 FROM pg_roles app
    WHERE app.rolname = :'app_role'
      AND app.rolname <> current_user
      AND NOT pg_has_role(app.oid, current_user, 'MEMBER')
      AND NOT pg_has_role(current_user, app.oid, 'MEMBER')
      AND has_schema_privilege(current_user, 'public', 'CREATE')
      AND NOT has_schema_privilege(app.oid, 'public', 'CREATE')
      AND NOT EXISTS (
          SELECT 1 FROM pg_database db WHERE db.datname = current_database()
            AND (pg_has_role(current_user, db.datdba, 'MEMBER')
                 OR pg_has_role(app.oid, db.datdba, 'MEMBER'))
      )
      AND NOT EXISTS (
          SELECT 1 FROM pg_roles privileged
          WHERE (privileged.rolsuper OR privileged.rolcreatedb OR privileged.rolcreaterole
                 OR privileged.rolreplication OR privileged.rolbypassrls)
            AND (pg_has_role(current_user, privileged.oid, 'MEMBER')
                 OR pg_has_role(app.oid, privileged.oid, 'MEMBER'))
      )
) AS allowed \gset
\if :allowed
\else
DO $$ BEGIN
    RAISE EXCEPTION 'Migration requires a dedicated migration owner and a separate runtime role without schema CREATE.';
END $$;
\endif

\ir migration-ledger.sql

SELECT NOT EXISTS (
    SELECT 1 FROM public.schema_migrations WHERE version = 34
) AS apply_v034, EXISTS (
    SELECT 1 FROM public.schema_migrations
    WHERE version = 34 AND filename = 'V034__quartz_cluster.sql' AND checksum = :'v034_sha256'
) AS matching_v034 \gset
\if :apply_v034
\ir migrations/V034__quartz_cluster.sql
INSERT INTO public.schema_migrations (version, description, filename, checksum, execution_time_ms)
VALUES (34, 'quartz cluster', 'V034__quartz_cluster.sql', :'v034_sha256',
        (EXTRACT(EPOCH FROM (clock_timestamp() - transaction_timestamp())) * 1000)::integer);
\elif :matching_v034
\echo V034 is already recorded.
\else
DO $$ BEGIN
    RAISE EXCEPTION 'V034 migration history checksum or filename disagrees with this release.';
END $$;
\endif

SELECT format('GRANT SELECT, INSERT, UPDATE, DELETE ON %I.%I TO %I', schemaname, tablename, :'app_role')
FROM pg_tables WHERE schemaname = 'public' AND left(tablename, 5) = 'qrtz_' \gexec

SELECT NOT EXISTS (
    SELECT FROM unnest(ARRAY['job_details','triggers','simple_triggers','simprop_triggers','cron_triggers',
        'blob_triggers','calendars','paused_trigger_grps','fired_triggers','scheduler_state','locks']) AS suffix
    CROSS JOIN unnest(ARRAY['SELECT','INSERT','UPDATE','DELETE']) AS privilege
    WHERE NOT COALESCE(has_table_privilege(:'app_role', to_regclass('public.qrtz_' || suffix), privilege), false)
) AND has_table_privilege(:'app_role', 'public.schema_migrations', 'SELECT')
  AND NOT has_table_privilege(:'app_role', 'public.schema_migrations', 'INSERT,UPDATE,DELETE,TRUNCATE,TRIGGER')
AS runtime_ready \gset
\if :runtime_ready
\else
DO $$ BEGIN
    RAISE EXCEPTION 'Runtime role is missing scheduler privileges or migration history is writable.';
END $$;
\endif

COMMIT;
