# Baut Teams Control und verpackt es als .streamDeckPlugin (Windows, PowerShell)
$ErrorActionPreference = 'Stop'
$id  = 'io.github.bullworks-at.teamscontrol'
$out = Join-Path $PSScriptRoot 'out'
Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish (Join-Path $PSScriptRoot 'TeamsControl.csproj') -c Release -o (Join-Path $out "$id.sdPlugin")
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish fehlgeschlagen' }
Get-ChildItem (Join-Path $out "$id.sdPlugin") -Filter *.pdb | Remove-Item
if (-not (Test-Path (Join-Path $out "$id.sdPlugin/manifest.json"))) { throw 'manifest.json fehlt im Ergebnis' }
$zip = Join-Path $out "$id.zip"
Compress-Archive -Path (Join-Path $out "$id.sdPlugin") -DestinationPath $zip
Move-Item $zip (Join-Path $out "$id.streamDeckPlugin")
Write-Host "Fertig: $(Join-Path $out "$id.streamDeckPlugin")"
