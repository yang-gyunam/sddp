# SDDP — Spec-Driven Design Platform

**Code shows what your team built. SDDP remembers why.**

Six months later, who can explain why a refund works the way it does? The discussion is in chat,
the rule is in a document, and the code is somewhere else. SDDP keeps the conversation, the
requirement, the spec and the code linked in one workspace, so anyone can follow the trail.

![Following a refund decision from a team chat to the requirement, the spec and PaymentService.cs](docs/assets/readme/01-decision-trail.gif)

<sub>Recorded in SDDP 0.5.0. The other workspace recordings show 0.11.0 unless noted.</sub>

**Free and open source (Apache-2.0) · Runs on your own machine · Sample projects included**

[Try it now](#quick-start) · [See more](#see-it-in-action) · [Install for a team](#install-for-your-team) · [Public guide](docs/public-guide.md)

## Quick Start

You need **Make and Docker with Compose v2**. Use Git if you want to check out the release tag.

**1. Start SDDP**

Start in the unpacked Free 0.11.0 distribution. Before the public tag is available, use the
supplied 0.11.0 candidate. Once published, the source for this guide can also be checked out with
`git clone --branch v0.11.0 https://github.com/yang-gyunam/sddp.git`. Run the following from
the release root, where `sddp.config.json` and `docker-compose.yml` are located.

```bash
make docker-setup
```

The first run downloads and builds the images, so allow some time. When you see
`SDDP is ready`, it is running.

**2. Load the demo project shown on this page**

```bash
docker compose exec -T sddp-db sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -v ON_ERROR_STOP=1 -f /scripts/demo/onbrick-seed.sql'
```

Use this on a new trial installation only. Running it again resets the demo project.

**3. Open [http://localhost:9010](http://localhost:9010)** and sign in as `minjun.park` with
password `Test@123!`.

### Your first five minutes

In the **OnBrick Payment System** project, find out why refunds work the way they do:

1. **Conversations → #design-review**: read how the team settled on two kinds of refund.
2. **Requirements → `REQ-PAY-001-3`**: see the rule they approved.
3. **Specs → `SPEC-PAY-001`**: see the design, then choose **More actions (…) → Doc** to read it as a printable document.

| Next | Run |
| --- | --- |
| Stop and keep your data | `docker compose stop` |
| Start again | `docker compose up -d --wait sddp-db sddp-redis sddp-api sddp-front` |
| Something went wrong | `docker compose logs --tail 50 sddp-api sddp-front`, then see [troubleshooting](docs/public-guide.md#quick-start-docker-only) |

If setup reports a port conflict, resolve it on the host first. If setup already prepared the
database and stopped while starting the API or web service, use **Start again** above. Run
`make docker-setup` again only if the application database is still empty.

The demo uses well-known passwords and listens only on your computer. Keep it that way, and
[install for your team](#install-for-your-team) when you are ready to share.

## See it in action

### Keep two records open side by side

Does the design cover what was asked for? Choose **Split Right** to read the spec next to its
requirement, and drag the divider to give either one more room.

![Using Split Right in Free 0.11.0 to compare SPEC-PAY-001 and REQ-PAY-001 as documents](docs/assets/readme/03-workspace-panels.gif)

### Read a record as a document

Turn any spec in your review into a clean A4 document with a table of contents, ready to print or
save as PDF. Choose **More actions (…) → Doc**.

![Opening SPEC-PAY-001 in its own Doc tab and finding References in the three-page A4 document](docs/assets/readme/04-document-review.gif)

### Start with a file. Find the context.

The Git File Viewer brings the repository into the project workspace. Search file names and paths across the whole repository, including unopened folders, then read the file with its context beside it.

| Beside each file | What you can find |
| --- | --- |
| **File Info** | File size, last-change commit time and linked Artifact owners |
| **Git** | Commit author, commit details and file change history |
| **Project context** | Links to Artifacts, Tasks, Specs, Requirements and Conversations |

![Searching the public repository in SDDP 0.5.0 and opening the project records linked to a file](docs/assets/readme/02-project-knowledge.gif)

Choose a commit to read an earlier version of the file. SDDP relationships remain the **current records you can access**, even when viewing historical content.

Open **Projects → your project → Files** after [connecting a public repository](docs/public-guide.md#connect-a-project-repository). Save the repository settings, check the connection and confirm them before creating file relationships.

Files is read-only in this release. File editing, branch switching and before/after comparisons are outside its scope.

## A Shared Memory for the Project

| When you need to… | Use… |
| --- | --- |
| Understand what the team agreed | Conversations, requirements and versioned specs |
| Draw and compare software designs | Diagrams, saved revisions and Visual diff |
| See how the work connects | Artifact links and the Traceability graph |
| Plan and account for implementation | Tasks, assignments and effort tracking |
| Keep language and knowledge consistent | The glossary and Knowledge entries |
| Capture a thought by speaking | Optional local Whisper dictation in conversations |

This repository is the **Free edition**, licensed under Apache-2.0. It supports public repositories without authentication. AI assistance, semantic search and code-generation tools are not included; optional Whisper transcription runs locally.

## Install for your team

Use the SDDP command-line tool on a server with HTTPS, your own passwords and an empty database.
It also runs backups later. You need Docker with Compose v2, a POSIX shell and the .NET SDK
pinned in [global.json](global.json).

```bash
dotnet pack src/backend/Sddp.Operations.Cli -c Release -o ./cli-packages
dotnet tool install Sddp.Operations.Cli --tool-path ./cli --source ./cli-packages --version 0.11.0
./cli/sddp-cli install --help
```

Prepare the production settings **before** running the install: follow
[Install on a production host](docs/public-guide.md#install-on-a-production-host).
Already running SDDP? Follow the [upgrade steps](RELEASE.md) before starting the new version.

## Optional extras

Speech-to-text for conversation messages (local Whisper):

```bash
docker compose up -d sddp-whisper
make whisper-warmup    # one-time model download (~460MB)
```

For logs and traces in a dashboard, you can also start the
[optional Aspire Dashboard](docs/public-guide.md#optional-telemetry-dashboard).
Quick Start does not start it.

### Local Frontend Development (Optional)

After the Docker setup above, use this path for Vite HMR. Run commands from the repository root:

```bash
cd src/frontend
npm ci
cd packages/web
VITE_API_URL=http://localhost:5001 npm run dev
```

Vite has no API proxy. This command sets the API origin for this local process only;
substitute your API host and port if different. Keep `VITE_API_URL` empty for the
Docker frontend, where nginx proxies `/api` and `/hubs` requests.

### Service URLs

| Service | URL |
|---------|-----|
| Frontend (Docker) | http://localhost:9010 |
| Frontend (Vite dev, optional) | http://localhost:3500 |
| API | http://localhost:5001 |
| API Docs (Scalar) | http://localhost:5001/scalar/v1 |
| Aspire Dashboard (optional, when started) | http://localhost:18888 |
| Whisper STT (optional) | http://localhost:9020 |

## Tech Stack

| Layer | Technology |
|-------|-----------|
| Frontend | Svelte 5, TypeScript, TailwindCSS, Vite |
| Backend | .NET 10, C#, ASP.NET Core |
| Database | PostgreSQL (EF Core + Dapper) |
| Cache | Redis |
| Logging | Serilog; optional Aspire Dashboard for telemetry |

## Project Structure

```text
src/
├── backend/
│   ├── Sddp.Api/
│   ├── Sddp.Application/
│   ├── Sddp.Domain/
│   ├── Sddp.Infrastructure/
│   └── Sddp.Abstractions/
└── frontend/packages/
    ├── ui/
    ├── shell/
    ├── activities/
    └── web/
```

## Documentation

- [Release notes](RELEASE.md) — free-edition scope, changes and limitations
- [Changelog](CHANGELOG.md) — version-by-version changes
- [GitHub Releases](https://github.com/yang-gyunam/sddp/releases) — published versions and source downloads
- [Public Guide](docs/public-guide.md) — supported setup, database, testing, and repository scope
- [scripts/db/README.md](scripts/db/README.md) — SQL provisioning entry points
- [src/frontend/packages/web/README.md](src/frontend/packages/web/README.md) — web package commands

## Testing

From the repository root, install frontend dependencies before running local checks:

```bash
cd src/frontend
npm ci
cd ../..
make test
make lint
```

<details>
<summary>What the included tests cover</summary>

The public repository includes a **limited test subset**, not full product acceptance tests.
The paths below are relative to `src/frontend/packages/`. Run `make` from the repository
root and the listed `npm` commands from `src/frontend`.

| Included tests | Source location | Execution | Scope |
| --- | --- | --- | --- |
| UI controls | [ui/src/controls/__tests__/](src/frontend/packages/ui/src/controls/__tests__/) | `make test` | Button, Input, Icon, IconButton and Badge rendering and interactions. |
| Error handler | [web/tests/unit/shell/utils/error-handler.test.ts](src/frontend/packages/web/tests/unit/shell/utils/error-handler.test.ts) | `make test` | Global error listeners and reporting to the Problems panel. |
| OnBrick smoke | [web/tests/e2e/S/S2-onbrick.full-story.spec.ts](src/frontend/packages/web/tests/e2e/S/S2-onbrick.full-story.spec.ts) | `npm run test:e2e:smoke -w @sddp/web` — separate from `make test` | Two scenario tests: Spec creation/readback/cleanup and access to seeded project conversations. |
| Additional L0 scenarios | [web/tests/e2e/L0/](src/frontend/packages/web/tests/e2e/L0/) | `npm run test:e2e:L0 -w @sddp/web` — separate from `make test` and OnBrick smoke | Selected shell, login, API, visual and accessibility scenarios; not a complete application test suite. |

`make test` runs only the two unit-test groups above, plus workspace dependency and lockfile
checks. It does not exercise repository setup, Files browsing/history, or complete business
workflows. .NET backend test projects and AI tests are not shipped. `make lint` runs the web
package's ESLint and Svelte/TypeScript checks; it does not execute application tests.

Browser tests require a prepared evaluation stack, seed data and a Playwright browser;
follow [public validation](docs/public-guide.md#validation) before running OnBrick smoke.
That headless smoke avoids shared global setup and Redis flushes. The additional L0 and
older headed showcase configurations use global setup that clears the evaluation Redis
instance and creates or updates an E2E project. Use disposable services for those commands.
Passing these checks does not establish that all SDDP features work.

</details>

## Contributing

Questions, bug reports and ideas are welcome in [Issues](https://github.com/yang-gyunam/sddp/issues).
Issues and pull requests are reviewed on a best-effort basis.

## License

[Apache-2.0](LICENSE)
