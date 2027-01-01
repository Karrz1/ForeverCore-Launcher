# Removes WoW Forever Bots from this PC. Double-click Uninstall.cmd in the main folder (or run this file in PowerShell).
# What it removes:
#   - the running server, MySQL and launcher of this folder (stopped cleanly first, so characters are saved)
#   - the "WoW Forever" and "WoW Forever Bots" shortcuts on the Desktop and in the Start Menu (only ones that point into this folder)
#   - the add-ons we ship (ForeverBots, ForeverBotsLang, ForeverDots, ForeverCombatNameplates, ForeverBotsPanel, ForeverGMPanel) and the launcher's WTF\ForeverLauncher.wtf in your game folder (macOS: also the launcher's copy
#     "World of Warcraft Forever.app" next to Blizzard's app, which is never modified)
#     (your own game settings, Config.wtf and SavedVariables are not touched)
#   - the WoW Forever certificates in the Windows trust store (your own and the ones added for friends' servers)
#   - the hosts lines this repack added (marked wow-forever-local and wow-forever-join); a backup of the hosts file is kept
#   - the firewall rule of Host for others and the Windows firewall rules for this folder's worldserver.exe and bnetserver.exe
#   - with -DeleteFolder (or answering Y): this whole folder, INCLUDING YOUR CHARACTERS. Without it the folder stays.
# The Windows parts need administrator rights: Windows asks once.
# Linux: the system parts are the CA in the system certificate store and the hosts lines (one root prompt through pkexec or sudo); the
# shortcuts are the .desktop menu entries; the firewall is never changed (the commands that close the ports are printed).
# macOS: the system parts are the CA in the System keychain and the hosts lines (one root prompt through sudo or the system password window);
# the shortcuts are the links in ~/Applications and on the Desktop; the firewall is never changed (the commands that close the ports are printed).
#   .\uninstall.ps1                    asks before it starts, and asks about the folder
#   .\uninstall.ps1 -Yes               no questions, the folder stays
#   .\uninstall.ps1 -Yes -DeleteFolder no questions, the folder is deleted too
#   .\uninstall.ps1 -DryRun            (or -WhatIf) only lists what it would remove: nothing is stopped, removed or changed, no questions, no administrator prompt
param([switch]$Yes, [switch]$DeleteFolder, [switch]$KeepFolder, [switch]$AdminPart, [Alias('WhatIf')][switch]$DryRun)
$ErrorActionPreference = 'Continue'
. "$PSScriptRoot/platform.ps1"
$root = (Split-Path $PSScriptRoot -Parent).TrimEnd('\')
$isAdmin = if ($IsUnixLike) { (& id -u) -eq '0' } else { ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator) }
# Y, or the Russian D (da) / N key (the Y key on a Russian keyboard)
$yesPattern = '^\s*([Yy]|\u0414|\u0434|\u041D|\u043D)'

# ------------------------------------------------------------------ the Windows parts (administrator)
function Remove-WindowsParts {
    # certificates: our own CA and every friend's server CA carry this name
    foreach ($store in 'Cert:\LocalMachine\Root', 'Cert:\CurrentUser\Root') {
        $certs = @(Get-ChildItem $store -ErrorAction SilentlyContinue | Where-Object { $_.Subject -like '*WoW Forever Local CA*' })
        foreach ($c in $certs) {
            if ($DryRun) { "Would remove certificate $($c.Subject) ($($c.Thumbprint)) from $store"; continue }
            try { Remove-Item -LiteralPath $c.PSPath -Force -ErrorAction Stop; "Removed certificate $($c.Subject) ($store)" }
            catch { Write-Warning "Could not remove certificate $($c.Thumbprint): $($_.Exception.Message)" }
        }
    }
    # hosts lines
    $hosts = Join-Path $env:SystemRoot 'System32\drivers\etc\hosts'
    try {
        $all = @(Get-Content -LiteralPath $hosts -ErrorAction Stop)
        $keep = @($all | Where-Object { $_ -notmatch 'wow-forever-(local|join)' })
        if ($keep.Count -ne $all.Count -and $DryRun) {
            @($all | Where-Object { $_ -match 'wow-forever-(local|join)' }) | ForEach-Object { "Would remove this hosts line: $_" }
        } elseif ($keep.Count -ne $all.Count) {
            Copy-Item -LiteralPath $hosts ($hosts + '.wowforever-uninstall.bak') -Force
            Set-Content -LiteralPath $hosts $keep -Encoding ASCII -ErrorAction Stop
            "Removed $($all.Count - $keep.Count) line(s) from the hosts file (backup: hosts.wowforever-uninstall.bak)"
        }
    } catch { Write-Warning "Could not change the hosts file: $($_.Exception.Message)" }
    # firewall: the Host for others rule (same name in HostForOthers.ps1 and the launcher) and the rules Windows made for our servers
    try {
        $r = @(Get-NetFirewallRule -DisplayName 'WoW Forever Bots (friends)' -ErrorAction SilentlyContinue)
        if ($r.Count -and $DryRun) { "Would remove the firewall rule 'WoW Forever Bots (friends)'" }
        elseif ($r.Count) { $r | Remove-NetFirewallRule; "Removed the firewall rule 'WoW Forever Bots (friends)'" }
        foreach ($exe in 'worldserver.exe', 'bnetserver.exe') {
            $p = Join-Path (Join-Path $root 'server') $exe
            $r = @(Get-NetFirewallApplicationFilter -Program $p -ErrorAction SilentlyContinue | Get-NetFirewallRule -ErrorAction SilentlyContinue)
            if ($r.Count -and $DryRun) { "Would remove $($r.Count) firewall rule(s) for $exe" }
            elseif ($r.Count) { $r | Remove-NetFirewallRule; "Removed $($r.Count) firewall rule(s) for $exe" }
        }
    } catch { Write-Warning "Could not change the firewall: $($_.Exception.Message)" }
}

