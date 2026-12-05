#!/usr/bin/env python3
"""What the rest of the machine did during a perf run (D25), from the files run.ps1 leaves:
machine.csv (typeperf, the whole machine's CPU each second), samples.csv (the app's own CPU), others.csv
(other processes' CPU over the run) and conflicts.txt (builds of another SDAHymns checkout seen).

    tools/perf/machine.py OUTDIR
"""
import csv
import pathlib
import sys


# More build-tool CPU than this during a run (an idle MSBuild node uses none) means a build ran beside it.
BUILD_LIMIT_MS = 1500


def main(out):
    out = pathlib.Path(out)
    others = out / "others.csv"
    cores, wall = 1, 0.0
    users = []
    if others.exists():
        rows = list(csv.reader(others.open()))
        if rows and rows[0][0] == "cores":
            cores, wall = int(rows[0][1]), float(rows[0][3])
            users = [(r[0], int(r[1]), float(r[2])) for r in rows[1:] if len(r) == 3]

    app = None
    samples = out / "samples.csv"
    if samples.exists():
        rows = [r for r in csv.DictReader(samples.open())]
        if len(rows) > 1:
            dt = float(rows[-1]["t_ms"]) - float(rows[0]["t_ms"])
            app = 100 * (float(rows[-1]["cpu_ms"]) - float(rows[0]["cpu_ms"])) / dt if dt > 0 else None

    machine = out / "machine.csv"
    total = []
    if machine.exists():
        for r in list(csv.reader(machine.open()))[1:]:
            try:
                total.append(float(r[1]))
            except (IndexError, ValueError):
                pass

    if total:
        mean = sum(total) / len(total)
        line = f"machine: {mean:.1f} % of all {cores} cores = {mean * cores:.0f} % of one core (max {max(total) * cores:.0f})"
        if app is not None:
            line += f"; the app {app:.0f} %, the rest {mean * cores - app:.0f} % of one core"
        print(line)
    if users and wall > 0:
        top = sorted(users, key=lambda u: -u[2])[:5]
        print("  others: " + ", ".join(f"{n} {100 * ms / wall:.0f} %" for n, _, ms in top))
    builds, used = out / "builders.csv", 0.0
    if builds.exists():
        rows = list(csv.reader(builds.open(encoding="utf-8-sig")))[1:]
        used = sum(float(r[2]) for r in rows if len(r) >= 3)
        for r in rows:
            print(f"  build tool: {r[0]} {r[1]} used {float(r[2]) / 1000:.1f} s of CPU: {r[3] if len(r) > 3 else ''}")
    conflicts = out / "conflicts.txt"
    if conflicts.exists() and conflicts.read_text(encoding="utf-8-sig").strip():
        print("CONTAMINATED: another SDAHymns build ran during the run:")
        print(conflicts.read_text(encoding="utf-8-sig").strip())
    elif used > BUILD_LIMIT_MS:
        print(f"CONTAMINATED: build tools used {used / 1000:.1f} s of CPU during the run")
    else:
        print(f"  no build ran during the run ({used / 1000:.1f} s of build-tool CPU)")


if __name__ == "__main__":
    main(sys.argv[1])
