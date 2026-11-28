param([ValidateSet('win-x64','win-arm64')][string]$Runtime = 'win-x64')
$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    $destination = Join-Path (Get-Location) "artifacts/publish/$Runtime"
    dotnet publish src/GnomeDesigner.WinForms/GnomeDesigner.WinForms.csproj -c Release -r $Runtime --self-contained true -o $destination
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
    Compress-Archive -Path "$destination/*" -DestinationPath "artifacts/GNOME-Designer-$Runtime.zip" -Force
} finally { Pop-Location }