# hosts lines (Linux and macOS: /etc/hosts; macOS also empties its name cache)
function Remove-UnixHostsLines {
    $hosts = '/etc/hosts'
    try {
        $all = @(Get-Content -LiteralPath $hosts -ErrorAction Stop)
        $keep = @($all | Where-Object { $_ -notmatch 'wow-forever-(local|join)' })
        if ($keep.Count -ne $all.Count -and $DryRun) {
            @($all | Where-Object { $_ -match 'wow-forever-(local|join)' }) | ForEach-Object { "Would remove this hosts line: $_" }
        } elseif ($keep.Count -ne $all.Count) {
            Copy-Item -LiteralPath $hosts ($hosts + '.wowforever-uninstall.bak') -Force
            [IO.File]::WriteAllText($hosts, (($keep -join "`n") + "`n"))   # in place, so a symlinked or bind-mounted hosts file survives
            "Removed $($all.Count - $keep.Count) line(s) from the hosts file (backup: /etc/hosts.wowforever-uninstall.bak)"
            if ($IsMacOS) { & dscacheutil -flushcache 2>$null; & killall -HUP mDNSResponder 2>$null }
        }
    } catch { Write-Warning "Could not change the hosts file: $($_.Exception.Message)" }
}

# ------------------------------------------------------------------ the macOS parts (root)
function Remove-MacParts {
    # certificates: every "WoW Forever Local CA" of the System keychain (our own and the ones added for friends' servers); the trust setting first, then the certificate
    $keychain = '/Library/Keychains/System.keychain'
    $found = @(); $hash = $null; $pem = New-Object Collections.Generic.List[string]; $inPem = $false
    foreach ($l in @(& security find-certificate -a -Z -p -c 'WoW Forever Local CA' $keychain 2>$null)) {
        if ("$l" -match '^SHA-1 hash:\s*([0-9A-Fa-f]{40})') { $hash = $Matches[1]; continue }
        if ("$l" -match '^-----BEGIN CERTIFICATE-----') { $inPem = $true; $pem.Clear() }
        if ($inPem) { $pem.Add("$l") }
        if ("$l" -match '^-----END CERTIFICATE-----') { $inPem = $false; if ($hash) { $found += [pscustomobject]@{ Hash = $hash; Pem = (($pem -join "`n") + "`n") } }; $hash = $null }
    }
    foreach ($c in $found) {
        if ($DryRun) { "Would remove certificate WoW Forever Local CA ($($c.Hash)) from the System keychain"; continue }
        $tmp = [IO.Path]::GetTempFileName()
        try {
            [IO.File]::WriteAllText($tmp, $c.Pem)
            & security remove-trusted-cert -d $tmp 2>$null | Out-Null
            & security delete-certificate -Z $c.Hash -t $keychain 2>$null | Out-Null
            if ($LASTEXITCODE -eq 0) { "Removed certificate WoW Forever Local CA ($($c.Hash)) (System keychain)" } else { Write-Warning "Could not remove certificate $($c.Hash)" }
        } finally { Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue }
    }
    Remove-UnixHostsLines
}

