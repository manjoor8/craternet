<#
    Starts the portable MariaDB server that CraterNet uses.

    Usage:
        pwsh -File scripts\start-db.ps1
        pwsh -File scripts\start-db.ps1 -Port 3307
#>
[CmdletBinding()]
param(
    [int]$Port = 3307
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$bin = Join-Path $root 'tools\mariadb\bin'
$mysqld = Join-Path $bin 'mariadbd.exe'
$installDb = Join-Path $bin 'mariadb-install-db.exe'
$ini = Join-Path $root 'db\my.ini'
$dataDir = Join-Path $root 'data\mariadb'

if (-not (Test-Path $mysqld)) {
    throw "MariaDB was not found at $mysqld. See README.md for how to download it."
}

# db\my.ini holds absolute paths, so it is generated from the template for this checkout
# and kept out of git (see .gitignore).
if (-not (Test-Path $ini)) {
    $template = Join-Path $root 'db\my.ini.template'
    if (-not (Test-Path $template)) { throw "Missing db\my.ini and db\my.ini.template." }

    $text = [IO.File]::ReadAllText($template).Replace('{{ROOT}}', ($root -replace '\\', '/'))
    [IO.File]::WriteAllText($ini, $text, [Text.UTF8Encoding]::new($false))
    Write-Host "Created db\my.ini for $root"
}

$listening = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue
if ($listening) {
    Write-Host "MariaDB is already listening on port $Port."
    return
}

if (-not (Test-Path (Join-Path $dataDir 'mysql'))) {
    Write-Host 'First run: initialising the database (root password: root)...'
    New-Item -ItemType Directory -Force $dataDir | Out-Null
    & $installDb "--config=$ini" "--datadir=$dataDir" '--password=root' "--port=$Port"
    if ($LASTEXITCODE -ne 0) { throw 'MariaDB initialisation failed.' }
}

Write-Host "Starting MariaDB on 127.0.0.1:$Port ..."
Start-Process -FilePath $mysqld `
    -ArgumentList "--defaults-file=`"$ini`"" `
    -WindowStyle Hidden `
    -RedirectStandardOutput (Join-Path $root 'data\mariadb-out.log') `
    -RedirectStandardError (Join-Path $root 'data\mariadb-err.log')

for ($i = 0; $i -lt 90; $i++) {
    Start-Sleep -Milliseconds 500
    if (Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue) {
        Write-Host "MariaDB is ready on 127.0.0.1:$Port."
        return
    }
}

throw "MariaDB did not start. Check data\mariadb-err.log."
