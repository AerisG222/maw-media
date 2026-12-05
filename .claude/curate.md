# curate checks for maw-media

Repo-specific drift checks for `/curate` (from `maw-agent-skills`), on top of its
general steps.

- `src/db-postgres/design.mmd` vs `src/db-postgres/tables/*.sql` - every table,
  column, primary / unique key and foreign key, and every table in exactly one
  `class ... <area>` line. Update the diagram if needed, then try
  `python3 src/db-postgres/gen-area-diagrams.py`; if rendering is unavailable, say so.
- `src/db-postgres/deploy.sh` queue vs the `.sql` files on disk - every file queued
  exactly once, nothing queued that is missing.
- `docs/*.md` - each has a `Status` / `Last updated` header; check it and the
  content (routes, parameters, rules) against commits in the window that touched
  the feature.
- SQL comments are the primary record of *why* in this repo - prefer promoting a
  schema or function fact into a comment there over `docs/` or `CLAUDE.md`.
