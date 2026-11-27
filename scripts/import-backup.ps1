<#
    Imports a Crater .sql backup into CraterNet from the command line.

    Usage:
        pwsh -File scripts\import-backup.ps1
        pwsh -File scripts\import-backup.ps1 -Path D:\backups\invoice.sql -Replace
        pwsh -File scripts\import-backup.ps1 -ResetPassword admin@example.com NewSecret
#>
[CmdletBinding()]
param(
    [string]$Path = 'invoice.sql',
    [switch]$Replace,
    [string]$DotnetPath = '',
    [string]$ResetPassword = '',
    [string]$NewPassword = ''
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'dotnet-path.ps1')

& (Join-Path $PSScriptRoot 'start-db.ps1')

$dotnet = Resolve-CraterNetDotnet -DotnetPath $DotnetPath
Push-Location $root

try {
    if ($ResetPassword) {
        if (-not $NewPassword) { throw 'Pass -NewPassword together with -ResetPassword.' }
        & $dotnet run --project 'src\CraterNet.Web' -- reset-password $ResetPassword $NewPassword
        return
    }

    $fullPath = if ([System.IO.Path]::IsPathRooted($Path)) { $Path } else { Join-Path $root $Path }
    if (-not (Test-Path $fullPath)) { throw "Backup file not found: $fullPath" }

    $cliArgs = @('run', '--project', 'src\CraterNet.Web', '--', 'import', $fullPath)
    if ($Replace) { $cliArgs += '--replace' }

    & $dotnet @cliArgs
}
finally {
    Pop-Location
}
