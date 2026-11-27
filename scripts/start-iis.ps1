<#
    Starts a CraterNet site and its application pool again after an update.

    Run on the web server, elevated:

        powershell -ExecutionPolicy Bypass -File start-iis.ps1
        powershell -ExecutionPolicy Bypass -File start-iis.ps1 -HealthUrl http://localhost/health
#>
[CmdletBinding()]
param(
    [string]$SiteName = 'CraterNet',
    [string]$AppPoolName = 'CraterNet',
    [int]$TimeoutSeconds = 30,
    [string]$HealthUrl = ''
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'iis-common.ps1')

Assert-Administrator
$script:IisMode = Initialize-Iis
Write-Host "IIS mode: $($script:IisMode)"

Start-SiteAndPool -siteName $SiteName -appPoolName $AppPoolName -timeoutSeconds $TimeoutSeconds

if ($HealthUrl) {
    Write-Host ''
    Write-Host "Checking $HealthUrl ..."
    $ok = $false
    for ($i = 0; $i -lt 10; $i++) {
        try {
            $response = Invoke-WebRequest -Uri $HealthUrl -UseBasicParsing -TimeoutSec 10
            Write-Host "  $($response.StatusCode) $($response.Content)" -ForegroundColor Green
            $ok = $true
            break
        } catch {
            $r = $_.Exception.Response
            if ($r) {
                $reader = New-Object IO.StreamReader($r.GetResponseStream())
                Write-Host "  $([int]$r.StatusCode) $($reader.ReadToEnd())" -ForegroundColor Yellow
                $ok = $true
                break
            }
            Start-Sleep -Seconds 2
        }
    }
    if (-not $ok) { Write-Warning "No response from $HealthUrl -- check logs\stdout_*.log in the site folder." }
}

Write-Host ''
Write-Host "Site '$SiteName' and pool '$AppPoolName' are running." -ForegroundColor Green
