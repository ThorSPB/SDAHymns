# Unpacks the changes perf.sh sent over the host's own clone, then builds: Release = the CI's Windows
# publish (self-contained single file, the shipped hymns.db beside it), Debug = the solution (tests).
# -R2R adds ReadyToRun (precompiled code), to measure what it would change.
param([string]$Repo = "C:\srv\SDAHymns-perf", [string]$Work = "C:\srv\sda-perf", [string]$Config = "Release", [switch]$R2R)
Set-Location $Repo
git checkout -q -- . 2>$null
git clean -qfd src tests tools 2>$null
tar -m -xzf (Join-Path $Work "changes.tgz")
if ($Config -eq "Release") {
  $out = Join-Path $Work "pub"
  Remove-Item -Recurse -Force $out -ErrorAction SilentlyContinue
  dotnet publish src\SDAHymns.Desktop\SDAHymns.Desktop.csproj -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishReadyToRun=$($R2R.IsPresent) -p:Version=0.0.0-perf -o $out `
    -nologo --tl:off "-clp:ErrorsOnly;DisableConsoleColor;NoSummary" 2>&1 | Select-Object -Unique | Select-Object -First 40
  $code = $LASTEXITCODE
  New-Item -ItemType Directory -Force (Join-Path $out "Resources") | Out-Null
  Copy-Item Resources\hymns.db (Join-Path $out "Resources") -Force
  "exit=$code"
} else {
  dotnet build SDAHymns.sln -c Debug -nologo --tl:off "-clp:ErrorsOnly;DisableConsoleColor;NoSummary" 2>&1 | Select-Object -Unique | Select-Object -First 40
  "exit=$LASTEXITCODE"
}
