#!/bin/bash
# The headline lines of perf runs (D25): the rest of the machine, start-up, memory, idle CPU, press summaries.
#   tools/perf/digest.sh OUTDIR [OUTDIR ...]
for d in "$@"; do
  [ -f "$d/run.log" ] || continue
  echo "== $d"
  [ -f "$d/machine.txt" ] && head -1 "$d/machine.txt" | sed 's/.*the rest/  rest/'
  grep -E "remote opened|idle |mem |perf-keys .*\(|  total|  frame1|  gc " "$d/run.log" | sed 's/^ *[0-9]* *//' | cut -c1-140
done
