# Copies the ForeverBots addon into the client's AddOns folder and leaves it enabled. Required: the client (70707) has no
# working native /w, so whispering a bot (/w, /whisper, /t, /tell, /cw) only works through this addon.
#   .\install-addon.ps1 -Client "C:\WoW Forever Client"
param([string]$Client)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
# the game folder is remembered, so updates can refresh the add-on without asking
. (Join-Path $PSScriptRoot 'platform.ps1')   # Invoke-AsRoot: the add-on copy asks for more rights when the game folder is protected
. (Join-Path $PSScriptRoot 'ClientBuild.ps1')
if (-not $Client -and (Get-SavedClient $root)) { $Client = (Get-SavedClient $root).Dir }
if (-not $Client) { throw 'Usage: install-addon.ps1 -Client "<your WoW folder>"' }
# the remembered folder (updates pass it in) may be a backup copy an earlier install found; the Battle.net install is used then
$saved = Get-SavedClient $root
if ($saved -and $saved.Dir -eq $Client) {
    $better = Get-BetterThanSaved $root
    if ($better) { Write-Host "Not using $Client (it looks like a backup copy); using the Battle.net install $better."; $Client = $better }
}
# Leaves exactly one copy of an add-on ($name: ForeverBots, ForeverDots, ...) in an AddOns folder: copies named like it
# (ForeverBots.bak, ForeverBots-old, "ForeverBots (2)") are removed, and the add-on folder itself is deleted and copied fresh, never
# merged into, so no file of an older version stays.
$script:CopyAddon = {
    param([string]$src, [string]$addons, [string]$name)
    New-Item -ItemType Directory -Force -Path $addons | Out-Null
    foreach ($d in @(Get-ChildItem -LiteralPath $addons -Directory -ErrorAction SilentlyContinue)) {
        if ($d.Name -ne $name -and $d.Name -match ('^' + $name + '($|[^A-Za-z0-9])')) {
            Write-Host "Removing the old copy $($d.FullName)"
            Remove-Item -LiteralPath $d.FullName -Recurse -Force
        }
    }
    $target = Join-Path $addons $name
    if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force }
    Copy-Item -LiteralPath $src -Destination $target -Recurse -Force
}
function Install-CleanAddon([string]$src, [string]$addons, [string]$name = 'ForeverBots') {
    try { & $script:CopyAddon $src $addons $name }
    catch {
        # Windows: a game folder in Program Files may not be writable without administrator rights. The install runs as the normal user, so
        # this one copy is done in an administrator process (one Windows prompt); a refused prompt is told as such.
        $denied = $_.Exception -is [UnauthorizedAccessException] -or $_.Exception.InnerException -is [UnauthorizedAccessException]
        if ($IsUnixLike -or -not $denied) { throw }
        Write-Host "Windows protects ${addons}: asking for permission to copy the add-on there."
        $esc = { param($s) "'" + ($s -replace "'", "''") + "'" }
        $cmd = "`$ErrorActionPreference = 'Stop'; & { $($script:CopyAddon.ToString()) } $(& $esc $src) $(& $esc $addons) $(& $esc $name)"
        $enc = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($cmd))
        $rc = @(Invoke-AsRoot 'powershell.exe' @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-EncodedCommand', $enc))[-1]
        if ($rc -eq 1223) { throw "The Windows permission was refused, so the add-on could not be copied into $addons. Run Install again and answer Yes, or copy the folder $src there yourself." }
        if ($rc -ne 0) { throw "The add-on could not be copied into $addons (exit code $rc)." }
    }
    $target = Join-Path $addons $name
    if (-not (Test-Path -LiteralPath (Join-Path $target "$name.toc"))) { throw "the add-on did not copy to $target" }
}
# The version in an add-on's .toc ("## Version: 2.11.0", "## Version: 1.0.1 Remastered") as a [version], or $null.
function Get-AddonVersion([string]$dir, [string]$name) {
    $toc = Join-Path $dir "$name.toc"
    if (-not (Test-Path -LiteralPath $toc)) { return $null }
    $m = Select-String -LiteralPath $toc -Pattern '^##\s*Version:\s*v?(\d+)(?:\.(\d+))?(?:\.(\d+))?' | Select-Object -First 1
    if (-not $m) { return $null }
    $g = $m.Matches[0].Groups
    $n = @(foreach ($i in 1..3) { if ($g[$i].Success) { [int]$g[$i].Value } else { 0 } })
    New-Object Version $n[0], $n[1], $n[2]
}
# ForeverBots Panel and ForeverGM Panel are Oxide's (Tempritscher's) and also come out on their own between our releases: a newer copy
# the player put in is kept, never replaced by the older one in this package.
$KeepNewerAddons = @('ForeverBotsPanel', 'ForeverGMPanel', 'TortoiseBotsForeverManager')
function Test-NewerInstalled([string]$src, [string]$addons, [string]$name) {
    if ($KeepNewerAddons -notcontains $name) { return $false }
    $ours = Get-AddonVersion $src $name
    $have = Get-AddonVersion (Join-Path $addons $name) $name
    return [bool]($ours -and $have -and $have -gt $ours)
}
# The other game folders of the same install (beta, Forever release, Classic) that already hold the add-on get the same fresh copy,
# so no game folder keeps an old one.
function Update-OtherAddonCopies([string]$src, [string]$clientRoot, [string]$done, [string]$name = 'ForeverBots') {
    foreach ($sub in '_forever_', '_classic_beta_', '_classic_', '_classic_era_', '') {
        $addons = if ($sub) { Join-Path $clientRoot "$sub/Interface/AddOns" } else { Join-Path $clientRoot 'Interface/AddOns' }
        if (-not (Test-Path -LiteralPath (Join-Path $addons $name))) { continue }
        if (Test-NewerInstalled $src $addons $name) { continue }
        if ((Resolve-Path -LiteralPath $addons).Path.TrimEnd('\', '/') -eq (Resolve-Path -LiteralPath $done).Path.TrimEnd('\', '/')) { continue }
        Install-CleanAddon $src $addons $name
        Write-Host "Also refreshed $addons/$name"
    }
}
$src = Join-Path $root 'addons/ForeverBots'
if (-not (Test-Path $src)) { throw "addon not found at $src" }
$dest = $null
# into the game folder of the build the server accepts (the beta and the Forever release can be installed side by side)
$use = Select-ClientProduct $root $Client
if ($use) { $dest = Join-Path $use.Dir 'Interface/AddOns' }
foreach ($sub in '_forever_/Interface/AddOns', '_classic_beta_/Interface/AddOns', '_classic_/Interface/AddOns', 'Interface/AddOns') {
    if ($dest) { break }
    $p = Join-Path $Client $sub
    if (Test-Path -LiteralPath (Split-Path $p -Parent)) { $dest = $p; break }
}
if (-not $dest) { $dest = Join-Path $Client '_forever_/Interface/AddOns' }   # verify folder name against a real client
Install-CleanAddon $src $dest
Update-OtherAddonCopies $src $Client $dest
# The add-ons shipped beside it (addons/<name>), the same way: ForeverBotsLang (the Remastered ForeverBots keeps the chosen language
# there), ForeverDots, Forever Combat Nameplates, Oxide's ForeverBots Panel and ForeverGM Panel, and the TortoiseBots team's
# TortoiseBotsForeverManager (by Sagiroth, MIT; for the TortoiseBots beta's bots, idle on ours)
$shipped = @('ForeverBots')
foreach ($a in 'ForeverBotsLang', 'ForeverDots', 'ForeverCombatNameplates', 'ForeverBotsPanel', 'ForeverGMPanel', 'TortoiseBotsForeverManager') {
    $aSrc = Join-Path $root "addons/$a"
    if (-not (Test-Path -LiteralPath (Join-Path $aSrc "$a.toc"))) { continue }
    if (Test-NewerInstalled $aSrc $dest $a) {
        Write-Host "Kept $a $(Get-AddonVersion (Join-Path $dest $a) $a) in $dest (newer than the $(Get-AddonVersion $aSrc $a) in this package)."
    } else { Install-CleanAddon $aSrc $dest $a }
    Update-OtherAddonCopies $aSrc $Client $dest $a
    $shipped += $a
}
# The Classic Forever dungeon-bot add-on (another server's) sends ".dungeonbots ..." chat commands at login, which this server does
# not have ("Command 'dungeonbots presets' does not exist"). It is not ours and is left untouched; the player is only told.
if (Test-Path -LiteralPath (Join-Path $dest 'ClassicForever_Bots')) {
    Write-Host "Note: the add-on ClassicForever_Bots is installed. It is made for another server and prints 'Command dungeonbots presets does not exist' here. Untick it in the AddOns list on the character screen."
}
Save-Client $root $Client
"$($shipped -join ', ') installed to $dest. In the character select screen click AddOns and make sure they are ticked (and 'Load out of date AddOns' if shown)."
