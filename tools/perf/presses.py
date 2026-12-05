#!/usr/bin/env python3
"""Summarises a perf run's key presses (D25): key to the first frame after it, the total to the second frame,
GC pause per press, and the presses slower than 100 ms, per perf-keys case.

    tools/perf/presses.py RUN.log [RUN.log ...]

"to frame1" (input + handler + frame1) is the comparable figure across builds: it ends at the start of the
render tick that draws the new slide. "total" also waits for the following tick, which is 0 ms when the UI
thread is behind (the tick was already due) and one vsync when it keeps up, so it reads worse as things get
faster.
"""
import math
import re
import sys

PRESS = re.compile(
    r"press \d+ \S+ -> (\S+): input ([\d.]+) handler ([\d.]+) .* frame1 ([\d.]+) frame2 ([\d.]+) total ([\d.]+) ms;"
    r" gc (\d+)/(\d+)/(\d+) pause ([\d.]+)")
CASE = re.compile(r"perf-keys (.*) \((\d+) presses")


def q(values, p):
    v = sorted(values)
    return v[min(len(v) - 1, math.ceil(p * len(v)) - 1)] if v else float("nan")


def main(paths):
    for path in paths:
        print("==", path)
        presses = []
        for line in open(path, encoding="utf-8"):
            m = PRESS.search(line)
            if m:
                if m.group(1) not in ("end", "title"):
                    i, h, f1, _, total = map(float, m.group(2, 3, 4, 5, 6))
                    presses.append((i + h + f1, total, float(m.group(10))))
                continue
            m = CASE.search(line)
            if m and presses:
                first = [p[0] for p in presses]
                total = [p[1] for p in presses]
                pause = sum(p[2] for p in presses) / len(presses)
                slow = sum(1 for x in first if x > 100)
                print(f"  {m.group(1)[:48]:48s} to frame1 median {q(first, .5):5.1f} p95 {q(first, .95):5.1f} max {max(first):6.1f}"
                      f" | total median {q(total, .5):5.1f} p95 {q(total, .95):5.1f} | gc {pause:4.1f} ms/press | >100 ms: {slow}")
                presses = []


if __name__ == "__main__":
    main(sys.argv[1:])
