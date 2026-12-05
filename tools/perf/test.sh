#!/bin/bash
# Builds this checkout's changes (Debug) in the host's own clone and runs the test suite there (D25).
#   tools/perf/test.sh     env: SDA_HOST, PERF_REPO, PERF_WORK
set -euo pipefail
host=${SDA_HOST:-thorspb}
repo_w=${PERF_REPO:-'C:\srv\SDAHymns-perf'}
work_w=${PERF_WORK:-'C:\srv\sda-perf'}
work_u=$(tr '\\' '/' <<<"$work_w")
here=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$here/../.." && pwd)
tmp=$(mktemp -d)
cd "$repo"
(git diff --name-only --diff-filter=d origin/main; git ls-files -o --exclude-standard) | sort -u > "$tmp/changed.txt"
tar czf "$tmp/changes.tgz" -T "$tmp/changed.txt"
scp -q "$tmp/changes.tgz" "$here/publish.ps1" "$host:$work_u/"
ssh "$host" "pwsh -NoProfile -File $work_w\\publish.ps1 -Repo $repo_w -Work $work_w -Config Debug" 2>&1 | sed 's/\x1b\[[0-9;]*m//g' | grep -E " error |exit=" | sort -u
ssh "$host" "cd $repo_w; dotnet test tests\\SDAHymns.Tests\\SDAHymns.Tests.csproj -c Debug --nologo --no-build --tl:off 2>&1 | Select-String 'Passed!|Failed!|Failed [A-Z]|error' | Select-Object -First 20" 2>&1 | sed 's/\x1b\[[0-9;]*m//g'
rm -rf "$tmp"
