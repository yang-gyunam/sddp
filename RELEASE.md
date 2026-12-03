# v0.9.0 (Free Edition)

## Server setup and health

- Start a new Docker installation with `make docker-setup`.
- Check the effective API configuration before startup and pin an approved configuration fingerprint.
- Readiness detects Redis authentication and connection failures. The app status bar shows `FREE` next to the version.
- Docker Compose builds a CPU-only Whisper service for local dictation. Existing model volumes can be reused. [Speech-to-text setup](docs/public-guide.md#quick-start-docker-only)

## Backup and recovery

- Request a server backup or restore verification from System Settings or `sddp-cli` and follow the same job status in both.
- Restore a local or encrypted offsite backup on a recovery host with `sddp-cli backup restore`, even if the original API is offline.
- Create and restore project snapshots from Project Settings or `sddp-cli snapshot`. Each restore creates a safety snapshot.

## Project access and scheduled work

- Apply project access revocations to open connections.
- Keep scheduled work in PostgreSQL so it survives an API restart.
- Use stable delivery IDs to suppress repeated notifications on supported paths.

## Upgrade precautions

- For a new installation, follow the [Docker quick start](docs/public-guide.md#quick-start-docker-only).
- To upgrade from Free 0.8.x, keep writes fenced while taking the backup and moving PostgreSQL to Ubuntu 24.04. Keep the previous volumes for rollback. [PostgreSQL transition and writer fence](scripts/upgrade/README.md#move-postgresql-to-the-ubuntu-2404-image)
- Apply V034, update the API and frontend together, and check that `/health` returns HTTP 200 before reopening access. Follow the [Free 0.9.0 upgrade guide](docs/public-guide.md#upgrade-free-08x-to-090).

See the [changelog](CHANGELOG.md) for details and the [Free edition guide](docs/public-guide.md#free-edition-support-scope) for edition scope.
