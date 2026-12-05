---
name: dream
description: Periodic knowledge curation for this repo - verify, consolidate, promote and prune Claude's private memories, CLAUDE.md, docs/ and the schema diagram against the code as it is now. Run by hand after a feature lands or about weekly.
disable-model-invocation: true
---

# dream

Curate what this project knows about itself so the next session starts from
accurate, well placed knowledge. This is a review pass, not a feature: you change
documentation and memory only, never application code or SQL behaviour, and you
never commit.

## Where knowledge belongs

| kind | home |
| ---- | ---- |
| why one object is the way it is | a comment on that object (SQL file, C# type) |
| how a feature works end to end | `docs/<feature>.md` |
| repo map, commands, conventions | `CLAUDE.md` - short; links out rather than inlining |
| user preferences, unsettled or in-flight decisions | private memory (your memory directory) |

Private memory is the inbox. The goal over time is that it holds only
preferences and work in progress, and everything settled about the project lives
in the repo where every session and every person can see it.

## Steps

### 1. Establish the window

Read `.claude/dream-log.md` (create it if missing). The last entry names the last
commit reviewed. Everything after it is in scope:
`git log --stat <last>..HEAD`. With no previous run, review the last ~3 months.

### 2. Verify private memories

For every memory file:

- Check each concrete claim - file paths, function / table / flag names,
  versions, issue numbers - against the code now. Fix what drifted; delete what is
  no longer true.
- Merge duplicates; tighten anything verbose.
- Keep `MEMORY.md` as an exact one-line-per-file index.

### 3. Promote settled project facts

A memory about the *project* (not the user) that is settled belongs in the repo:

- about one object -> a comment on that object. The comment says *why*, in the
  style of the surrounding comments. A comment-only change to a SQL file is fine:
  every script is re-runnable.
- about a feature -> the relevant `docs/` file.
- a convention or command -> `CLAUDE.md`.

After promoting, delete the memory, or reduce it to the user-facing preference if
one remains (e.g. "check with the user before changing X").

Do not promote anything that names private details (emails, secrets, personal
paths) or that the user has said to keep private.

### 4. Check for drift

Compare each of these to the code, in the commit window first and then broadly
when cheap:

- `src/db-postgres/design.mmd` vs `src/db-postgres/tables/*.sql` - every table,
  column, primary / unique key and foreign key; every table must also appear in
  one `class ... <area>` line. Update the diagram if needed and then try
  `python3 src/db-postgres/gen-area-diagrams.py`; if rendering is unavailable, say so.
- `src/db-postgres/deploy.sh` queue vs the `.sql` files on disk - every file is
  queued exactly once, and nothing queued is missing.
- `docs/*.md` - does the `Status` / `Last updated` header and the content still
  match what the commits in the window did to that feature?
- `CLAUDE.md` - every path, command and convention it states still holds.
  New conventions visible across several recent commits are candidates to add.

Fix documentation drift directly. If the *code* looks wrong (rather than the
docs), do not fix it - list it in the summary for the user.

### 5. Keep it lean

- `CLAUDE.md` loads into every session: keep it under ~150 lines. Move detail
  out to `docs/` and link to it.
- Remove content that restates what the code or git history already says
  plainly.

### 6. Log and report

Append an entry to `.claude/dream-log.md`:

```
## YYYY-MM-DD - <short HEAD sha>

reviewed: <first>..<last sha> (N commits)
- memories: <added / updated / promoted / deleted, one line each>
- repo docs: <files changed and why, one line each>
- for the user: <anything needing a decision, or "nothing">
```

Then tell the user what changed and anything that needs their decision. Leave all
changes uncommitted for them to review.

## Rules

- Verify before you write: never record a fact you have not checked against the
  code in this run.
- Never delete or weaken an existing *why* comment in code; extend it instead.
- Never change code behaviour, and never commit.
- Memories marked as deliberate decisions ("X is intended, don't change it") keep
  their intent wherever they end up.
