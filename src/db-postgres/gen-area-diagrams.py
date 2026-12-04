#!/usr/bin/env python3
#
# splits design.mmd into one diagram per area, written to diagrams/design.<area>.mmd.
#
# design.mmd stays the only place the schema is described.  the areas come from its
# own styling block - each `class <tables> <area>` line is one area - so adding a
# table to the master and to one of those lines is all it takes for it to appear
# here.
#
# an area diagram holds that area's tables in full, every relationship touching
# them, and the tables at the far end of those relationships as bare name-only
# boxes.  the bare boxes keep their home area's colour with a dashed border, so it
# reads as "defined elsewhere" without needing a legend.
#
# finally renders design.mmd and each area file to diagrams/*.svg with
# mermaid-cli (via npx).
#
# the outputs are generated - edit design.mmd and rerun this instead.
import re
import subprocess
import sys
from pathlib import Path

here = Path(__file__).resolve().parent
src = here / "design.mmd"
out_dir = here / "diagrams"

text = src.read_text()

fm = re.match(r"^---\n(.*?)\n---\n", text, re.S)
if not fm:
    sys.exit("design.mmd: expected a --- frontmatter block")
frontmatter = fm.group(1)
body = text[fm.end():]

# entity blocks, with any %% comment lines directly above them
entities = {}
order = []
for m in re.finditer(r"((?:^    %%[^\n]*\n)*)^    (\w+) \{\n.*?^    \}\n", body, re.M | re.S):
    name = m.group(2)
    block = m.group(0)
    # drop section divider comments (%% ---- ...) - they belong to the master's layout
    block = "".join(l for l in block.splitlines(keepends=True) if not l.startswith("    %% ----"))
    entities[name] = block
    order.append(name)

rels = re.findall(r'^    ((\w+) \S+ (\w+) : ".*")$', body, re.M)
classdefs = dict(re.findall(r"^    classDef (\w+)\s+(.*)$", body, re.M))

area_of = {}
areas = {}
for tables, area in re.findall(r"^    class ([\w,]+) (\w+)$", body, re.M):
    for t in tables.split(","):
        area_of[t] = area
        areas.setdefault(area, []).append(t)

unassigned = [e for e in order if e not in area_of]
if unassigned:
    sys.exit(f"design.mmd: tables not in any `class ... <area>` line: {', '.join(unassigned)}")

out_dir.mkdir(exist_ok=True)
for stale in out_dir.glob("design.*.mmd"):
    stale.unlink()

for area, tables in areas.items():
    focus = set(tables)
    area_rels = [r for r in rels if r[1] in focus or r[2] in focus]
    refs = sorted({t for _, a, b in area_rels for t in (a, b)} - focus)

    fm_out = re.sub(r"^title: (.*)$", rf"title: \1 - {area}", frontmatter, count=1, flags=re.M)

    lines = [f"---\n{fm_out}\n---\n",
             "erDiagram\n",
             "    %% GENERATED from design.mmd by gen-area-diagrams.py - do not edit\n\n"]

    for e in order:
        if e in focus:
            lines.append(entities[e] + "\n")

    lines.append("    %% relationships\n")
    lines += [f"    {r[0]}\n" for r in area_rels]
    lines.append("\n")

    lines.append(f"    classDef {area} {classdefs[area]}\n")
    for c in sorted({area_of[t] for t in refs}):
        lines.append(f"    classDef {c}_ref {classdefs[c]},stroke-dasharray:5 3\n")

    lines.append(f"    class {','.join(t for t in order if t in focus)} {area}\n")
    for c in sorted({area_of[t] for t in refs}):
        lines.append(f"    class {','.join(t for t in refs if area_of[t] == c)} {c}_ref\n")

    dest = out_dir / f"design.{area}.mmd"
    dest.write_text("".join(lines))
    print(f"{dest.relative_to(here)}: {len(focus)} tables, {len(refs)} referenced, {len(area_rels)} relationships")

# render the full diagram and every area to diagrams/*.svg
for stale in out_dir.glob("design*.svg"):
    stale.unlink()

for mmd in [src, *sorted(out_dir.glob("design.*.mmd"))]:
    svg = out_dir / f"{mmd.stem}.svg"
    print(f"rendering {svg.relative_to(here)}")
    subprocess.run(
        ["npx", "@mermaid-js/mermaid-cli", "-i", str(mmd), "-o", str(svg)],
        check=True,
    )
