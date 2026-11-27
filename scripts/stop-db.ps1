<#
    Stops the portable MariaDB server started by start-db.ps1.
#>
[CmdletBinding()]
param(
    [int]$Port = 3307
)

$ErrorActionPreference = 'Continue'

$root = Split-Path -Parent $PSScriptRoot
$admin = Join-Path $root 'tools\mariadb\bin\mariadb-admin.exe'
$ini = Join-Path $root 'db\my.ini'

if (-not (Test-Path $admin)) {
    throw "MariaDB was not found at $admin."
}

if (-not (Test-Path $ini)) {
    Write-Host "db\my.ini does not exist yet — run scripts\start-db.ps1 first."
    return
}

if (-not (Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue)) {
    Write-Host "Nothing is listening on port $Port."
    return
}

& $admin "--defaults-file=$ini" -uroot -proot shutdown
Write-Host 'MariaDB stopped.'
