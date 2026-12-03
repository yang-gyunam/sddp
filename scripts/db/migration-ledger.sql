CREATE TABLE IF NOT EXISTS public.schema_migrations (
    id                SERIAL PRIMARY KEY,
    version           INTEGER NOT NULL UNIQUE,
    description       TEXT NOT NULL,
    filename          TEXT NOT NULL,
    checksum          VARCHAR(64) NOT NULL,
    applied_at        TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    execution_time_ms INTEGER,
    applied_by        TEXT NOT NULL DEFAULT current_user
);

COMMENT ON TABLE public.schema_migrations IS
  'SDDP platform schema version tracking (incremental migrations)';

REVOKE ALL ON TABLE public.schema_migrations FROM PUBLIC;
REVOKE ALL ON TABLE public.schema_migrations FROM :"app_role";
GRANT SELECT ON TABLE public.schema_migrations TO :"app_role";
SELECT format('REVOKE ALL ON SEQUENCE %s FROM %I',
              pg_get_serial_sequence('public.schema_migrations', 'id'), :'app_role')
WHERE pg_get_serial_sequence('public.schema_migrations', 'id') IS NOT NULL \gexec
