# maw-media

The media api behind mikeandwan.us: an ASP.NET Core (.NET 11) minimal api over a
PostgreSQL 19 database where most of the domain logic lives in plpgsql functions.
People and faces are *published into* this database from a separate system,
maw-media-ai - here they are a read-mostly projection, not the system of record.

## Layout

| path | what |
| ---- | ---- |
| `src/MawMedia/` | the api host - `Program.cs`, `Routes/*Routes.cs` (one file per area), auth policies |
| `src/MawMedia.Services/` | repositories (Dapper over `media.*` functions), file stores, upload, zip downloads |
| `src/MawMedia.Services.Abstractions/`, `src/MawMedia.Models/` | interfaces and models shared across projects |
| `src/MawMedia.Authorization/` | scope and static asset authorization handlers |
| `src/MawMedia.Jobs/` | the background jobs, one pass per run: `archive-uploads`, `landmarks`, `location-correction`, `reverse-geocode`. Its own image (`Containerfile.jobs`), run by systemd timers beside the api; `tools/jobs-dev-run.sh <job>` on dev |
| `src/MawMedia.Jobs.ArchiveUploads/` | the archive-uploads pass: a second copy, on aws, of what people upload once it is published - see `docs/content-management.md` section 5.3 |
| `src/MawMedia.Jobs.Landmarks/` | the landmarks pass: finds landmarks near photos from wikipedia / wikidata - see `docs/landmarks.md` |
| `src/MawMedia.Jobs.LocationCorrection/` | the location-correction pass: fixes inaccurate gps locations |
| `src/MawMedia.Jobs.ReverseGeocode/` | the reverse-geocode pass: google's address and points of interest for locations without them |
| `src/MawMedia.Processing/` | scaling, video encoding and reading metadata, by running exiftool, magick and ffmpeg; and what the api and the programs that process uploads say to each other (`Work/`). Its settings were tuned by measurement - see `src/MawMedia.Publisher/CLAUDE.md` before changing one |
| `src/MawMedia.UploadProcessor/` | the program that makes thumbnails and the like from uploads: asks the api for work, wherever it runs, and has no database. Its own image (`Containerfile.upload-processor`), two of them always running beside the api; `tools/upload-processor-dev-run.sh` on dev |
| `src/MawMedia.Publisher/` | the desktop command that scales, publishes and archives photos and videos. Not in any image - see its own `CLAUDE.md` |
| `src/db-postgres/` | the whole schema - see below |
| `tests/MawMedia.Services.Tests/` | integration tests against a real postgres |
| `tests/MawMedia.Processing.Tests/`, `tests/MawMedia.Publisher.Tests/`, `tests/MawMedia.UploadProcessor.Tests/` | unit tests, without a database; those needing sample media are skipped where there is none |
| `deploy/` | ansible playbooks (app, schema, pg-upgrade) - see `deploy/README.md` |
| `tools/` | dev database helpers (`psql-dev.sh`, `db-dev-*.sh`, `pg-image.sh`) |
| `docs/` | feature design docs |

## Commands

- build: `dotnet build maw-media.slnx`
- test: `dotnet test` (Microsoft.Testing.Platform, xunit v3). The fixture runs
  `test-up.sh`, which starts a throwaway podman postgres on port 9876 and deploys
  the schema with `src/db-postgres/deploy.sh`; needs podman and gpg.
- run locally: `tools/db-dev-start.py` starts the dev postgres pod;
  `tools/media-dev-start.sh` (run from `tools/`) loads the dev env file and runs the api
- check the deploy files: `deploy/check.sh` after changing anything in `deploy/` - renders the
  templates and lints the playbooks, without deploying
- ci: `.github/workflows/checks.yml` runs the tests, `dotnet format --verify-no-changes` and
  `deploy/check.sh` on every push; on `main`, `build.yml` publishes the images only if they pass
- schema diagrams: `python3 src/db-postgres/gen-area-diagrams.py` - splits `design.mmd` into
  per area diagrams and renders all of them to `src/db-postgres/diagrams/` (rendering
  uses `npx @mermaid-js/mermaid-cli`, so it needs node)
