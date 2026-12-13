"""Carry a save (or craft files) over to Homestead 0.4.0, where the internal names lost the WOLF prefix.

Homestead 0.4.0 renamed parts (WOLF_Depot -> Homestead_Depot; in saves and craft files WOLF.Depot -> Homestead.Depot),
part modules, scenarios and the difficulty settings class (WOLF_X -> Homestead_X) and localization keys
(#autoLOC_USI_WOLF_X, #LOC_USI_WOLF_X, #autoLOC_WOLF_X -> #LOC_Homestead_X). A save written by 0.3.0 or older
loses its Homestead vessels, depots and settings in 0.4.0 unless it is carried over first.

Usage (the game must be closed — the script checks):
    python rename_save.py --backup DIR PATH [PATH ...]     PATH: a save folder (all .sfs and .craft inside) or a file
    python rename_save.py --dry PATH [PATH ...]            only show what would change

Every file is checked before anything is written; any problem stops the script with exit code 1 and nothing changed:
- a path that does not exist, or the game running;
- a save already opened in 0.4.0 before it was carried over: it has both the old and the new scenario or settings
  node (KSP kept the unknown old node and added an empty new one). Renaming would leave two copies of the same
  scenario, and the vessels with old-name parts were already deleted at that load — restore the file from before
  0.4.0 and carry that over instead;
- a backup that would be the file itself, or that already holds a different file (two files with the same backup
  name, a backup folder reused for another save).
Then every changed file is copied to DIR (DIR/<folder name>/<path inside the folder>; for a file argument,
DIR/<parent folder name>/<file name>) and rewritten through a temporary file, byte for byte except the renamed
names (line ends and encoding stay as they were). Files inside DIR are never read as input. A file already
carried over has nothing to rename and is skipped, so a second run changes nothing.
"""
import argparse
import os
import re
import shutil
import subprocess
import sys
from collections import Counter
from pathlib import Path

RULES = [
    (re.compile(rb"#autoLOC_USI_WOLF_"), b"#LOC_Homestead_"),
    (re.compile(rb"#LOC_USI_WOLF_"), b"#LOC_Homestead_"),
    (re.compile(rb"#autoLOC_WOLF_"), b"#LOC_Homestead_"),
    # parts in saves and craft files: WOLF.Depot, WOLF.Cargo.Kontainer.125 (KSP writes _ as .)
    (re.compile(rb"\bWOLF\.(?=[A-Za-z0-9])"), b"Homestead."),
    # modules, scenarios, settings: WOLF_DepotModule, WOLF_ScenarioModule, WOLF_GameParameters
    (re.compile(rb"\bWOLF_(?=[A-Za-z0-9])"), b"Homestead_"),
]
# A save opened by 0.4.0 before the rename holds both nodes of one of these pairs.
BOTH_NAMES = [
    ("WOLF_ScenarioModule", re.compile(rb"name = WOLF_ScenarioModule\b"), re.compile(rb"name = Homestead_ScenarioModule\b")),
    ("WOLF_CrewTransferScenario", re.compile(rb"name = WOLF_CrewTransferScenario\b"),
     re.compile(rb"name = Homestead_CrewTransferScenario\b")),
    ("WOLF_GameParameters", re.compile(rb"(?m)^\s*WOLF_GameParameters\s*$"),
     re.compile(rb"(?m)^\s*Homestead_GameParameters\s*$")),
]
SUFFIXES = {".sfs", ".craft"}


def game_running():
    if os.name != "nt":
        return False
    r = subprocess.run(["tasklist", "/FI", "IMAGENAME eq KSP_x64.exe", "/NH"], capture_output=True, text=True)
    if r.returncode != 0:
        sys.exit("could not ask Windows whether KSP is running (tasklist failed); close the game and retry")
    return "KSP_x64.exe" in r.stdout


def inside(path, folder):
    try:
        path.relative_to(folder)
        return True
    except ValueError:
        return False


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("paths", nargs="+", type=Path)
    g = ap.add_mutually_exclusive_group(required=True)
    g.add_argument("--backup", type=Path, help="folder for the originals of changed files")
    g.add_argument("--dry", action="store_true")
    a = ap.parse_args()

    problems = []
    missing = [p for p in a.paths if not p.exists()]
    if missing:
        sys.exit("no such path: " + ", ".join(map(str, missing)))
    if not a.dry and game_running():
        sys.exit("KSP is running: it would write the save back over the carried-over one. Close the game first.")
    backup = a.backup.resolve() if a.backup else None

    plan = []          # (file, new bytes, backup copy)
    copies = {}        # backup copy -> file it is for
    total = Counter()
    for root in a.paths:
        root = root.resolve()
        if backup and (root == backup or inside(root, backup)):
            problems.append(f"{root} is inside the --backup folder {backup} - choose a backup folder outside the save")
            continue
        files = [root] if root.is_file() else sorted(
            p for p in root.rglob("*") if p.is_file() and p.suffix.lower() in SUFFIXES)
        for f in files:
            if backup and inside(f, backup):
                continue
            data = f.read_bytes()
            new = data
            counts = Counter()
            for rx, rep in RULES:
                new, n = rx.subn(rep, new)
                counts[rep.decode()] += n
            if new == data:
                continue
            both = [name for name, old, nw in BOTH_NAMES if old.search(data) and nw.search(data)]
            if both:
                problems.append(f"{f}: already opened in Homestead 0.4.0 before the rename (both the old and the new node of "
                                f"{', '.join(both)}); "
                                f"restore it from before 0.4.0 and carry that over")
                continue
            copy = None
            if backup:
                copy = (backup / root.name / f.relative_to(root)) if root.is_dir() else (backup / root.parent.name / f.name)
                if copy.resolve() == f:
                    problems.append(f"{f}: its backup would be the file itself - choose a --backup folder outside the save")
                    continue
                if copies.get(copy, f) != f:
                    problems.append(f"{f} and {copies[copy]} would share the backup {copy} - carry them over separately")
                    continue
                copies[copy] = f
                if copy.exists() and copy.read_bytes() != data:
                    problems.append(f"{f}: {copy} already holds another file's original - use another --backup folder")
                    continue
            plan.append((f, new, copy))
            total.update(counts)
            print(f"{f}: " + ", ".join(f"{k} {v}" for k, v in counts.items() if v))

    if problems:
        print("\nNothing changed:", *problems, sep="\n  ", file=sys.stderr)
        sys.exit(1)
    if a.dry:
        print(f"would change {len(plan)} files: " + ", ".join(f"{k} {v}" for k, v in total.items()))
        return

    for f, new, copy in plan:
        if not copy.exists():
            copy.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(f, copy)
        if copy.read_bytes() != f.read_bytes():
            sys.exit(f"copy of {f} differs from the file; it and the files after it are not changed")
        tmp = f.with_name(f.name + ".homestead-tmp")
        tmp.write_bytes(new)
        os.replace(tmp, f)
    print(f"changed {len(plan)} files: " + ", ".join(f"{k} {v}" for k, v in total.items()))


if __name__ == "__main__":
    main()
