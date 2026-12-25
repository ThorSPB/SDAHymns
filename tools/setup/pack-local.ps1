# Packs this checkout as release.yml does for the developer channel, without publishing it: the installer, and a folder an
# installed copy can update from (SDAHYMNS_UPDATE_SOURCE=<Out>\releases). For trying install and update for real.
param(
    [Parameter(Mandatory)][string]$Version,              # e.g. 0.25.0-dev.9001
    [string]$Out = "C:\srv\sda-test\pack"
)
$ErrorActionPreference = "Stop"
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
$app = "$Out\app-$Version"
dotnet publish "$repo\src\SDAHymns.Desktop\SDAHymns.Desktop.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishReadyToRun=true "-p:Version=$Version" -o $app --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "publish failed" }
New-Item -ItemType Directory -Force "$app\Resources" | Out-Null
Copy-Item "$repo\Resources\hymns.db" "$app\Resources\" -Force
vpk pack --packId SDAHymns --packVersion $Version --packDir $app --mainExe SDAHymns.Desktop.exe `
    --icon "$repo\src\SDAHymns.Desktop\Assets\app.ico" --channel dev --outputDir "$Out\vpk-$Version" | Out-Null
if ($LASTEXITCODE -ne 0) { throw "vpk pack failed" }
$payload = Get-ChildItem "$Out\vpk-$Version" -Filter "*-Setup.exe" | Select-Object -First 1 -ExpandProperty FullName
& "$PSScriptRoot\make-setup.ps1" -Version $Version -Payload $payload -App $app -Out "$Out\SDAHymns-Setup-$Version.exe"
Get-ChildItem $Out -File | Select-Object Name, @{ n = "MB"; e = { [math]::Round($_.Length / 1MB, 1) } }