- the postgres image/version for dev, test, staging and prod all come from
  `pg_major` in `deploy/vars/maw-media.yml` via `tools/pg-image.sh` - change it there only

## Database conventions (`src/db-postgres/`)

- One file per object, named `<schema>.<object>.sql`, under `tables/`, `views/`,
  `funcs/`, `seed/`, `post-deploy/`.
- **Every new file must be added to the ordered `queue` list in `deploy.sh`.** Order
  is dependency order. The foreign keys form a cycle (place -> media -> location ->
  place), which is why `tables/media.place_2.sql` exists - read its header before
  touching place.
- Every script is re-runnable: `CREATE ... IF NOT EXISTS`, `CREATE OR REPLACE`, and
  `DO` blocks that check `pg_indexes` / `pg_constraint` before adding.
- Changing a function's parameters makes `CREATE OR REPLACE` add an overload, so the
  file first drops the previous signature spelled out in full:
  `DROP FUNCTION IF EXISTS media.f(UUID, INTEGER, ...)` - never the bare name, which
  is ambiguous once both exist.
- Changes to an existing table are appended as dated blocks:
  `-- YYYY-MM-DD - begin - <what>` ... `-- YYYY-MM-DD - end - <what>`, with the why.
- Naming: `pk_`, `fk_`, `uq_`, `ix_`, `ck_` + `media_<table>` + `$`-separated
  columns or targets, e.g. `fk_media_face$media_person`.
- Least privilege grants to the `maw_media` role, per table. Tests run as
  `svc_maw_media` precisely so a missing grant fails a test - don't run the code
  under test as `postgres`.
- No triggers anywhere; cross-row invariants are enforced in the writing functions.
- Visibility (what a user may see) is decided in exactly one place,
  `views/media.user_media.sql`; every read path goes through it.
  See `docs/media-restrictions.md`. The one exception is a view only link, which has no user:
  `views/media.link_media.sql`, read only by the `/shared` routes.
- A **group** is who may *see* something, a **role** is what somebody may *do*, and neither
  implies the other. Ability is decided by `media.has_permission` and `media.get_is_admin`.
  See `docs/content-management.md`, sections 2 and 3.
- Write functions that can refuse return an integer status (0 = success) and
  `RAISE NOTICE` the reason - follow that pattern for new ones.
- New ids are uuid v7 (`Guid.CreateVersion7()` / `uuidv7()`).
- The comments in these files are the primary record of *why* - keep them, and
  extend them when behaviour changes.
- When tables change, update `design.mmd` (and its `class ... <area>` lines) and rerun
  `gen-area-diagrams.py`.

## C# conventions

- `TreatWarningsAsErrors`, nullable on, runtime async on (`Directory.Build.props`).
- Central package management: versions live only in `Directory.Packages.props`.
- Don't reference `Microsoft.Extensions.Logging.Abstractions` or `Microsoft.Extensions.Options`
  directly - .NET 11 ships them with the framework, and a direct reference brings
  back a second logging source generator (CS0757). Fix NU1510 by removing the
  reference, never by suppressing it.
- Seal types not designed for inheritance. The build enforces it for non public types (CA1852),
  and that results are used (CA1806) - see the analyzers in `.editorconfig`.

## Knowledge upkeep

Put each piece of knowledge in the closest durable home:

| kind of knowledge | home |
| ----------------- | ---- |
| why one object is the way it is | a comment on that object |
| how a feature works end to end | `docs/<feature>.md` (keep its `Status` / `Last updated` header current) |
| repo map, commands, conventions | this file - keep it short, link out rather than inline |
| user preferences, unsettled decisions | Claude's private memory |

When a session settles something non-obvious, record it in one of these before
finishing. `/curate` (a user-level skill from the `maw-agent-skills` repo)
periodically verifies, promotes and prunes all of this, using this repo's checks
in `.claude/curate.md`; its runs are logged in `.claude/curate-log.md`.

## Commits

Short, lowercase, imperative subject lines (`bump deps`, `seal types that are not
designed for inheritance`). Don't commit unless asked.
