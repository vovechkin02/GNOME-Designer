param([switch]$WorkspaceSmoke)
$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    dotnet --list-sdks
    if ($LASTEXITCODE -ne 0) { throw '.NET 11 SDK is required.' }
    dotnet build GNOME-Designer.slnx -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    dotnet run --project tests/GnomeDesigner.Tests -c Release --no-build
    if ($LASTEXITCODE -ne 0) { throw 'Core tests failed.' }
    if ($WorkspaceSmoke) {
        dotnet run --project tests/GnomeDesigner.WinForms.Tests -c Release --no-build
        if ($LASTEXITCODE -ne 0) { throw 'Workspace smoke test failed.' }
    }
} finally { Pop-Location }
