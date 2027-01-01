# Dot-sourced by the start scripts. Compares the build of the game client with the build the realm accepts (a realm only lists for a
# client whose build equals realmlist.gamebuild; a Battle.net-patched client logs in but sees "no realms online"). Warns only, never stops a start.
. "$PSScriptRoot/platform.ps1"

# The launcher runs Start-WoWForever.ps1 -PrepareOnly with no console window, its output going to a pipe. Windows PowerShell 5.1
# then fails every coloured Write-Host with "The handle is invalid": a colour needs a console to set it on. ensure-data.ps1 and
# refresh-db2.ps1 stopped there, so the server never started (a player, 0.1.42). Without a console the colour is left out and the
# text still goes to the launcher's log. This file is dot-sourced before any coloured output by every script on that path, and the
# function is seen by the scripts they call. Windows only: PowerShell 7 on Linux and macOS writes colours without a console, and
# there the console colour that was read cannot be set back.
$script:HostHasConsoleColor = $true
if (-not $IsUnixLike) { try { $Host.UI.RawUI.ForegroundColor = $Host.UI.RawUI.ForegroundColor } catch { $script:HostHasConsoleColor = $false } }
if (-not $script:HostHasConsoleColor) {
    function Write-Host {
        param(
            [Parameter(Position = 0, ValueFromPipeline = $true, ValueFromRemainingArguments = $true)] $Object,
            [switch] $NoNewline,
            $Separator = ' ',
            [ConsoleColor] $ForegroundColor,
            [ConsoleColor] $BackgroundColor)
        process { Microsoft.PowerShell.Utility\Write-Host -Object $Object -NoNewline:$NoNewline -Separator $Separator }
    }
}

function Get-RealmBuild([string]$Root) {
    # the newest "SET gamebuild=N" in the shipped auth updates is what the realm was set to
    $build = $null
    foreach ($f in @(Get-ChildItem (Join-Path $Root 'sql/custom/auth') -Filter '*.sql' -File -ErrorAction SilentlyContinue | Sort-Object Name)) {
        $m = [regex]::Matches((Get-Content $f.FullName -Raw -ErrorAction SilentlyContinue), '(?i)SET\s+`?gamebuild`?\s*=\s*(\d+)')
        if ($m.Count) { $build = [int]$m[$m.Count - 1].Groups[1].Value }
    }
    $build
}
# The child of $Dir called $Name (its full path), whatever the case of its name, or $null. The game's files come from Windows and Linux
# file names are case-sensitive (Wow.exe, WTF).
function Get-CiChild([string]$Dir, [string]$Name) {
    if (-not $Dir) { return $null }
    $p = Join-Path $Dir $Name
    if (Test-Path -LiteralPath $p) { return $p }
    if ($IsUnixLike) {
        $hit = Get-ChildItem -LiteralPath $Dir -Force -ErrorAction SilentlyContinue | Where-Object { $_.Name -ieq $Name } | Select-Object -First 1
        if ($hit) { return $hit.FullName }
    }
    $null
}
# Battle.net products a WoW Forever client folder can hold, with their game folder and program. Two of them are installed side by side
# now and have different builds: the beta (wow_classic_beta) and the Forever release (wowf). The build decides which one is used.
$ClientLayouts = [ordered]@{ 'wow_classic_beta' = @('_classic_beta_', 'WowB.exe'); 'wowf' = @('_forever_', 'Wow.exe') }
# Shown when no installed client has an accepted build.
$ClientInstallHint = if ($IsMacOS) { 'Install the Mac game with Battle.net (WoW Forever, product wowf), then choose its folder: /Applications/World of Warcraft (the one with .build.info, _forever_ and World of Warcraft.app). If Battle.net already has a newer build than this repack, a repack update for it usually follows soon (see our Discord).' } else { 'Update the game with Battle.net (WoW Forever), then choose its folder: the one with _forever_ (Wow.exe) or _classic_beta_ (WowB.exe). If Battle.net already has a newer build than this repack, a repack update for it usually follows soon (see our Discord).' }
# The game program in a game folder (_forever_ / _classic_beta_): Wow.exe / WowB.exe (the Windows client, also under Wine); on macOS the
# native client is the app bundle "World of Warcraft.app" (the launcher's own re-signed copy "World of Warcraft Forever.app" does not count).
# Returns its path, or $null.
function Get-ClientProgram([string]$GameDir, [string]$ExeName) {
    $p = Get-CiChild $GameDir $ExeName
    if ($p) { return $p }
    if ($IsMacOS -and $GameDir) {
        $app = @(Get-ChildItem -LiteralPath $GameDir -Directory -Filter 'World of Warcraft*.app' -ErrorAction SilentlyContinue | Where-Object { $_.Name -ne 'World of Warcraft Forever.app' } | Sort-Object Name | Select-Object -First 1)
        if ($app.Count) { return $app[0].FullName }
    }
    $null
}
# The build of a native Mac game app: the last number of CFBundleVersion in Contents/Info.plist (1.60.1.70938 gives 70938), or $null.
function Get-MacAppBuild([string]$App) {
    $plist = Join-Path $App 'Contents/Info.plist'
    if (-not (Test-Path -LiteralPath $plist -PathType Leaf)) { return $null }
    $v = (& /usr/bin/plutil -extract CFBundleVersion raw -o - $plist 2>$null | Select-Object -First 1)
    if ("$v" -match '(\d+)$') { return [int]$Matches[1] }
    $null
}

