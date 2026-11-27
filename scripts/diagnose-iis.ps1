<#
    Read-only health check for a CraterNet deployment on IIS.

    Run it on the web server (an elevated PowerShell gives the most detail):

        powershell -ExecutionPolicy Bypass -File diagnose-iis.ps1
        powershell -ExecutionPolicy Bypass -File diagnose-iis.ps1 -SitePath C:\inetpub\craternet -DbPort 3306

    It checks the runtime, the ASP.NET Core Module, the site files, App_Data permissions,
    database reachability, then starts the app once on a spare port to capture its real
    start-up error instead of IIS's generic 500 page.
#>
[CmdletBinding()]
param(
    [string]$SitePath = 'C:\inetpub\craternet',
    [string]$DbHost = '127.0.0.1',
    [int]$DbPort = 3306,
    [int]$ProbePort = 5099
)

$ErrorActionPreference = 'Continue'
$problems = New-Object System.Collections.Generic.List[string]

function Ok($message) { Write-Host "  [ok]   $message" -ForegroundColor Green }
function Bad($message) { Write-Host "  [fail] $message" -ForegroundColor Red; $problems.Add($message) }
function Info($message) { Write-Host "  [info] $message" -ForegroundColor Cyan }

Write-Host ''
Write-Host '== .NET runtimes ==' -ForegroundColor White
$runtimes = & dotnet --list-runtimes 2>&1
$aspNet = $runtimes | Where-Object { $_ -match 'Microsoft\.AspNetCore\.App 10\.' }
if ($aspNet) { Ok ($aspNet -join ' | ') }
else { Bad 'ASP.NET Core 10 runtime not found - install the .NET 10 Hosting Bundle and restart IIS' }

Write-Host ''
Write-Host '== IIS ASP.NET Core Module ==' -ForegroundColor White
$appHostConfig = Join-Path $env:windir 'System32\inetsrv\config\applicationHost.config'
if (Test-Path $appHostConfig) {
    $config = [IO.File]::ReadAllText($appHostConfig)
    if ($config -match 'AspNetCoreModuleV2') { Ok 'AspNetCoreModuleV2 is registered in IIS' }
    else { Bad 'AspNetCoreModuleV2 missing - the Hosting Bundle is not installed' }
} else {
    Bad 'applicationHost.config not found - is the IIS role installed?'
}

Write-Host ''
Write-Host '== Site files ==' -ForegroundColor White
foreach ($file in @('web.config', 'CraterNet.Web.dll', 'appsettings.json')) {
    $path = Join-Path $SitePath $file
    if (Test-Path $path) { Ok $file } else { Bad "$file missing in $SitePath" }
}

Write-Host ''
Write-Host '== App_Data (backup snapshots) ==' -ForegroundColor White
$appData = Join-Path $SitePath 'App_Data'
try {
    New-Item -ItemType Directory -Force $appData | Out-Null
    $probeFile = Join-Path $appData ".write-test-$PID"
    Set-Content -Path $probeFile -Value 'ok' -ErrorAction Stop
    Remove-Item $probeFile -Force
    Ok 'writable by the current account'
} catch {
    Bad "App_Data is not writable by this account - grant the app pool modify rights ($($_.Exception.Message))"
}

Write-Host ''
Write-Host "== Database $DbHost`:$DbPort ==" -ForegroundColor White
$tcp = Test-NetConnection -ComputerName $DbHost -Port $DbPort -WarningAction SilentlyContinue
if ($tcp.TcpTestSucceeded) { Ok 'port reachable' } else { Bad "cannot reach $DbHost`:$DbPort - is MariaDB running and the firewall open?" }

Write-Host ''
Write-Host "== Start-up probe on port $ProbePort ==" -ForegroundColor White
$dll = Join-Path $SitePath 'CraterNet.Web.dll'
if (Test-Path $dll) {
    $stdout = Join-Path $env:TEMP "craternet-probe-$PID.out.log"
    $stderr = Join-Path $env:TEMP "craternet-probe-$PID.err.log"
    Remove-Item $stdout, $stderr -Force -ErrorAction SilentlyContinue

    $process = Start-Process -FilePath 'dotnet' -ArgumentList @($dll, '--urls', "http://localhost:$ProbePort") `
        -WorkingDirectory $SitePath -RedirectStandardOutput $stdout -RedirectStandardError $stderr `
        -PassThru -WindowStyle Hidden

    Start-Sleep -Seconds 7

    if ($process.HasExited) {
        Bad "app exited immediately with code $($process.ExitCode)"
        Get-Content $stderr -ErrorAction SilentlyContinue | Select-Object -Last 20 | ForEach-Object { Write-Host "        $_" }
        Get-Content $stdout -ErrorAction SilentlyContinue | Select-Object -Last 20 | ForEach-Object { Write-Host "        $_" }
    } else {
        try {
            $health = Invoke-WebRequest "http://localhost:$ProbePort/health" -UseBasicParsing -TimeoutSec 8
            Ok "app started - /health $($health.StatusCode): $($health.Content)"
        } catch {
            $response = $_.Exception.Response
            if ($response) {
                $reader = New-Object IO.StreamReader($response.GetResponseStream())
                Info "app started - /health $([int]$response.StatusCode): $($reader.ReadToEnd())"
            } else {
                Bad "app started but did not answer: $($_.Exception.Message)"
            }
        }
        Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
    }

    Remove-Item $stdout, $stderr -Force -ErrorAction SilentlyContinue
} else {
    Bad 'CraterNet.Web.dll not found - skipping the start-up probe'
}

Write-Host ''
Write-Host '== Recent IIS / ANCM events ==' -ForegroundColor White
try {
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = (Get-Date).AddHours(-3) } -MaxEvents 300 -ErrorAction Stop |
        Where-Object { $_.ProviderName -match 'AspNetCore|IIS' } |
        Select-Object -First 6 TimeCreated, ProviderName, @{ n = 'Message'; e = { ($_.Message -split "`n")[0] } } |
        Format-Table -AutoSize
} catch {
    Info 'event log not readable (run elevated to see the ASP.NET Core Module errors)'
}

Write-Host ''
Write-Host '== Summary ==' -ForegroundColor White
if ($problems.Count -eq 0) {
    Write-Host '  No blocking problems found.' -ForegroundColor Green
    Write-Host '  If the browser still shows a 500, enable detailed errors or check the site binding.'
} else {
    $problems | ForEach-Object { Write-Host "  - $_" -ForegroundColor Red }
}
Write-Host ''
