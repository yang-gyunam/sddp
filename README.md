# SDDP — Spec-Driven Design Platform

SDDP is a self-hosted workspace where software teams discuss requirements, review specifications, and trace design decisions to the code that implements them.

A team can link a requirement to the conversation that shaped it, then review and approve the design in a versioned spec. When a developer revisits a file, they can follow those links back to the original discussion.

This repository contains **SDDP Free**, released under the [Apache 2.0 license](LICENSE).

[Key features](#key-features) · [Example](#example) · [Installation](#installation) · [Development](#development)

## Key features

Select a feature to jump to its demo GIF below.

| Feature | What you can do |
| --- | --- |
| [Conversations and requirements](#conversations-and-requirements) | Record proposals, objections, and decisions in a project channel. Link the discussion to the requirement it explains. |
| [Spec reviews and versions](#spec-reviews-and-versions) | Compare a requirement with its spec side by side. Collect sign-offs, lock the approved version, and start a new version when the design changes. |
| [Diagrams and documents](#diagrams-and-documents) | Compare diagram revisions visually. Open a spec as an A4 document with a table of contents, then print it or save it as a PDF. |
| [Tasks and traceability](#tasks-and-traceability) | Assign work, track effort, and follow links between requirements, specs, tasks, and implementation files. |
| [Git File Viewer](#git-file-viewer) | Connect a public repository, browse files and their history in a read-only view, and open linked project records. |
| [Project knowledge](#project-knowledge) | Define terms in a shared glossary, write Knowledge pages, and search across project records. |

## Example

### How do you refund just the shipping fee?

In the OnBrick sample project, the payments team proposes calculating refunds as a percentage of the original payment. A reviewer points out that support staff sometimes need to refund an exact amount, such as a ₩2,500 shipping fee. The team agrees to support both methods and to check that all refunds together stay within the original payment amount.

![Following the refund discussion to the requirement, approved payment spec, and linked PaymentService.cs artifact](docs/assets/readme/01-decision-trail.gif)

After [loading the sample data](#quick-start), open **OnBrick Payment System** and follow the decision through these records.

| Open | What to look for |
| --- | --- |
| **Conversations → #design-review** | The percentage proposal, the shipping fee objection, and the final decision |
| **Requirements → REQ-PAY-001-3** | The two refund methods and the rule for checking previous refunds |
| **Specs → SPEC-PAY-001** | The payment design and the reviewers’ sign-offs |
| **Artifacts** | The path `src/backend/Services/PaymentService.cs` and its link to the payment spec |

<details>
<summary>Compare the requirement with the design and save the spec as a PDF</summary>

Open `SPEC-PAY-001` and the parent requirement `REQ-PAY-001`, then choose **Split Right**. Drag the divider to give either record more room.

![Comparing a payment spec and its source requirement in two panels](docs/assets/readme/03-workspace-panels.gif)

In the spec, choose **More actions (…) → Doc**. Use the table of contents to jump to a section, then choose **Save as PDF** in the browser’s print dialog.

![Opening the payment spec as an A4 document and navigating to its references](docs/assets/readme/04-document-review.gif)

</details>

<details>
<summary>Start from a Git file and find the discussion behind it</summary>

In a project with a connected repository, open **Files** and search by file name or path. Select a commit to read the file at that revision. The side panel shows the current linked records you have permission to view. [Connect a project repository](docs/public-guide.md#connect-a-project-repository)

![Finding a file and opening the project records linked to it](docs/assets/readme/02-project-knowledge.gif)

</details>

<sub>The decision and Git recordings show SDDP 0.5.0. The split view and document recordings show 0.11.0.</sub>

## Installation

### Quick Start

For a fresh local trial, install Make and Docker with Compose v2. Download and unpack a source archive from [GitHub Releases](https://github.com/yang-gyunam/sddp/releases) or check out the corresponding Git tag.

Run this once from the release directory containing `docker-compose.yml`. Setup builds the images, then adds the schema and sample accounts to an empty database.

```bash
make docker-setup
```

When you see `SDDP is ready`, load the OnBrick example. **Running the next command again replaces the OnBrick sample records, including your edits.**

```bash
docker compose exec -T sddp-db sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -v ON_ERROR_STOP=1 -f /scripts/demo/onbrick-seed.sql'
```

Open [localhost:9010](http://localhost:9010) and sign in as `minjun.park` with password `Test@123!`. Use these shared credentials only for a local trial.

### Restart an existing trial

Run `docker compose stop` to stop the services and keep your data. To resume, or to retry startup after the database is ready, run the following command.

```bash
docker compose up -d --wait sddp-db sddp-redis sddp-api sddp-front
```

If the web page stays unavailable, check `docker compose logs --tail 50 sddp-api sddp-front`. [Startup troubleshooting](docs/public-guide.md#quick-start-docker-only)

### Install for your team

For a new installation, build the operations CLI from the same release as your server. Prepare an empty database, an HTTPS endpoint, and your own credentials before running the installer. [Build the CLI](docs/public-guide.md#install-sddp-free) · [Production setup](docs/public-guide.md#install-on-a-production-host)

For an existing installation, back up the database, configuration, and application files before following the upgrade steps for your release. [Backup and recovery](docs/public-guide.md#server-backup-and-recovery) · [Release notes](RELEASE.md)

## Development

The web client uses Svelte 5 and TypeScript. The ASP.NET Core API uses PostgreSQL and Redis. For local builds, use the versions pinned in [.nvmrc](.nvmrc) and [global.json](global.json).

Run the frontend checks from the repository root.

```bash
npm ci --prefix src/frontend
make test
make lint
```

`make test` checks workspace dependencies and the lockfile, then runs the UI control and browser error handling unit tests. `make lint` runs ESLint and the web app’s type checks. The OnBrick browser tests run separately against a disposable installation with sample data. [Validation](docs/public-guide.md#validation) · [Local frontend development](docs/public-guide.md#local-frontend-development-optional)

- **Source** — [API](src/backend/Sddp.Api/) · [Web client](src/frontend/packages/web/) · [Database scripts](scripts/db/README.md)
- **Documentation** — [Public guide](docs/public-guide.md) · [Free edition scope](docs/public-guide.md#free-edition-support-scope) · [Artifact generation](docs/public-guide.md#artifact-generation-scope) · [Changelog](CHANGELOG.md)
- **Contributing** — [Issues and suggestions](https://github.com/yang-gyunam/sddp/issues) · [Report a vulnerability privately](SECURITY.md) · [Third-party notices](NOTICE)

## Feature demos

### Conversations and requirements

![Opening a project conversation and following its link to a requirement](docs/assets/readme/05-conversations-and-requirements.gif)

### Spec reviews and versions

![Comparing a specification with its source requirement and reviewing version history](docs/assets/readme/06-spec-reviews-and-versions.gif)

### Diagrams and documents

![Comparing diagram revisions and opening a specification in document view](docs/assets/readme/07-diagrams-and-documents.gif)

### Tasks and traceability

![Following a task into Effort and opening a related specification in Traceability](docs/assets/readme/08-tasks-and-traceability.gif)

### Git File Viewer

![Browsing a repository file and opening its related project records](docs/assets/readme/09-git-file-viewer.gif)

### Project knowledge

![Looking up glossary terms and searching project knowledge](docs/assets/readme/10-project-knowledge-and-search.gif)
