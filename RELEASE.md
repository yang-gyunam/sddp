# SDDP v0.11.0 — Free Edition

## Installation and first sign-in

- Run `sddp-cli install` from the Free release directory to initialize an empty database. Existing users continue to sign in with their SDDP accounts.
- Supply the first production administrator password through standard input. The installer checks API readiness through the web service before reporting success.
- For a localhost trial, load the OnBrick project and follow a refund decision from the discussion to the approved requirement and printable specification.

## Installation and upgrades

- For a new deployment, follow the [Free installation guide](docs/public-guide.md#install-sddp-free-011). Use its production Compose example to keep the API, PostgreSQL and Redis off host ports and set Redis authentication.
- If the database is already initialized, use the [restart instructions](docs/public-guide.md#quick-start-docker-only). Before upgrading, [back up the database, configuration and application data](docs/public-guide.md#preserve-files-when-upgrading).

See the [changelog](CHANGELOG.md) for the full changes.
