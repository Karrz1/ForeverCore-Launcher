# Creates two shortcuts on the Desktop and in the Start Menu: "WoW Forever" (the launcher window, Play-WoWForever.cmd) and "WoW Forever Bots" (the control panel, WoW-Forever-Bots.cmd).
# It also removes the older separate shortcuts this repack made (Start server, Stop server, Update server, Create account, Auto-restart,
# Join our Discord, the "WoW Forever Bots" Start Menu folder and the "WoW Forever - ..." Desktop ones). Only ours are removed:
# a shortcut counts when it points into this install folder (or is our Discord link under our own name). Safe to run again.
#   .\make-shortcuts.ps1                -> Start Menu + Desktop
#   .\make-shortcuts.ps1 -NoDesktop     -> Start Menu only
param([switch]$NoDesktop)
$ErrorActionPreference = 'Stop'
$root = (Split-Path $PSScriptRoot -Parent).TrimEnd('\', '/')
# a new launcher from an update goes in first (see update-launcher.ps1: the updaters of 0.1.21 and older reach it only through here)
$swap = Join-Path $PSScriptRoot 'update-launcher.ps1'
if (Test-Path $swap) { try { & $swap | ForEach-Object { Write-Host $_ } } catch { Write-Warning $_.Exception.Message } }
if ($IsMacOS) {
    # No Start Menu: links to the launcher app in ~/Applications (Launchpad and Spotlight find it) and on the Desktop, and a Desktop file that opens
    # the control panel in Terminal. Only our own items are replaced: a link, or a file that runs WoW-Forever-Bots.command.
    . "$PSScriptRoot/platform.ps1"
    $app = Join-Path $root 'WoW Forever Launcher.app'
    $apps = "$HOME/Applications"
    New-Item -ItemType Directory -Force $apps | Out-Null
    $desktop = $null
    if (-not $NoDesktop) { $desktop = Get-DesktopFolder; if ($desktop -eq $HOME) { $desktop = $null } }   # no desktop folder: nothing on it (never the home folder)
    $dirs = @($apps); if ($desktop) { $dirs += $desktop }
    $made = @()
    foreach ($dir in $dirs) {
        $link = Join-Path $dir 'WoW Forever.app'
        $old = Get-Item -LiteralPath $link -Force -ErrorAction SilentlyContinue
        if ($old -and $old.LinkType -eq 'SymbolicLink') { Remove-Item -LiteralPath $link -Force; $old = $null }
        if (Test-Path -LiteralPath $app) { if (-not $old) { New-Item -ItemType SymbolicLink -Path $link -Target $app | Out-Null; $made += $link } }
        else { Write-Warning "$app is missing: no launcher shortcut in $dir." }
    }
    if ($desktop) {
        $panel = Join-Path $desktop 'WoW Forever Bots.command'
        $ours = (-not (Test-Path -LiteralPath $panel)) -or ((Get-Content -LiteralPath $panel -Raw -ErrorAction SilentlyContinue) -match 'WoW-Forever-Bots\.command')
        if ($ours) {
            $q = "'" + ("$root/WoW-Forever-Bots.command" -replace "'", "'\''") + "'"
            [IO.File]::WriteAllText($panel, "#!/bin/bash`nexec $q`n", (New-Object Text.UTF8Encoding $false))
            & chmod 755 $panel
            $made += $panel
        }
    }
    "Shortcuts 'WoW Forever' and 'WoW Forever Bots' created: " + $(if ($made) { $made -join ', ' } else { 'nothing new.' })
    return
}
if ($IsLinux) {
    # Desktop Entry files in the application menu (~/.local/share/applications) and on the desktop instead of .lnk shortcuts; icon repack/wow-forever.png
    . "$PSScriptRoot/platform.ps1"
    # a path as the Exec= value: quoted, escaped as the Desktop Entry specification says
    function ConvertTo-DesktopExec([string]$s) { '"' + $s.Replace('\', '\\\\').Replace('"', '\\"').Replace('`', '\\`').Replace('$', '\\$').Replace('%', '%%') + '"' }
    function Write-DesktopEntry([string]$File, [string]$Name, [string]$Comment, [string]$Exe, [string]$Terminal) {
        $text = @"
[Desktop Entry]
Type=Application
Name=$Name
Comment=$Comment
Exec=$(ConvertTo-DesktopExec $Exe)
Path=$root
Icon=$iconName
Terminal=$Terminal
Categories=Game;
StartupWMClass=WowForeverLauncher
"@
        [IO.File]::WriteAllText($File, ($text.Replace("`r`n", "`n") + "`n"), (New-Object Text.UTF8Encoding $false))
        & chmod 755 $File
    }
    $data = if ($env:XDG_DATA_HOME) { $env:XDG_DATA_HOME } else { "$HOME/.local/share" }
    $apps = "$data/applications"; $iconDir = "$data/icons/hicolor/256x256/apps"
    New-Item -ItemType Directory -Force $apps | Out-Null
    $iconName = 'wow-forever'
    $iconSrc = Join-Path $PSScriptRoot 'wow-forever.png'
    if (-not (Test-Path -LiteralPath $iconSrc)) { $iconSrc = Join-Path $root 'forever-launcher.png' }
    if (Test-Path -LiteralPath $iconSrc) {
        New-Item -ItemType Directory -Force $iconDir | Out-Null
        Copy-Item -LiteralPath $iconSrc "$iconDir/$iconName.png" -Force
        if (Get-Command gtk-update-icon-cache -ErrorAction SilentlyContinue) { & gtk-update-icon-cache -q -t "$data/icons/hicolor" 2>$null }
    } else {
        $iconName = 'applications-games'
        Write-Warning 'repack/wow-forever.png is missing: the entries get a generic icon.'
    }
    $desktop = $null
    if (-not $NoDesktop) { $desktop = Get-DesktopFolder; if ($desktop -eq $HOME) { $desktop = $null } }   # no desktop folder: no desktop entries (never the home folder)
    $dirs = @($apps); if ($desktop) { $dirs += $desktop }
    # the older separate entries of this repack; only ours (they run something in this folder)
    foreach ($dir in $dirs) {
        foreach ($f in @(Get-ChildItem -LiteralPath $dir -File -Filter 'WoW Forever - *.desktop' -ErrorAction SilentlyContinue)) {
            if (Select-String -LiteralPath $f.FullName -Pattern "$root/" -SimpleMatch -Quiet) { Remove-Item -LiteralPath $f.FullName -Force -ErrorAction SilentlyContinue }
        }
    }
    $play = "$root/WowForeverLauncher"
    $playRuns = [bool]((Get-Item -LiteralPath $play -ErrorAction SilentlyContinue).UnixFileMode -band [IO.UnixFileMode]::UserExecute)
    foreach ($dir in $dirs) {
        Write-DesktopEntry "$dir/wow-forever-bots.desktop" 'WoW Forever Bots' 'WoW Forever Bots control panel' "$root/WoW-Forever-Bots.sh" 'true'
        if ($playRuns) { Write-DesktopEntry "$dir/wow-forever.desktop" 'WoW Forever' 'Start the game (launcher window)' $play 'false' }
        else { Write-DesktopEntry "$dir/wow-forever.desktop" 'WoW Forever' 'Start the game (launcher window)' "$root/Play-WoWForever.sh" 'true' }
        if ($dir -eq $desktop -and (Get-Command gio -ErrorAction SilentlyContinue)) {   # desktops that ask before running a file on the desktop
            & gio set "$dir/wow-forever-bots.desktop" metadata::trusted true 2>$null
            & gio set "$dir/wow-forever.desktop" metadata::trusted true 2>$null
        }
    }
    if (Get-Command update-desktop-database -ErrorAction SilentlyContinue) { & update-desktop-database $apps 2>$null }
    "Shortcuts 'WoW Forever' and 'WoW Forever Bots' created in the application menu" + $(if ($desktop) { ' and on the desktop.' } else { '.' })
    return
}
$sh = New-Object -ComObject WScript.Shell
$programs = [Environment]::GetFolderPath('Programs')
$desktop = [Environment]::GetFolderPath('Desktop')
$discord = $null
$linkFile = Join-Path $PSScriptRoot 'discord-link.txt'
if (Test-Path $linkFile) {
    $first = @(Get-Content $linkFile | Where-Object { $_ -match '^\s*https://' })[0]
    if ($first) { $discord = $first.Trim() }
}
function Is-Ours($file) {
    try {
        if ($file.Extension -eq '.lnk') {
            $l = $sh.CreateShortcut($file.FullName)
            return (($l.TargetPath -like "$root\*") -or ($l.Arguments -like "*$root\*") -or ($l.WorkingDirectory.TrimEnd('\') -eq $root))
        }
        if ($file.Extension -eq '.url' -and $discord) {
            return ([bool](Select-String -Path $file.FullName -Pattern ([regex]::Escape($discord)) -Quiet))
        }
    } catch { }
    $false
}
# old Start Menu folder
$oldMenu = Join-Path $programs 'WoW Forever Bots'
if (Test-Path $oldMenu -PathType Container) {
    Get-ChildItem $oldMenu -File | Where-Object { Is-Ours $_ } | Remove-Item -Force -ErrorAction SilentlyContinue
    if (-not (Get-ChildItem $oldMenu -Force)) { Remove-Item $oldMenu -Force -ErrorAction SilentlyContinue }
}
# old Desktop shortcuts
Get-ChildItem $desktop -File -Filter 'WoW Forever - *' -ErrorAction SilentlyContinue | Where-Object { Is-Ours $_ } | Remove-Item -Force -ErrorAction SilentlyContinue
# the one shortcut
$ico = Join-Path $PSScriptRoot 'wow-forever.ico'
function New-Link($dir) {
    $l = $sh.CreateShortcut((Join-Path $dir 'WoW Forever Bots.lnk'))
    $l.TargetPath = "$root\WoW-Forever-Bots.cmd"; $l.WorkingDirectory = $root; $l.Description = 'WoW Forever Bots control panel'
    if (Test-Path $ico) { $l.IconLocation = $ico }
    $l.Save()
    $p = $sh.CreateShortcut((Join-Path $dir 'WoW Forever.lnk'))
    $exe = "$root\WoWForeverLauncher.exe"
    $p.TargetPath = $(if (Test-Path $exe) { $exe } else { "$root\Play-WoWForever.cmd" }); $p.WorkingDirectory = $root; $p.Description = 'Start the game (launcher window)'; if (-not (Test-Path $exe)) { $p.WindowStyle = 7 }
    if (Test-Path $ico) { $p.IconLocation = $ico }
    $p.Save()
}
New-Link $programs
if (-not $NoDesktop) { New-Link $desktop }
"Shortcuts 'WoW Forever' and 'WoW Forever Bots' created in the Start Menu" + $(if ($NoDesktop) { '.' } else { ' and on the Desktop.' })
