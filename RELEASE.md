# SDDP v0.12.0 — Free Edition

## Project activity calendar

- Explore daily activity on the project Dashboard for the last 12 months or a calendar year.
- Select a day in the heat map to open its results in a separate Project Search tab. The count includes only items you can read.
- Switch to the 3D view to compare busy days from four angles.

## Project limits and editing

- Each tenant can have up to 10 unarchived projects, including up to 5 Active projects. Check capacity in **Settings → System → Projects**.
- Owners can initialize a project without adding another member. Administrators can discard a Planning project.
- Only Active projects accept content changes. Other project pages explain how to resume editing.

## Reconnection and browser updates

- After a long outage, the app rejoins the open conversation and reloads missed messages.
- Older notification requests no longer overwrite newer alerts or read status.
- The browser checks for a new app on each visit. Static files now carry the same security headers as the entry page.

## API security

- The API uses `Microsoft.Bcl.Cryptography` 10.0.16 to address CVE-2026-128145 and the `NU1903` restore failure in v0.11.3.

## Installation and upgrades

- For a new installation, follow the [Free installation guide](docs/public-guide.md#install-sddp-free).
- To upgrade from 0.11.x, stop writes and [back up the database, configuration and application data](docs/public-guide.md#preserve-files-when-upgrading).
- [Apply V037 as the migration owner](scripts/db/README.md#project-status-writes-0120). Planning projects with content become Active, even if the tenant exceeds the limit. Initialization and reopening require fewer than 5 Active projects.
- [Rebuild and restart the API and web app together](docs/public-guide.md#upgrade-free-011x-to-0120). Reload each browser once.

See the [changelog](CHANGELOG.md) for the full changes.
