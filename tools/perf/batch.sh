#!/bin/bash
# One build's whole measurement (D25): builds REV, then runs every scenario on it, one after another.
#   tools/perf/batch.sh REV OUTDIR
set -uo pipefail
rev=$1; out=$2
here=$(cd "$(dirname "$0")" && pwd)
mkdir -p "$out"
# A run with a build beside it (perf.sh exit 3) is measured again, up to three times; the build is kept.
run() {
  local s=$1 secs=$2; shift 2
  mkdir -p "$out/$s"
  local rc=0 attempt
  for attempt in 1 2 3; do
    env "$@" "$here/perf.sh" "$here/scripts/$s.txt" "$secs" "$out/$s" > "$out/$s/perf.out" 2>&1
    rc=$?
    echo "$s attempt $attempt rc=$rc"
    [ $rc -eq 3 ] || break
    set -- NO_BUILD=1 "${@/#REV=*/NO_BUILD=1}"
  done
}
run next-baseline 260 REV="$rev"
run service 120 NO_BUILD=1
run flows 240 NO_BUILD=1
run focus 90 NO_BUILD=1
run strip-motion 40 NO_BUILD=1 RECORD=1
