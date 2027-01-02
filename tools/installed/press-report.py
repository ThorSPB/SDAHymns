#!/usr/bin/env python3
"""Read an SDAHymns press log (presses.log, D27) and say where the time of each press went.

    press-report.py --host winbox              # fetch from a Windows machine over ssh (its user's log)
    press-report.py PATH [PATH ...]            # or read files
    options: --since 2026-12-06  --slow 80 (list presses slower than this, ms)  --all (every press)

Per show (from the projector opening to its closing): how many presses moved it and how long they took
(median / p95 / max of wait + shown), the presses that changed nothing, stalls of the app, times another
program had the keyboard, and every press slower than --slow with its breakdown:
  wait   Windows had the press, the app had not looked yet (the UI thread was busy; ~16 ms resolution)
  run    the app's own code for the press
  frame  until the frame that draws the change began
  shown  until that frame was done (the picture handed to Windows)
  gc     garbage collections meanwhile (gen0/gen1/gen2) and how long they paused the app
What happens after Windows has the picture (the graphics driver, a cable or splitter, the projector's own
processing) and before the press reaches Windows (the clicker's radio) is not in the log.
"""

import argparse
import statistics
import subprocess
import sys
import tempfile
from dataclasses import dataclass, field
from datetime import datetime
from pathlib import Path


@dataclass
class Show:
    opened: datetime
    info: dict = field(default_factory=dict)
    closed: datetime | None = None
    summary: dict = field(default_factory=dict)
    presses: list = field(default_factory=list)
    nothing: list = field(default_factory=list)
    stalls: list = field(default_factory=list)
    away: list = field(default_factory=list)


def parse(lines):
    for raw in lines:
        parts = raw.rstrip("\n").split("\t")
        if len(parts) < 2:
            continue
        try:
            at = datetime.strptime(parts[0], "%Y-%m-%d %H:%M:%S.%f")
        except ValueError:
            continue
        fields = dict(p.split("=", 1) for p in parts[2:] if "=" in p)
        yield at, parts[1], fields


def num(v):
    try:
        return float(v)
    except (TypeError, ValueError):
        return None


def total(f):
    """Wait + shown: from Windows having the press to the frame being done."""
    shown = num(f.get("shown"))
    return None if shown is None else shown + (num(f.get("wait")) or 0)


def fetch(host):
    tmp = Path(tempfile.mkdtemp(prefix="presses-"))
    got = []
    for name in ("presses.1.log", "presses.log"):
        dest = tmp / name
        r = subprocess.run(["scp", "-q", f"{host}:AppData/Roaming/SDAHymns/{name}", str(dest)], capture_output=True)
        if r.returncode == 0:
            got.append(dest)
    if not got:
        sys.exit(f"no presses.log on {host} (is it 0.23 or later, and has a show run since?)")
    return got


def shows_of(events, since):
    shows, current, outside = [], None, Show(opened=datetime.min)
    for at, kind, f in events:
        if since and at < since:
            continue
        if kind == "start":
            current = None
        elif kind == "press" and f.get("result") == "opened":
            current = Show(opened=at)
            shows.append(current)
            current.presses.append((at, f))
        elif kind == "opened":
            if current is None:
                current = Show(opened=at)
                shows.append(current)
            current.info = f
        elif kind == "closed":
            if current is not None:
                current.closed, current.summary = at, f
            current = None
        else:
            target = current or outside
            if kind == "press":
                (target.nothing if f.get("result") == "nothing" else target.presses).append((at, f))
            elif kind == "stall":
                target.stalls.append((at, f))
            elif kind in ("background", "foreground", "covered"):
                target.away.append((at, kind, f))
    return shows, outside


def press_line(at, f):
    t = total(f)
    return (f"  {at:%H:%M:%S}  {f.get('key', '?'):<14} {f.get('in', ''):<22} {f.get('hymn', ''):<14} "
            f"slide {f.get('slide', ''):<6} {f.get('result', ''):<8} "
            f"total {'-' if t is None else f'{t:.0f}'} ms = wait {f.get('wait')} + run {f.get('run')} → frame {f.get('frame', '-')} → shown {f.get('shown', '-')}"
            f"  gc {f.get('gc')} {f.get('pause')} ms  mem {f.get('ws')} MB")


