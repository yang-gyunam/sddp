# SDDP v0.10.0 — Free Edition

## Versioned YAML and Markdown

- Export a specification, requirement, glossary term, task, tracked artifact, or Knowledge page as YAML or Markdown.
- Paste YAML into a create or edit form. To update an existing record from a file, choose **Import** from its detail menu, review the differences, and apply the changes.
- If the record changes after preview, open a fresh preview before applying. An open specification or requirement editor keeps its unsaved draft and blocks a stale save.

## Printable A4 documents

- Choose **Doc** from the detail view’s **…** menu to open the record as an A4 document in a new tab.
- Navigate by section using the table of contents. Print from the browser to keep the page layout and page breaks shown in the Doc tab.

## Installation and upgrades

- For a new installation, follow the [Docker quick start](docs/public-guide.md#quick-start-docker-only).
- When upgrading from Free 0.8.x, complete the database transition and V034 migration first. [Upgrade from Free 0.8.x](docs/public-guide.md#upgrade-free-08x-to-090)
- If your PostgreSQL server uses GSSAPI encryption, set the encryption mode explicitly before upgrading. The API no longer attempts it by default. [Full changelog](CHANGELOG.md)
- Update the API and web together and verify that `/health` returns HTTP 200 before reopening access. API clients that handle link errors should review the two error-code changes in the [full changelog](CHANGELOG.md).
