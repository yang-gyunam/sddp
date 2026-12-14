# Public Guide

This guide covers the supported public-repository workflow for running SDDP, provisioning the database, and executing the public validation paths.

## Scope

This is the Free edition. See [release notes](../RELEASE.md) for the current support scope and limitations.

The public repository includes:

- the backend and frontend application code
- the public test suite
- database provisioning scripts
- the OnBrick showcase scenario
- the read-only Git File Viewer with current SDDP relationship links

## Free edition licenses

In 0.12.0 the API directly references Microsoft.Bcl.Cryptography 10.0.16.
The updated Entity Framework Core, Microsoft.Extensions and XML cryptography
packages also use 10.0.16. See the [MIT terms and copyright notices](../NOTICE).
The activity calendar uses the existing web dependencies.

SDDP Free source code is licensed under [Apache-2.0](../LICENSE). The Doc fonts
Pretendard, D2 Coding and Intel One Mono are distributed under the SIL Open Font
License 1.1. You may embed them in PDFs and distribute those documents. When
redistributing the font files, include their copyright notices and OFL texts.
The web distribution serves these texts under `/licenses/fonts/`.

The distribution notice identifies the DOMPurify license selection and the
OpenSSL and BusyBox packages in the local image recipes. It includes the
BusyBox source and Alpine build references. [Third-party notices](../NOTICE)

## Requirements

- Installation from source: Git, Docker with Docker Compose v2, a POSIX-compatible shell and the .NET SDK pinned in [global.json](../global.json) to build the Free CLI
- Make for the local evaluation shortcut, database helpers and validation targets
- Local frontend builds/tests: Node.js from `.nvmrc` (22.23.5) and npm
- Optional Whisper warmup: curl and Python 3

Run commands from the Free release directory unless a `cd` command says otherwise.

## Install SDDP Free

