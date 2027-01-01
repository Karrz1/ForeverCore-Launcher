# 0.1.45 update: bring an existing worldserver.conf up to the new shipped defaults.
# A line is changed only while it still holds the default we shipped before 0.1.45; a value the player set is left alone.
# Lines that start with # and files in worldserver.conf.d are never touched. A backup is made before the first change.
# Safe to run twice: after a successful run the marker file worldserver.conf.0145-done makes later runs do nothing, so a
# player who sets an old value again on purpose keeps it.
#   pwsh -File conf-update-0145.ps1 -Conf "C:\...\worldserver.conf"      (run with the world server stopped)
param([Parameter(Mandatory = $true)][string]$Conf)
$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $Conf -PathType Leaf)) { Write-Output "conf-0145: no file at $Conf, nothing to do"; exit 0 }
$marker = "$Conf.0145-done"
if (Test-Path -LiteralPath $marker) { Write-Output 'conf-0145: already done'; exit 0 }
if (Get-Process -Name worldserver -ErrorAction SilentlyContinue) { Write-Output 'conf-0145: stop the world server first'; exit 1 }

$bytes = [IO.File]::ReadAllBytes($Conf)
$bom   = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
$old   = [Text.UTF8Encoding]::new($false).GetString($bytes)
if ($bom) { $old = $old.Substring(1) }
$new   = $old
$done  = @()

# 1) bgpvp-1225: battleground rank points 250 / 100 -> 100 / 25, only when BOTH still hold our old values.
$win  = '(?m)^([ \t]*Classic\.PvPRank\.PointsBattlegroundWin[ \t]*=[ \t]*)250(?=[ \t]*\r?$)'
$loss = '(?m)^([ \t]*Classic\.PvPRank\.PointsBattlegroundLoss[ \t]*=[ \t]*)100(?=[ \t]*\r?$)'
if ([regex]::IsMatch($new, $win) -and [regex]::IsMatch($new, $loss)) {
    $new = [regex]::Replace($new, $win, '${1}100')
    $new = [regex]::Replace($new, $loss, '${1}25')
    $done += 'rank points'
}

# 2) clsfix-1225: warlock demon scaling lines get their new names (old names are no longer read).
$p    = 'Classic\.PetGearScaling\.'
$ap   = "(?m)^([ \t]*)${p}DemonSpellPowerToAP([ \t]*=[ \t]*)0\.57(?=[ \t]*\r?$)"
$dmg  = "(?m)^([ \t]*)${p}DemonSpellPowerToDamage([ \t]*=[ \t]*)0\.15[ \t]*(\r?)$"
$mana = "(?m)^[ \t]*${p}DemonManaRegenPct[ \t]*=[ \t]*1(\.0)?[ \t]*\r?\n"
$arm  = if ($new -match "(?m)^[ \t]*${p}DemonArmorPct[ \t]*=") { '' } else { "`${3}`n`${1}Classic.PetGearScaling.DemonArmorPct           = 0.35" }
$before = $new
$new  = [regex]::Replace($new, $ap, '${1}Classic.PetGearScaling.DemonAttackPowerPct     = 0.17')
$new  = [regex]::Replace($new, $dmg, '${1}Classic.PetGearScaling.DemonSpellDamagePct     = 0.10' + $arm + '${3}')
$new  = [regex]::Replace($new, $mana, '')
if ($new -cne $before) { $done += 'demon scaling' }

# 2b) the comment lines above those settings still name the old demon settings: same rewrite, only where our old text stands.
$c    = '(?m)^#([ \t]+)Classic\.PetGearScaling\.'
$cap  = "${c}DemonSpellPowerToAP[ \t]*= 0\.57  share of strongest spell school -> demon AP \(unverified\)[ \t]*(\r?)$"
$cdmg = "${c}DemonSpellPowerToDamage = 0\.15  share of strongest spell school -> demon damage \(unverified\)[ \t]*(\r?)$"
$cman = "(?m)^#[ \t]+Classic\.PetGearScaling\.DemonManaRegenPct[ \t]*= 1\.0   share of owner mana regen[^\r\n]*\r?\n#[ \t]+owner's LIVE rate \(dips during the[ \t]*\r?\n#[ \t]+five-second rule\); pass-through guess[ \t]*\r?\n"
$carm = if ($new -match "(?m)^#[ \t]+Classic\.PetGearScaling\.DemonArmorPct") { '' } else { "`${2}`n#`${1}Classic.PetGearScaling.DemonArmorPct           = 0.35  share of owner armor (verified)" }
$cbefore = $new
$new  = [regex]::Replace($new, $cap,  '#${1}Classic.PetGearScaling.DemonAttackPowerPct     = 0.17  share of strongest spell school -> demon AP (verified)${2}')
$new  = [regex]::Replace($new, $cdmg, '#${1}Classic.PetGearScaling.DemonSpellDamagePct     = 0.10  share of strongest spell school -> demon damage (verified)' + $carm + '${2}')
$new  = [regex]::Replace($new, $cman, '')
if ($new -cne $cbefore) { $done += 'demon comments' }

# 3) owdiff1225: kill experience as live, Classic.ForeverKillXp 0 -> 1.
$kxp = '(?m)^([ \t]*Classic\.ForeverKillXp[ \t]*=[ \t]*)0(?=[ \t]*\r?$)'
if ([regex]::IsMatch($new, $kxp)) { $new = [regex]::Replace($new, $kxp, '${1}1'); $done += 'kill experience' }

# 4) patchnotes-1225: instances a player may enter per hour, AccountInstancesPerHour 10 -> 5 (live hotfix of 20 November).
$iph = '(?m)^([ \t]*AccountInstancesPerHour[ \t]*=[ \t]*)10(?=[ \t]*\r?$)'
if ([regex]::IsMatch($new, $iph)) { $new = [regex]::Replace($new, $iph, '${1}5'); $done += 'instances per hour' }

# 5) charsafe-1225: the database error log is kept to 100 MB with 3 old files. Only the exact line we shipped is changed.
$dbe = '(?m)^Appender\.DBErrors=2,2,0,DBErrors\.log,w(?=\r?$)'
if ([regex]::IsMatch($new, $dbe)) { $new = [regex]::Replace($new, $dbe, 'Appender.DBErrors=2,2,0,DBErrors.log,w,104857600,3'); $done += 'database error log size' }

if ($new -cne $old) {
    $backup = "$Conf.before-0145"
    if (-not (Test-Path -LiteralPath $backup)) { Copy-Item -LiteralPath $Conf $backup }
    $out = [Text.UTF8Encoding]::new($false).GetBytes($new)
    if ($bom) { $out = [byte[]](0xEF, 0xBB, 0xBF) + $out }
    [IO.File]::WriteAllBytes($Conf, $out)
    Write-Output ('conf-0145: changed ' + ($done -join ', ') + "; backup $backup")
} else {
    Write-Output 'conf-0145: nothing to change'
}
Set-Content -LiteralPath $marker -Value (Get-Date -Format o)
exit 0