# ------------------------------------------------------------------ the Linux parts (root)
function Remove-LinuxParts {
    # certificates: the files this package put in the system store (wow-forever-<hash>.crt) and the p11-kit entries named like our CA
    $changed = $false
    foreach ($dir in '/usr/local/share/ca-certificates', '/etc/pki/ca-trust/source/anchors', '/etc/ca-certificates/trust-source/anchors') {
        foreach ($f in @(Get-ChildItem -LiteralPath $dir -Filter 'wow-forever-*.crt' -File -ErrorAction SilentlyContinue)) {
            if ($DryRun) { "Would remove certificate $($f.FullName)"; continue }
            try { Remove-Item -LiteralPath $f.FullName -Force -ErrorAction Stop; "Removed certificate $($f.FullName)"; $changed = $true }
            catch { Write-Warning "Could not remove certificate $($f.FullName): $($_.Exception.Message)" }
        }
    }
    if (Get-Command trust -ErrorAction SilentlyContinue) {
        $uri = $null; $uris = @()
        foreach ($l in @(& trust list --filter=ca-anchors 2>$null)) {
            if ($l -match '^pkcs11:') { $uri = "$l".Trim() }
            elseif ($uri -and $l -match '^\s*label:\s*(.*)$' -and $Matches[1].Contains('WoW Forever Local CA')) { $uris += $uri; $uri = $null }
        }
        foreach ($u in $uris) {
            if ($DryRun) { "Would remove certificate WoW Forever Local CA ($u) from the p11-kit store"; continue }
            & trust anchor --remove $u 2>$null
            if ($LASTEXITCODE -eq 0) { 'Removed certificate WoW Forever Local CA (p11-kit store)'; $changed = $true } else { Write-Warning "Could not remove certificate $u" }
        }
    }
    if ($changed) {
        if (Get-Command update-ca-certificates -ErrorAction SilentlyContinue) { & update-ca-certificates --fresh | Out-Null; if ($LASTEXITCODE) { Write-Warning 'update-ca-certificates failed.' } }
        if (Get-Command update-ca-trust -ErrorAction SilentlyContinue) {
            & update-ca-trust extract 2>$null | Out-Null
            if ($LASTEXITCODE) { & update-ca-trust 2>$null | Out-Null; if ($LASTEXITCODE) { Write-Warning 'update-ca-trust failed.' } }
        }
    }
    Remove-UnixHostsLines
}
# The firewall is never changed here: the commands that undo the ports Host for others asks you to open (TCP 1119, 8081, 8085).
function Write-FirewallNote {
    if ($IsMacOS) {
        "The firewall was not changed. If you allowed the servers in the macOS firewall for friends (Host-For-Others$CmdSuffix), take them out again:"
        foreach ($x in 'bnetserver', 'worldserver') { "  sudo /usr/libexec/ApplicationFirewall/socketfilterfw --remove `"$(Join-Path (Join-Path $root 'server') $x)`"" }
        '  (and remove the port forwarding in your router for TCP 1119, 8081 and 8085)'
        return
    }
    "The firewall was not changed. If you opened the game ports for friends (Host-For-Others$CmdSuffix), close them again:"
    $shown = $false
    if (Get-Command ufw -ErrorAction SilentlyContinue) { $shown = $true; '  ufw:       sudo ufw delete allow 1119/tcp; sudo ufw delete allow 8081/tcp; sudo ufw delete allow 8085/tcp' }
    if (Get-Command firewall-cmd -ErrorAction SilentlyContinue) { $shown = $true; '  firewalld: sudo firewall-cmd --permanent --remove-port=1119/tcp --remove-port=8081/tcp --remove-port=8085/tcp && sudo firewall-cmd --reload' }
    if (-not $shown) { '  (no ufw or firewalld found: remove your own rule for TCP 1119, 8081 and 8085, and the port forwarding in your router)' }
}

if ($AdminPart) { if ($IsMacOS) { Remove-MacParts } elseif ($IsUnixLike) { Remove-LinuxParts } else { Remove-WindowsParts }; Start-Sleep -Seconds 2; return }   # the elevated second window

# ------------------------------------------------------------------ questions
if (-not (Test-Path -LiteralPath (Join-Path $root 'repack/uninstall.ps1'))) { throw "This file must be in the repack folder of WoW Forever Bots." }
if ($DryRun) { Write-Host 'DRY RUN: nothing is stopped, removed or changed. This only lists what the uninstall would do.'; $Yes = $true }
if (-not $Yes) {
    Write-Host ''
    Write-Host "This removes WoW Forever Bots from this PC: $(if ($IsMacOS) { 'shortcuts' } elseif ($IsUnixLike) { 'menu entries' } else { 'shortcuts' }), add-ons, certificates, hosts lines and $(if ($IsUnixLike) { 'the firewall notes' } else { 'firewall rules' })."
    Write-Host "Folder: $root"
    $a = Read-Host 'Continue? (Y/N)'
    if ($a -notmatch $yesPattern) { 'Nothing was changed.'; return }
    if (-not $DeleteFolder -and -not $KeepFolder) {
        Write-Host ''
        Write-Host 'Delete the whole folder too? Your characters and bots are stored in it and will be gone for good.'
        Write-Host "To keep your characters, answer N, or copy the folder $(Join-Path $root 'backups') somewhere safe first."
        $a = Read-Host 'Delete the folder? (Y/N)'
        if ($a -match $yesPattern) { $DeleteFolder = $true }
    }
}
if ($KeepFolder) { $DeleteFolder = $false }

# ------------------------------------------------------------------ the server, MySQL and the launcher
$stop = Join-Path $PSScriptRoot 'Stop-WoWForever.ps1'
$rootLike = if ($IsUnixLike) { [WildcardPattern]::Escape($root) + '/*' } else { "$root\*" }
if ($DryRun) {
    'Would stop the server, MySQL and the launcher of this folder.'
    foreach ($p in @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne $PID -and $_.Path -and $_.Path -like $rootLike })) { "  running now: $($p.Name) ($($p.Path))" }
} elseif (Test-Path -LiteralPath $stop) {
    'Stopping the server (characters are saved)...'
    try { & $stop | Out-Null } catch { Write-Warning "Stopping the server: $($_.Exception.Message)" }
}
if (-not $DryRun) {
    $mine = @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne $PID -and $_.Path -and $_.Path -like $rootLike })
    if ($IsUnixLike) {   # SIGTERM first, SIGKILL for what is still there after 5 seconds
        foreach ($p in $mine) { & kill -TERM $p.Id 2>$null; if ($LASTEXITCODE -eq 0) { "Closed $($p.Name)" } }
        for ($i = 0; $i -lt 10 -and @($mine | Where-Object { Get-Process -Id $_.Id -ErrorAction SilentlyContinue }).Count; $i++) { Start-Sleep -Milliseconds 500 }
        foreach ($p in $mine) { if (Get-Process -Id $p.Id -ErrorAction SilentlyContinue) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } }
    } else {
        foreach ($p in $mine) {
            try { Stop-Process -Id $p.Id -Force -ErrorAction Stop; "Closed $($p.Name)" } catch { }
        }
    }
}

# ------------------------------------------------------------------ shortcuts (this user's Desktop and Start Menu, and the shared ones)
if ($IsMacOS) {
    # the links to the launcher app (~/Applications, Desktop) and the Desktop file that opens the control panel; only ones that point into this folder
    foreach ($dir in @("$HOME/Applications", (Get-DesktopFolder), "$HOME/Desktop") | Select-Object -Unique) {
        if (-not $dir -or -not (Test-Path -LiteralPath $dir -PathType Container)) { continue }
        $link = Join-Path $dir 'WoW Forever.app'
        $item = Get-Item -LiteralPath $link -Force -ErrorAction SilentlyContinue
        if ($item -and $item.LinkType -eq 'SymbolicLink' -and "$($item.LinkTarget)".StartsWith("$root/")) {
            if ($DryRun) { "Would remove shortcut $link" } else { Remove-Item -LiteralPath $link -Force -ErrorAction SilentlyContinue; "Removed shortcut $link" }
        }
        $panel = Join-Path $dir 'WoW Forever Bots.command'
        if ((Test-Path -LiteralPath $panel -PathType Leaf) -and (Select-String -LiteralPath $panel -SimpleMatch "$root/" -Quiet)) {
            if ($DryRun) { "Would remove shortcut $panel" } else { Remove-Item -LiteralPath $panel -Force -ErrorAction SilentlyContinue; "Removed shortcut $panel" }
        }
    }
} elseif ($IsUnixLike) {
    # menu entries (.desktop files in the applications folder and on the Desktop; only ones that point into this folder) and the icon
    $dataHome = if ($env:XDG_DATA_HOME) { $env:XDG_DATA_HOME } else { "$HOME/.local/share" }
    $removedEntry = $false
    foreach ($dir in @("$dataHome/applications", (Get-DesktopFolder), "$HOME/Desktop") | Select-Object -Unique) {
        if (-not $dir -or -not (Test-Path -LiteralPath $dir -PathType Container)) { continue }
        foreach ($f in @(Get-ChildItem -LiteralPath $dir -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -like '*.desktop' -and ($_.Name -like 'wow-forever*' -or $_.Name -like 'WoW Forever*' -or $_.Name -like 'forever-launcher*') })) {
            if (-not (Select-String -LiteralPath $f.FullName -SimpleMatch $root -Quiet)) { continue }
            if ($DryRun) { "Would remove menu entry $($f.FullName)" } else { Remove-Item -LiteralPath $f.FullName -Force -ErrorAction SilentlyContinue; "Removed menu entry $($f.FullName)"; $removedEntry = $true }
        }
    }
    if ($removedEntry) {
        $stillUsed = @(Get-ChildItem -LiteralPath "$dataHome/applications" -Filter '*.desktop' -File -ErrorAction SilentlyContinue | Where-Object { Select-String -LiteralPath $_.FullName -Pattern '^Icon=(wow-forever|forever-launcher)' -Quiet })
        if (-not $stillUsed.Count) {
            foreach ($f in @(Get-ChildItem -Path "$dataHome/icons/hicolor/*/apps" -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -in 'wow-forever.png', 'forever-launcher.png' })) { Remove-Item -LiteralPath $f.FullName -Force -ErrorAction SilentlyContinue; "Removed icon $($f.FullName)" }
        }
        if (Get-Command update-desktop-database -ErrorAction SilentlyContinue) { & update-desktop-database "$dataHome/applications" 2>$null | Out-Null }
    }
}
$sh = if ($IsUnixLike) { $null } else { New-Object -ComObject WScript.Shell }
$discord = $null
$linkFile = Join-Path $PSScriptRoot 'discord-link.txt'
if (Test-Path -LiteralPath $linkFile) {
    $first = @(Get-Content -LiteralPath $linkFile | Where-Object { $_ -match '^\s*https://' })[0]
    if ($first) { $discord = $first.Trim() }
}
function Is-Ours($file) {
    try {
        if ($file.Extension -eq '.lnk') {
            $l = $sh.CreateShortcut($file.FullName)
            return (($l.TargetPath -like "$root\*") -or ($l.Arguments -like "*$root\*") -or ($l.WorkingDirectory.TrimEnd('\') -eq $root))
        }
        if ($file.Extension -eq '.url' -and $discord) {
            return ([bool](Select-String -LiteralPath $file.FullName -Pattern ([regex]::Escape($discord)) -Quiet))
        }
    } catch { }
    $false
}
foreach ($dir in @([Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('Programs'),
                   [Environment]::GetFolderPath('CommonDesktopDirectory'), [Environment]::GetFolderPath('CommonPrograms'))) {
    if (-not $dir -or -not (Test-Path -LiteralPath $dir)) { continue }
    $files = @(Get-ChildItem -LiteralPath $dir -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -like 'WoW Forever*' })
    $sub = Join-Path $dir 'WoW Forever Bots'
    if (Test-Path -LiteralPath $sub -PathType Container) { $files += @(Get-ChildItem -LiteralPath $sub -File -ErrorAction SilentlyContinue) }
    foreach ($f in $files) {
        if (Is-Ours $f) {
            if ($DryRun) { "Would remove shortcut $($f.FullName)" } else { Remove-Item -LiteralPath $f.FullName -Force -ErrorAction SilentlyContinue; "Removed shortcut $($f.FullName)" }
        }
    }
    if (-not $DryRun -and (Test-Path -LiteralPath $sub -PathType Container) -and -not (Get-ChildItem -LiteralPath $sub -Force)) { Remove-Item -LiteralPath $sub -Force -ErrorAction SilentlyContinue }
}

# ------------------------------------------------------------------ add-ons and the launcher's settings file in the game folder
$client = $null
try { . (Join-Path $PSScriptRoot 'ClientBuild.ps1'); $s = Get-SavedClient $root; if ($s) { $client = $s.Dir } } catch { }
if ($client -and (Test-Path -LiteralPath $client)) {
    # the saved folder can be the install root or one of its game folders (_forever_, _classic_beta_ ...)
    $bases = @($client)
    $parent = Split-Path $client -Parent
    if ($parent -and (Test-Path -LiteralPath (Join-Path $parent '.build.info'))) { $bases += $parent }
    foreach ($base in $bases) {
        foreach ($sub in '_forever_', '_classic_beta_', '_classic_', '_classic_era_', '') {
            $game = if ($sub) { Join-Path $base $sub } else { $base }
            if (-not (Test-Path -LiteralPath $game)) { continue }
            foreach ($a in 'ForeverBots', 'ForeverBotsLang', 'ForeverDots', 'ForeverCombatNameplates', 'ForeverBotsPanel', 'ForeverGMPanel') {
                $d = Join-Path $game "Interface/AddOns/$a"
                if (Test-Path -LiteralPath $d) { if ($DryRun) { "Would remove add-on $d" } else { Remove-Item -LiteralPath $d -Recurse -Force -ErrorAction SilentlyContinue; "Removed add-on $d" } }
            }
            $w = Join-Path $game 'WTF/ForeverLauncher.wtf'
            $clone = Join-Path $game 'World of Warcraft Forever.app'
            if ($IsMacOS -and (Test-Path -LiteralPath $clone)) { if ($DryRun) { "Would remove $clone" } else { Remove-Item -LiteralPath $clone -Recurse -Force -ErrorAction SilentlyContinue; "Removed $clone" } }
            if (Test-Path -LiteralPath $w) { if ($DryRun) { "Would remove $w" } else { Remove-Item -LiteralPath $w -Force -ErrorAction SilentlyContinue; "Removed $w" } }
        }
    }
} else { "No game folder saved, so the add-ons were not looked for. Delete Interface${PathSep}AddOns${PathSep}ForeverBots and ForeverDots in your game folder if you want." }

# ------------------------------------------------------------------ the Windows parts
if ($isAdmin -or $DryRun) { if ($IsMacOS) { Remove-MacParts } elseif ($IsUnixLike) { Remove-LinuxParts } else { Remove-WindowsParts } }   # a dry run only reads, so it needs no administrator window
elseif ($IsUnixLike) {
    'Root rights are needed once to remove the certificates and hosts lines from the system.'
    try {
        # env: sudo and pkexec drop the environment the bundled PowerShell needs (it has no ICU library)
        $rc = Invoke-AsRoot (Get-Command env).Source @('DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1', 'POWERSHELL_TELEMETRY_OPTOUT=1', 'POWERSHELL_UPDATECHECK=Off', (Get-PsHostPath), '-NoProfile', '-File', $PSCommandPath, '-AdminPart')
        if ($rc -ne 0) { throw "exit code $rc" }
    } catch { Write-Warning "The root permission was refused, so the certificates and hosts lines are still there. Run Uninstall$CmdSuffix again and allow it." }
}
else {
    'Windows will ask for permission once: it is needed to remove the certificates, hosts lines and firewall rules.'
    try {
        $p = Start-Process powershell.exe -Verb RunAs -Wait -PassThru -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"", '-AdminPart'
        $null = $p.Handle
    } catch { Write-Warning 'The Windows permission was refused, so the certificates, hosts lines and firewall rules are still there. Run Uninstall.cmd again and answer Yes.' }
}
if ($IsUnixLike) {
    Write-FirewallNote
    'If you also trusted the certificate inside a Wine/Proton prefix (the game reads that store, not the system one), remove "WoW Forever Local CA" there too (winecfg, or delete it from the prefix certificate store).'
}

# ------------------------------------------------------------------ the folder
if ($DryRun) {
    $dfm = if ($DeleteFolder) { "Would delete the whole folder $root (characters included)." } else { "Would keep the folder $root." }
    $dfm; 'Dry run finished: nothing was changed.'; return
}
if ($DeleteFolder) {
    if (-not (Test-Path -LiteralPath (Join-Path $root 'server')) -or $root.Length -lt 6 -or ($IsUnixLike -and $root -eq $HOME)) { Write-Warning "Not deleting $root : it does not look like a WoW Forever Bots folder."; return }
    "Deleting $root in a few seconds, after this window closes."
    if ($IsUnixLike) {
        $null = Start-DetachedProgram '/bin/sh' @('-c', 'sleep 2; rm -rf -- "$1"', 'sh', $root) '/tmp' '/dev/null'
    } else {
        $cmd = 'ping -n 6 127.0.0.1 >nul & rd /s /q "' + $root + '"'
        Start-Process cmd.exe -ArgumentList '/c', $cmd -WorkingDirectory $env:TEMP -WindowStyle Hidden
    }
} else {
    "Done. The folder $root was kept (your characters are in it). Delete it yourself when you no longer need it."
}
