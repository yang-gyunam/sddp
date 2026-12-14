# Changelog

All notable changes to this project will be documented in this file.

## [v0.12.0] - 2026-12-15

### Security and dependencies

- Updated `Microsoft.Bcl.Cryptography` to 10.0.16 for CVE-2026-128145. This also resolves the `NU1903` error when restoring the API.
- Aligned Entity Framework Core, the updated `Microsoft.Extensions.*` packages and `System.Security.Cryptography.Xml` with .NET 10.0.16.
- Extended the content security policy and other browser security headers to scripts, styles, fonts and icons.

### Project management

- Tenants can have up to 10 unarchived projects. Existing projects remain available above the limit. Creating another returns `PROJECT_LIMIT_EXCEEDED`.
- **Settings → System → Projects** shows remaining capacity. The sidebar loads badges and permissions in groups of 50 projects.
- Administrators can discard a Planning project. Its tabs close and its code stays reserved.
- Owners can initialize a project without another member. Each tenant can have up to 5 Active projects.
- Content changes require an Active project. Settings remain editable in Planning and Active, and membership can change until archival.

### Project activity and search

- The Dashboard shows the last 12 months or a selected year in the browser’s time zone.
- Selecting a heat map day opens a separate search tab with the items you can read, including completed tasks and Knowledge revisions.
- Creating and completing a task on the same day counts once. Creating and editing a Knowledge page that day counts each visible save.
- The summary shows total activity, the busiest day and streaks. Wider panels also support a rotating 3D view.
- Project Search labels and errors, Knowledge history dates and backup dates now appear in English.

### API changes

- Use `GET /api/projects/quota` for capacity and `GET /api/projects?include=summary` for badges and permissions.
- Use `DELETE /api/projects/{id}` to discard a Planning project. Content writes outside Active return `409 PROJECT_NOT_ACTIVE`.
- `GET /api/projects/{projectId}/activity-calendar` accepts `from`, `to` and `timeZone` for up to 366 days.
- Project Search accepts `activityDate` with `timeZone` and optional `q`. Omitting both text and date returns HTTP 400 with `VALIDATION_ERROR`.

### Fixed

- After loading the example data, Docker setup now suggests signing in as `minjun.park`, an account included in the Free test seed.
- The app rejoins an open conversation after a prolonged outage and reloads missed messages. Polling continues if rejoining fails.
- Late notification responses no longer erase newer alerts or undo read status.
- Keyboard navigation skips statistics without actions. Browser resize notices no longer replace the page with an error screen.
- Browsers revalidate the entry page on each visit. Only hashed assets and versioned fonts receive a one-year cache lifetime.

### Installation and upgrades

