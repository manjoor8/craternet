<#
    Starts MariaDB (if needed) and runs the CraterNet web app.

    If an older CraterNet instance is already listening on the port it is stopped first,
    so the build never fails with a locked CraterNet.Web.exe.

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

function Test-PortBusy {
    return [bool](Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue)
}

if (Test-PortBusy) {
    $running = Get-Process -Name 'CraterNet.Web' -ErrorAction SilentlyContinue
    if ($running) {
        Write-Host "Port $Port is used by a running CraterNet instance - stopping it first..."
        $running | Stop-Process -Force
        for ($i = 0; $i -lt 24 -and (Test-PortBusy); $i++) { Start-Sleep -Milliseconds 250 }
    }

    if (Test-PortBusy) {
        throw "Port $Port is already in use by another process. Stop it, or run with -Port <another port>."
    }
}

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
