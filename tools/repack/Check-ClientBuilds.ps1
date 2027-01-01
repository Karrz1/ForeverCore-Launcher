# DEV SIDE: run by build-package.ps1 on Windows, Linux and macOS before anything is packed (not shipped).
#   pwsh Check-ClientBuilds.ps1 -Source <server source checkout>
# Stops when:
#   - client-builds.txt (this folder) is empty or names a build twice;
#   - the launcher's own list (BuildCatalog.DefaultKnownBuilds) is not the same list in the same order;
#   - a listed build has no build_info row in the source's auth SQL (the servers refuse such a client);
#   - a build the last published release accepted is no longer listed (its players could not log in after the update).
#     That list is downloaded from GitHub, so the check needs a network connection.
param([Parameter(Mandatory)][string]$Source)
$ErrorActionPreference = 'Stop'

function Get-Builds([string]$Path) {
    @(Get-Content -LiteralPath $Path | ForEach-Object { $_.Trim() } | Where-Object { $_ -match '^[0-9]+$' })
}

$problems = New-Object System.Collections.Generic.List[string]
$builds = Get-Builds (Join-Path $PSScriptRoot 'client-builds.txt')
if (-not $builds) { throw 'client-builds.txt lists no client build.' }
$twice = @($builds | Group-Object | Where-Object { $_.Count -gt 1 } | ForEach-Object Name)
if ($twice) { $problems.Add("client-builds.txt names a build twice: $($twice -join ', ')") }

$catalog = Join-Path $PSScriptRoot '../../src/WowForeverLauncher.Core/Client/BuildCatalog.cs'
$match = [regex]::Match([IO.File]::ReadAllText($catalog), 'DefaultKnownBuilds\s*=\s*\[([^\]]*)\]')
if (-not $match.Success) { throw "DefaultKnownBuilds not found in $catalog" }
$launcher = @([regex]::Matches($match.Groups[1].Value, '[0-9]+') | ForEach-Object Value)
if (($launcher -join ',') -ne ($builds -join ',')) {
    $problems.Add("the launcher's list (BuildCatalog.DefaultKnownBuilds) differs from client-builds.txt" +
        "`n    only in client-builds.txt: $(@($builds | Where-Object { $launcher -notcontains $_ }) -join ', ')" +
        "`n    only in the launcher:      $(@($launcher | Where-Object { $builds -notcontains $_ }) -join ', ')" +
        "`n    (both empty: the order differs, or one list repeats a build)")
}

$sql = @('sql/base/auth_database.sql', 'sql/updates/auth', 'sql/custom/auth' | ForEach-Object { Join-Path $Source $_ } | Where-Object { Test-Path -LiteralPath $_ } |
    ForEach-Object { Get-ChildItem -LiteralPath $_ -Recurse -Filter *.sql -File })
if (-not $sql) { throw "No auth SQL under $Source/sql" }
$noRow = @($builds | Where-Object { -not ($sql | Select-String -Pattern "\(\s*$_\s*,\s*[0-9]+\s*,\s*[0-9]+\s*,\s*[0-9]+\s*," -List | Select-Object -First 1) })
if ($noRow) { $problems.Add("no build_info row in $Source/sql for: $($noRow -join ', ') (add an auth file, see patches/0003-*.patch)") }

$url = 'https://github.com/Karrz1/Karrz-playerbots-wow-forever/releases/latest/download/client-builds.txt'
$released = [IO.Path]::GetTempFileName()
try {
    # Windows PowerShell 5.1 does not offer TLS 1.2 by itself on every Windows
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    try { Invoke-WebRequest -Uri $url -OutFile $released -UseBasicParsing }
    catch { throw "Cannot download the last release's client builds ($url): $($_.Exception.Message)" }
    $old = Get-Builds $released
} finally { Remove-Item -LiteralPath $released -Force -ErrorAction SilentlyContinue }
if (-not $old) { throw "The last release's client-builds.txt lists no build ($url)." }
$dropped = @($old | Where-Object { $builds -notcontains $_ })
if ($dropped) { $problems.Add("accepted by the last release but no longer in client-builds.txt: $($dropped -join ', ')") }

if ($problems.Count) { throw ("Client build check failed:`n  " + ($problems -join "`n  ")) }
"Client builds: $($builds.Count) listed, all in the launcher and the auth SQL; the $($old.Count) of the last release are still accepted."
