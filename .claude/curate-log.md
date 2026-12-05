# curate log

Runs of `/curate` (from `maw-agent-skills`; repo checks in `.claude/curate.md`),
newest last. Each entry names the last commit it reviewed; the next run starts
from there. The first entry was made by this repo's earlier `/dream` skill.

## 2026-12-05 - 61c3440

reviewed: 6796712..61c3440 (56 commits, first run - last ~3 months)
- memories: promoted and deleted all three - stats-include-inaccessible-media-by-design (-> comments in media.get_stats / media.get_stats_for_year), timestamp-and-coordinate-tolerances-are-deliberate (-> comments in media.get_categories / media.fix_inaccurate_location), dotnet11-upgrade-waits-on-asp-versioning (#1239 part was already in MawMedia.csproj + Extensions/OpenApi.cs; CS0757 trap -> comment in Directory.Packages.props, moved to CLAUDE.md C# conventions after the user removed the unused entries). MEMORY.md is now empty.
- repo docs: CLAUDE.md + dream SKILL.md - build-diagram.sh was deleted in cfcf8be, point at gen-area-diagrams.py instead
- repo docs: CLAUDE.md - added the drop-the-old-signature convention for function parameter changes (16 funcs follow it)
- repo docs: docs/browse-by-location.md - `t=` media type filter on place listings (373b776) and restricted media refused as covers (9f851d8); Last updated bumped
- checked clean: design.mmd vs tables (no table changes since it was rebuilt), deploy.sh queue vs .sql files, CLAUDE.md paths, docs/media-restrictions.md (no related commits after its 2026-10-07 update)
- for the user: unused PackageVersion entries for Logging.Abstractions / Options - resolved: user removed them