# One row per product in the client folder's .build.info: Product, Build (the last number of Version), Dir (its game folder, or $null
# when that folder is not there). $ClientDir can be the folder with .build.info or a game folder in it (_forever_ / _classic_beta_);
# a game folder only yields its own product.
function Get-ClientProducts([string]$ClientDir) {
    if (-not $ClientDir) { return @() }
    $base = $ClientDir; $only = $null
    if (-not (Test-Path -LiteralPath (Join-Path $base '.build.info'))) {
        $only = Split-Path $ClientDir -Leaf
        $base = Split-Path $ClientDir -Parent
    }
    $info = Join-Path $base '.build.info'
    if (-not (Test-Path -LiteralPath $info)) { return @() }
    $lines = @(Get-Content -LiteralPath $info -ErrorAction SilentlyContinue)
    if ($lines.Count -lt 2) { return @() }
    $col = @(@($lines[0] -split '\|') | ForEach-Object { ($_ -split '!')[0] })
    $iv = [array]::IndexOf($col, 'Version'); $ip = [array]::IndexOf($col, 'Product')
    if ($iv -lt 0) { return @() }
    foreach ($l in @($lines | Select-Object -Skip 1 | Where-Object { $_.Trim() })) {
        $f = $l -split '\|'
        $product = if ($ip -ge 0) { $f[$ip].Trim() } else { '' }
        $build = if ($f[$iv].Trim() -match '(\d+)$') { [int]$Matches[1] } else { $null }
        $dir = $null
        if ($ClientLayouts.Contains($product)) {
            $d = Join-Path $base $ClientLayouts[$product][0]
            $prog = Get-ClientProgram $d $ClientLayouts[$product][1]
            if ($prog) {
                $dir = $d
                if ($IsMacOS -and $prog.EndsWith('.app')) { $appBuild = Get-MacAppBuild $prog; if ($appBuild) { $build = $appBuild } }   # the app is what runs: its own version, else .build.info
            }
        }
        if ($only -and $dir -and (Split-Path $dir -Leaf) -ne $only) { continue }
        [pscustomobject]@{ Product = $product; Build = $build; Dir = $dir }
    }
}
# The client builds this package works with, preferred first: repack\client-builds.txt (one list for the scripts and the launcher),
# else the realm's build.
# Builds the player chose to play although no release knows them yet (config\untested-builds.txt) come last, so a known client
# is always preferred.
function Get-AcceptedBuilds([string]$Root) {
    $list = @(Get-KnownBuilds $Root)
    foreach ($b in @(Get-UntestedBuilds $Root)) { if ($list -notcontains $b.Build) { $list += $b.Build } }
    $list
}
function Get-KnownBuilds([string]$Root) {
    $f = Join-Path $Root 'repack/client-builds.txt'
    $list = @(Get-Content $f -ErrorAction SilentlyContinue | ForEach-Object { $_.Trim() } | Where-Object { $_ -match '^\d+$' } | ForEach-Object { [int]$_ })
    if ($list.Count) { return $list }
    $r = Get-RealmBuild $Root
    if ($r) { return @($r) }
    @()
}
# Second line of server\data\dbc\.client-build. Some table records come locked (encrypted) in the game files until Blizzard releases
# their key; the extractor then writes them empty. When a release builds new keys into mapextractor.exe (70790: two keys for the Forever
# launch content; 70840: three more), this changes, and refresh-db2.ps1 extracts the tables once more on the same client build.
# 2026-12-21: the package ships the key list (server\TactKeys.txt) for when the extractor cannot download it; tables made by an
# extraction whose download failed (a Chinese Windows install had the raid MapDifficulty rows locked, a player) are made once more.
$TableKeysRevision = 'keys 2026-12-21'
# The second line for tables just extracted: $TableKeysRevision when the extractor had a key list (it writes dbc\.tact-keys:
# online, file or online+file), 'keys missing' when it had none, so refresh-db2.ps1 extracts them again at the next start.
# An extractor older than that record writes no file; its tables are taken as they are.
function Get-TableKeysStamp([string]$Dbc) {
    $f = Join-Path $Dbc '.tact-keys'
    if (-not (Test-Path -LiteralPath $f)) { return $TableKeysRevision }
    $got = "$(Get-Content -LiteralPath $f -TotalCount 1)".Trim()
    if ($got -ne 'none') { return $TableKeysRevision }
    Write-Warning 'The game tables were extracted without the encryption key list (server/TactKeys.txt missing and the download failed), so records of new content are missing. They are extracted again at the next start.'
    'keys missing'
}
# The version (major, minor, bugfix) of the realm's build, from the newest build_info row of the shipped auth updates for it.
function Get-RealmVersion([string]$Root) {
    $realm = Get-RealmBuild $Root
    if (-not $realm) { return $null }
    $v = $null
    foreach ($f in @(Get-ChildItem (Join-Path $Root 'sql/custom/auth') -Filter '*.sql' -File -ErrorAction SilentlyContinue | Sort-Object Name)) {
        $m = [regex]::Matches((Get-Content $f.FullName -Raw -ErrorAction SilentlyContinue), "\(\s*$realm\s*,\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*,")
        if ($m.Count) { $g = $m[$m.Count - 1].Groups; $v = '{0}.{1}.{2}' -f $g[1].Value, $g[2].Value, $g[3].Value }
    }
    $v
}
# Untested client builds: newer than every build this release knows, of the same game version (1.60.1.N), which the player agreed to
# play at their own risk in the launcher (or the host allowed: launcher Host for friends, New game build, or Host-For-Others.cmd -AllowBuild N). One full version per line in
# config\untested-builds.txt. A build a release later knows is no longer untested and is left out (and cleaned from the file).
function Get-UntestedBuilds([string]$Root) {
    $f = Join-Path $Root 'config/untested-builds.txt'
    if (-not (Test-Path $f)) { return @() }
    $known = @(Get-KnownBuilds $Root)
    $max = ($known + @(0) | Measure-Object -Maximum).Maximum
    $ver = Get-RealmVersion $Root
    $keep = @(); $out = @()
    foreach ($l in @(Get-Content $f -ErrorAction SilentlyContinue)) {
        $t = $l.Trim()
        if (-not ($t -match '^(\d+\.\d+\.\d+)\.(\d+)$')) { continue }
        $b = [int]$Matches[2]
        if ($b -le $max -or ($ver -and $Matches[1] -ne $ver)) { continue }
        $keep += $t
        $out += [pscustomobject]@{ Build = $b; Version = $Matches[1] }
    }
    if ($keep.Count -ne @(Get-Content $f -ErrorAction SilentlyContinue | Where-Object { $_.Trim() }).Count) {
        try { if ($keep.Count) { Set-Content $f $keep -Encoding ascii } else { Remove-Item $f -Force } } catch { }
    }
    $out
}
# Adds client version $Version (1.60.1.N) to config\untested-builds.txt. $null when added (or already there), else why not.
function Add-UntestedBuild([string]$Root, [string]$Version) {
    if (-not ($Version -match '^(\d+\.\d+\.\d+)\.(\d+)$')) { return "$Version is not a client version like 1.60.1.70700." }
    $b = [int]$Matches[2]; $v = $Matches[1]
    $known = @(Get-KnownBuilds $Root)
    if ($known -contains $b) { return $null }
    $max = ($known + @(0) | Measure-Object -Maximum).Maximum
    if ($b -le $max) { return "Build $b is older than build $max, the newest this release knows: update the game with Battle.net." }
    $ver = Get-RealmVersion $Root
    if ($ver -and $v -ne $ver) { return "$Version is not a $ver build; only a newer $ver build can be played untested." }
    if (@(Get-UntestedBuilds $Root | Where-Object { $_.Build -eq $b }).Count) { return $null }
    $f = Join-Path $Root 'config/untested-builds.txt'
    New-Item -ItemType Directory -Force (Split-Path $f -Parent) | Out-Null
    Add-Content $f "$v.$b" -Encoding ascii
    $null
}
function Remove-UntestedBuild([string]$Root, [int]$Build) {
    $f = Join-Path $Root 'config/untested-builds.txt'
    if (-not (Test-Path $f)) { return }
    $keep = @(Get-Content $f | Where-Object { $_.Trim() -and $_.Trim() -notmatch "\.$Build$" })
    if ($keep.Count) { Set-Content $f $keep -Encoding ascii } else { Remove-Item $f -Force }
}
# bnetserver and worldserver only let in a build that has a build_info row, and read the table at startup: run before they start.
# Writes the rows of the untested builds (the realm's own gamebuild never changes); safe to run every start.
function Sync-UntestedBuildRows([string]$Root) {
    try {
        $rows = @(Get-UntestedBuilds $Root)
        if (-not $rows.Count) { return }
        $sql = ''
        foreach ($r in $rows) {
            $p = $r.Version -split '\.'
            $sql += "DELETE FROM build_info WHERE build=$($r.Build); INSERT INTO build_info (build,majorVersion,minorVersion,bugfixVersion,hotfixVersion) VALUES ($($r.Build),$([int]$p[0]),$([int]$p[1]),$([int]$p[2]),NULL); "
        }
        # the login database as bnetserver.conf names it (LoginDatabaseInfo "host;port;user;password;database"), else the repack's "auth"
        $db = 'auth'
        $bnet = Join-Path $Root 'server/bnetserver.conf'
        $m = if (Test-Path -LiteralPath $bnet) { Select-String -LiteralPath $bnet -Pattern '^\s*LoginDatabaseInfo\s*=\s*"?([^"]*)"?' | Select-Object -Last 1 }
        if ($m) { $parts = $m.Matches[0].Groups[1].Value -split ';'; if ($parts.Count -ge 5 -and $parts[4].Trim()) { $db = $parts[4].Trim() } }
        # mysql's own error lines are read here, not printed as a red error: a native command's error output stops a script that runs
        # with ErrorActionPreference Stop in Windows PowerShell 5.1
        $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        try { $out = @(& "$Root/mysql/bin/mysql$ExeSuffix" "--defaults-file=$Root/config/my.ini" -u root $db -e $sql 2>&1 | ForEach-Object { "$_" }); $code = $LASTEXITCODE }
        finally { $ErrorActionPreference = $prev }
        if ($code) {
            # ERROR 1146: the login database has no build_info table (a player, 21 Nov 2026, an older install). It is not made here: an
            # empty login database gets all its tables from the server's own setup, which a table made here would stop.
            if (($out -join ' ') -match 'ERROR 1146') { "Untested client build(s) not allowed yet: the login database ($db) has no build_info table, so it is not set up yet or comes from an older install. They are let in at the first start after it has one."; return }
            throw "mysql exit code ${code}: $(($out | Select-Object -Last 2) -join ' ')"
        }
        "Untested client build(s) $(($rows | ForEach-Object { $_.Build }) -join ', ') allowed (played at your own risk)."
    } catch { Write-Warning "Could not allow the untested client build(s): $($_.Exception.Message)" }
}
# The realm is on the first build of client-builds.txt (the newest auth update sets it); bnetserver and worldserver also let in the
# other listed builds (Realm.AlsoAcceptBuilds), so a player whose client Battle.net has patched (or not yet) can still log in.
# worldserver needs the line too: it builds the realm entry a client asks for before character create, and without its build in the
# list that entry is empty and Finish does nothing (seen with 70755 on 3 November 2026). Run before the servers start; writes each
# conf only when the line differs.
function Sync-AlsoAcceptBuilds([string]$Root) {
    $realm = Get-RealmBuild $Root
    if (-not $realm) { return }
    $also = @(Get-AcceptedBuilds $Root | Where-Object { $_ -ne $realm })
    $want = 'Realm.AlsoAcceptBuilds = "' + ($also -join ',') + '"'
    foreach ($name in 'bnetserver.conf', 'worldserver.conf') {
        try {
            $conf = Join-Path $Root "server/$name"
            if (-not (Test-Path $conf)) { continue }
            $lines = @(Get-Content $conf)
            $hit = $false
            $out = @(foreach ($l in $lines) { if ($l -match '^\s*Realm\.AlsoAcceptBuilds\s*=') { $hit = $true; $want } else { $l } })
            if (-not $hit) { $out += $want }
            # bnetserver reads Network.RequestsPerSecond and warns when an older conf has no such line (the server falls back to 10)
            if ($name -eq 'bnetserver.conf' -and -not @($out | Where-Object { $_ -match '^\s*Network\.RequestsPerSecond\s*=' }).Count) { $out += 'Network.RequestsPerSecond = 10' }
            if (($out -join "`n") -ne ($lines -join "`n")) { Set-Content $conf $out -Encoding ascii }
        } catch { Write-Warning "Could not set Realm.AlsoAcceptBuilds in $($name): $($_.Exception.Message)" }
    }
}
# The installed product of $ClientDir to use: the one with the first accepted build that has its game folder, or $null.
# The text languages Battle.net has downloaded for one game (its row in .build.info: Tags lists "ruRU text?" per language), or an
# empty list when that is not readable. $GameDir is the game folder (_forever_ / _classic_beta_), $Product its .build.info product.
function Get-ClientTextLocales([string]$GameDir, [string]$Product) {
    $info = Join-Path (Split-Path $GameDir -Parent) '.build.info'
    $lines = @(Get-Content -LiteralPath $info -ErrorAction SilentlyContinue)
    if ($lines.Count -lt 2) { return @() }
    $col = @(@($lines[0] -split '\|') | ForEach-Object { ($_ -split '!')[0] })
    $it = [array]::IndexOf($col, 'Tags'); $ip = [array]::IndexOf($col, 'Product')
    if ($it -lt 0) { return @() }
    foreach ($l in @($lines | Select-Object -Skip 1 | Where-Object { $_.Trim() })) {
        $f = $l -split '\|'
        if ($f.Count -le $it) { continue }
        if ($Product -and $ip -ge 0 -and $f.Count -gt $ip -and $f[$ip].Trim() -ne $Product) { continue }   # another game's row
        return @([regex]::Matches($f[$it], '\b([a-z]{2}[A-Z]{2}) text\?') | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique)
    }
    @()
}
# The language the game shows its texts in, for the server's game tables (server\data\dbc\<language>) and the NPC and quest names.
# 0.1.29 took the first language word anywhere in .build.info, which can be another game's row (an English retail row before the
# Russian Forever one) or a speech language, so a Russian client got English tables. Now, in this order:
#   1. textLocale in the game's WTF\ForeverLauncher.wtf (the file the launcher starts the game with), then WTF\Config.wtf,
#      when Battle.net has that language for this game (or the list is not readable)
#   2. the text language Battle.net downloaded for this game's own row: English when it is there, else the first one
#   3. enUS
# Returns Locale (enGB is read as enUS: the English tables are enUS), Source (where it came from, for the log), Installed (list).
function Get-ClientLocale([string]$GameDir, [string]$Product) {
    $installed = @(Get-ClientTextLocales $GameDir $Product)
    $norm = { param($l) if ($l -eq 'enGB') { 'enUS' } else { $l } }
    foreach ($w in 'ForeverLauncher.wtf', 'Config.wtf') {
        $f = Get-CiChild (Get-CiChild $GameDir 'WTF') $w
        if (-not $f) { continue }
        $m = Select-String -LiteralPath $f -Pattern '^\s*SET\s+textLocale\s+"([a-zA-Z]{4})"' -ErrorAction SilentlyContinue | Select-Object -First 1
        if (-not $m) { continue }
        $l = $m.Matches[0].Groups[1].Value
        if (-not $installed.Count -or $installed -contains $l) {
            return [pscustomobject]@{ Locale = (& $norm $l); Source = "textLocale in WTF${PathSep}$w"; Installed = $installed }
        }
    }
    if ($installed.Count) {
        $l = if ($installed -contains 'enUS') { 'enUS' } elseif ($installed -contains 'enGB') { 'enGB' } else { $installed[0] }
        return [pscustomobject]@{ Locale = (& $norm $l); Source = "the text languages installed for $Product"; Installed = $installed }
    }
    [pscustomobject]@{ Locale = 'enUS'; Source = 'nothing found, English'; Installed = $installed }
}
function Select-ClientProduct([string]$Root, [string]$ClientDir) {
    $rows = @(Get-ClientProducts $ClientDir | Where-Object { $_.Dir })
    foreach ($b in Get-AcceptedBuilds $Root) {
        $hit = @($rows | Where-Object { $_.Build -eq $b })
        if ($hit.Count) { return $hit[0] }
    }
    $null
}
# The place of $ClientDir's best client build in the accepted list (0 = preferred), or 99 when none is accepted.
function Get-ClientRank([string]$Root, [string]$ClientDir) {
    $use = Select-ClientProduct $Root $ClientDir
    if (-not $use) { return 99 }
    [array]::IndexOf([int[]]@(Get-AcceptedBuilds $Root), [int]$use.Build)
}
# A folder whose name says it is a copy (F:\wow-70532-backup, "World of Warcraft - Copy", ...). Such a folder is only used when
# nothing else fits or the player chose it.
function Test-BackupPath([string]$Dir) { [bool]($Dir -match '(?i)(^|[^a-z])(backups?|bak|old|copy|kopie|sicherung)([^a-z]|$)') }
# Linux, macOS: the game folder the launcher saved (~/.config/forever-launcher/settings.json, key GameDir; a game folder such as .../_forever_), or $null.
function Get-LauncherGameDir {
    $cfg = if ($env:XDG_CONFIG_HOME) { $env:XDG_CONFIG_HOME } else { "$HOME/.config" }
    try { $g = (Get-Content -LiteralPath "$cfg/forever-launcher/settings.json" -Raw -ErrorAction Stop | ConvertFrom-Json).GameDir; if ($g) { return "$g" } } catch { }
    $null
}
# The Wine prefixes (folders with a drive_c) a Windows game may be in: ~/.wine*, ~/Games/battlenet; macOS also the CrossOver, Whisky and
# Sikarugir bottles and every folder in ~/Games. Callers look for the game inside drive_c; a prefix that is not there is simply empty.
function Get-WinePrefixes {
    $pre = @(Get-ChildItem -LiteralPath $HOME -Directory -Filter '.wine*' -Force -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName }) + @("$HOME/Games/battlenet")
    if ($IsMacOS) {
        foreach ($b in "$HOME/Library/Application Support/CrossOver/Bottles", "$HOME/Library/Containers/com.isaacmarovitz.Whisky/Bottles", "$HOME/Library/Application Support/com.isaacmarovitz.Whisky/Bottles", "$HOME/Games") {
            $pre += @(Get-ChildItem -LiteralPath $b -Directory -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })
        }
        foreach ($a in @(Get-ChildItem -LiteralPath "$HOME/Applications/Sikarugir" -Directory -Filter '*.app' -ErrorAction SilentlyContinue)) { $pre += "$($a.FullName)/Contents/SharedSupport/prefix" }
    }
    $pre
}
# The client folders (with .build.info) Battle.net has installed, from the World of Warcraft uninstall entries in the registry.
# Battle.net's own files (ProgramData\Battle.net\Agent\product.db) are not read by a script: antivirus programs treat a
# PowerShell script that reads Battle.net data as a password stealer. The launcher finds the client itself and passes it in.
function Get-BattleNetClients {
    $paths = New-Object System.Collections.Generic.List[string]
    if ($IsUnixLike) {   # no registry: the folder the launcher saved, and the World of Warcraft folders of the usual Wine prefixes
        $g = Get-LauncherGameDir; if ($g) { $paths.Add($g) }
        if ($IsMacOS) { $paths.Add('/Applications/World of Warcraft') }   # where Battle.net puts the native Mac client
        $prefixes = Get-WinePrefixes
        foreach ($pre in $prefixes) {
            foreach ($rel in 'Program Files (x86)/World of Warcraft', 'Program Files/World of Warcraft') {
                if (Test-Path -LiteralPath "$pre/drive_c/$rel") { $paths.Add("$pre/drive_c/$rel") }
            }
        }
    }
    foreach ($k in 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*', 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*') {
        try {
            foreach ($e in @(Get-ItemProperty $k -ErrorAction SilentlyContinue)) {
                if ("$($e.DisplayName)" -match 'World of Warcraft' -and $e.InstallLocation) { $paths.Add([string]$e.InstallLocation) }
            }
        } catch { }
    }
    $out = New-Object System.Collections.Generic.List[string]
    foreach ($p in $paths) {
        $d = if ($IsUnixLike) { $p.TrimEnd('/') } else { ($p -replace '/', '\').TrimEnd('\') }
        if ($d -match '^[A-Za-z]:$') { continue }
        try {   # .NET file checks: a path on a drive that is not there (an unplugged disk) is simply not used
            if (-not [IO.File]::Exists([IO.Path]::Combine($d, '.build.info'))) {
                $up = [IO.Path]::GetDirectoryName($d)   # a game folder (_forever_ / _classic_beta_): its client folder is the parent
                if (-not ($up -and [IO.File]::Exists([IO.Path]::Combine($up, '.build.info')))) { continue }
                $d = $up
            }
        } catch { continue }
        if (-not @($out | Where-Object { $_ -eq $d }).Count) { $out.Add($d) }
    }
    @($out)
}
# $Dirs ordered for use: an accepted build first (the preferred build first), then a client Battle.net installed, then a folder not
# named like a backup, then the order they were found in.
function Sort-ClientFolders([string]$Root, [string[]]$Dirs, [string[]]$Registered) {
    $i = 0
    $rows = foreach ($d in $Dirs) {
        [pscustomobject]@{ Dir = $d; Rank = (Get-ClientRank $Root $d); Bnet = [int](-not @($Registered | Where-Object { $_ -eq $d }).Count); Backup = [int](Test-BackupPath $d); Order = ($i++) }
    }
    @($rows | Sort-Object Rank, Bnet, Backup, Order)
}
# The folders of a sorted list (Sort-ClientFolders) that are as good as the first one: more than one means the player chooses.
function Get-ClientTies($Sorted) {
    $s = @($Sorted)
    if (-not $s.Count -or $s[0].Rank -eq 99) { return @() }
    @($s | Where-Object { $_.Rank -eq $s[0].Rank -and $_.Bnet -eq $s[0].Bnet -and $_.Backup -eq $s[0].Backup } | ForEach-Object { $_.Dir })
}
# config\client.txt: the client folder on the first line; a second line "picked" when the player chose it (then it is never replaced).
function Get-SavedClient([string]$Root) {
    $f = Join-Path $Root 'config/client.txt'
    $l = @(Get-Content -LiteralPath $f -TotalCount 2 -ErrorAction SilentlyContinue)
    if (-not $l.Count -or -not $l[0].Trim()) { return $null }
    [pscustomobject]@{ Dir = $l[0].Trim(); Picked = ($l.Count -gt 1 -and $l[1].Trim() -eq 'picked') }
}
function Save-Client([string]$Root, [string]$Dir, [switch]$Picked) {
    $old = Get-SavedClient $Root
    if ($old -and $old.Picked -and $old.Dir -eq $Dir) { $Picked = $true }   # the player's own choice stays marked
    $f = Join-Path $Root 'config/client.txt'
    New-Item -ItemType Directory -Force (Split-Path $f -Parent) | Out-Null
    $text = @($Dir); if ($Picked) { $text += 'picked' }
    Set-Content $f $text -Encoding ascii
}
# A remembered folder that was found automatically, is named like a backup and is not a Battle.net install gives way to a
# Battle.net-installed client of an accepted build that is not a backup. Returns that client folder, or $null to keep the saved one.
function Get-BetterThanSaved([string]$Root) {
    $s = Get-SavedClient $Root
    if (-not $s -or $s.Picked -or -not (Test-BackupPath $s.Dir)) { return $null }
    $bnet = @(Get-BattleNetClients)
    $base = if ([IO.File]::Exists([IO.Path]::Combine($s.Dir, '.build.info'))) { $s.Dir } else { [IO.Path]::GetDirectoryName($s.Dir) }
    if ($bnet -contains $base) { return $null }
    $best = @(Sort-ClientFolders $Root $bnet $bnet | Where-Object { $_.Rank -ne 99 -and -not $_.Backup })
    if ($best.Count) { return $best[0].Dir }
    $null
}
# $null when $ClientDir has a client this package can use, else a message saying what is there and what is needed.
# The full version (1.60.1.N) of the game in $ClientDir when Battle.net updated it past every build this release knows and it is the
# same game version, so it can be played untested; else $null.
function Get-NewerClientVersion([string]$Root, [string]$ClientDir) {
    $ver = Get-RealmVersion $Root
    $max = (@(Get-KnownBuilds $Root) + @(0) | Measure-Object -Maximum).Maximum
    if (-not $ver -or -not $max) { return $null }
    $base = if (Test-Path -LiteralPath (Join-Path $ClientDir '.build.info')) { $ClientDir } else { Split-Path $ClientDir -Parent }
    $text = "$(Get-Content -LiteralPath (Join-Path $base '.build.info') -Raw -ErrorAction SilentlyContinue)"
    $new = @(Get-ClientProducts $ClientDir | Where-Object { $_.Dir -and $_.Build -gt $max -and $text -match ('(?<![\d.])' + [regex]::Escape("$ver.$($_.Build)") + '(?!\d)') } | Sort-Object Build -Descending)
    if ($new.Count) { "$ver.$($new[0].Build)" } else { $null }
}
function Test-ClientFolder([string]$Root, [string]$ClientDir) {
    $want = @(Get-AcceptedBuilds $Root)
    if (-not $want.Count -or (Select-ClientProduct $Root $ClientDir)) { return $null }
    $have = (@(Get-ClientProducts $ClientDir) | ForEach-Object { "$($_.Product) build $($_.Build)" }) -join ', '
    if (-not $have) { $have = 'no WoW client' }
    $newer = Get-NewerClientVersion $Root $ClientDir
    if ($newer) { return "Battle.net has already updated your game to $newer. This release knows the game up to build $((@(Get-KnownBuilds $Root) | Measure-Object -Maximum).Maximum). Get the newest WoW Forever Bots release (Update in the launcher); if there is none for your game yet, it usually follows soon (see our Discord)." }
    "The game in $ClientDir is $have, but this server needs build $((@($want) | Measure-Object -Maximum).Maximum)$(if ($want.Count -gt 1) { " or an older one from repack${PathSep}client-builds.txt" }). $ClientInstallHint"
}
function Test-ClientBuild([string]$Root) {
    try {
        $saved = Join-Path $Root 'config/client.txt'
        if (-not (Test-Path -LiteralPath $saved)) { return }
        $dir = (Get-Content -LiteralPath $saved -TotalCount 1).Trim()
        $msg = Test-ClientFolder $Root $dir
        if ($msg) { Write-Warning "$msg With another build you can log in to Battle.net but the realm list stays empty (no realms online)." }
        else { $p = Select-ClientProduct $Root $dir; if ($p) { "Using the game in $($p.Dir) (build $($p.Build)), which this server accepts." } }
    } catch { }
}

# The files worldserver needs for the six start zones before it starts at all (World.cpp: "Unable to load map and vmap data for
# starting zones - server shutting down!"): the map tile and the vmap tile of each, plus the vmap trees of maps 0 and 1. Returns the
# missing ones (relative to $DataDir, e.g. server\data); none missing = an empty list. An extraction that stopped part way (a player:
# mapextractor exited with code 1, 2200 maps written but 0001_33_39.map missing) must never count as complete.
function Get-MissingStartZoneData([string]$DataDir) {
    $missing = @()
    foreach ($m in '0000', '0001') {
        if (-not (Test-Path -LiteralPath (Join-Path $DataDir "vmaps/$m/$m.vmtree"))) { $missing += "vmaps${PathSep}$m${PathSep}$m.vmtree" }
    }
    # tile = map_gx_gy of the start positions World.cpp checks (Coldridge, Northshire, Valley of Trials, Deathknell, Shadowglen, Camp Narache)
    foreach ($t in '0000_43_31', '0000_48_32', '0001_33_39', '0000_28_28', '0001_12_30', '0001_37_32') {
        $m = $t.Substring(0, 4)
        if (-not (Test-Path -LiteralPath (Join-Path $DataDir "maps/$t.map"))) { $missing += "maps${PathSep}$t.map" }
        if (-not (Test-Path -LiteralPath (Join-Path $DataDir "vmaps/$m/$t.vmtile"))) { $missing += "vmaps${PathSep}$m${PathSep}$t.vmtile" }
    }
    $missing   # callers wrap the call in @( ) so none or one missing file is still a list
}

# ---- game data of an earlier install -----------------------------------------------------------------------------------------
# A rebuilt package unpacked into a new folder starts with an empty server\data. These helpers find the data of an earlier install,
# say whether it is complete, partly there or made for another map data version, and copy it (APFS clone / reflink where the
# file system has one, so a copy of about 2 GB costs no time and no space). Used by install.ps1 and extract-data.ps1.

$script:GameDataFolders = @('dbc', 'gt', 'maps', 'vmaps', 'mmaps', 'cameras')

# The map data version this package needs (version.json, written by build-package.ps1); '' when unknown.
function Get-PackageDataVersion([string]$Root) {
    try {
        $j = Get-Content -LiteralPath (Join-Path $Root 'version.json') -Raw -ErrorAction Stop | ConvertFrom-Json
        if ($j.dataVersion) { return [string]$j.dataVersion }
    } catch { }
    ''
}

# Writes server\data\.extract-complete: the time, then the map data version of this package (readers only test that the file exists).
function Set-ExtractMarker([string]$Root, [string]$DataDir) {
    $lines = @((Get-Date -Format s))
    $v = Get-PackageDataVersion $Root
    if ($v) { $lines += "dataVersion=$v" }
    Set-Content -LiteralPath (Join-Path $DataDir '.extract-complete') $lines -Encoding ascii
}

# What a data folder holds: State is none (no maps), partial, complete (marker and the start-zone files worldserver checks) or stale
# (complete, but made for another map data version than this package needs: not used).
function Get-GameDataStatus([string]$DataDir, [string]$Root) {
    $s = [pscustomobject]@{ Dir = $DataDir; State = 'none'; Maps = 0; Mmaps = 0; Note = '' }
    $maps = Join-Path $DataDir 'maps'
    if (-not (Test-Path -LiteralPath $maps -PathType Container)) { return $s }
    $s.Maps = @(Get-ChildItem -LiteralPath $maps -Filter '*.map' -File -ErrorAction SilentlyContinue).Count
    $s.Mmaps = @(Get-ChildItem -LiteralPath (Join-Path $DataDir 'mmaps') -Filter '*.mmap' -File -ErrorAction SilentlyContinue).Count
    if ($s.Maps -eq 0 -or -not (Test-Path -LiteralPath (Join-Path $DataDir 'dbc'))) { return $s }
    $marker = Join-Path $DataDir '.extract-complete'
    if ((Test-Path -LiteralPath $marker) -and -not @(Get-MissingStartZoneData $DataDir).Count) {
        $s.State = 'complete'
        $have = @(Get-Content -LiteralPath $marker -ErrorAction SilentlyContinue | Where-Object { "$_" -like 'dataVersion=*' })
        $want = Get-PackageDataVersion $Root
        if ($have.Count -and $want -and "$($have[0])".Trim() -ne "dataVersion=$want") {
            $s.State = 'stale'
            $s.Note = "it was made for map data version $(("$($have[0])" -split '=')[1]) and this package needs $want"
        }
    } else { $s.State = 'partial' }
    $s
}

# Game data folders of other installs, best first: complete before partial, then the most pathing maps. Looked in: -DataFrom (an
# install folder or a data folder; when given it is the only place looked in), else $env:FOREVER_DATA_DIR (same) and the install
# folders next to this one (earlier versions).
function Find-ExistingGameData([string]$Root, [string]$DataFrom) {
    $own = [IO.Path]::GetFullPath((Join-Path $Root 'server/data')).TrimEnd('\', '/')
    $dirs = New-Object Collections.Generic.List[string]
    foreach ($c in $(if ($DataFrom) { @($DataFrom) } else { @($env:FOREVER_DATA_DIR) })) {
        if (-not $c) { continue }
        $c = $c.Trim().Trim('"')
        if (-not $c) { continue }
        if (Test-Path -LiteralPath (Join-Path $c 'server/data/maps')) { $dirs.Add((Join-Path $c 'server/data')) } else { $dirs.Add($c) }
    }
    $parent = Split-Path $Root -Parent
    if ($parent -and -not $DataFrom) {
        foreach ($d in @(Get-ChildItem -LiteralPath $parent -Directory -ErrorAction SilentlyContinue)) {
            $sd = Join-Path $d.FullName 'server/data'
            if (Test-Path -LiteralPath (Join-Path $sd 'maps')) { $dirs.Add($sd) }
        }
    }
    $found = @()
    foreach ($d in $dirs) {
        try { $full = [IO.Path]::GetFullPath($d).TrimEnd('\', '/') } catch { continue }
        if ($full -eq $own -or @($found | Where-Object { $_.Dir -eq $full }).Count) { continue }
        $st = Get-GameDataStatus $full $Root
        if ($st.State -ne 'none') { $found += $st }
    }
    @($found | Sort-Object @{ Expression = { switch ($_.State) { 'complete' { 0 } 'partial' { 1 } default { 2 } } } }, @{ Expression = { $_.Mmaps }; Descending = $true })
}

# Copies one folder; $To must not exist. macOS: cp -c clones on APFS (and fails across volumes: then a plain copy); Linux: --reflink=auto.
function Copy-GameDataFolder([string]$From, [string]$To) {
    Remove-Item -LiteralPath $To -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force (Split-Path $To -Parent) | Out-Null
    if ($IsMacOS) {
        & cp -Rc $From $To 2>$null
        if ($LASTEXITCODE -eq 0) { return $true }
        Remove-Item -LiteralPath $To -Recurse -Force -ErrorAction SilentlyContinue
        & cp -R $From $To
        return ($LASTEXITCODE -eq 0)
    }
    if ($IsLinux) { & cp -a --reflink=auto $From $To; return ($LASTEXITCODE -eq 0) }
    robocopy $From $To /E /NFL /NDL /NJH /NJS | Out-Null
    $LASTEXITCODE -lt 8
}

# Copies the game data folders of $From into $To (the ones that exist). $true when every copy worked; a failed copy leaves nothing behind.
function Import-GameData([string]$From, [string]$To) {
    New-Item -ItemType Directory -Force $To | Out-Null
    foreach ($d in $script:GameDataFolders) {
        $src = Join-Path $From $d
        if (-not (Test-Path -LiteralPath $src -PathType Container)) { continue }
        Write-Host "  copying $d ..."
        if (-not (Copy-GameDataFolder $src (Join-Path $To $d))) {
            foreach ($x in $script:GameDataFolders) { Remove-Item -LiteralPath (Join-Path $To $x) -Recurse -Force -ErrorAction SilentlyContinue }
            return $false
        }
    }
    $true
}

# The WoW Forever dungeons came with newer game clients. An install whose game data was built from an older client still counts as
# complete (start zones are there), so these maps were never extracted: players fall through the floor in them, and bots have no
# pathing. Checked per map: the map tiles, the vmap tree, every model the map's vmap tiles name (vmaps\<name>.vmo, one level up from
# the map's own folder: a copy of vmaps\<map>\ alone leaves them out), and the navmesh. Returns one line per missing piece.
$ForeverDungeonMaps = [ordered]@{
    2959 = 'City of Dalaran'; 2970 = 'The Drowned City'; 2974 = 'Blackmaw Hold'; 2994 = 'Alcaz Prison'; 2998 = 'Excavation Site'
    2999 = 'Ruins of Lordaeron'; 3001 = "The Shaper's Terrace"; 3039 = "Krol'dok Stronghold"; 3065 = 'The Hall of Thanes'
    2981 = 'Hyjal Summit'; 3052 = 'The Barrow Deeps'
}
function Get-VmapTileModelNames([string]$TileFile) {
    # vmtile layout (src/common/Collision: MapTree.cpp LoadMapTile, ModelInstance.cpp ModelSpawn::readFromFile): 8-byte magic,
    # uint32 spawn count, then per spawn: uint8 flags, uint8 adtId, uint32 ID, 7 floats, 6 more floats when flags has 0x4
    # (MOD_HAS_BOUND), uint32 name length, the name
    $names = @()
    $fs = [IO.File]::OpenRead($TileFile)
    try {
        $br = New-Object IO.BinaryReader($fs)
        $null = $br.ReadBytes(8)
        $count = $br.ReadUInt32()
        for ($i = 0; $i -lt $count; $i++) {
            $flags = $br.ReadByte(); $null = $br.ReadByte(); $null = $br.ReadUInt32(); $null = $br.ReadBytes(28)
            if ($flags -band 4) { $null = $br.ReadBytes(24) }
            $len = $br.ReadUInt32()
            if ($len -gt 500) { break }
            $names += [Text.Encoding]::ASCII.GetString($br.ReadBytes([int]$len))
        }
    } catch { } finally { $fs.Dispose() }
    $names
}
function Get-MissingDungeonData([string]$DataDir) {
    $missing = @()
    foreach ($e in $ForeverDungeonMaps.GetEnumerator()) {
        $id = [int]$e.Key; $m = '{0:D4}' -f $id; $name = $e.Value
        if (-not (Get-ChildItem (Join-Path $DataDir 'maps') -Filter "$m*.map" -File -ErrorAction SilentlyContinue | Select-Object -First 1)) {
            $missing += "$name ($id): maps${PathSep}$m*.map"; continue
        }
        if (-not (Test-Path -LiteralPath (Join-Path $DataDir "vmaps/$m/$m.vmtree"))) { $missing += "$name ($id): vmaps${PathSep}$m${PathSep}$m.vmtree"; continue }
        $models = @{}
        foreach ($t in Get-ChildItem (Join-Path $DataDir "vmaps/$m") -Filter '*.vmtile' -File -ErrorAction SilentlyContinue) {
            foreach ($n in Get-VmapTileModelNames $t.FullName) { $models[$n] = 1 }
        }
        $noModel = @($models.Keys | Where-Object { -not (Test-Path -LiteralPath (Join-Path $DataDir "vmaps/$_.vmo")) })
        if ($noModel.Count) { $missing += "$name ($id): $($noModel.Count) model file(s) in vmaps$PathSep (first: $($noModel[0]).vmo)" }
        if (-not (Test-Path -LiteralPath (Join-Path $DataDir "mmaps/$m.mmap"))) { $missing += "$name ($id): mmaps${PathSep}$m.mmap" }
    }
    $missing
}
# $true when the dungeon data is incomplete and nobody has rebuilt the data from this client build yet. After a full rebuild the
# client build is written to server\data\.dungeon-data, so a map this client really has no files for does not rebuild on every start.
function Test-DungeonDataStale([string]$DataDir) {
    $gone = @(Get-MissingDungeonData $DataDir)
    if (-not $gone.Count) { return $false }
    $build = ''; $stamp = ''
    $cb = Join-Path $DataDir 'dbc/.client-build'; if (Test-Path -LiteralPath $cb) { $build = "$(Get-Content -LiteralPath $cb -TotalCount 1)".Trim() }
    $dd = Join-Path $DataDir '.dungeon-data'; if (Test-Path -LiteralPath $dd) { $stamp = "$(Get-Content -LiteralPath $dd -TotalCount 1)".Trim() }
    return -not ($build -and $stamp -eq $build)
}
