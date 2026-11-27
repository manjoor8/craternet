<#
    Starts MariaDB (if needed) and runs the CraterNet web app.

    Usage:
        pwsh -File scripts\start-app.ps1
        pwsh -File scripts\start-app.ps1 -Port 5080
        pwsh -File scripts\start-app.ps1 -DotnetPath 'C:\Program Files\dotnet\dotnet.exe'

    Then open http://localhost:5080
#>
[CmdletBinding()]
param(
    [int]$Port = 5080,
    [string]$DotnetPath = ''
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'dotnet-path.ps1')

& (Join-Path $PSScriptRoot 'start-db.ps1')

$dotnet = Resolve-CraterNetDotnet -DotnetPath $DotnetPath
$env:ASPNETCORE_URLS = "http://localhost:$Port"

Write-Host ''
Write-Host "CraterNet starting on http://localhost:$Port"
Write-Host 'Press Ctrl+C to stop the web app (MariaDB keeps running).'
Write-Host ''

Push-Location $root
try {
    & $dotnet run --project 'src\CraterNet.Web'
}
finally {
    Pop-Location
}
