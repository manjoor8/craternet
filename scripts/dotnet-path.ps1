<#
    Resolves a .NET 10 SDK. The SDK used during setup lives outside PATH in the
    user profile, so look there as a fallback.

    Returns the full path to dotnet.exe (or the command name 'dotnet').
#>
function Resolve-CraterNetDotnet {
    [CmdletBinding()]
    param(
        [string]$DotnetPath = ''
    )

    if ($DotnetPath) {
        if (-not (Test-Path $DotnetPath)) { throw "dotnet was not found at $DotnetPath." }
        return (Resolve-Path $DotnetPath).Path
    }

    $candidates = @()

    $onPath = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($onPath) { $candidates += $onPath.Source }

    $candidates += (Join-Path $env:USERPROFILE 'dotnet10\dotnet.exe')
    $candidates += 'C:\Program Files\dotnet\dotnet.exe'

    foreach ($candidate in $candidates) {
        if (-not (Test-Path $candidate)) { continue }

        $sdks = & $candidate --list-sdks 2>$null
        if ($sdks -match '^10\.') {
            return $candidate
        }
    }

    throw "A .NET 10 SDK was not found. Install it from https://dotnet.microsoft.com/download/dotnet/10.0 and pass -DotnetPath if needed."
}
