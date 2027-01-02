# MawMedia.Publisher

A .NET 11 CLI (Spectre.Console.Cli) that finds the photos and videos in a directory, scales them to AVIF and AV1,
writes SQL, deploys and archives them for media.mikeandwan.us. See `README.md` for the external tools it needs and
how to run it. It runs on the desktop that has the originals, not on the server, and no image contains it.

It was a repository of its own, maw-media-publisher, until 2026-12-31. Its history came with it.

## Running and testing

- `dotnet build -c Release src/MawMedia.Publisher` - the `mmp` alias in the README runs the Release build, so
  a change is not in use until this is run
- `dotnet test --project tests/MawMedia.Publisher.Tests`, and the same for `MawMedia.Processing.Tests`
- Some of the latter read sample media from `~/maw-media-publisher` (`Constants.cs`). They are skipped where that
  directory does not exist, as in ci. Scaling the samples is always skipped,
  because it is a slow manual run.

## Layout

- `Commands/FullProcessCommand.cs`: the whole pipeline (find, then exif, then scale, then SQL, then deploy, then
  archive). It also defines the exit codes and the parallelism limits.
- `Finder/`: finds media. It pairs `abc.NEF` with `abc.dng` and `*.pp3`, assigns slugs and detects file clashes.
- `Sql/`, `Deploy/`, `Archive/`: SQL generation, local or production deploy, and S3 Deep Archive. What was archived is
  then noted in both databases (`archive.sql`, `media.set_media_archived`), so these need that function first.

What it shares with the upload processor is in `src/MawMedia.Processing`, which knows nothing of categories, web
paths or the database:

- `Metadata/`: wraps exiftool and ffprobe. `OutputInspector` validates the scaled outputs.
- `Scale/`: `MediaScaler` makes every scale, with `AvifWriter` (photos and posters), `PhotoScaler` (rawtherapee then
  magick) and `VideoScaler` (ffmpeg with svt-av1).

## Conventions

- Run external tools with `ExecuteWithErrorsAsync` (`CommandExtensions.cs` in `MawMedia.Processing`) so failures report stderr.
- Parse and format numbers and dates with `CultureInfo.InvariantCulture`.
- One file failing is recorded and the others keep going. SQL, deploy and archive are skipped if anything failed.

## Settled decisions (don't revisit without new evidence)

The reasoning and measurements are recorded in comments next to the code.

- AVIF output is 8-bit 4:2:0 only, because Android 17 showed corrupt images at higher bit depths. Photos use q72 and
  posters q62 (`AvifWriter.cs`). The settings were chosen using SSIMULACRA2. avifenc, 4:4:4 and slower speeds gave
  no gain.
- Video is svt-av1 at preset 6, crf 35, with a 240-frame GOP (`VideoScaler.cs`). It was tuned with VMAF.
- Videos up to 1080p are decoded once for all scales. Larger videos are encoded one scale at a time to limit memory.
- DxO PureRAW DNGs are made by hand outside the pipeline. They are used for processing but not archived
  (`MediaFinder.cs`).
- There is no automatic exposure or saturation correction. RawTherapee's default profile already applies the
  auto-matched curve.

## Benchmarking

Full-resolution images (45 MP) cost several GB of memory per job in magick or ssimulacra2. Measure one job before
running jobs in parallel, and keep large scratch data off RAM-backed filesystems.
