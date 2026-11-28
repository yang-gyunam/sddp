# v0.8.1 (Free Edition)

## Specifications

- Add structured acceptance conditions to a specification and check them during review.
- Choose a rejection category and see the latest rejection on the specification.
- A conflicting edit returns HTTP 409 so a newer revision is preserved.

## Sessions and project access

- Changing your password keeps your current session signed in and prevents other sessions from renewing.
- An administrator password reset prevents the affected user's existing sessions from renewing.
- Removing or deactivating a project member clears cached membership on the API instance that handled the change. Other API instances can retain cached membership until it expires, with a 30-second cache lifetime.

## Conversations

- Large conversation lists load with less work on the server.
- The latest message time, direct message preview, and unread badge are calculated together.
- Deleted messages no longer count toward unread badges in the starred list.

## Upgrade precautions

- For a new installation, follow the [Docker quick start](docs/public-guide.md#quick-start-docker-only).
- When upgrading from Free 0.8.0, stop writers, back up the database and API files together, and apply V030 and V032 in a single transaction before starting the updated API. Follow the [upgrade guide](docs/public-guide.md#upgrade-from-free-080).
- Update the API and frontend together, check that `/health` returns 200, and sign in again once.

See the [changelog](CHANGELOG.md) for details and the [Free edition guide](docs/public-guide.md#free-edition-support-scope) for edition scope.