- Use the [Free installation guide](docs/public-guide.md#install-sddp-free) for a new database.
- Before upgrading from 0.11.x, stop writes and [back up the database, configuration and application data](docs/public-guide.md#preserve-files-when-upgrading).
- [Apply V037](scripts/db/README.md#project-status-writes-0120) as the migration owner. Planning projects with content become Active. If the tenant reaches or exceeds 5 Active projects, reduce the count below 5 before initializing or reopening another.
- [Rebuild and restart the API and web app together](docs/public-guide.md#upgrade-free-011x-to-0120), then reload each browser once.
- For a custom nginx configuration, adopt the updated entry page, asset caching and header rules from [nginx.conf](src/frontend/packages/web/nginx.conf). Header inheritance requires nginx 1.29.3 or later.

## [v0.11.3] - 2026-12-10

### README feature demos

- Tap a feature to scroll to its demo within the README.
- Browse all six GIFs together at the end of the page.
- View the demos directly in the README on mobile browsers.

## [v0.11.2] - 2026-12-10

Published as a source tag only. This version has no GitHub Release; v0.11.3 includes these changes.

### Effort

- Keep dates, Hours and Status aligned in a shared weekly grid. Dates and weekdays switch between one and two lines based on the width of the detail panel.
- Display logged and allocated hours as `6 / 12` under **Status (h)**, with long ratios breaking after the slash.
- Show the reason for a non-working date on hover or keyboard focus. The tooltip fits inside split panels and uses a light background in dark mode.
- Align the counts under member names, keep the Allocation Conflicts control visible in narrow panels, and mark daily conflicts with an orange dot above the Hours bars.

### Feature demos

- Open an animated demo from each feature in the README table.
- Follow a task into the updated Effort screen and then to a related specification in Traceability.
- Mouse movement and click indicators show which controls are used in the recorded workflows.

## [v0.11.1] - 2026-12-09

### Security

- Update the Free API image to .NET and ASP.NET Core 10.0.16, including the SignalR WebSocket cleanup fix (CVE-2026-133299).
- Pin source and container builds to .NET SDK 10.0.405, which enforces NuGet package source mappings consistently across locales (CVE-2026-136567).
- Update the API's JWT bearer authentication and ASP.NET Core OpenAPI packages to 10.0.16.

### Installation and recovery

- Use the release's version when building the API, web and operations CLI. The install commands read the CLI version from the checked-out source.
- Open the installation files for your chosen version from GitHub Releases or check out that release's tag.
- Include the running deployment's Compose file order in backup and recovery checks so site overrides are preserved.

## [v0.11.0] - 2026-12-08

### Installation and sign-in

- Start a new Free installation from its release directory with `sddp-cli install`. Existing users keep their SDDP accounts.
- Supply the initial production administrator password through standard input. Reserve the example users and projects for a localhost trial.
- Setup waits for the web proxy to reach a ready API. If the database was prepared before a later startup failure, restart the services with the existing database.
- The single-host production example removes host port mappings for the API, PostgreSQL and Redis and configures Redis authentication.

### OnBrick and operations

- Follow the OnBrick refund decision from the design-review channel to the approved requirement and printable payment specification.
- Reload the OnBrick SQL in a disposable evaluation database to replace that project's examples. The Make demo target resets all volumes in its Compose project.
- Use the same CLI for project snapshots and backup jobs. Restore from the installation host when the service is offline.

## [v0.10.0] - 2026-12-06

### Security and compatibility

- Check project membership and target visibility when saving new references on specifications, requirements, glossary terms, tasks, and artifacts. Linking a requirement to a specification also checks that the requirement is the current active revision.
- A missing conversation at `POST /api/requirements/{id}/link-conversation` or a missing requirement at `POST /api/specs/{id}/link-requirement` returns HTTP 400 with `VALIDATION_ERROR`. Clients that branch on `errorCode` should update their previous `LINK_ERROR` handling.
- Project details and the primary flow support existing artifacts without a template version. Forms, the artifact API, and YAML and Markdown imports now accept `Controller` and `Middleware` and preserve those names on export.
- Disable custom HTML attributes in Markdown rendered by Doc and update the web application's DOMPurify dependency to 3.5.0. [DOMPurify release notes](https://github.com/cure53/DOMPurify/releases/tag/3.5.0)
- Update the Redis and Gitea images to Alpine OpenSSL `3.5.10-r0` and the Redis image to BusyBox `1.37.0-r21`. [Alpine security database](https://secdb.alpinelinux.org/v3.22/main.json) · [OpenSSL release notes](https://www.openssl-library.org/news/openssl-3.5-notes/)
- The API no longer attempts GSSAPI (Kerberos) encryption first when it opens a PostgreSQL connection. When reverse DNS lookup of the database address was slow, that attempt could block server threads for several seconds and delay all requests. If your PostgreSQL server uses GSSAPI encryption, set `GSS Encryption Mode=Prefer` or `Require` in `ConnectionStrings__DefaultConnection`, or set `PGGSSENCMODE`, before upgrading. [Npgsql security settings](https://www.npgsql.org/doc/security.html)

### YAML and Markdown

- Export specifications, requirements, glossary terms, tasks, tracked artifacts, and Knowledge pages as versioned YAML or Markdown. Conversion preserves supported structured fields, significant text, and versioned references.
- Fill create and edit forms from YAML. A new Knowledge page can include its title, slug, tags, and body in the initial save.
- Open **Import** from the detail menu to preview changes. Validation reports unsupported schema versions and invalid fields before saving.
- Refresh the preview if the underlying record changes. If an import updates a specification or requirement you are editing, the editor preserves your draft and blocks a stale save.
- Trim leading and trailing whitespace from new or changed artifact paths before validating and saving them relative to the project's artifact root.

### A4 documents

- Open **Doc** from the detail menu for specifications, requirements, glossary terms, tasks, artifacts, Knowledge pages, diagrams, files, and Effort reports.
- Use the table of contents and page numbers to navigate. Reopening the same document returns to its tab. A different requested version or Effort period opens a separate tab.
- Print the A4 layout and page breaks shown on screen. Print styles apply only to the active Doc view.
- The web image bundles Pretendard, D2 Coding, and Intel One Mono with their font notices and licenses. [Third-party notices](NOTICE)

## [v0.9.0] - 2026-12-03

### Security

- Update the Alpine images to Nginx 1.31.10 for the web and Redis 7.4.12.
- Base the database image on Ubuntu 24.04 with PostgreSQL 16.16 and pgvector 0.8.7 from the PostgreSQL APT repository. [Move PostgreSQL to the Ubuntu 24.04 image](scripts/upgrade/README.md#move-postgresql-to-the-ubuntu-2404-image)
- Update `ws` on both supported version lines and `cross-spawn` in development tools to address WebSocket denial of service and Windows command injection advisories. [WebSocket advisory](https://github.com/websockets/ws/security/advisories/GHSA-37g9-w4hg-h9qr) · [Windows advisory](https://github.com/moxystudio/node-cross-spawn/security/advisories/GHSA-ghv9-86vm-4v8m)
- Update the optional Gitea tools profile to 28.4.0 and remove the unused SQLite command-line tool from the running container. Back up Gitea data and configuration before upgrading. [Upgrade guide](docs/public-guide.md#upgrade-free-08x-to-090)
- Build the CPU-only Whisper image locally with FFmpeg 9.1 and pinned Python dependencies. Reuse the existing model volume. [Speech-to-text setup](docs/public-guide.md#quick-start-docker-only)

### Server configuration and availability

- Check the effective API configuration before startup with `--check-server-config` and enforce the reviewed fingerprint with `--require-config-fingerprint`.
- Return HTTP 503 from `/health` when the API cannot authenticate to or reach Redis.
- Store login rate limits and conversation presence in Redis. Free supports a single API instance with Docker Compose.
- Start a new Docker installation with `make docker-setup`. The app status bar shows `FREE` next to the version. [Docker quick start](docs/public-guide.md#quick-start-docker-only)

### Project access and background work

- Check active project membership in PostgreSQL and apply access changes to open hub connections.
- Claim pending events in PostgreSQL before dispatch and use stable delivery IDs to suppress repeated notifications on supported paths.
- Store scheduler triggers in PostgreSQL so scheduled work survives an API restart.

### Backup, recovery, and snapshots

- Use the host backup tools to capture a consistent generation, verify a restore, and store or recover an encrypted offsite copy. [Host backup and recovery](scripts/upgrade/README.md)
- Reapply recorded privacy changes and access revocations before reopening a restored installation.
- Request server backups and restore verification from System Settings or `sddp-cli backup`. The host worker can continue with the API offline.
- Run `sddp-cli backup restore` on the recovery host to restore from a local backup generation or a remote backup receipt while the original API is offline. [Recover on a separate host](scripts/upgrade/README.md#recover-on-a-separate-host)
- Use `sddp-cli snapshot` to list, create, and restore project snapshots through the same API as Project Settings. Restoring requires confirmation and creates a safety snapshot first.

### Upgrades and compatibility

- Upgrade from the Free 0.8.1 schema in a maintenance window. Stop the old API and workers before applying V034. Free minimum installations on one host can use the supplied [writer fence checker](scripts/upgrade/README.md#fence-a-free-minimum-installation-on-one-host). Take a new backup after reopening and reapplying the fence. [Free 0.9.0 upgrade](docs/public-guide.md#upgrade-free-08x-to-090)
- Move the database with `scripts/upgrade/transition-postgres.py` before applying V034. The Compose file uses the new volumes `postgres_ubuntu_data` and `postgres_ubuntu_tablespace` and keeps the old volumes unchanged for rollback. The new database image refuses to start on a data directory created by the old image.
- Backups record `installedRelease.schemaVersion` and `database.sizeBytes`. The existing `release` field still names the version of the backup tools.
- Set `SDDP_REQUIRED_SCHEMA_VERSION=34` on candidate APIs and renew the approved configuration fingerprint before reopening traffic.
- During later sequential upgrades, older senders can omit delivery IDs and some notifications can appear more than once.

## [v0.8.1] - 2026-12-01

### Specifications

- Add structured acceptance conditions to specifications, with an editor in the specification form and a checklist in the review workflow.
- Record a category when rejecting a specification, and keep the most recent rejection on the specification.
- Refuse to edit an expired specification version, or to save over a newer version, with HTTP 409 instead of overwriting it. Requests may send `expectedVersion`; requests that omit it keep working.
- Stop the specification Generation action from naming a command-line tool that the Free edition does not include.

### Sessions and project access

- Keep the current session after a password change and prevent other sessions from renewing.
- Prevent a user's existing sessions from renewing after an administrator resets their password.
- Clear cached membership on the API instance that removes or deactivates a project member. Other instances can retain the cached membership for up to 30 seconds.

### Conversations

- Count messages in the database so list requests read less message data.
- Read the list timestamp, direct message preview, and unread count together.
- Exclude deleted messages from unread counts in the starred list.

### Upgrades and compatibility

- Apply V030 and V032 in a single transaction before starting the updated API. Both add a nullable column to `specs`. Until both columns exist, `/health` returns HTTP 503 and names the missing migration. [Upgrade from Free 0.8.0](docs/public-guide.md#upgrade-from-free-080)
- Sign in again once after upgrading. Sessions created by an earlier version cannot renew.
- Treat `AIAgent` as a system role in the API schema. Free installations do not assign this role.

## [v0.8.0] - 2026-11-25

### Git File Viewer

- List immediate files and subfolders when a folder is selected.
- Show the full folder path, entry type and size, SDDP ownership, and the Git author of the last change at the selected revision.
- Open matching SDDP profiles through avatars. Keep the Git author name visible when no profile matches.

### Conversations and preferences

- Put Send below the text field in Channel and direct message composers.
- Add a sound preference and a status-bar speaker control.
- Play or stop browser read-aloud on supported content, including conversation messages.

### Security and upgrades

- Measure successful authenticated reads of Files, Artifact source content, Specs, Conversations, and project search by response bytes and request count.
- Record a warning when a user crosses a configured per-project or overall threshold. Warnings omit response content, file paths, and search terms.
- Report the same 0.8.0 version in the API and web application.
- Free 0.7.0 databases require no new migration. For older versions, apply outstanding Free migrations through [V027](scripts/db/README.md#project-search). [Upgrade precautions](RELEASE.md#upgrade-precautions)

## [v0.7.0] - 2026-11-23

Project Search and Service Health are included by default in Free and Pro.

### Project Search and Service Health

- Search all 12 menus of the selected project. Results and menu counts respect project, item and private conversation access.
- Combine terms with AND, OR, quoted phrases and parentheses. Filter by menu or field and sort by relevance or last update.
- Load 10 matches at a time and open read-only details. Search committed file paths and previewable text, then open a matching revision and line.
- Check each configured service in **Overview**, including its status, probe and duration when available. Refresh on demand or wait for the next one-minute check.
- Use **Timeline** to review up to 12 observations while the view is open. Filter by service or status change and expand readings to see failures, recoveries and refresh gaps.

### Installation and upgrade

- New installations create the search tables and indexes during normal database provisioning.
- Back up the database and API files together before upgrading and rehearse on a restored copy. [Backup and recovery](docs/deploy/api-data.md)
- Apply outstanding migrations, then run [V027](scripts/db/README.md#project-search) with the migration role before starting the updated API and web app.
- The first file search indexes the configured Git revision. Later searches refresh the index when that revision changes.

## [v0.6.1] - 2026-11-19

### Security and upgrades

- Pin the API container to the official multi-platform ASP.NET Core and .NET
  10.0.15 image digest.
- Report the same release version in the API and web application.
- Follow the [upgrade guide](docs/public-guide.md#preserve-files-when-upgrading)
  for V025, which adds weekly statistics consent storage.
- Replay recorded deletions and clear restored statistics consent before reopening
  an installation. [Recovery guide](docs/deploy/api-data.md#restore-a-backup-safely)

### Diagrams

- Fix Diagram draft switching, automatic refresh with a saved display order,
  canceled type selection, and a history comparison that could reopen after saving.
- Correct Mermaid Class parameter source locations and keep readable V1 revisions
  available when another stored revision is corrupt.
- Preserve unapplied YAML during file import, refresh source previews after draft
  edits, and accept ordinary State event names beginning with `entry` or `exit`.
- Use saved origin selections and labels when refreshing an unedited derived diagram.
- Keep readable drafts if saving or comparing revisions is denied. Clear a draft
  when the details view loses access.

### Weekly statistics

- Fail API readiness when consent storage or database grants are missing. Continue
  delivering other tenants' reports when one delivery fails.
- Keep stored statistics consent withdrawable when the recipient changes or is
  removed. Keep UTC report weeks stable across PostgreSQL session time zones.
- Include recorded delete activity in weekly totals and forward optional recipient
  settings from Compose to the API.

## [v0.6.0] - 2026-11-18

### Diagrams

- Add the project Diagrams menu, searchable lists with a type filter,
  saved diagram details and links between diagrams and related items.
- Create Flowchart, Sequence, Class, State, ERD and C4 Context/Container diagrams.
  Use Canvas or Table view, drag nodes from the palette, connect them, rename on
  double-click and resize with live previews. Connections follow resized nodes.
  The canvas supports undo, redo, zoom and fit.
- Import or export validated SDDP YAML as text or a file. Preview the supported
  Mermaid subset, review ambiguous input and retain source metadata. Visual edits
  mark the original source as stale. Mermaid export of edited diagrams is unavailable.
- Build a snapshot from selected project items and current relationships. Refresh
  previews without saving. Saving checks whether source items are still readable.
- Save immutable revisions and compare them in Visual, YAML or Source view, including
  removed elements and differences in semantics, presentation and provenance.
  Preserve conflicted drafts and prompt to save before leaving with unsaved edits.

### Project access

- Primary Flow and Traceability Map enforce project and private conversation read
  permissions. Hide unreadable references, keep independently readable items
  visible and count only visible results.
- Apply separate permissions for reading, creating and updating diagrams.
- Include diagrams in relationship search and filter inaccessible endpoints while
  preserving stored entity type values.

### Compatibility and upgrades

- V021 adds shared diagram and revision storage, and V022 synchronizes built-in role
  permissions. [Migration guide](scripts/db/README.md#diagram-storage-and-permissions)
- V023 enables schema2 for the opt-in V2 API. Existing schema1 documents and
  history stay readable. An explicit V2 save upgrades a document.
- V024 adds a diagram fingerprint for list reads.
- V1 lists skip corrupt models. V1 clients receive HTTP 409
  `UNSUPPORTED_MODEL_SCHEMA` for schema2 documents after access checks.

## [v0.5.1] - 2026-10-23

### Knowledge editor

- Improve shared rich-text typography with 16px body text, 24px line height,
  8px paragraph spacing and consistent headings and lists in Knowledge views.
- Restore the saved Knowledge body immediately after discarding edits and avoid
  spurious unsaved-change state when reopening the editor.
- Preserve ordered-list numbering types and table-cell alignment through save and
  reopen, alongside start numbers, nested lists, column widths and merged cells.
  Unsupported attribute values remain rejected.

### Security and deployment

- Patch the Monaco DOMPurify dependency and refresh compatible Vite, Storybook and
  Vitest dependencies to address newly reported security advisories.
- Correct the bundled Gitea API origin to container port 3000 and allow
  `SDDP_GIT__SERVERURL` overrides for customized installations.
- Specify the API origin when starting the local Vite frontend.
- No application database schema changes or new migrations are introduced in 0.5.1.

### Documentation

- Clarify destructive OnBrick seeding, fresh-database provisioning limits, test
  side effects and the separate default-credential guards.
- Update the public introduction for Files and mark Aspire as optional in setup instructions.
- Refresh the README and animated walkthroughs, and document the included test paths,
  commands and limited coverage without implying full product verification.
- Correct the OnBrick smoke description: it creates and reads back a unique Spec, then
  deactivates it. It does not create a temporary Conversation.

## [v0.5.0] - 2026-10-20

### Git File Viewer

- Browse committed project files and whole-file Git history, with File Info and Git metadata shown separately.
- Follow links to current, authorized Artifacts, Tasks, Specs, Requirements and Conversations.
- Search every committed file name/path, including unopened folders, and open results directly.
- Restore a selected historical commit and its original path after browser reloads; remove revision parameters when returning to the latest version.
- Retain search results after file selection, scroll the selected tree row into view, and copy search state when splitting a tab without coupling subsequent changes.
- Preserve chosen side-panel widths during browser resizing, fit file contents into the remaining space, and keep the panel resize handle usable beside the editor scrollbar.
- Reuse shared compact tree/list patterns, show filenames above parent paths in search, and provide collapse/refresh actions beside the search field.
- Show file-type icons consistently and align both editor scrollbars with the app's rounded appearance and theme.
- Align page, panel and relationship components with the existing UI and preserve file, version, search and expanded folders on the page's Refresh repository action. Browser reloads restore file/version URLs but do not persist search or custom panel widths.
- File editing, branch switching and before/after comparisons are outside this release scope.

### Repository setup and access

- Add repository drafts, connection checks and confirmation in Settings → Project → General. Require confirmation before saving the first file relationship and lock the confirmed repository coordinates.
- Allow public repositories only in the Free edition. Reject authentication token registration and repositories that require authentication on the server.
- Let administrators register project-scoped public GitHub/Gitea connections in System Config and select the connection in project settings.
- Check anonymous GitHub readability during Files access without consuming the provider's metadata API quota on each read.
- Enforce project access restrictions on Artifact source reads, refresh the repository form after Reload, and preserve the current repository configuration during project snapshot restore.
- Provide a transactional, repeatable V016/V017 SQL entrypoint for reviewed upgrades from 0.4.0/0.4.1. See [repository upgrade notes](docs/deploy/repository-050.md).

### Shared interaction

- Replace browser confirmation dialogs with the shared application Modal; cancelling Knowledge archive leaves the item unchanged.
- Add Single Expand and Collapse All to the sidebar's overflow menu when it contains at least two supported panels. Single Expand defaults to off and its preference survives browser reloads.
- Preserve the sidebar's selected expansion state while project panels reload.

### Known limitations

- The 2026-10-20 dependency audit retained seven Moderate npm findings, including two runtime findings, with no High/Critical findings; the NuGet audit reported no vulnerabilities.
- This free source distribution does not include AI/LLM modules or an automatic in-place upgrade bundle.

See [release notes](RELEASE.md) for installation, upgrade precautions and validation scope.

## [v0.4.1] - 2026-10-18

### Security and compatibility

- Update the ASP.NET Core runtime to 10.0.13 with a pinned image digest.
- Update ProseMirror and affected transitive dependencies within the existing package ranges.
- Keep shared conversation and snapshot integration compatible with the Free edition, including disabled AI UI adapters.
- Verify public builds, tests, fresh-database/API behavior and edition boundaries locally.

### OnBrick corrections

- Initialize the sample artifact/glossary audit owners and empty glossary lists and provide a scoped, idempotent repair for existing OnBrick data that causes project detail HTTP500.
- Fix required Spec input, unique test data and Channel loading/accessibility selectors.
- Require both real OnBrick smoke tests and project statistics/legacy repair checks in the release gate.

### Known limitations

- The 2026-10-18 dependency audit retained seven Moderate findings, including two runtime findings, with no High/Critical findings.
- This free source distribution does not include AI/LLM modules or an automatic in-place upgrade bundle.

See [release notes](RELEASE.md) for installation, upgrade precautions and validation scope.

## [v0.4.0] - 2026-10-03

### Fixed

- Improved browser back/forward navigation and multi-panel item URLs across project menus.
- Corrected related-item links, dark-theme surfaces and theme indicators.
- Standardized list row heights and aligned frontend/API version reporting.

### Security and distribution

- Updated the transitive devalue dependency to 5.9.4.
- Kept the public edition free-only, excluding AI modules, model services and AI settings.
- Corrected provisioning guidance and the limited public unit-test commands.

See [release notes](RELEASE.md) for installation, upgrade precautions and known limitations.

## [v0.3.0] - 2026-09-13

### Security

- Strengthened tenant isolation and project-scoped permissions.
- Restricted private conversation references and notifications to eligible members.
- Made refresh-token rotation atomic and kept sessions bound to the selected tenant.
- Added single-use invitations and enforced conversation membership revocation in real time.
- Updated editor dependencies with security fixes.

### Reliability and UI

- Improved Knowledge editing, conflict handling, and unsaved draft preservation.
- Corrected profile fields and added loading feedback to Artifact pages.
- Improved notification retries and failure reporting.
- Added persistent API storage for artifact descriptors and Git working directories.
- Fixed public Docker builds and release version reporting.
- AI/LLM integration and artifact generation remain unavailable in this release.

### Upgrading from v0.2.0

- Back up the database and API files before upgrading.
- Preserve existing container files: [API data preservation](docs/deploy/api-data.md).
- Upgrade the API and frontend together; stop all older API instances first.
- Existing sessions may require signing in again; pending invitations must be issued again.
- Multi-tenant login may return `409 TENANT_SELECTION_REQUIRED`; the updated UI handles selection.
- Malformed resource IDs return `400 INVALID_ID`.
- Conflicting project headers return `400 PROJECT_SCOPE_MISMATCH`.
- Failed notifications stop retrying after five attempts; operator review is required and delivery may repeat.

## [v0.2.0] - 2026-06-28

### Added
- Speech-to-text message dictation in conversations (local Whisper via `sddp-whisper`, max 60s recording with countdown, Korean/English auto-detect)
- `sddp-whisper` service in `docker-compose.yml` for on-premise transcription

### Fixed
- Windows compatibility: shell scripts now enforce LF line endings to prevent container crash loops on CRLF checkout
- Microphone access allowed for same-origin requests via `Permissions-Policy` header (required for dictation)

## [v0.1.0] - 2026-03-12

### Added
- Conversation system (Channel, Forum, DirectMessage)
- Spec lifecycle management (Draft → InReview → Approved → Locked)
- Requirement tracking with priority levels
- Sign-off workflow with SLA monitoring
- Glossary term management
- Relationship & dependency tracking
- Entity metadata schema definition
- Audit logging
- Role-based access control (7 roles, 31 permissions)
- Multi-tenant, multi-project support

### Architecture
- Backend: .NET 10, Clean Architecture, CQRS with MediatR
- Frontend: Svelte 5 (Runes), monorepo (ui → shell → activities → web)
- Database: PostgreSQL with EF Core + Dapper
- Real-time: SignalR WebSocket hubs
