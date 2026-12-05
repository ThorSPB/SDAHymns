#!/bin/bash
# The performance audit's runner (D25): sends this checkout's changes to the host's own clone, builds the
# Release publish (or Debug with CONFIG=Debug), runs a driver script on the real desktop while sampling CPU
# and memory, and brings back the driver's log, the samples and (RECORD=1) a 60-fps recording.
#   tools/perf/perf.sh SCRIPT [SECONDS] [OUTDIR]
#   env: SDA_HOST, PERF_REPO, PERF_WORK, CONFIG=Release|Debug, R2R=1 (ReadyToRun), RECORD=1, KEEP_DATA=1, NO_BUILD=1,
#        COMPOSITION=winui|dcomp|redirect, REV=<commit> (build that commit instead of the working tree)
# Before the run it waits until no build or test of another SDAHymns checkout runs on the host (quiet.ps1);
# after it, it prints what the rest of the machine used meanwhile (machine.py), so contention shows.
set -euo pipefail
script=$1; seconds=${2:-60}; out=${3:-/tmp/sda-perf}
host=${SDA_HOST:-thorspb}
repo_w=${PERF_REPO:-'C:\srv\SDAHymns-perf'}
work_w=${PERF_WORK:-'C:\srv\sda-perf'}
work_u=$(tr '\\' '/' <<<"$work_w")
config=${CONFIG:-Release}
here=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$here/../.." && pwd)
mkdir -p "$out"
cd "$repo"
scp -q "$here/publish.ps1" "$here/run.ps1" "$here/start.ps1" "$here/quiet.ps1" "$script" "$host:$work_u/"
if [ "${NO_BUILD:-}" != 1 ]; then
  if [ -n "${REV:-}" ]; then
    git diff --name-only --diff-filter=d origin/main "$REV" > "$out/changed.txt"
    git archive --format=tar.gz -o "$out/changes.tgz" "$REV" $(cat "$out/changed.txt")
  else
    (git diff --name-only --diff-filter=d origin/main; git ls-files -o --exclude-standard) | sort -u > "$out/changed.txt"
    tar czf "$out/changes.tgz" -T "$out/changed.txt"
  fi
  scp -q "$out/changes.tgz" "$host:$work_u/"
  r2r=""; if [ "${R2R:-}" = 1 ]; then r2r=" -R2R"; fi
  build=$(ssh "$host" "pwsh -NoProfile -File $work_w\\publish.ps1 -Repo $repo_w -Work $work_w -Config $config$r2r" 2>&1 | sed 's/\x1b\[[0-9;]*m//g')
  if ! grep -q "exit=0" <<<"$build"; then echo "$build"; exit 1; fi
fi
app="$work_w\\pub\\SDAHymns.Desktop.exe"
if [ "$config" = Debug ]; then app="$repo_w\\src\\SDAHymns.Desktop\\bin\\Debug\\net10.0\\SDAHymns.Desktop.exe"; fi
name=$(basename "$script")
flags=""
if [ "${RECORD:-}" = 1 ]; then flags+=" -Record"; fi
if [ "${KEEP_DATA:-}" = 1 ]; then flags+=" -KeepData"; fi
if [ -n "${COMPOSITION:-}" ]; then flags+=" -Composition $COMPOSITION"; fi
python3 ~/projects/pi-control/scripts/waitfor.py --name "sda-perf-quiet-$$" --timeout 3600 \
  --cmd "ssh $host 'pwsh -NoProfile -File $work_w\\quiet.ps1 -Seconds 10' >/dev/null" >/dev/null
ssh "$host" "pwsh -NoProfile -File $work_w\\quiet.ps1 -Seconds 5" 2>&1 | sed 's/\x1b\[[0-9;]*m//g' > "$out/quiet-before.txt" || true
ssh "$host" "pwsh -NoProfile -File $work_w\\start.ps1 -Script $work_w\\$name -Seconds $seconds -Work $work_w -App $app$flags" >/dev/null
python3 ~/projects/pi-control/scripts/waitfor.py --name "sda-perf-$$" --timeout $((seconds * 3 + 180)) \
  --cmd "ssh $host 'if (Test-Path $work_w\\run.done) { exit 0 } else { exit 1 }'" >/dev/null
scp -q "$host:$work_u/${name%.*}.log" "$out/run.log"
scp -q "$host:$work_u/samples.csv" "$out/samples.csv"
rm -f "$out/conflicts.txt" "$out/builders.csv"
for f in machine.csv others.csv conflicts.txt builders.csv; do scp -q "$host:$work_u/$f" "$out/$f" 2>/dev/null || true; done
python3 "$here/machine.py" "$out" | tee "$out/machine.txt"
# a run that had a build beside it is not evidence: exit 3 (batch.sh measures it again)
if grep -q CONTAMINATED "$out/machine.txt"; then exit 3; fi
if [ "${RECORD:-}" = 1 ]; then scp -q "$host:$work_u/out.mp4" "$out/run.mp4"; fi
echo "$out/run.log $out/samples.csv"
