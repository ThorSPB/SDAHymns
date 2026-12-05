#!/bin/bash
# Runs the remote on a real Windows desktop under a driver script, records it at 60 fps and brings the
# video and the driver's log back. Usage: tools/real-run/run.sh SCRIPT [SECONDS] [OUTDIR]
# The host's clone must exist (git clone ... C:\srv\SDAHymns) with ffmpeg at C:\srv\tools\ffmpeg.exe.
set -euo pipefail
script=$1; seconds=${2:-30}; out=${3:-/tmp/sda-real-run}
host=${SDA_HOST:-thorspb}; work='C:\srv\sda-test'; remote_work=C:/srv/sda-test
here=$(cd "$(dirname "$0")" && pwd); repo=$(cd "$here/../.." && pwd)
mkdir -p "$out"
cd "$repo"
# Send what differs from origin/main (and untracked files), build there.
(git diff --name-only --diff-filter=d origin/main; git ls-files -o --exclude-standard) | sort -u > "$out/changed.txt"
tar czf "$out/changes.tgz" -T "$out/changed.txt"
scp -q "$out/changes.tgz" "$here/build.ps1" "$here/run-remote.ps1" "$here/start-task.ps1" "$script" "$host:$remote_work/"
build=$(ssh "$host" "pwsh -NoProfile -File $work\\build.ps1" 2>&1 | sed 's/\x1b\[[0-9;]*m//g')
if ! grep -q "exit=0" <<<"$build"; then echo "$build"; exit 1; fi
name=$(basename "$script")
# KEEP_DATA=1: run on the data folder as it is (e.g. a user's hymns.db copied into C:\srv\sda-test\data first).
keep=""; [ "${KEEP_DATA:-}" = 1 ] && keep=" -KeepData"
# FULL=1: record the whole screen (the main window), not only its right half (the remote).
[ "${FULL:-}" = 1 ] && keep="$keep -Full"
ssh "$host" "pwsh -NoProfile -File $work\\start-task.ps1 -Script $work\\$name -Seconds $seconds$keep" >/dev/null
python3 ~/projects/pi-control/scripts/waitfor.py --name "sda-real-run-$$" --timeout $((seconds * 4 + 120)) \
  --cmd "ssh $host 'if (Test-Path $work\\run.done) { exit 0 } else { exit 1 }'" >/dev/null
scp -q "$host:$remote_work/out.mp4" "$out/run.mp4"
scp -q "$host:$remote_work/${name%.*}.log" "$out/run.log"
echo "$out/run.mp4 $out/run.log"
