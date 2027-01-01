# One-click install: database, client lookup, game data (maps), certificate, add-on, shortcuts, start, and how to log in.
# Run it by double-clicking Install.cmd in the main folder. Safe to run again: finished steps are skipped, so after an
# interruption (or the long map extraction) just run it again.
#   install.ps1 -Client "D:\WoW Forever"   -> use this client folder instead of looking for it
#   install.ps1 -SkipMaps                  -> do not extract the maps now (the server will not run without them)
#   install.ps1 -Threads 4                 -> worker threads of the map extraction (default: half of the cores)
#   install.ps1 -DataFrom <folder>         -> take the game data of an earlier install from this install folder (or data folder); install folders next to this one are looked at too
#   install.ps1 -Data reuse|missing|rebuild -> with game data from an earlier install: reuse = copy it when complete, missing = copy it and build only what is missing, rebuild = extract everything again (no question is asked)
[CmdletBinding()]
param([string]$Client, [switch]$SkipMaps, [switch]$NoStart, [switch]$Elevated, [string]$For, [switch]$Gui, [int]$Threads = 0, [string]$DataFrom, [ValidateSet('reuse', 'missing', 'rebuild')][string]$Data)   # -Gui: started by the launcher window: no questions, no pauses; -Elevated, -For: set by elevate.ps1 (Windows)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
# The "from the internet" mark is taken off the package by the launcher, or by repack\unblock.ps1 that Install.cmd runs first.
. "$PSScriptRoot/platform.ps1"
. "$PSScriptRoot/client-search.ps1"   # finding the game folder (also loads ClientBuild.ps1)

