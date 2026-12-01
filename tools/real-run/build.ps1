# Unpacks the changed files sent by run.sh over the host's clone and builds the desktop app.
param([string]$Repo = "C:\srv\SDAHymns", [string]$Work = "C:\srv\sda-test")
Set-Location $Repo
tar -m -xzf (Join-Path $Work "changes.tgz")
dotnet build src\SDAHymns.Desktop\SDAHymns.Desktop.csproj -c Debug -nologo --tl:off "-clp:ErrorsOnly;DisableConsoleColor;NoSummary" 2>&1 | Select-Object -Unique | Select-Object -First 40
"exit=$LASTEXITCODE"
