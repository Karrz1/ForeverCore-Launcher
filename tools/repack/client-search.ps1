# Finding the WoW Forever game folder for install.ps1: the folder search, a pasted path, and the folder window.
# Loaded with a dot (. client-search.ps1) by install.ps1 and by tests\repack\test-client-search.ps1; it loads ClientBuild.ps1.
. "$PSScriptRoot/platform.ps1"
. "$PSScriptRoot/ClientBuild.ps1"   # the build the realm accepts is read from the shipped auth updates, never typed here

# Looks for WoW Forever client folders (a folder with .build.info next to _forever_ (Wow.exe, or World of Warcraft.app of the native Mac client) or _classic_beta_ (WowB.exe)). Returns candidates
# in the order Sort-ClientFolders gives: an accepted build first (repack\client-builds.txt), then the clients Battle.net installed, then
# folders not named like a backup. $roots is a list of folders to search (to depth 3); the Battle.net installs are always included.
# Battle.net can have two WoW Forever installs of different builds (the beta and the Forever release); a build is what decides.
function Find-ClientFolders([string[]]$roots, [int]$maxSeconds = 25, [string[]]$registered = @(Get-BattleNetClients)) {
    $found = New-Object System.Collections.Generic.List[string]
    foreach ($d in $registered) { if (-not $found.Contains($d)) { $found.Add($d) } }
    $clock = [Diagnostics.Stopwatch]::StartNew()   # the search gives up after $maxSeconds; the player can pick the folder by hand
    # Every path is used literally (-LiteralPath): a folder named with [ or ] (common in downloaded media folders) is otherwise read as a
    # wildcard pattern and stopped the whole install ("The specified wildcard character pattern is not valid"). A folder that still
    # cannot be read (no access, a broken link, a name Windows refuses) is skipped; the search goes on.
    $maxDepth = if ($IsUnixLike) { 6 } else { 3 }   # a Wine prefix or a Steam library keeps the game deeper
    $skipNames = if ($IsUnixLike) { @('proc', 'sys', 'dev', 'windows', 'node_modules', '.git', '.cache', '.npm', '.cargo', '.rustup') } else { @('Windows', '$Recycle.Bin', 'System Volume Information', 'ProgramData', 'node_modules', '.git') }
    if ($IsMacOS) { $skipNames += 'Library', '.Trash', 'Macintosh HD', 'System', 'private', 'usr', 'bin', 'sbin', 'cores', '.docker' }   # the Wine bottles in ~/Library are roots of their own (Get-ClientSearchRoots)
    foreach ($r in $roots) {
        if (-not $r) { continue }
        try { if (-not (Test-Path -LiteralPath $r)) { continue } } catch { continue }
        $stack = New-Object System.Collections.Generic.Stack[object]
        $stack.Push(@($r, 0))
        while ($stack.Count -and $clock.Elapsed.TotalSeconds -lt $maxSeconds) {
            $item = $stack.Pop(); $dir = $item[0]; $depth = $item[1]
            try {
                if (Test-Path -LiteralPath (Join-Path $dir '.build.info')) {
                    if ((Test-Path -LiteralPath (Join-Path $dir '_forever_')) -or (Test-Path -LiteralPath (Join-Path $dir '_classic_beta_')) -or @(Get-ChildItem -LiteralPath $dir -Filter 'Wow*.exe' -File -ErrorAction SilentlyContinue).Count -or ($IsUnixLike -and @(Get-ChildItem -LiteralPath $dir -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -like 'Wow*.exe' }).Count)) {
                        if (-not $found.Contains($dir)) { $found.Add($dir) }
                        continue
                    }
                }
                if ($depth -ge $maxDepth) { continue }
                foreach ($sub in @(Get-ChildItem -LiteralPath $dir -Directory -Force:([bool]$IsUnixLike) -ErrorAction SilentlyContinue)) {
                    if ($sub.Name -in $skipNames) { continue }
                    if ($IsMacOS -and $sub.Name -like '*.app') { continue }   # an application bundle holds no client folder; /Applications/* is searched one folder at a time
                    $stack.Push(@($sub.FullName, ($depth + 1)))
                }
            } catch { continue }
        }
    }
    @(Sort-ClientFolders $root @($found) $registered | ForEach-Object { $_.Dir })
}
# The client folder (with .build.info) for a path the player typed or pasted: quotes and spaces around it are removed, and a game
# folder (_forever_ / _classic_beta_) or the program inside it (Wow.exe; on macOS World of Warcraft.app or a file in it) leads to its client folder. $null when there is none.
function Resolve-ClientInput([string]$text) {
    if (-not $text) { return $null }
    $p = $text.Trim().Trim('"').Trim("'").Trim().TrimEnd('\', '/')
    if (-not $p) { return $null }
    if ($IsUnixLike) {   # ~ is the home folder; a Windows-style path (C:\Program Files (x86)\World of Warcraft) is looked for in the Wine prefixes (C: is drive_c, Z: is /)
        if ($p -eq '~') { $p = $HOME } elseif ($p.StartsWith('~/')) { $p = Join-Path $HOME $p.Substring(2) }
        if ($IsMacOS -and $p -match '^(.*?/World of Warcraft[^/]*\.app)(/.*)?$') { $p = $Matches[1] }   # a path inside the game app: the app itself, then the folders above it
        if ($p -match '^([A-Za-z]):[\\/]*(.*)$') {
            $rest = $Matches[2] -replace '\\', '/'
            $cands = @()
            if ($Matches[1] -ieq 'z') { $cands += "/$rest" }
            elseif ($Matches[1] -ieq 'c') {
                $prefixes = @($env:WINEPREFIX) + @(Get-WinePrefixes)
                foreach ($pre in $prefixes) { if ($pre -and (Test-Path -LiteralPath "$pre/drive_c")) { $cands += "$pre/drive_c/$rest" } }
            }
            foreach ($c in $cands) { if (Test-Path -LiteralPath $c) { $p = $c; break } }
        }
    }
    if ($p -match '^[A-Za-z]:$') { $p += '\' }
    try {
        if (Test-Path -LiteralPath $p -PathType Leaf) { $p = Split-Path $p -Parent }
        for ($i = 0; $i -lt 3 -and $p; $i++) {
            if (Test-Path -LiteralPath (Join-Path $p '.build.info') -PathType Leaf) { return $p }
            $p = Split-Path $p -Parent
        }
    } catch { }
    $null
}
# The game folders the game launcher installed (see Get-BattleNetClients in ClientBuild.ps1).
function Get-InstalledClients { @(Get-BattleNetClients) }
# The folders the search looks in (to depth 3): the usual game places of this user, then every drive.
function Get-ClientSearchRoots {
    if ($IsUnixLike) {   # the folder the launcher saved, then the usual game places of this user (Wine and Steam prefixes, Lutris, Games, CrossOver and Whisky bottles on macOS), the usual mount points, the home folder last
        $roots = @()
        $g = Get-LauncherGameDir
        if ($g) { $roots += $g; $roots += (Split-Path $g -Parent) }
        if ($IsMacOS) {
            # the native Mac client first (Battle.net installs it in /Applications/World of Warcraft), then the usual places of this user and external disks; the
            # Wine bottles of a Windows client come after them, the home folder last
            $roots += '/Applications/World of Warcraft'
            $roots += @(Get-ChildItem -LiteralPath '/Applications' -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -notlike '*.app' } | ForEach-Object { $_.FullName })
            $roots += "$HOME/Applications", "$HOME/Games"
            $roots += @(Get-ChildItem -LiteralPath '/Volumes' -Directory -ErrorAction SilentlyContinue | Where-Object { -not $_.LinkTarget } | ForEach-Object { $_.FullName })   # external disks; the start volume is a link to /
            $roots += "$HOME/Desktop", "$HOME/Downloads", "$HOME/Documents", '/Users/Shared'
            $roots += @(Get-WinePrefixes | ForEach-Object { "$_/drive_c" })
            $roots += $HOME
        } else {
            $roots += @(Get-ChildItem -LiteralPath $HOME -Directory -Filter '.wine*' -Force -ErrorAction SilentlyContinue | ForEach-Object { "$($_.FullName)/drive_c" })
            $roots += "$HOME/Games"
            $roots += @(Get-Item -Path "$HOME/.local/share/Steam/steamapps/compatdata/*/pfx/drive_c" -Force -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })
            $roots += "$HOME/.local/share/Steam/steamapps/common", "$HOME/.local/share/lutris", "$HOME/.local/share/Steam", '/mnt', '/media', "/run/media/$([Environment]::UserName)"
            # the user's own Desktop, Downloads and Documents folders, whatever language their names are in
            foreach ($k in 'DESKTOP', 'DOWNLOAD', 'DOCUMENTS') { $d = $null; try { $d = (& xdg-user-dir $k 2>$null) } catch { }; if ($d) { $roots += $d } }
            $roots += "$HOME/Desktop", "$HOME/Downloads", "$HOME/Documents", '/opt', '/data', '/games', '/srv', $HOME
        }
        return @($roots | Where-Object { $_ } | Select-Object -Unique | Where-Object { Test-Path -LiteralPath $_ -PathType Container })
    }
    $roots = @("$env:USERPROFILE\Desktop", "$env:USERPROFILE\Downloads", "$env:USERPROFILE\Documents", "$env:PUBLIC\Games", "$env:ProgramFiles", "${env:ProgramFiles(x86)}")
    foreach ($d in Get-PSDrive -PSProvider FileSystem) { $roots += $d.Root }
    $roots
}
# Linux, macOS: the program that can show a folder window in a graphical session (Linux: zenity, kdialog or yad; macOS: osascript), or $null.
function Get-FolderPickerTool {
    if ($IsMacOS) { if ($env:SSH_CONNECTION) { return $null }; return 'osascript' }
    if (-not ($env:DISPLAY -or $env:WAYLAND_DISPLAY)) { return $null }
    foreach ($t in 'zenity', 'kdialog', 'yad') { if (Get-Command $t -ErrorAction SilentlyContinue) { return $t } }
    $null
}
function Pick-Folder($start) {
    if ($IsUnixLike) {
        $tool = Get-FolderPickerTool
        if (-not $tool) { return $null }
        if (-not $start -or -not (Test-Path -LiteralPath $start -PathType Container)) { $start = $HOME }
        $title = 'Select your WoW Forever game folder (the one that contains the file .build.info)'
        $out = switch ($tool) {
            'osascript' { & osascript -e 'on run argv' -e 'POSIX path of (choose folder with prompt (item 1 of argv) default location (POSIX file (item 2 of argv)))' -e 'end run' $title $start 2>$null }
            'zenity' { & zenity --file-selection --directory "--title=$title" "--filename=$start/" 2>$null }
            'kdialog' { & kdialog --title $title --getexistingdirectory $start 2>$null }
            default { & yad --file --directory "--title=$title" "--filename=$start/" 2>$null }
        }
        if ($LASTEXITCODE -or -not $out) { return $null }
        $dir = "$(@($out)[0])"   # osascript ends the folder with a slash
        return $(if ($dir.Length -gt 1) { $dir.TrimEnd('/') } else { $dir })
    }
    Add-Type -AssemblyName System.Windows.Forms
    $d = New-Object System.Windows.Forms.FolderBrowserDialog
    if ($start) { $d.SelectedPath = $start }
    $d.Description = 'Select your WoW Forever game folder (the one that contains the file .build.info)'
    $d.ShowNewFolderButton = $false
    if ($d.ShowDialog() -eq 'OK') { return $d.SelectedPath }
    return $null
}
