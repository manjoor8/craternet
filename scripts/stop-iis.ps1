<#
    Stops a CraterNet site and its application pool so the folder can be updated.

    Run on the web server, elevated:

        powershell -ExecutionPolicy Bypass -File stop-iis.ps1
        powershell -ExecutionPolicy Bypass -File stop-iis.ps1 -SiteName CraterNet -AppPoolName CraterNet
#>
[CmdletBinding()]
param(
    [string]$SiteName = 'CraterNet',
    [string]$AppPoolName = 'CraterNet',
    [int]$TimeoutSeconds = 30
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'iis-common.ps1')

Assert-Administrator
$script:IisMode = Initialize-Iis
Write-Host "IIS mode: $($script:IisMode)"

Stop-SiteAndPool -siteName $SiteName -appPoolName $AppPoolName -timeoutSeconds $TimeoutSeconds

Write-Host ''
Write-Host "Site '$SiteName' and pool '$AppPoolName' are stopped -- the site folder can be updated." -ForegroundColor Green
