# Makes the Windows installer people download (D38): our setup program with Velopack's setup carried inside it.
# Used by release.yml and by pack-local.ps1.
param(
    [Parameter(Mandatory)][string]$Version,   # the app's version
    [Parameter(Mandatory)][string]$Payload,   # the *-Setup.exe that vpk pack made
    [Parameter(Mandatory)][string]$App,       # the published app's folder (for its size)
    [Parameter(Mandatory)][string]$Out        # the file to write
)
$ErrorActionPreference = "Stop"
$repo = Resolve-Path "$PSScriptRoot/../.."
$program = "$repo/publish/setup/SDAHymns.Setup.exe"
if (-not (Test-Path $program) -or (Get-Item $program).VersionInfo.ProductVersion -notlike "$Version*") {
    dotnet publish "$repo/src/SDAHymns.Setup/SDAHymns.Setup.csproj" -c Release -r win-x64 "-p:Version=$Version" -o "$repo/publish/setup" --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "publishing the setup program failed" }
}
$work = (Resolve-Path $repo).Path
Push-Location $work   # the CLI looks for the solution from here
try {
    dotnet run --project "$work/src/SDAHymns.CLI" -c Release -- attach-setup --program $program --payload $Payload --app $App --version $Version --out $Out
    if ($LASTEXITCODE -ne 0) { throw "joining the setup files failed" }
}
finally { Pop-Location }