Free signs users in against its PostgreSQL user database. The same CLI installs SDDP on a fresh
database and provides backup and project snapshot commands after installation. For an existing
database, use the [restart instructions](#quick-start-docker-only) or [release upgrade notes](../RELEASE.md).

```bash
dotnet pack src/backend/Sddp.Operations.Cli -c Release -o ./cli-packages
dotnet tool install Sddp.Operations.Cli --tool-path ./cli --source ./cli-packages \
  --version "$(dotnet msbuild src/backend/Sddp.Operations.Cli/Sddp.Operations.Cli.csproj -getProperty:Version)"
./cli/sddp-cli --version
./cli/sddp-cli install --help
```

`install` uses the release in the current directory. Pass `--installation /path/to/release`
when invoking it from another directory. The CLI checks that the release matches its edition.

### Try Free locally

On a new, disposable installation, keep the supplied loopback Compose settings and run:

```bash
./cli/sddp-cli install --seed-test
docker compose ps
curl -fsS http://localhost:9010/readyz
```

Setup starts PostgreSQL and Redis, prepares the empty database, starts the API and web
service, and checks readiness through the web proxy. Open `http://localhost:9010` and sign in
as `admin` with the local evaluation password `Admin@123!`. The `--seed-test` flag adds
shared test users and project data. For a baseline without those examples, omit the flag on a
fresh database. The [OnBrick story](#database-commands) uses its own scenario seed.

### Install on a production host

1. Start with a fresh Free release and an empty database. Configure the HTTPS reverse proxy on
   the installation host to forward to `127.0.0.1:9010`, preserve the Host header, set
   `X-Forwarded-Proto: https` for HTTPS requests, replace incoming forwarded client addresses
   and support WebSocket upgrades. Set
   `SDDP_INGRESS_TRUSTED_PROXY` to the proxy's source IP as seen by the web container, or the
   dedicated proxy CIDR.
2. Have your secret manager supply three independent values on installation and each later
   start. For each, use a hex string generated from 32 random bytes. The API uses the database
   password to connect by default. If you provision a separate runtime DB role, also supply
   `SDDP_APP_DB_USER` and `SDDP_APP_DB_PASSWORD`.

   | Variable | Used by |
   | --- | --- |
   | `POSTGRES_PASSWORD` | PostgreSQL and the default API database connection |
   | `SDDP_REDIS_PASSWORD` | Redis, its health check and the API's Redis connection |
   | `SDDP_JWT_SECRET` | The API when signing and validating access tokens |

3. Save the following as `docker-compose.override.yml` beside `docker-compose.yml`. Use a
   Docker Compose version that supports `!reset`. Compose loads both files automatically.
   Only the web frontend keeps its loopback host port.
   PostgreSQL, Redis, the API and the optional services communicate over the Compose network.

   ```yaml
   services:
     sddp-db:
       ports: !reset []
       environment:
         POSTGRES_PASSWORD: ${POSTGRES_PASSWORD:?Set POSTGRES_PASSWORD}
     sddp-redis:
       ports: !reset []
       command: ["redis-server", "--appendonly", "yes", "--requirepass", "${SDDP_REDIS_PASSWORD:?Set SDDP_REDIS_PASSWORD}"]
       environment:
         REDISCLI_AUTH: ${SDDP_REDIS_PASSWORD:?Set SDDP_REDIS_PASSWORD}
       healthcheck:
         test: ["CMD", "redis-cli", "-e", "ping"]
     sddp-api:
       ports: !reset []
       environment:
         ASPNETCORE_ENVIRONMENT: Production
         DOTNET_ENVIRONMENT: Production
         Authentication__DevelopmentCredentials__AllowKnownCredentials: "false"
         Authentication__DevelopmentCredentials__ExposureMode: External
         Jwt__Secret: ${SDDP_JWT_SECRET:?Set SDDP_JWT_SECRET}
         Redis__ConnectionString: "sddp-redis:6379,password=${SDDP_REDIS_PASSWORD:?Set SDDP_REDIS_PASSWORD}"
     sddp-front:
       environment:
         SDDP_WEB_TRUSTED_PROXY: ${SDDP_INGRESS_TRUSTED_PROXY:?Set the trusted proxy IP or CIDR}
     sddp-whisper:
       ports: !reset []
     sddp-aspire:
       ports: !reset []
     sddp-gitea:
       ports: !reset []
   ```

4. For this two-file layout, leave `COMPOSE_FILE` unset in the shell and in `.env`. Set
   `ADMIN_PASSWORD_FILE` to an owner-readable private file containing the initial administrator
   password on one line (at least 15 characters, at most 72 UTF-8 bytes). From the release
   directory, validate the merged settings and install:

   ```bash
   unset COMPOSE_FILE
   docker compose config --quiet
   ./cli/sddp-cli install --admin-password-stdin < "$ADMIN_PASSWORD_FILE"
   docker compose ps
   ```

5. Open your HTTPS site and sign in as `admin` using that password. The installer writes its
   BCrypt hash into the initial database. Keep both Compose files and the same secret references
   for later starts. See [server backup and recovery](#server-backup-and-recovery) to prepare a backup.

## Shared Make and Compose settings

Make does not parse the root `.env`. For DB provisioning and infrastructure commands, pass
`POSTGRES_USER`, `POSTGRES_DB`, `SDDP_STORAGE_TABLESPACE_NAME`,
`SDDP_STORAGE_TABLESPACE_PATH` and `SDDP_STORAGE_QUOTA_GB` using shell `export` or `make KEY=value`.
Make command-line values take priority over shell values, then defaults. The same selected values
are passed to child Compose and Make commands. If a shared setting exists only in `.env`, these
Make commands stop before running Docker and report the key to export. Do not source dotenv as shell code.

For example, in a new disposable installation:

```bash
export POSTGRES_USER=custom_user POSTGRES_DB=custom_db SDDP_STORAGE_QUOTA_GB=57
# Also export tablespace name/path if set in .env.
make docker-setup
```

Changing these values does not rename an existing database or migrate its volumes. Direct
`docker compose` still reads `.env`; keep the exports when alternating between the two tools.
Passwords remain on the existing Compose configuration path. Public container/service names are fixed.

## Server backup and recovery

With the API online and a recovery worker configured, an installation operator can queue and
inspect backups from `./cli/sddp-cli backup` or **Settings → System → Config → Server backup and
recovery**. When the source API is offline, use `./cli/sddp-cli backup restore --help` on the
recovery host to plan a restore. The [host backup and recovery guide](../scripts/upgrade/README.md)
covers worker setup, stopped-writer backups, restore rehearsals, encrypted offsite storage and
recovery on a separate host.

## Project snapshots from the CLI

Open **Settings → Project → General → Snapshots** to create, list or restore project snapshots in the browser.
The `sddp-cli snapshot` commands use the same authenticated project API. Use the
[Free installation CLI](#install-sddp-free) and run `./cli/sddp-cli -h` for the command list.
Use `./cli/sddp-cli snapshot restore -h` or `./cli/sddp-cli backup verify -h` for required
options and a shell example. Use `./cli/sddp-cli --version` to check the installed build.

Use the access token from an SDDP sign-in for the intended user. In Bash, read it without displaying
it, then pipe it to the command. Set the site URL, tenant ID and project ID for your installation.

```bash
read -rs SDDP_ACCESS_TOKEN
printf '%s\n' "$SDDP_ACCESS_TOKEN" | ./cli/sddp-cli snapshot list \
  --server "$SDDP_URL" --tenant "$TENANT_ID" --project "$PROJECT_ID"
unset SDDP_ACCESS_TOKEN
```

For creation, use `snapshot create --name "Before changes"` with the same site and scope options.
For restoration, use `snapshot restore --snapshot "$SNAPSHOT_ID" --confirm`. A restore replaces
the current project data and the server first creates a safety snapshot. Use HTTPS for remote
sites. HTTP is accepted for loopback addresses. Successful requests print snapshot summaries as JSON
on standard output. Errors go to standard error. Exit codes are 0 for success, 1 for command-line
syntax, transport, or other request failures, 2 for rejected local input, 3 for authentication or
permission denial, 4 for a missing resource, and 5 for a conflict.

## Quick Start (Docker Only)

For a new localhost evaluation on a host with Docker and Make, the shortcut below runs the
same seeded setup as `./cli/sddp-cli install --seed-test`. Docker builds the application, so
this path requires no host .NET SDK or Node.js.

```bash
make docker-setup
```

Run this once in a new loopback evaluation installation. It prepares the images, starts
PostgreSQL and Redis, provisions and seeds the empty application database, starts the API
and frontend, and checks readiness through the web proxy. Open `http://localhost:9010`.
An existing schema causes setup to stop before provisioning or seeding. To restart an
initialized evaluation installation, including after an API or web startup failure, run:

```bash
docker compose up -d --wait sddp-db sddp-redis sddp-api sddp-front
```

If the web endpoint stays unavailable, run `docker compose logs sddp-api sddp-front`.
If provisioning or seeding fails, inspect the reported database error before restarting the
application. Use the [release upgrade steps](../RELEASE.md) for an upgrade.

The first start builds the pinned PostgreSQL and Redis images from
`docker/postgres` and `docker/redis` on the installation host. The builds use
Docker Hub, Debian and Alpine package repositories, and the pinned gosu source
and Go modules. Keep the build directories with the Compose file when moving
the installation. The patched PostgreSQL image uses PostgreSQL 16 and the
existing database volume.

The Docker frontend uses same-origin routing with the default configuration.

Optional — speech-to-text for conversation messages (local Whisper, no cloud calls):

```bash
docker compose up -d --wait sddp-whisper
make whisper-warmup
```

Compose builds the CPU transcription image from the locked dependencies in `docker/whisper`.
The service binds its host port to localhost and uses a read-only root filesystem with the
existing `whisper_data` volume. The first model download is about 460 MB. Allow about 1 GiB
in the model volume for the downloaded files and the download cache.

### Check server configuration before startup

Run the check against the candidate API image with the Compose files, profiles and environment
files intended for the deployment. The command reads effective API settings and prints one JSON
report. It returns exit code 0 on success or 2 for invalid settings or a fingerprint mismatch.

```bash
docker compose run --rm --no-deps sddp-api --check-server-config > server-config.approved.json
approved=$(jq -er 'select(.valid) | .fingerprint' server-config.approved.json)
docker compose run --rm --no-deps sddp-api --check-server-config \
  "--require-config-fingerprint=$approved"
```

Generate the approval report from the reviewed deployment settings. Check each target with the
same approval. If a node differs, compare the reports' `groupFingerprints` to locate the setting
group and use `issues` for validation diagnostics. Verify image identity, secret references and
versions, and storage mounts against the deployment inventory. The report contains fingerprints
of selected non-secret settings, with database and Redis credentials and the JWT key excluded.

For a guarded start, add `docker-compose.config-guard.yml` as the final Compose
file for the single-node installation. Set `SDDP_APPROVED_CONFIG_FINGERPRINT` to the
reviewed report's fingerprint in the deployment environment file. Generate the
first approval with the same configuration and image, leaving out only the
guard overlay. A regular Compose start with the overlay passes the approved
fingerprint to the API and stops startup before opening its listener if the
settings differ.

```bash
export SDDP_APPROVED_CONFIG_FINGERPRINT="$approved"
docker compose -f docker-compose.yml -f docker-compose.config-guard.yml up -d
```

When using a one-off `--check-server-config` command, pass
`--require-config-fingerprint` explicitly because Compose replaces the service
command with the provided arguments. Report schema 2 includes PostgreSQL
session target, host recheck, load balancing and connection timeout. Generate
a fresh approval from the reviewed settings when updating from schema 1.
Recreate the API after environment or mounted settings change. Keep the last
approved deployment configuration and its secret references.
For the 0.8.1 to 0.9.0 upgrade, set `SDDP_REQUIRED_SCHEMA_VERSION=34` before generating approval. The `schema` group changes when an upgrade
target is set. Check the API's `/health` before admitting traffic. [Free 0.9.0 upgrade](#upgrade-free-08x-to-090)

Free supports a single API instance. If startup fails configuration approval, restore the last
approved settings and image, rerun the check, and recreate the API. Verify `/health` (including
PostgreSQL and Redis connectivity) and a login.

### Optional telemetry dashboard

Aspire Dashboard is an optional viewer for OpenTelemetry logs and traces. SDDP runs without it;
the API's required Compose dependencies are PostgreSQL and Redis. Start Aspire separately
when you want to inspect traces.

To use the dashboard:

```bash
docker compose up -d sddp-aspire
```

Open `http://localhost:18888` after the container starts. Without the dashboard, use
`docker compose logs -f sddp-api` to read API console logs.

Aspire is defined in the default Compose configuration, so running `docker compose up -d`
without service names also starts it.

### Optional weekly statistics sharing

To offer weekly statistics sharing, set `ProductStatistics__Recipient` to an approved HTTPS
collector URL, `ProductStatistics__Token` to its dedicated token, and
`ProductStatistics__RecipientRetentionDays` to the disclosed retention period in days in the
local `.env`. Recreate the API container to apply the settings. Each tenant administrator can
preview the counts and opt in from **Settings → System Config → Usage statistics**. Sharing is off
by default. Keep the collector token in the deployment configuration.

### Local frontend development (optional)

After completing the Docker setup, run the local frontend from the repository root:

```bash
cd src/frontend
npm ci
cd packages/web
VITE_API_URL=http://localhost:5001 npm run dev
```

Vite has no API proxy. This command sets the API origin for this local process only;
substitute your API host and port if different. Keep `VITE_API_URL` empty for the
Docker frontend, where nginx proxies `/api` and `/hubs` requests.

## URLs

- Frontend: `http://localhost:9010`
- Frontend dev server (optional): `http://localhost:3500`
- API: `http://localhost:5001`
- API docs: `http://localhost:5001/scalar/v1`
- Aspire Dashboard (optional, when started): `http://localhost:18888`
- Whisper STT (optional): `http://localhost:9020`

## Database Commands

```bash
make db-provision      # schema + base data (clean DB only)
make db-seed-test      # shared test data
make db-reset          # drop + recreate + provision
make db-reset-full     # deletes ALL project volumes, then provisions the DB
make demo-onbrick      # deletes ALL project volumes, rebuilds services and seeds OnBrick
```

- `make db-provision` runs on a **clean database only**. For an existing installation, follow the [version-specific upgrade steps](../RELEASE.md). `make db-reset` destroys the database and is only for deliberate evaluation resets.
- `make db-seed-test` loads the tracked public shared test dataset.
- `make demo-onbrick` runs `docker compose down -v` before rebuilding and provisioning. It removes DB, Redis, API-file and Gitea volumes for this Compose project without an interactive confirmation. Use it only in a disposable evaluation environment.
- The SQL below replaces the OnBrick project's artifacts, tasks, specs, requirements,
  conversations and related example records. Run it on a disposable evaluation database
  after loading the shared test data. Repeating it discards changes to those OnBrick records.
  Other projects in the same tenant keep their data.
  Run from the repository root:

```bash
docker compose exec -T sddp-db psql -v ON_ERROR_STOP=1 -U sddp -d sddp -f /scripts/demo/onbrick-seed.sql
```

The command uses the default DB user/database; substitute your configured values if changed.
Evaluation accounts, including the OnBrick users, are in
[provision-test.sql](../scripts/db/provision-test.sql); the seed supplies scenario content.
For the known audit-field issue in an existing OnBrick dataset, use the targeted
[audit repair procedure](#validation) instead of reseeding.

## Connect a project repository

Open **Settings → Project → General → Git Repository** with a role that has project update
permission. The older Integrations entry points to General; no feature flag is needed for Git settings.

1. Enter a public HTTPS clone URL without credentials, branch and optional Artifact root directory. Set the sync
   interval and choose **Save repository**. This saves a draft; Files browsing does not freeze it.
2. Choose **Check connection**. The server checks the remote branch, the root directory and any existing
   file relationship paths. Correct failures before continuing. Checks expire after 15 minutes and are
   invalidated when the URL, branch or root changes.
3. Use **Browse files** to inspect the repository if needed. Confirm the saved configuration using
   **Confirm repository → Confirm and lock settings** before saving the first Artifact or file–Spec mapping.
4. After confirmation, the URL, branch and root are locked. The sync interval remains editable and new
   commits continue to sync. Changing the selected connection rechecks access and existing file paths
   before saving. Deleting relationships or resetting the project lifecycle does not unlock it.

An empty Artifact root means tracked Artifact paths are relative to the repository root. Files always
browses the whole repository. Projects with existing file relationships preserve their existing connection
coordinates and must verify those paths before confirmation. A missing URL can be entered for the first
connection. Moving an existing repository, changing its branch or reinterpreting its Artifact root requires
a separate migration review; this release does not include an unlock/migration screen.

Repository connections on installations upgrading from 0.4.0/0.4.1 require **V016 and V017**. Existing projects
are not silently marked confirmed: their owners must check and confirm them before new API or CLI file
relationships can be saved. Existing data remains readable. See the
[0.5.0 repository upgrade notes](deploy/repository-050.md).

### Public Git connections, storage and synchronization

| Setting | Current behavior |
| --- | --- |
| `projects.repo_url` / `repo_branch` | Repository and branch for this project; use a URL without embedded credentials. |
| `projects.sync_interval_minutes` | Default 60. A file request fetches when this interval has elapsed; there is no background polling in this path. Values of 0 or less disable periodic synchronization after the initial clone. |
| `projects.last_synced_at` | Written after successful synchronization. The page's Refresh repository action follows the interval and does not force a remote fetch. |
| `SDDP_GIT__REPOROOT` | Git working directories; default `data/git-repos`, inside the `api_data` volume. |
| `SDDP_GIT__SERVERURL` | Compose input for the API's `Git__ServerUrl`; defaults to `http://sddp-gitea:3000`. Explicitly allowed internal Gitea origin. HTTP is accepted only for this configured Gitea origin; other Git server connections require HTTPS. |

Free supports public repositories only. Private repositories and authentication token registration
are rejected by the server. Public github.com repositories can be connected directly. Administrators
can register a public GitHub/Gitea connection in Settings → System Config → Git Connections,
restricted to one project. Select it in Project → General → Git Repository, then save, check and confirm.
For a configured internal Gitea server, use its matching clone URL; the repository must still be public.
For the bundled service:

1. Start it with `docker compose --profile tools up -d sddp-gitea`.
   Compose builds the pinned Gitea image with its Alpine security updates from
   `docker/gitea` on the installation host.
2. Open `http://localhost:3100` to complete Gitea setup and create a **public** repository
   with at least one commit. Host port 3100 maps to container port 3000.
3. In SDDP's Git Connections settings, use provider **Gitea** and server URL
   `http://sddp-gitea:3000`. Use `http://sddp-gitea:3000/owner/repository.git` as the
   project's repository URL and select a branch that exists.
   These addresses are resolved by the API container, not your browser.
4. Save the project repository, check the connection, browse files, then confirm it.

If you use a different Gitea origin, set `SDDP_GIT__SERVERURL` in the root `.env`
and recreate the API with `docker compose up -d sddp-api`. The origin must be reachable
from that container. For an API started outside Compose, set `Git__ServerUrl` directly.
Earlier exports hardcoded `http://sddp-gitea:3100`; the bundled service's correct internal
port is 3000. An installation customized to listen on 3100 can retain it with
`SDDP_GIT__SERVERURL=http://sddp-gitea:3100`. Existing project URLs are not rewritten:
review any already confirmed repository before changing its server address.

The connection check verifies repository visibility against provider metadata. Later GitHub Files reads
verify anonymous Git access without repeating the metadata request; access failures are never treated
as public access. Gitea reads continue to use the provider visibility check.

No repository token is needed or accepted in this edition. Preserve the API data volume and database
together during upgrades. Project snapshot restore retains the project's current Git connection and
confirmation state, rather than restoring old repository settings.

The Files view pins its tree/search/history to the locally synchronized commit. Use the page refresh to
reload that snapshot when synchronization is due; an older commit remains selected until **Back to latest**.
Files does not force-push, switch branches or resolve diverged branches. Draft repository settings are managed in General.

### Use Files

- Search matches file names and repository-relative paths across all committed folders, including unopened ones.
  It does not search file contents or uncommitted working files. Selecting a result keeps the query and results;
  clear the search to return to the tree with the selected file revealed.
- Select a history entry to read that whole file version. History follows renames. Before/after comparison and
  two-commit comparison are not included.
- File Info shows size, the last change's commit time and the linked Artifact's SDDP owner. This is not a
  filesystem modification time or Git author; Git author is shown separately in the Git section.
- Artifacts, Tasks, Specs, Requirements and Conversations show current, authorized, explicitly linked records,
  even for a historical file. An empty relationship section is valid; matching names alone do not create links.
- The page refresh preserves file/revision/search/expanded folders. Browser reload restores file/revision from
  the URL, but search, expanded-folder choices and custom panel widths are not browser-persistent. Required
  ancestors reopen for the selected file. Split tabs copy search/file/revision state and then operate independently.
- File content is read-only. Binary/non-UTF-8 files and files above the preview limit (5 MiB by default) show
  metadata and an explanation. Symbolic links show their target text; submodules are not traversed.

### Troubleshooting

| Symptom | Check |
| --- | --- |
| Access Denied | Signed-in account, tenant and active project membership/role. Git credentials do not grant SDDP access. |
| Repository unavailable | Public repository visibility, project URL/branch, selected project connection and API-server network access. An authenticated browser opening the repository does not prove anonymous access. |
| New remote commit is not visible | Synchronization interval and last successful sync; page refresh is not a force-fetch operation. |
| No linked records / Unassigned | Exact Artifact path and root mapping, explicit links, and the current user's access to related records. |
| Preview unavailable | Binary encoding or configured file-size limit; metadata/history may still be available. |

## Verify the Files view

On the candidate installation, use a repository connected and confirmed through General and an ordinary project member:

1. Search for a file in an unopened folder, open it, clear search and verify the selected row is visible.
2. Open a historical version and return to latest. Reload a historical file URL and check the commit and body.
3. Follow existing links to all five SDDP record types, checking the destination and access restrictions.
4. Switch tabs, split Files, change one side and verify the other remains unchanged. Resize the window and
   verify chosen side-panel widths; verify the active file's status bar and both page/browser refresh behavior.
5. Check missing-repository, denied-access and preview-limited states, and inspect browser/API error reports.

This is a candidate verification checklist, not a claim that every installation has passed it.
The public unit suite and OnBrick smoke below do not exercise the full repository/Files workflow.

## Sidebar and confirmation controls

Sidebars with at least two supported collapsible panels show **⋮ → Single Expand / Collapse All**
beside their header controls. Single Expand is off by default. When enabled, opening a panel closes
the other panels; the preference survives browser reloads. Collapse All closes the panels without
changing that preference. The options do not appear in sidebars with only one panel or in the custom
Conversations sidebar.

Confirmation actions use the application's shared Modal. Cancelling an action, including Knowledge
archive, leaves the selected data unchanged. The sidebar's Refresh action retains its current
expansion state while the project panels reload.

## Knowledge document editing

Knowledge uses the shared rich-text editor in reading and editing views, with
consistent typography in history and conflict comparisons. Body text uses 16px type,
24px line height and 8px paragraph spacing.

Discarding edits restores the saved body immediately. Saving and reopening preserves
ordered-list start numbers and numbering types, nested lists, table-cell alignment,
column widths and merged cells. Supported numbering types are decimal, lower/upper
alphabetic and lower/upper Roman; table alignment supports left, center and right.
This describes preservation of supported document formatting, not additional toolbar controls.
Unsupported attributes and values are rejected rather than silently accepted.

## Validation

Install frontend dependencies first. From the repository root:

```bash
cd src/frontend
npm ci
cd ../..
make build
make test
make lint
```

`make build` requires the local .NET SDK and builds the backend in Release mode. It builds
`ui`, `shell` and `activities` before the web bundle consumes their `dist/` exports.
`make test` runs the selected UI-control and public error-handler suites once.
Backend and AI tests are not shipped; this limited suite is not full product acceptance.

The release gate also runs both OnBrick smoke tests on a disposable PostgreSQL/Redis/API
stack and the built frontend. It checks Spec creation/readback/cleanup, seeded Channel access
and messages, project detail statistics, and repair of the legacy missing artifact/glossary audit owners.
Chromium is required; missing browsers or skipped/flaky tests fail the gate.

To repeat only these two tests against your prepared evaluation stack (load the OnBrick seed
first), run from the repository root, adjusting both URLs to your stack:

```bash
cd src/frontend
npx playwright install chromium
E2E_WEB_BASE_URL=http://localhost:9010 E2E_API_BASE=http://localhost:9010/api \
  npm run test:e2e:smoke -w @sddp/web
```

This headless configuration has no global setup, Redis flush, or shared saved login. It creates
one uniquely named Spec and deactivates that same Spec after readback; seeded records remain.
It does not seed or repair the database automatically. Results use `test-results/onbrick-smoke`
and `test-results/onbrick-smoke.json`; set `ONBRICK_OUTPUT_DIR` and `ONBRICK_REPORT` to preserve
separate runs.

Existing OnBrick installations seeded before this fix may return HTTP500 on project detail
because the sample artifact and two glossary rows have NULL `updated_by`, and the glossary
list fields are NULL. Back up the database, then run the scoped,
idempotent repair from the repository root:

```bash
docker compose exec -T sddp-db psql -v ON_ERROR_STOP=1 -U sddp -d sddp \
  < scripts/demo/onbrick-repair-audit.sql
```

It fills only the missing update owners of three known OnBrick sample rows from their creators,
and initializes missing `usage_examples` / `related_term_ids` in the two glossary rows to empty arrays.
It preserves valid update owners, timestamps and all other rows. Do **not** replay
`onbrick-seed.sql` to repair existing data: it replaces the OnBrick project's example records.
The fix does not repair arbitrary corrupt audit data from other sources.

The older headed `npm run test:e2e` showcase remains available. Its global setup clears all
keys in the Compose Redis instance and creates/updates an E2E project. Use that command only
with disposable services; it is not used by the release gate.

The showcase signs in many times a minute from one address. The API accepts 10 sign-ins per
address per minute by default, so many tests then fail with HTTP 429 (`LOGIN_RATE_LIMITED`).
Raise the limit on the disposable stack only, for example in a `docker-compose.override.yml`
next to `docker-compose.yml`, and recreate the API container:

```yaml
services:
  sddp-api:
    environment:
      Authentication__LoginProtection__IpPermitLimit: "1000"
```

Do not keep this value on an installation people sign in to.

## Contribution Model

Issues and pull requests are reviewed on a best-effort basis.

## Preserve files when upgrading

Before replacing an existing API container, follow [API data preservation](deploy/api-data.md).
The `api_data` volume preserves descriptors and Git working directories. For older installations
without that volume, copy existing container files into it before recreation. Database-only backups do not include these files.
When restoring a backup, [replay recorded deletions and reset restored statistics consent](deploy/api-data.md#restore-a-backup-safely)
before restarting the API.

To restore an entire installation with the source API offline, run
`sddp-cli backup restore` on the recovery host. See the [host recovery guide](../scripts/upgrade/README.md#recover-on-a-separate-host)
for the recovery plan, target directories, confirmation and reopening checks.

For Free 0.5.0/0.5.1, rehearse [migrations V021 through V025](../scripts/db/README.md#diagram-storage-and-permissions)
on a restored copy before upgrading the installation. If a Free 0.6.0 upgrade applied
only V021 through V024, apply [V025 for weekly statistics consent](../scripts/db/README.md#weekly-statistics-consent).
For Free 0.4.0/0.4.1, apply the
[repository migrations](deploy/repository-050.md) first. For installations that have yet to apply V027,
follow the [search migration and runtime grants](../scripts/db/README.md#project-search) before
applying the specification migrations below.

### Upgrade from Free 0.8.0

1. Stop services that write to the database or API files. Back up the database and API files together and rehearse the upgrade on a restored copy. [Backup and recovery](deploy/api-data.md)
2. As the migration owner, apply V030 and V032 in a single transaction before starting the updated API. Existing specifications retain their data. [Migration commands](../scripts/db/README.md#specification-acceptance-conditions-and-review-rejection)
3. Update the API and frontend together. Check that `/health` returns HTTP 200 and that the app status bar and API report the same version. If a required column is missing, `/health` returns HTTP 503 and identifies the migration to apply.
4. Reload open tabs and sign in again once. Sessions created before the upgrade cannot renew.

### Upgrade Free 0.8.x to 0.9.0

Use one maintenance window with the old application stopped before upgrading to 0.9.0. Start
from an installation with the 0.8.1 schema. For 0.8.0, first complete the
[0.8.1 upgrade](#upgrade-from-free-080). Keep the existing storage topology during the
version change. PostgreSQL moves to new volumes on the same host (step 4), and the old volumes stay
unchanged for rollback.

1. **Prepare the rollback inputs.** Secure the old API and web image IDs, Compose files
   and overrides, secret references, volume mappings, and database role and tablespace
   definitions. Prepare a separate recovery target and rehearse the procedure on a restored
   copy. Record the current PostgreSQL, Redis, and optional Gitea image references too.
2. **Stop the application and fence writes.** Remove the installation from routing and
   let active work finish. Record pending jobs held by the old in-memory scheduler so
   they can be checked against durable records before any resubmission. Stop every old API
   replica, web frontend, independent worker and scheduled writer. Fence external SQL,
   file and Git updates. Stop local Gitea when present. Keep the database available to the
   backup and migration roles. Verify that only one PostgreSQL primary can write. For Free
   minimum on one host with no external writers, follow the [single-host writer fence example](../scripts/upgrade/README.md#fence-a-free-minimum-installation-on-one-host).
   It provides a Compose override and a checker you can pass directly to both host commands.
3. **Capture and verify the backup.** Run `backup.sh` for the stopped deployment with its
   actual Compose file and containers. Pass `--writer-fence-check` and keep the same writer
   fence active through the PostgreSQL move. If the fence is opened, reapply it with a new fence
   generation ID and take a new backup before moving PostgreSQL. Include PostgreSQL, API data, Git and separately
   mounted state. Use `restore-check.sh` against a separate PostgreSQL cluster with matching
   roles, extensions and tablespaces. Keep the completed generation and recovery inputs
   accessible outside the source host. [Host backup commands](../scripts/upgrade/README.md#capture-a-consistent-backup)
   For the optional Gitea `tools` profile, test the new image on a copy of its data and
   configuration volumes. After upgrade, check an authenticated clone and push. To roll
   back Gitea, start the old image with volumes restored from the pre-upgrade backup.
   [Gitea upgrade procedure](https://docs.gitea.com/installation/upgrade-from-gitea/)
4. **Move PostgreSQL to the Ubuntu 24.04 image.** The 0.9.0 database image is based on Ubuntu
   24.04 instead of Debian Bookworm. Its C library sorts text differently, so the new image refuses
   to start on a data directory that it did not create. Stop the old database container without
   removing it or its volumes. Follow the [host transition commands](../scripts/upgrade/README.md#move-postgresql-to-the-ubuntu-2404-image)
   to start a standalone Ubuntu container under a different name, prepare its roles and tablespaces,
   and restore the generation from step 3 onto `postgres_ubuntu_data` and `postgres_ubuntu_tablespace`.
   Bring up the 0.9.0 `sddp-db` service only after the tool records `awaiting-migration`, when Compose
   can replace the stopped source container and mount the restored Ubuntu volumes.
   The new volumes need free space for at least 1.2 times the database size. The move is a full
   restore followed by index checks; time it on the restored copy from step 3 to plan the window.
   In an isolated Docker rehearsal with synthetic data, the backup, plan, and restore checks took
   about 49 seconds for 850 MiB and 4.3 minutes for 3,321 MiB. Budget separate time for stopping
   the old database, preparing the new cluster, applying V034, and starting the application.
   Measure a restored copy of your own data to plan the maintenance window.
5. **Apply V034.** From the 0.9.0 release root, follow the
   [scheduler migration procedure](../scripts/db/README.md#durable-scheduler-090) with the
   dedicated migration owner and separate API runtime role. Confirm that version 34 is recorded
   and readable by the runtime role. Keep all previous API and outbox workers stopped while
   migrating and starting the new version.
6. **Approve and verify the candidate.** Set `SDDP_REQUIRED_SCHEMA_VERSION=34` on every
   candidate API and regenerate the [approved configuration fingerprint](#check-server-configuration-before-startup).
   Start the matching 0.9.0 API and web images with traffic still fenced. Check each API
   directly for HTTP 200 from `/health`, then use operator-only access to the normal web
   entrypoint to verify version, login, representative reads and writes, and SignalR.
   Reopen traffic and approved writers after those checks pass.
7. **Roll back if checks fail.** Keep traffic fenced and stop all candidate writers.
   If the candidate accepted no writes, stop the new database and use the saved Compose file and
   image to start the database service on the old PostgreSQL volumes. If the candidate accepted
   writes, preserve and reconcile them before restoring the pre-upgrade generation. Restore that
   generation with the old images and recorded storage mappings. Reapply the latest privacy and revocation records, then verify login, reads,
   writes and Git before reopening the old installation. [Host recovery procedure](../scripts/upgrade/README.md#recover-on-a-separate-host)

Sequential API replacement applies to later upgrades from 0.9.0. During a compatible
mixed-version rollout, an older sender can omit the notification delivery ID and a
notification can be displayed more than once. Finish replacing the old senders before
relying on delivery-ID deduplication throughout the installation.

### Upgrade Free 0.11.x to 0.12.0

0.12.0 accepts content only in Active projects and returns `409 PROJECT_NOT_ACTIVE` in other
statuses. Project settings stay editable in Planning and Active, and members until the project
is archived.

1. Stop services that write to the database or API files. Back up the database and API files together. [Backup and recovery](deploy/api-data.md)
2. As the migration owner, apply V037 so that Planning projects already in use become Active. [Migration command](../scripts/db/README.md#project-status-writes-0120)
3. Update the API and frontend together. Check that `/health` returns HTTP 200 and that the app status bar and API report the same version.

## Artifact generation scope

The Generation tab displays artifacts recorded on the server. The Free operations CLI handles
installation, backup, recovery and project snapshots. Code generation requires separately
managed tooling. The legacy regeneration endpoint returns HTTP 410 and retains the
`GENERATION_VIA_CLI` error code for compatibility.

## Free edition support scope

The global Search UI and SLA policy management UI are unavailable in this edition. SLA policy APIs remain available; no SLA management screen is included. Semantic search (`POST /api/search`) and its execution dependencies are excluded from this public distribution. Under Projects, open Search to search all 12 menus of the selected project. Choose AND or OR, or combine terms with quotes and parentheses. The list shows 10 matches at a time. Select a result to open its read-only source. Files search includes paths and previewable text at the configured branch revision. Project list search, Files repository-path search and item navigation remain available; item URLs and browser back/forward navigation support multiple panels. Configure repositories in Settings → Project → General; the older Integrations entry redirects there.

## Evaluation credentials and tests

The supplied Compose profile binds host ports to loopback and uses known public evaluation credentials.
For a shared deployment, follow [Install on a production host](#install-on-a-production-host).

L0 browser tests and the OnBrick scenario are separate from the unit suite. See [Validation](#validation) for their execution prerequisites and side effects.

The base database retains shared report/embedding storage for project snapshot compatibility, without
AI session tables or AI configuration seeds. Common capability types and disabled frontend adapters
remain in the source for compatibility; AI execution modules and their dedicated dependencies are
not included. See [release notes](../RELEASE.md).

## Upgrade the scheduler to 0.9.0

Follow the [full Free upgrade procedure](#upgrade-free-08x-to-090) and the
[V034 migration and runtime permissions](../scripts/db/README.md#durable-scheduler-090).
