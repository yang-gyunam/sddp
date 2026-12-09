# SDDP v0.11.1 — Free Edition

## API security update

- Rebuild the Free API image from this release to run ASP.NET Core 10.0.16. This fixes a SignalR issue that could leave resources in use after a WebSocket disconnected (CVE-2026-133299).
- Use .NET SDK 10.0.405 for source builds. It fixes NuGet package source mapping across system locales (CVE-2026-136567). [Microsoft release notes](https://github.com/dotnet/core/blob/main/release-notes/10.0/10.0.16/10.0.16.md)

## Installation and recovery

- Build and install the operations CLI from the same release as the API and web. The installation examples read the CLI package version from the release source.
- Choose a source archive or Git tag from GitHub Releases for a fresh deployment.
- Backups preserve the running deployment's Compose file order, including site overrides used to prepare recovery.

## Installation and upgrades

- For a new deployment, follow the [Free installation guide](docs/public-guide.md#install-sddp-free). Use its production Compose example to keep the API, PostgreSQL and Redis off host ports and set Redis authentication.
- If the database is already initialized, use the [restart instructions](docs/public-guide.md#quick-start-docker-only). Before upgrading, [back up the database, configuration and application data](docs/public-guide.md#preserve-files-when-upgrading).

See the [changelog](CHANGELOG.md) for the full changes.
