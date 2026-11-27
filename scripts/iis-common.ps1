<#
    Shared helpers for the IIS deployment scripts (stop / start / deploy).
    Requires an elevated PowerShell on the web server.
#>

function Assert-Administrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Run this script from an elevated PowerShell (Run as Administrator).'
    }
}

function Initialize-Iis {
    try {
        Import-Module WebAdministration -ErrorAction Stop
        return 'WebAdministration'
    } catch {
        $appcmd = Join-Path $env:windir 'system32\inetsrv\appcmd.exe'
        if (Test-Path $appcmd) { return 'appcmd' }
        throw 'IIS management tools are not installed (neither WebAdministration nor appcmd.exe was found).'
    }
}

function Test-SiteExists([string]$name) {
    if ($script:IisMode -eq 'WebAdministration') {
        return [bool](Get-Item "IIS:\Sites\$name" -ErrorAction SilentlyContinue)
    }
    $appcmd = Join-Path $env:windir 'system32\inetsrv\appcmd.exe'
    return ((& $appcmd list site "$name" 2>$null) -match [regex]::Escape($name))
}

function Test-AppPoolExists([string]$name) {
    if ($script:IisMode -eq 'WebAdministration') {
        return [bool](Get-Item "IIS:\AppPools\$name" -ErrorAction SilentlyContinue)
    }
    $appcmd = Join-Path $env:windir 'system32\inetsrv\appcmd.exe'
    return ((& $appcmd list apppool "$name" 2>$null) -match [regex]::Escape($name))
}

function Get-SiteState([string]$name) {
    if ($script:IisMode -eq 'WebAdministration') {
        return (Get-WebsiteState -Name $name).Value
    }
    $appcmd = Join-Path $env:windir 'system32\inetsrv\appcmd.exe'
    $line = & $appcmd list site "$name" 2>$null
    if ($line -match 'state:(\w+)') { return $Matches[1] }
    return 'Unknown'
}

function Get-AppPoolState([string]$name) {
    if ($script:IisMode -eq 'WebAdministration') {
        return (Get-WebAppPoolState -Name $name).Value
    }
    $appcmd = Join-Path $env:windir 'system32\inetsrv\appcmd.exe'
    $line = & $appcmd list apppool "$name" 2>$null
    if ($line -match 'state:(\w+)') { return $Matches[1] }
    return 'Unknown'
}

function Wait-Until([scriptblock]$condition, [string]$description, [int]$timeoutSeconds = 30) {
    $deadline = (Get-Date).AddSeconds($timeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        if (& $condition) { return $true }
        Start-Sleep -Milliseconds 400
    }
    return $false
}

function Stop-SiteAndPool([string]$siteName, [string]$appPoolName, [int]$timeoutSeconds = 30) {
    $appcmd = Join-Path $env:windir 'system32\inetsrv\appcmd.exe'

    if ((Test-SiteExists $siteName) -and (Get-SiteState $siteName) -eq 'Started') {
        Write-Host "Stopping site '$siteName'..."
        if ($script:IisMode -eq 'WebAdministration') { Stop-Website -Name $siteName -ErrorAction Stop }
        else { & $appcmd stop site "/site.name:$siteName" | Out-Null }

        if (-not (Wait-Until { (Get-SiteState $siteName) -eq 'Stopped' } "site '$siteName'" $timeoutSeconds)) {
            throw "Site '$siteName' did not stop within $timeoutSeconds seconds."
        }
        Write-Host "  site stopped."
    } else {
        Write-Host "Site '$siteName' is already stopped (or does not exist)."
    }

    if ((Test-AppPoolExists $appPoolName) -and (Get-AppPoolState $appPoolName) -ne 'Stopped') {
        Write-Host "Stopping application pool '$appPoolName'..."
        if ($script:IisMode -eq 'WebAdministration') { Stop-WebAppPool -Name $appPoolName -ErrorAction Stop }
        else { & $appcmd stop apppool "/apppool.name:$appPoolName" | Out-Null }

        if (-not (Wait-Until { (Get-AppPoolState $appPoolName) -eq 'Stopped' } "pool '$appPoolName'" $timeoutSeconds)) {
            throw "Application pool '$appPoolName' did not stop within $timeoutSeconds seconds (a request may still be running)."
        }
        Write-Host "  application pool stopped."
    } else {
        Write-Host "Application pool '$appPoolName' is already stopped (or does not exist)."
    }
}

function Start-SiteAndPool([string]$siteName, [string]$appPoolName, [int]$timeoutSeconds = 30) {
    $appcmd = Join-Path $env:windir 'system32\inetsrv\appcmd.exe'

    if (Test-AppPoolExists $appPoolName) {
        Write-Host "Starting application pool '$appPoolName'..."
        if ($script:IisMode -eq 'WebAdministration') { Start-WebAppPool -Name $appPoolName -ErrorAction Stop }
        else { & $appcmd start apppool "/apppool.name:$appPoolName" | Out-Null }

        if (-not (Wait-Until { (Get-AppPoolState $appPoolName) -eq 'Started' } "pool '$appPoolName'" $timeoutSeconds)) {
            throw "Application pool '$appPoolName' did not start within $timeoutSeconds seconds."
        }
        Write-Host "  application pool started."
    }

    if ((Test-SiteExists $siteName) -and (Get-SiteState $siteName) -ne 'Started') {
        Write-Host "Starting site '$siteName'..."
        if ($script:IisMode -eq 'WebAdministration') { Start-Website -Name $siteName -ErrorAction Stop }
        else { & $appcmd start site "/site.name:$siteName" | Out-Null }

        if (-not (Wait-Until { (Get-SiteState $siteName) -eq 'Started' } "site '$siteName'" $timeoutSeconds)) {
            throw "Site '$siteName' did not start within $timeoutSeconds seconds."
        }
        Write-Host "  site started."
    }
}