def report(show, slow, every):
    end = show.closed or (show.presses[-1][0] if show.presses else show.opened)
    hymns = []
    for _, f in show.presses:
        h = f.get("hymn")
        if h and h != "-" and (not hymns or hymns[-1] != h):
            hymns.append(h)
    print(f"\n=== {show.opened:%Y-%m-%d %H:%M} – {end:%H:%M}" + ("" if show.closed else " (no close in the log)")
          + f"  hymns: {', '.join(hymns) or '-'}")
    if show.info:
        print("    " + "  ".join(f"{k}={v}" for k, v in show.info.items()))
    moved = [(at, f) for at, f in show.presses if f.get("result") not in ("opened", "closed")]
    times = sorted(t for _, f in moved if (t := total(f)) is not None)
    if times:
        p95 = times[min(len(times) - 1, max(0, int(round(0.95 * len(times))) - 1))]
        print(f"    {len(times)} presses moved the show: median {statistics.median(times):.0f} ms, p95 {p95:.0f} ms, max {times[-1]:.0f} ms")
    opened = [(at, f) for at, f in show.presses if f.get("result") == "opened"]
    for at, f in opened:
        print(f"    opened by a press in {total(f):.0f} ms" if total(f) is not None else "    opened")
    if show.nothing:
        print(f"    {len(show.nothing)} slide key(s) changed nothing:")
        for at, f in show.nothing:
            print(press_line(at, f))
    if show.stalls:
        print(f"    {len(show.stalls)} stall(s) (the app could not take input):")
        for at, f in show.stalls:
            print(f"  {at:%H:%M:%S}  {f.get('ms')} ms  gc {f.get('gc')} {f.get('pause')} ms  mem {f.get('ws')} MB")
    for at, kind, f in show.away:
        if kind == "covered":
            print(f"  {at:%H:%M:%S}  projector {f.get('screen')} was hidden by {f.get('by')}, brought forward ({f.get('at')})")
            continue
        detail = f.get("foreground") if kind == "background" else f"after {f.get('after')}"
        over = f"  [over the projectors: {f['over']}]" if "over" in f else ""
        print(f"  {at:%H:%M:%S}  {'another program had the keyboard: ' if kind == 'background' else 'back to SDAHymns '}{detail}{over}")
    listed = moved + opened if every else [(at, f) for at, f in moved + opened if (total(f) or 0) >= slow]
    if listed:
        print(f"    {'every press' if every else f'presses of {slow:.0f} ms or more'}:")
        for at, f in sorted(listed, key=lambda x: x[0]):
            print(press_line(at, f))


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("files", nargs="*", type=Path)
    ap.add_argument("--host")
    ap.add_argument("--since", type=lambda s: datetime.strptime(s, "%Y-%m-%d"))
    ap.add_argument("--slow", type=float, default=80)
    ap.add_argument("--all", action="store_true")
    a = ap.parse_args()
    files = list(a.files) + (fetch(a.host) if a.host else [])
    if not files:
        ap.error("give a file or --host")
    lines = []
    for path in files:
        lines.extend(path.read_text(encoding="utf-8", errors="replace").splitlines())
    events = sorted(parse(lines), key=lambda e: e[0])
    starts = [at for at, kind, f in events if kind == "start"]
    versions = sorted({f.get("version") for _, kind, f in events if kind == "start"})
    print(f"{len(starts)} app start(s), versions: {', '.join(v for v in versions if v)}")
    shows, outside = shows_of(events, a.since)
    for show in shows:
        report(show, a.slow, a.all)
    if outside.presses or outside.stalls:
        print(f"\n(outside a show: {len(outside.presses)} presses, {len(outside.stalls)} stalls)")


if __name__ == "__main__":
    main()
