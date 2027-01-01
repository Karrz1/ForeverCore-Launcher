# Run elevated by the launcher (one Windows permission prompt): points the game's portal name at the chosen server.
#   Apply-Server.ps1 -Portal trinity.actual.battle.net -Address 203.0.113.5
# Only the hosts line for exactly this portal name is replaced; a backup of the hosts file is kept once.
# This script does not touch certificates or trust settings.
param(
    [Parameter(Mandatory)][string]$Portal,
    [Parameter(Mandatory)][string]$Address,
    [string]$Marker = 'wow-forever-join'
)
$ErrorActionPreference = 'Stop'
if ($Portal -notmatch '^[A-Za-z0-9.-]+\.actual\.battle\.net$') { throw "Portal '$Portal' must end in .actual.battle.net" }
$ip = $null
if (-not [Net.IPAddress]::TryParse($Address, [ref]$ip)) { throw "Address '$Address' is not an IP address." }

if ($IsLinux -or $IsMacOS) {
    # /etc/hosts is written by root only: the new file is built here from the current one, root copies it in place (pkexec / sudo prompt; macOS: sudo or the system password window)
    . "$PSScriptRoot/platform.ps1"
    if ($Marker -notmatch '^[A-Za-z0-9._-]+$') { throw "Marker '$Marker' may only hold letters, digits and . _ -" }
    $old = @(); if (Test-Path -LiteralPath /etc/hosts -PathType Leaf) { $old = @(Get-Content -LiteralPath /etc/hosts) }
    $keep = @($old | Where-Object {
        $t = ($_ -replace '#.*$', '').Trim() -split '\s+'
        -not ($t.Count -ge 2 -and ($t[1..($t.Count - 1)] -contains $Portal))
    })
    $keep += ('{0} {1} # {2}' -f $ip.ToString(), $Portal, $Marker)
    $tmp = [IO.Path]::GetTempFileName()
    try {
        [IO.File]::WriteAllLines($tmp, [string[]]$keep, (New-Object Text.UTF8Encoding $false))
        $flush = if ($IsMacOS) { ' && { dscacheutil -flushcache; killall -HUP mDNSResponder; true; }' } else { '' }   # macOS caches names: the new line is only seen after that
        $rc = @(Invoke-AsRoot 'bash' @('-c', ('[[ -f /etc/hosts && ! -e /etc/hosts.wowforever.bak ]] && cp -p /etc/hosts /etc/hosts.wowforever.bak; install -m 644 "$1" /etc/hosts' + $flush), '_', $tmp))[-1]
    } finally { Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue }
    if ($rc -ne 0) { throw 'Could not write /etc/hosts.' }
    "hosts: $Portal -> $($ip.ToString())"
    return
}
$hosts = Join-Path $env:SystemRoot 'System32\drivers\etc\hosts'
$bak = $hosts + '.wowforever.bak'
# some PCs have no hosts file at all (removed by a cleaner tool): then it is simply made
$exists = Test-Path -LiteralPath $hosts -PathType Leaf
if ($exists -and -not (Test-Path $bak)) { Copy-Item $hosts $bak }
if (-not $exists) { New-Item -ItemType Directory -Force (Split-Path $hosts -Parent) | Out-Null }
$old = @(); if ($exists) { $old = @(Get-Content $hosts) }
$keep = @($old | Where-Object {
    $t = ($_ -replace '#.*$', '').Trim() -split '\s+'
    -not ($t.Count -ge 2 -and ($t[1..($t.Count - 1)] -contains $Portal))
})
$keep += ('{0} {1} # {2}' -f $ip.ToString(), $Portal, $Marker)
Set-Content $hosts $keep -Encoding ASCII
"hosts: $Portal -> $($ip.ToString())"
