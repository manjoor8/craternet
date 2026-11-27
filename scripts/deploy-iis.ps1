<#
    Deploys a CraterNet package to an IIS site:

        stop site + app pool  ->  back up appsettings.json / web.config  ->  copy files
        ->  start site + app pool  ->  optional /health check

    Run on the web server, elevated:

        powershell -ExecutionPolicy Bypass -File deploy-iis.ps1 -PackageZip C:\temp\craternet-iis.zip
        powershell -ExecutionPolicy Bypass -File deploy-iis.ps1 -PackageZip C:\temp\craternet-iis.zip `
                   -SitePath C:\inetpub\craternet -SiteName CraterNet -AppPoolName CraterNet `
                   -HealthUrl http://localhost/health

    The server's appsettings.json is kept unless -OverwriteConfig is given, so the deployment
    never replaces the production connection string with the template one.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$PackageZip,

    [string]$SitePath = 'C:\inetpub\craternet',
    [string]$SiteName = 'CraterNet',
    [string]$AppPoolName = 'CraterNet',
    [string]$HealthUrl = '',
    [switch]$OverwriteConfig
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'iis-common.ps1')

Assert-Administrator
$script:IisMode = Initialize-Iis

if (-not (Test-Path -LiteralPath $PackageZip)) { throw "Package not found: $PackageZip" }
if (-not (Test-Path -LiteralPath $SitePath)) { throw "Site folder not found: $SitePath" }

$PackageZip = (Resolve-Path -LiteralPath $PackageZip).Path
$SitePath = (Resolve-Path -LiteralPath $SitePath).Path
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$backupDir = Join-Path (Split-Path -Parent $SitePath) "craternet-config-$stamp"

Write-Host "Package : $PackageZip"
Write-Host "Site    : $SiteName  (pool $AppPoolName)"
Write-Host "Folder  : $SitePath"
Write-Host ''

# 1. keep the current configuration files
New-Item -ItemType Directory -Force -Path $backupDir | Out-Null
foreach ($file in @('appsettings.json', 'web.config')) {
    $source = Join-Path $SitePath $file
    if (Test-Path -LiteralPath $source) {
        Copy-Item -LiteralPath $source -Destination (Join-Path $backupDir $file) -Force
        Write-Host "Backed up $file -> $backupDir"
    }
}

# 2. stop
Stop-SiteAndPool -siteName $SiteName -appPoolName $AppPoolName

# 3. copy (and always bring the site back up if the copy fails)
$temp = Join-Path $env:TEMP "craternet-deploy-$stamp"
try {
    Expand-Archive -LiteralPath $PackageZip -DestinationPath $temp -Force

    $files = Get-ChildItem -LiteralPath $temp -Force | Where-Object {
        $OverwriteConfig -or $_.Name -ne 'appsettings.json'
    }

    foreach ($item in $files) {
        Copy-Item -LiteralPath $item.FullName -Destination $SitePath -Recurse -Force
    }
    Write-Host "Copied $($files.Count) item(s) into $SitePath"

    if (-not (Test-Path -LiteralPath (Join-Path $SitePath 'appsettings.json'))) {
        Copy-Item -LiteralPath (Join-Path $temp 'appsettings.json') -Destination $SitePath -Force
        Write-Host 'No appsettings.json existed on the server -- copied the template.' -ForegroundColor Yellow
    }

    foreach ($folder in @('App_Data', 'logs')) {
        New-Item -ItemType Directory -Force -Path (Join-Path $SitePath $folder) | Out-Null
    }
}
catch {
    Write-Warning "Deployment failed: $($_.Exception.Message)"
    Write-Host 'Starting the site again with the previous files...' -ForegroundColor Yellow
    Start-SiteAndPool -siteName $SiteName -appPoolName $AppPoolName
    throw
}
finally {
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}

# 4. start
Start-SiteAndPool -siteName $SiteName -appPoolName $AppPoolName

# 5. health
if ($HealthUrl) {
    Write-Host ''
    Write-Host "Checking $HealthUrl ..."
    $checked = $false
    for ($i = 0; $i -lt 10; $i++) {
        try {
            $response = Invoke-WebRequest -Uri $HealthUrl -UseBasicParsing -TimeoutSec 10
            Write-Host "  $($response.StatusCode) $($response.Content)" -ForegroundColor Green
            $checked = $true
            break
        } catch {
            $r = $_.Exception.Response
            if ($r) {
                $reader = New-Object IO.StreamReader($r.GetResponseStream())
                Write-Host "  $([int]$r.StatusCode) $($reader.ReadToEnd())" -ForegroundColor Yellow
                $checked = $true
                break
            }
            Start-Sleep -Seconds 2
        }
    }
    if (-not $checked) {
        Write-Warning "No response from $HealthUrl -- see $(Join-Path $SitePath 'logs\stdout_*.log')."
    }
}

Write-Host ''
Write-Host 'Deployment finished.' -ForegroundColor Green
Write-Host "Previous appsettings.json / web.config: $backupDir"