# A folder as it was typed or handed over: no quotes, no backslash at the end (but D:\ stays D:\).
function Get-PlainFolder([string]$Dir) {
    $d = ($Dir.Trim().TrimStart('"') -replace '".*$', '').Trim().TrimEnd('\')
    if ($d -match '^[A-Za-z]:$') { "$d\" } else { $d }
}
# The folder as one word of a command line: a backslash right before the closing quote has to be written twice.
function Format-FolderArg([string]$Dir) { '"' + ($Dir -replace '(\\+)$', '$1$1') + '"' }

if ($MyInvocation.InvocationName -eq '.') { return }   # dot-sourced by the tests: functions only

# Install.cmd -Client "D:\My Games\" -SkipMaps: Windows takes the \" for a quote sign that belongs to the name, so $Client is
# D:\My Games" -SkipMaps. No folder has a quote sign in its name: what follows it are the other switches.
if (-not $IsUnixLike) {
    if ($Client -match '"(.*)$') {
        if ($Matches[1] -match '(^|\s)-SkipMaps\b') { $SkipMaps = $true }
        if ($Matches[1] -match '(^|\s)-NoStart\b') { $NoStart = $true }
    }
    if ($Client) { $Client = Get-PlainFolder $Client }
    if ($DataFrom) { $DataFrom = Get-PlainFolder $DataFrom }
}

# "OneDrive" when the folder lies in a folder OneDrive keeps in the cloud (Windows moves Desktop and Documents there by itself;
# a player, 0.1.44: server on such a Desktop), else ''.
function Get-CloudFolder([string]$Dir) {
    $d = $Dir.TrimEnd('\') + '\'
    foreach ($c in $env:OneDrive, $env:OneDriveConsumer, $env:OneDriveCommercial) {
        if ($c -and $d.StartsWith($c.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) { return "OneDrive ($c)" }
    }
    ''
}
# A player without administrator rights lets another account of the PC (a parent, the owner) type a password: everything here then runs as
# that administrator, whose desktop, Start Menu and server window are not the player's. $For is the player (SID). That run gives the player
# the folder, leaves the shortcuts and the first start out and writes this file; the player's own side does them (Complete-AsPlayer).
$leftForPlayer = Join-Path $root 'config\finish-as-player.txt'
function Complete-AsPlayer {
    if (-not (Test-Path -LiteralPath $leftForPlayer)) { return }
    $start = (Get-Content -LiteralPath $leftForPlayer -TotalCount 1) -eq 'start'
    Remove-Item -LiteralPath $leftForPlayer -Force -ErrorAction SilentlyContinue
    try { & "$PSScriptRoot/make-shortcuts.ps1" | ForEach-Object { Write-Host $_ } } catch { Write-Warning "No shortcuts were made ($($_.Exception.Message)). The launcher in $root works without them." }
    if ($start) { Start-Process explorer.exe -ArgumentList "`"$root\repack\FirstStart.cmd`"" }
}
function Stop-InstallMySql { try { & "$root/mysql/bin/mysqladmin$ExeSuffix" "--defaults-file=$root/config/my.ini" -u root shutdown 2>$null } catch { } }
function Step($n, $total, $text) { Write-Host "`n[$n/$total] $text" -ForegroundColor Cyan }

# --- rights --------------------------------------------------------------------------------------------------------------
# Windows: the whole install runs as administrator (for the certificate and hosts line of step 5), started again through
# elevate.ps1; step 8 hands the server back to the normal user.
# Linux, macOS: it runs as the normal user, so the database, the servers and the game data belong to you and the normal Stop and
# Update buttons work. The few steps that need root (the certificate and the hosts line in make-certs.ps1, the add-on copy when the
# game folder is protected) ask for it one at a time: pkexec or sudo, or the macOS password window.
if (-not $IsUnixLike -and -not (& "$PSScriptRoot/elevate.ps1" -Test)) {
    $pass = @()
    # The launcher runs as the normal user and reads what is printed here. It used to get "Setup needs administrator rights" and nothing
    # else, so its Install button never worked unless the launcher itself was started as administrator.
    if ($Gui) { $pass += '-Gui' }
    if ($Client) { $pass += "-Client $(Format-FolderArg $Client)" }
    if ($SkipMaps) { $pass += '-SkipMaps' }
    if ($NoStart) { $pass += '-NoStart' }
    if ($Threads) { $pass += "-Threads $Threads" }
    if ($Data) { $pass += "-Data $Data" }
    if ($DataFrom) { $pass += "-DataFrom $(Format-FolderArg $DataFrom)" }
    $pass += "-For $(& "$PSScriptRoot/elevate.ps1" -Who)"
    if ($Gui) {
        $code = & "$PSScriptRoot/elevate.ps1" -Script $PSCommandPath -Pass $pass -Relay
        if ($code -eq 0) { Complete-AsPlayer }
        exit $code
    }
    & "$PSScriptRoot/elevate.ps1" -Script $PSCommandPath -Pass $pass
    Complete-AsPlayer
    return
}
if ($IsUnixLike -and (Test-IsAdmin)) { Write-Warning 'Running as root: the database and the servers will belong to root. Run it as your normal user instead.' }
$interactive = -not ($IsUnixLike -and [Console]::IsInputRedirected)   # without a terminal nothing is asked
if ($Client -and $IsUnixLike) { $r = Resolve-ClientInput $Client; if ($r) { $Client = $r } }   # ~, quotes, a trailing slash, a Windows-style path of a Wine prefix; on macOS also the game folder, the game app or a file in it
if ($IsUnixLike) { Enter-SingleInstance 'install' 'Install' }   # before the transcript: a second one must not write into install.log
try { Start-Transcript -Path "$PSScriptRoot/install.log" -Append | Out-Null } catch { }
$total = 8
$otherAdmin = -not $IsUnixLike -and $For -match '^S-1-' -and $For -ne (& "$PSScriptRoot/elevate.ps1" -Who)
try {
    Remove-Item -LiteralPath $leftForPlayer -Force -ErrorAction SilentlyContinue
    if ($otherAdmin) {
        Write-Host 'The permission came from another Windows account. The server, the shortcuts and the files stay yours.'
        # first, so that whatever this run makes can be used and deleted by the player, also when it stops half-way
        & "$env:SystemRoot\System32\icacls.exe" $root /grant "*${For}:(OI)(CI)M" /C /Q | Out-Null
        if ($LASTEXITCODE) { Write-Warning "The rights on $root could not be changed (code $LASTEXITCODE; a drive without rights, such as exFAT, needs none)." }
    }
    Step 1 $total 'Checking the folder'
    if ($IsUnixLike) {
        if ($root -match '[^\x20-\x7E]') { throw "MySQL cannot use this folder because its path has letters other than English ones: $root. Move the whole folder to a simple path such as ~/WoWForeverBots and run Install$CmdSuffix again." }
    } else {
        if ($root -match '\s') { throw "The folder path has spaces ($root). Move the folder to something like C:\WoWForever and run Install.cmd again." }
        $cloud = Get-CloudFolder $root
        if ($cloud) {
            $say = "This folder is inside $cloud, which copies files to the internet while the server writes them. That can break the database and lose characters. Move the whole folder out of it, to something like C:\WoWForever"
            if (Test-Path "$root/mysql-data/mysql") { Write-Warning "$say (stop the server first, then run Install.cmd once in the new place)." }
            else { throw "$say, and run Install.cmd again." }
        }
    }
    if ($IsMacOS) { & xattr -dr com.apple.quarantine $root 2>$null }   # Gatekeeper: programs downloaded with a browser do not start while this mark is on them (Install.command already did it before PowerShell started)
    $files = @("mysql/bin/mysqld$ExeSuffix", "server/worldserver$ExeSuffix", "server/bnetserver$ExeSuffix",
               "server/mapextractor$ExeSuffix", "server/vmap4extractor$ExeSuffix", "server/vmap4assembler$ExeSuffix", "server/mmaps_generator$ExeSuffix")
    if ($IsUnixLike) { $files += 'mysql/bin/mysql' }   # the SQL client (the Windows package is not checked for mysql.exe here)
    foreach ($f in $files) {
        # checked here, not only at step 4: an antivirus that quarantines one of the map tools otherwise stops the install halfway
        if (-not (Test-Path (Join-Path $root $f))) {
            if ($IsUnixLike) { throw "$f is missing. Either the archive was not fully unpacked (unpack the WHOLE package into this folder again, overwriting), or a security program removed it. Restore the file, then run Install$CmdSuffix again." }
            $f = $f.Replace('/', '\')   # Windows: the path as the player knows it
            throw "$f is missing. Either the zip was not fully unpacked (unzip the WHOLE package into this folder again, overwriting), or an antivirus program removed it: look in its quarantine or protection history (Windows Security > Virus & threat protection > Protection history), restore the file, allow this folder, then run Install.cmd again."
        }
        if ($IsUnixLike) {   # a package unpacked without the executable bits (a zip, a copy from another file system)
            $prog = Join-Path $root $f
            if (-not ((Get-Item -LiteralPath $prog).UnixFileMode -band [IO.UnixFileMode]::UserExecute)) {
                & chmod +x $prog 2>$null
                if ($LASTEXITCODE) { throw "$f is not executable and could not be made so (chmod +x $prog). Is the folder on a disk mounted with noexec?" }
            }
        }
    }
    $freeGb = Get-FreeDiskGB $root
    if ($freeGb -lt 50) { Write-Warning "Only $freeGb GB free on this drive; about 50 GB are needed while the game data is built (about 45 GB of it is removed again at the end)." }
    # data counts as complete ONLY with the marker; a partial run (even with many navmesh tiles) is finished by extract-data.ps1 -Resume
    # and only when the start-zone files worldserver checks first are there (a marker from a run that stopped part way is not believed;
    # extract-data.ps1 then removes it and builds the data again)
    $dataDone = (Test-Path "$root/server/data/.extract-complete") -and -not @(Get-MissingStartZoneData "$root/server/data").Count -and -not (Test-DungeonDataStale "$root/server/data")

    Step 2 $total "Finding your WoW Forever game folder (build $((@(Get-AcceptedBuilds $root) | Measure-Object -Maximum).Maximum) or older)"
    $saved = Join-Path $root 'config/client.txt'
    $picked = $false
    if (-not $Client -and (Get-SavedClient $root)) {
        $Client = (Get-SavedClient $root).Dir
        # a backup copy found by an earlier install gives way to the installed game
        $better = Get-BetterThanSaved $root
        if ($better) { Write-Host "Not using $Client (it looks like a backup copy); using the installed game in $better."; $Client = $better }
    }
    elseif (-not $Client -and $IsUnixLike) { $g = Get-LauncherGameDir; if ($g) { $Client = $g.TrimEnd('/') } }   # the folder the launcher saved
    # the launcher saves the game folder (_forever_ / _classic_beta_); the client folder with .build.info is its parent
    if ($Client -and -not (Test-Path -LiteralPath (Join-Path $Client '.build.info')) -and (Test-Path -LiteralPath (Join-Path (Split-Path $Client -Parent) '.build.info'))) { $Client = Split-Path $Client -Parent }
    if ($Client -and -not (Test-Path -LiteralPath (Join-Path $Client '.build.info'))) { Write-Warning "$Client has no .build.info; looking again."; $Client = $null }
    # a remembered folder of another build (the other Forever install) is not used; look again
    if ($Client -and -not $Gui -and (Test-ClientFolder $root $Client)) { Write-Warning (Test-ClientFolder $root $Client); Write-Host 'Looking for another game folder.'; $Client = $null }
    if (-not $Client -and $Gui) { throw 'No valid game folder was given to the installer.' }
    if (-not $Client) {
        # look for it, then let the player confirm or change it in a folder window (it opens at the best guess)
        Write-Host 'Looking for it (at most 25 seconds)...'
        $roots = @(Get-ClientSearchRoots)
        $registered = @(Get-InstalledClients)
        # the search never stops the install: if it fails, the player chooses or pastes the folder below
        $found = @(); try { $found = @(Find-ClientFolders $roots 25 $registered) } catch { Write-Warning "The search stopped early ($($_.Exception.Message)); choose the folder yourself." }
        $ties = @(Get-ClientTies (Sort-ClientFolders $root $found $registered))
        $guess = if ($found.Count) { $found[0] } else { $null }
        if ($ties.Count -gt 1) {
            # several equally good clients (same build, none set apart as installed or by a backup name): the player says which
            Write-Host 'Found more than one WoW Forever game folder that would work:'
            for ($i = 0; $i -lt $ties.Count; $i++) { Write-Host "  $($i + 1)) $($ties[$i])" }
            if ($interactive) { $n = Read-Host "Type the number of the one you play with (or press Enter to choose a folder yourself)" } else { $n = '1'; Write-Host "Using the first one: $($ties[0])" }
            if ($n -match '^\d+$' -and [int]$n -ge 1 -and [int]$n -le $ties.Count) { $Client = $ties[[int]$n - 1]; $picked = $true }
        } elseif ($guess) { Write-Host "Found a likely game folder: $guess" } else { Write-Host 'Could not find it by itself.' }
        if (-not $Client -and -not $interactive) { if ($guess) { $Client = $guess } }   # nothing can be asked: the best guess
        elseif (-not $Client -and $IsUnixLike -and -not (Get-FolderPickerTool)) {   # no folder window: the guess is confirmed here, else the path is typed below
            if ($guess) { $a = Read-Host "Use $guess? [Y/n]"; if ($a -notmatch '^(n|no|nein)$') { $Client = $guess } }
        }
        elseif (-not $Client) {
            Write-Host 'A window opens: select the folder of your WoW Forever game (the one that contains the file .build.info).'
            $Client = $null; try { $Client = Pick-Folder $guess } catch { Write-Warning "The folder window could not open ($($_.Exception.Message))." }
            if ($Client) { $Client = Resolve-ClientInput $Client }
            if ($Client -and $Client -ne $guess) { $picked = $true }
        }
        # no folder chosen in the window (or not one with .build.info): the path can be pasted here instead
        for ($try = 0; -not $Client -and $interactive -and $try -lt 3; $try++) {
            if ($IsUnixLike) {
                Write-Host "Paste the path of your WoW Forever game folder (the folder with the file .build.info, for example $(if ($IsMacOS) { '/Applications/World of Warcraft' } else { '~/.wine/drive_c/Program Files (x86)/World of Warcraft' })) and press Enter."
                Write-Host 'In a terminal: drag the folder into this window, or use Tab to complete the path. Press Enter on an empty line to stop.'
            } else {
                Write-Host 'Paste the path of your WoW Forever game folder (the folder with the file .build.info, for example C:\Program Files (x86)\World of Warcraft) and press Enter.'
                Write-Host 'In Explorer: open the folder, click the address bar, Ctrl+C, then right-click in this window to paste. Press Enter on an empty line to stop.'
            }
            $typed = Read-Host 'Game folder'
            if (-not $typed.Trim()) { break }
            $Client = Resolve-ClientInput $typed
            if ($Client) { $picked = $true } else { Write-Warning "No .build.info found in $typed or the folders above it." }
        }
        if (-not $Client -or -not (Test-Path -LiteralPath (Join-Path $Client '.build.info'))) { throw $(if ($IsUnixLike) { "No valid game folder chosen (it must contain .build.info). Run Install$CmdSuffix again, or run it as: Install$CmdSuffix `"/path/to/your/game folder`"" } else { 'No valid game folder chosen (it must contain .build.info). Run Install.cmd again, or run it as: Install.cmd "C:\path\to\your\game folder"' }) }
    }
    # the game data is extracted from this client, so it must be a build the server accepts
    $wrong = Test-ClientFolder $root $Client
    $newer = if ($wrong) { Get-NewerClientVersion $root $Client }
    if ($newer -and -not $Gui) {
        # the launcher offers the same (untested game build, at your own risk)
        Write-Warning $wrong
        Write-Host "You can also go on with $newer now, AT YOUR OWN RISK: nobody has tested it with this release (crashes, disconnects or odd game data are possible)." -ForegroundColor Yellow
        if ((Read-Host 'Go on with the untested game version? [y/N]') -match '^\s*(y|yes|j|ja|\u0434|\u0434\u0430)\s*$') {
            $wrong = Add-UntestedBuild $root $newer
            if (-not $wrong) { $wrong = Test-ClientFolder $root $Client }
        }
    }
    if ($wrong) { throw $wrong }
    Save-Client $root $Client -Picked:$picked
    Test-ClientBuild $root

    Step 3 $total 'Setting up the database (a few minutes)'
    & "$PSScriptRoot/first-run.ps1"
    foreach ($dump in 'world.sql', 'hotfixes.sql') { Remove-Item "$root/sql/$dump" -ErrorAction SilentlyContinue }   # imported; no need to keep hundreds of MB

    Step 4 $total 'Game data (maps) from your own client'
    if ($Data -eq 'rebuild' -and ((Test-Path "$root/server/data/.extract-complete") -or (Test-Path "$root/server/data/maps") -or (Test-Path "$root/server/maps"))) {
        # also an unfinished set, and what the Windows tools leave in server\ while they work
        Write-Host 'Extracting the game data again (-Data rebuild): the data in this folder is removed first.'
        foreach ($base in "$root/server/data", "$root/server") {
            foreach ($d in @($script:GameDataFolders) + @('Buildings', 'dir_bin')) { Remove-Item "$base/$d" -Recurse -Force -ErrorAction SilentlyContinue }
            Remove-Item "$base/.extract-complete", "$base/.extract-maps.done", "$base/.extract-vmaps.done", "$base/.extract-mmaps.done" -Force -ErrorAction SilentlyContinue
        }
        $dataDone = $false
    }
    if ($dataDone) { Write-Host 'Already done. (install.ps1 -Data rebuild extracts it again.)' }
    elseif ($SkipMaps) { Write-Warning "Skipped. Run repack${PathSep}extract-data.ps1 later; the server will not start without the data." }
    else {
        # game data of an earlier install (an earlier version of the package, next to this folder, or -DataFrom): a complete set is copied and
        # the extraction skipped, a partial one is copied and only what is missing is built. A question is asked only in a terminal.
        $seed = $null
        if ($Data -ne 'rebuild') {
            $found = @(Find-ExistingGameData $root $DataFrom)
            foreach ($f in @($found | Where-Object { $_.State -eq 'stale' })) { Write-Warning "Game data in $($f.Dir) is not used: $($f.Note)." }
            $usable = @($found | Where-Object { $_.State -eq 'complete' -or ($_.State -eq 'partial' -and $Data -ne 'reuse') })
            if ($usable.Count) {
                $best = $usable[0]
                $isFull = $best.State -eq 'complete'
                Write-Host "Game data of an earlier install was found: $($best.Dir) ($($best.Maps) map files, $($best.Mmaps) pathing maps, $(if ($isFull) { 'complete' } else { 'not finished' }))."
                $take = $true
                if (-not $Data -and $interactive -and -not $Gui) {
                    $q = if ($isFull) { 'Copy it and skip the extraction (the copy is quick)? [Y/n] (n: extract everything again)' } else { 'Copy it and build only what is missing? [Y/n] (n: extract everything again)' }
                    $take = (Read-Host $q) -notmatch '^(n|no|nein)$'
                }
                if ($take) { $seed = $best.Dir } else { Write-Host 'Extracting everything from your game.' }
            }
        }
        Write-Host "This is the slow part: about 10 to 20 minutes on a modern PC, longer on an older one (maps, then the pathfinding data for every map). The bots need it to walk. Do not close this window; if it is interrupted, run Install$CmdSuffix again and it continues."
        $more = @{}; if ($seed) { $more.SeedFrom = $seed }
        & "$PSScriptRoot/extract-data.ps1" -Client $Client -Threads $Threads @more
        $dataDone = (Test-Path "$root/server/data/.extract-complete") -and -not @(Get-MissingStartZoneData "$root/server/data").Count -and -not (Test-DungeonDataStale "$root/server/data")
    }

    Step 5 $total 'Certificate and hosts entry (so the game client trusts your own server)'
    & "$PSScriptRoot/make-certs.ps1"

    Step 6 $total 'Installing the ForeverBots add-on into your game folder'
    & "$PSScriptRoot/install-addon.ps1" -Client $Client

    Step 7 $total $(if ($IsMacOS) { 'Creating Applications and Desktop shortcuts' } elseif ($IsUnixLike) { 'Creating application menu and desktop shortcuts' } else { 'Creating Start Menu and Desktop shortcuts' })
    if ($otherAdmin) { Write-Host 'Made for your own account at the end.' } else { & "$PSScriptRoot/make-shortcuts.ps1" }
    # settings (step 3), certificate and hosts entry (step 5) and shortcuts now all name this folder: a move is finished
    Remove-Item (Join-Path $root 'config/moved-from.txt') -ErrorAction SilentlyContinue

    Step 8 $total "Starting the server (in $(if ($IsUnixLike) { 'the background' } else { 'its own window' }); the first start applies database updates: several minutes)"
    if ($NoStart) { Write-Host 'Skipped (-NoStart).' }
    elseif (-not $dataDone) { Write-Warning "No game data yet, so the server is not started. Finish step 4 (run Install$CmdSuffix again), then start it from the menu." }
    else {
        if ($IsUnixLike) {
            # nothing above ran with more rights: MySQL and the servers belong to this user, so the normal Stop and Update options work
            New-Item -ItemType Directory -Force "$root/server/logs" | Out-Null
            if (Test-Path -LiteralPath "$PSScriptRoot/Start-WoWForever.ps1") {
                $null = Start-DetachedProgram (Get-PsHostPath) @('-NoProfile', '-File', "$PSScriptRoot/Start-WoWForever.ps1") $root "$root/server/logs/first-start.log"
                Write-Host "The server is starting. Progress: $root/server/logs/Server.log (and first-start.log in the same folder). The first start can take several minutes."
            } else { Write-Warning "repack/Start-WoWForever.ps1 is missing: start the server from the control panel (WoW-Forever-Bots$CmdSuffix, option 1)." }
        } else {
            # Everything above ran as administrator. Stop the database and start the server again through Explorer, so it runs as
            # your normal user (an administrator-started server could not be stopped by the normal Stop/Update buttons).
            Stop-InstallMySql
            Start-Sleep 3
            if (-not $otherAdmin) { Start-Process explorer.exe -ArgumentList "`"$root\repack\FirstStart.cmd`"" }
        }
    }
    if ($otherAdmin) {
        # MySQL must not stay behind as the administrator's program, whether the server is started now or later
        if ($NoStart -or -not $dataDone) { Stop-InstallMySql }
        Set-Content -LiteralPath $leftForPlayer $(if ($dataDone -and -not $NoStart) { 'start' } else { 'no start' }) -Encoding ascii
    }

    # --- first account and the next-steps note --------------------------------------------------------------------------
    try { Stop-Transcript | Out-Null } catch { }   # the log ends here: the account step is not written to install.log
    & "$PSScriptRoot/finish-install.ps1" -Root $root -Gui:($Gui -or $otherAdmin)   # another administrator: the server is not up yet, so no account question
}
catch {
    Write-Host "`nInstall stopped: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host "Fix that and run Install$CmdSuffix again: the steps already done are skipped. Details: repack${PathSep}install.log"
    if ($otherAdmin -and (Test-Path "$root/config/my.ini")) { Stop-InstallMySql }   # the player could not stop another account's program
    try { Stop-Transcript | Out-Null } catch { }
    # this window was opened for the installer (as administrator) and would close at once: keep the message on screen
    if (-not $Gui -and -not $IsUnixLike) { try { [void](Read-Host 'Press Enter to close this window') } catch { Start-Sleep 60 } }
    exit 1
}
try { Stop-Transcript | Out-Null } catch { }
if (-not $Gui -and -not $IsUnixLike) { try { [void](Read-Host 'Press Enter to close this window') } catch { Start-Sleep 30 } }
exit 0
