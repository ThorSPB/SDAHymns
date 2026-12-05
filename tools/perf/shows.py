#!/usr/bin/env python3
"""Summarises a perf run's perf-show lines (D25): showing a hymn with the projector already open, median and
p90 of the time to run and to the second frame, and the refits per show.

    tools/perf/shows.py RUN.log [RUN.log ...]
"""
import math
import re
import sys

SHOW = re.compile(r"perf-show \d+ \(display open\): show ([\d.]+) ms \(refit (\d+)x [\d.]+\), frame1 [\d.]+, frame2 ([\d.]+)")


def q(values, p):
    v = sorted(values)
    return v[min(len(v) - 1, math.ceil(p * len(v)) - 1)] if v else float("nan")


for path in sys.argv[1:]:
    shows = [tuple(map(float, m.groups())) for m in map(SHOW.search, open(path, encoding="utf-8")) if m]
    run = [s[0] for s in shows]
    frame = [s[2] for s in shows]
    refits = [s[1] for s in shows]
    print(f"{path}: {len(shows)} shows, run median {q(run, .5):.1f} p90 {q(run, .9):.1f} ms, "
          f"to frame2 median {q(frame, .5):.1f} p90 {q(frame, .9):.1f} ms, refits per show median {q(refits, .5):.0f}")
