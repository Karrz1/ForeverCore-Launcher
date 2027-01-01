# DEV SIDE: assembles the release zips. ONE script and ONE list of steps for Windows, Linux and macOS; run it on the system you package for.
# Scripts, templates and docs come from THIS folder (tools\repack) on all three. sql\, the add-ons, the bot bridge and COPYING come from the
# server source checkout (-Source). Only what a system really needs differs:
#   programs   built from -Source (build-server.ps1) when missing, or always with -BuildServer.
#   MySQL      Windows: <root>\mysql-portable\ (and optional <root>\openssl-portable\).  Linux, macOS: downloaded, with PowerShell 7.
#   databases  -WorldDumpZip <Windows package zip> or -DbZip <wow-forever-db-*.zip>; else Linux/macOS build them, Windows takes the
#              newest wow-forever-db-*.zip under <root>\release\ (none: built without dumps).
# Output:
#   Windows:       <root>\release\<ver>\  WoW-Forever-Bots-<ver>.zip, wow-forever-update-<ver>.zip (no MySQL, no dumps; the Update button),
#                  WoW-Forever-Friend-<ver>.zip, ForeverBots-addon-<ver>.zip, client-builds.txt, SHA256SUMS.txt
#   Linux, macOS:  <build>/dist/  WoW-Forever-Bots-<ver>-<platform>.zip and WoW-Forever-Friend-<ver>-<platform>.zip (+ .sha256)
# Also run package-source.ps1 (GPL source, separate asset). Nothing is uploaded; publishing is manual.
#   .\build-package.ps1 -Version 0.1.46 -Source <checkout> [-Client <build>]
# Windows: -Root holds mysql-portable\, openssl-portable\ and release\ (default: the folder of -Source). Refuses to pack when the checkout's sql\
# or add-ons are not the programs' commit's, or this folder lacks repack changes of that commit (Assert-KitMatchesPrograms). -BinCommit names
# that commit instead of the source's HEAD; the programs must be built from it.
param([Parameter(Mandatory)][string]$Version, [string]$DbZip, [string]$BinCommit,
    [string]$Source, [string]$Client, [string]$WorldDumpZip, [switch]$NoLauncher, [switch]$NoArchive, [string]$StageDir, [string]$LauncherExe, [switch]$Docker, [switch]$BuildServer,
    [string]$Root, [ValidateSet('Release', 'RelWithDebInfo', 'Debug')][string]$BuildType = 'Release')
$ErrorActionPreference = 'Stop'
$win = -not ($IsLinux -or $IsMacOS)
$platform = 'win-x64'; if ($IsLinux) { $platform = 'linux-x64' }; if ($IsMacOS) { $platform = 'osx-arm64' }
function Test-NonAsciiNoBom([string]$Path) {
    $b = [IO.File]::ReadAllBytes($Path)
    if ($b.Length -ge 3 -and $b[0] -eq 0xEF -and $b[1] -eq 0xBB -and $b[2] -eq 0xBF) { return $false }
    [bool]($b | Where-Object { $_ -gt 127 } | Select-Object -First 1)
}$bad = @(Get-ChildItem (Join-Path $PSScriptRoot '*') -Include *.ps1,*.cmd,*.bat -File | Where-Object { Test-NonAsciiNoBom $_.FullName })
if ($bad) { throw ('Non-ASCII characters in installer scripts: ' + (($bad | ForEach-Object Name) -join ', ')) }
# -Docker (Linux): the same build inside the Ubuntu 22.04 image of docker/Dockerfile.ubuntu2204, so the package runs on 22.04 and newer (glibc 2.35).
# It builds the server first (build-server.ps1 in the same container), then the package. Paths given as arguments must lie in the repository, the server source or the build folder.
if ($Docker) {
    . "$PSScriptRoot/linux-common.ps1"
    $null = $PSBoundParameters.Remove('BuildServer')   # the container always builds the server first (-WithServer)
    Invoke-InDocker -Script $PSCommandPath -Params $PSBoundParameters -PathParams 'DbZip', 'WorldDumpZip', 'StageDir', 'LauncherExe' -WithServer
    return
}
. "$PSScriptRoot/linux-common.ps1"   # Get-Forever*Dir, Find-TrinityCoreSource, Save-Download, Expand-PortableMysql, $Mysql*
if ($IsMacOS) { . "$PSScriptRoot/mac-common.ps1" }      # the Mach-O work
Add-Type -AssemblyName System.IO.Compression.FileSystem
# Files of a running server or of tests never ship: what the bot chat program keeps (server\BotBridge: the bots' memories, the
# replies it wrote, the event log), logs, crash dumps, databases, certificates, secrets, backups, measurements and switched-off
# settings. 0.1.34 to 0.1.39.1 carried the build PC's server\BotBridge (a player 2026-11-22). Every package (Windows, Linux, macOS)
# is checked before it is zipped; a hit stops the build. PowerShell's own symbols under tools\ are not ours and stay.
function Assert-NoRuntimeFiles([string]$Dir) {
    $badDirs = 'BotBridge', 'minds', 'logs', 'Crashes', 'mysql-data', 'secrets', 'certs', 'backups', 'update-tmp', 'update-download', 'symbols'
    $badFiles = '*.jsonl', '*.log', '*.dmp', '*.pem', '*.key', '*.pfx', '*.p12', '*.lock', '*.csv', '*.conf.off*', 'first-login.txt', 'ai-bots.txt', 'api.txt'
    $base = (Resolve-Path -LiteralPath $Dir).Path.TrimEnd('\', '/')
    $hits = @(foreach ($f in Get-ChildItem -LiteralPath $base -Recurse -File -Force) {
        $rel = $f.FullName.Substring($base.Length).TrimStart('\', '/') -replace '\\', '/'
        $folders = @($rel -split '/' | Select-Object -SkipLast 1)
        if (@($folders | Where-Object { $badDirs -contains $_ }).Count -or @($badFiles | Where-Object { $f.Name -like $_ }).Count -or
            ($f.Name -like '*.pdb' -and -not $rel.StartsWith('tools/')) -or $rel.StartsWith('server/include/')) { $rel }
    })
    if ($hits.Count) { throw ("The package holds files of a running server or of tests, which never ship:`n  " + ($hits -join "`n  ")) }
}
# ---- helpers -----------------------------------------------------------------------------------------------------------------
function Invoke-LinuxNative([string]$What, [scriptblock]$Cmd) {
    & $Cmd
    if ($LASTEXITCODE -ne 0) { throw "$What failed (exit $LASTEXITCODE)" }
}
# The friend download of a Linux or macOS package (WoW-Forever-Friend-<ver>-<platform>.zip next to its full zip): the launcher, the add-ons,
# the notice and README-FRIEND.md, and friend-mode.txt, which turns the launcher's friend mode on (FriendMode in the launcher). Made from the
# finished, checked package folder, with the same file times and zip options.
# version.json names the commit of the source folder (git rev-parse HEAD), not of the programs: a server build that did not run again
# (or failed) left older programs in build/bin/Release, and the package went out with them under the new commit. The macOS zips of
# 0.1.41 and 0.1.41.2 carried bnetserver 51b5ae0971fa (13 Nov) and worldserver 8e679df0e12d (18 Nov) under c34ff4b3955c, and every
# login ended with WOW51900306 (issue #52, a player, 7 Dec 2026). Each program's "TrinityCore rev." line must name the commit
# packed; a "+" after it (build-server.ps1 applies patches/ to the checkout) is fine.
function Assert-ProgramsFromCommit([string]$BinDir, [string]$Commit) {
    foreach ($program in 'bnetserver', 'worldserver') {
        $path = Join-Path $BinDir "$program$exe"
        $text = [Text.Encoding]::GetEncoding(28591).GetString([IO.File]::ReadAllBytes($path))
        $rev = [regex]::Match($text, 'TrinityCore rev\. ([0-9a-f]{7,40})\+? ([0-9-]+)')
        if (-not $rev.Success) { throw "$path carries no `"TrinityCore rev.`" line: build the server again (build-server.ps1)." }
        $built = $rev.Groups[1].Value
        if (-not $Commit.StartsWith($built, [StringComparison]::OrdinalIgnoreCase)) {
            throw "$path was built from $built ($($rev.Groups[2].Value)), but the package is for $($Commit.Substring(0, 12)): build the server again (build-server.ps1), then package."
        }
        "Programs:   $program built from $built"
    }
}

function Write-FriendZipUnix([string]$Out, [string]$StageRoot, [string]$Name, [string[]]$Launcher, [string]$Repack) {
    $fname = $Name -replace '^WoW-Forever-Bots-', 'WoW-Forever-Friend-'
    $fout = "$StageRoot/$fname"
    Remove-Item $fout -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force $fout | Out-Null
    foreach ($l in $Launcher) { Invoke-LinuxNative "copying $l" { & cp -a "$Out/$l" "$fout/$l" } }
    Invoke-LinuxNative 'copying the add-ons' { & cp -a "$Out/addons" "$fout/addons" }
    Copy-Item "$Out/NOTICE.txt" "$fout/NOTICE.txt" -Force
    Copy-Item "$Repack/README-FRIEND.md" "$fout/README.md" -Force
    [IO.File]::WriteAllText("$fout/friend-mode.txt", "This launcher only joins friends' servers. Delete this file to see the server controls again.`n")
    $env:FOREVER_PKG_OUT = $fout; $env:FOREVER_PKG_NAME = $fname
    if (-not $env:FOREVER_PKG_STAMP) { $env:FOREVER_PKG_STAMP = [DateTimeOffset]::FromUnixTimeSeconds([long]$env:FOREVER_PKG_EPOCH).UtcDateTime.ToString('yyyyMMddHHmm.ss') }   # touch -t works on macOS and Linux; -d "@epoch" is GNU only
    Invoke-LinuxNative 'setting file times' { & bash -c 'find "$FOREVER_PKG_OUT" -exec env TZ=UTC touch -h -t "$FOREVER_PKG_STAMP" {} +' }
    Remove-Item "$StageRoot/$fname.zip" -Force -ErrorAction SilentlyContinue
    Invoke-LinuxNative 'zip (friend)' { & bash -c 'cd "$FOREVER_PKG_STAGE" && find "$FOREVER_PKG_NAME" | LC_ALL=C sort | TZ=UTC zip -q -X -y -6 "$FOREVER_PKG_NAME.zip" -@' }
    [IO.File]::WriteAllText("$StageRoot/$fname.zip.sha256", "$((Get-FileHash "$StageRoot/$fname.zip" -Algorithm SHA256).Hash.ToLower())  $fname.zip`n")
    "Archive: $StageRoot/$fname.zip"
}
# -BuildServer: runs build-server.ps1 (same -Source and -BuildType) before packing. Without it the server is still built when a program is missing from
# the -BuildType output folder (<source>/build/bin/Release for Release).
function Invoke-ServerBuildIfNeeded([string]$SrcDir, [string[]]$Programs, [string]$Lib) {
    $out = "$(Get-ForeverServerBuildDir ([IO.Path]::GetFullPath($SrcDir)) $BuildType)/bin/$BuildType"
    # Visual Studio puts programs and libraries into one folder; the Unix build has bin/ and lib/
    $bin = "$out/bin"; $libs = "$out/lib"; $suffix = ''
    if ($win) { $bin = $out; $libs = $out; $suffix = '.exe' }
    $missing = @($Programs | Where-Object { -not (Test-Path "$bin/$_$suffix") }) + @(@($Lib) | Where-Object { -not (Test-Path "$libs/$_") })
    if (-not $BuildServer -and -not $missing) { return }
    if ($BuildServer) { 'Building the server (-BuildServer).' } else { "Building the server (missing: $($missing -join ', '))." }
    $a = @{ BuildType = $BuildType }
    if ($Source) { $a.Source = $Source }
    & "$PSScriptRoot/build-server.ps1" @a
    if (-not $?) { throw 'build-server.ps1 failed.' }
}
# The core checkout gives sql\, the add-ons and the bot bridge; the scripts are this folder's.
# 0.1.17 shipped 245 programs with SQL that stopped at 2026_10_23_03, so an update never got the 2026_10_24 files. Before anything is
# staged: the programs' commit (-BinCommit, or the rev. line in worldserver) must be in this checkout, sql\ and the add-on must be that
# commit's exactly, and every line that commit's branch added to its repack scripts must be in this folder's copy.
function Invoke-SrcGit {
    $eap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $o = & git -C $src @args 2>$null; $script:gitExit = $LASTEXITCODE; $o } finally { $ErrorActionPreference = $eap }
}
function Assert-KitMatchesPrograms([string]$Worldserver, [string]$Commit) {
    if (-not (Test-Path $Worldserver)) { throw "Not found: $Worldserver" }
    $rev = [regex]::Match([Text.Encoding]::GetEncoding(28591).GetString([IO.File]::ReadAllBytes($Worldserver)), 'TrinityCore rev\. ([0-9a-f]{7,40})(\+?) [^()]*\(([^()]*) branch\)')
    $bin = $Commit
    $binFull = Invoke-SrcGit rev-parse --verify --quiet "$bin^{commit}"
    if ($gitExit -ne 0 -or -not $binFull) { throw "The programs' commit $bin is not in $src : fetch it there first (git -C `"$src`" fetch origin <its branch>)" }
    $kitHead = Invoke-SrcGit rev-parse HEAD
    $kitBranch = Invoke-SrcGit rev-parse --abbrev-ref HEAD
    if ($rev.Success) { "Programs:   worldserver built from $binFull ($($rev.Groups[3].Value) branch)" } else { "Programs:   $binFull" }
    "Kit source: $src at $kitHead ($kitBranch)"
    $taken = 'sql', 'src/modules/PlayerbotV2', 'tools/addon-installer'
    $dirty = @(Invoke-SrcGit status --porcelain --untracked-files=all -- @taken)
    # build-server.ps1 applied patches/ to this checkout, so the files they touch are expected to differ
    $patched = @(Select-String -Path "$PSScriptRoot/patches/*.patch" -Pattern '^\+\+\+ b/(\S+)' | ForEach-Object { $_.Matches[0].Groups[1].Value })
    $dirty = @($dirty | Where-Object { $patched -notcontains $_.Substring(3) })
    if ($dirty.Count) { throw ("The kit source has uncommitted or untracked files the package would take; commit or remove them:`n  " + ($dirty -join "`n  ")) }
    # sql\ and the add-on: exactly the programs' commit (D = missing from the kit, A = only in the kit, M = changed)
    $diff = @(Invoke-SrcGit diff --name-status --no-renames $binFull HEAD -- sql src/modules/PlayerbotV2/Addon)
    if ($gitExit -ne 0) { throw 'git diff of sql\ and the add-on failed' }
    if ($diff.Count) {
        throw ("The kit source's sql\ / add-on differ from the programs' commit $binFull (D = missing from the kit, A = only in the kit, M = changed):`n  " + ($diff -join "`n  ") +
            "`nBring them to that commit (git checkout $binFull -- sql src/modules/PlayerbotV2/Addon), commit, and pack again.")
    }
    # the package's scripts are this folder's: what the programs' branch added to the core's repack\ since the two split must be in here
    $base = Invoke-SrcGit merge-base $binFull HEAD
    if ($gitExit -ne 0 -or -not $base) { throw "The kit source and $binFull share no history: the repack scripts cannot be checked" }
    $missing = New-Object System.Collections.Generic.List[string]
    foreach ($row in @(Invoke-SrcGit diff --name-status --no-renames $base $binFull -- repack)) {
        $st, $path = $row -split "`t", 2
        $kitFile = Join-Path $PSScriptRoot ($path -replace '^repack/', '')
        if ($st -eq 'D') { if (Test-Path $kitFile) { Write-Warning "$path was removed on the programs' branch but is still in tools\repack" }; continue }
        if (-not (Test-Path $kitFile)) { $missing.Add("$path (the whole file)"); continue }
        $have = New-Object 'System.Collections.Generic.HashSet[string]'
        foreach ($l in [IO.File]::ReadAllLines($kitFile)) { [void]$have.Add($l.Trim()) }
        foreach ($l in @(Invoke-SrcGit diff --unified=0 --no-renames $base $binFull -- $path)) {
            if ($l.StartsWith('+') -and -not $l.StartsWith('+++')) {
                $t = $l.Substring(1).Trim()
                if ($t -and -not $have.Contains($t)) { $missing.Add("$path : $t"); break }
            }
        }
    }
    if ($missing.Count) { throw ("tools\repack lacks changes from the programs' commit $binFull (since $base):`n  " + ($missing -join "`n  ") + "`nApply them to tools\repack, commit, and pack again.") }
    $script:BinFull = $binFull; $script:KitHead = $kitHead
}

# ---- 1. inputs ---------------------------------------------------------------------------------------------------------------
$repack = $PSScriptRoot
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if ($Version -notmatch '^[0-9]+(\.[0-9]+)*$') { throw '-Version must be the package version, for example -Version 0.1.36.' }
# the client build players should use: the first of client-builds.txt, or -Client
$known = @(Get-Content "$repack/client-builds.txt" | ForEach-Object { $_.Trim() } | Where-Object { $_ -match '^[0-9]+$' })
if (-not $Client) { $Client = $known[0] }
if ($known -notcontains $Client) { throw "client build $Client is not in tools/repack/client-builds.txt. Add it there once the server accepts it (realm build or Realm.AlsoAcceptBuilds) and its game data matches." }
if (-not $Source) { $Source = Find-TrinityCoreSource }
if (-not (Test-Path (Join-Path $Source 'sql'))) { throw "Server source not found at $Source (pass -Source <checkout>, or set TRINITYCORE_DIR)." }
$src = (Resolve-Path $Source).Path
if (-not (Test-Path "$src/src/modules/PlayerbotV2/Addon")) { throw "$src is not the server source checkout (no src/modules/PlayerbotV2/Addon)." }
$exe = ''; if ($win) { $exe = '.exe' }
$serverBins = 'bnetserver', 'worldserver', 'dungeon_reach_check', 'mapextractor', 'mmap_probe', 'mmap_world_dump', 'mmaps_generator', 'road_corpus_dumper',
    'road_diag', 'road_stats', 'road_validator', 'road_visualize', 'vmap4assembler', 'vmap4extractor', 'walk_link_check', 'wmo_road_stats'
$appName = 'WoW Forever Launcher.app'

# ---- 2. the server programs exist (built now when missing) -------------------------------------------------------------------
$lib = 'openssl_ed25519.dll'; if ($IsLinux) { $lib = 'libopenssl_ed25519.so' }; if ($IsMacOS) { $lib = 'libopenssl_ed25519.dylib' }
Invoke-ServerBuildIfNeeded $src $serverBins $lib
$outBin = "$(Get-ForeverServerBuildDir $src $BuildType)/bin/$BuildType"
$binDir = "$outBin/bin"; $libDir = "$outBin/lib"
if ($win) { $binDir = $outBin; $libDir = $outBin }
foreach ($f in $serverBins) { if (-not (Test-Path "$binDir/$f$exe")) { throw "$binDir/$f$exe not built (run build-server.ps1 -BuildType $BuildType)." } }
if (-not (Test-Path "$libDir/$lib")) { throw "$lib not built." }
$want = if ($BinCommit) { $BinCommit } else { 'HEAD' }
$commit = Invoke-SrcGit rev-parse --verify --quiet "$want^{commit}"
if ($gitExit -ne 0 -or -not $commit) { throw "The programs' commit $want is not in $src : fetch it there first." }
Assert-ProgramsFromCommit $binDir $commit
Assert-KitMatchesPrograms "$binDir/worldserver$exe" $commit
# Backwards compatible: every client build the last release accepted is still accepted, and all build lists agree. After the server build,
# because patches/ adds auth rows to the source.
& "$PSScriptRoot/Check-ClientBuilds.ps1" -Source $src
if ($win) {
    # <root> holds mysql-portable\, openssl-portable\ and release\
    $root = if ($Root) { (Resolve-Path $Root).Path } else { Split-Path $src -Parent }
    $outDir = Join-Path $root "release\$Version"
    $name = "WoW-Forever-Bots-$Version"
    $out = if ($StageDir) { Join-Path ([IO.Path]::GetFullPath($StageDir)) $name } else { Join-Path $outDir '_stage' }
    $launcherOut = Join-Path $env:TEMP "wf-launcher-publish-$Version"
} else {
    $build = Get-ForeverBuildDir
    $cache = Get-ForeverCacheDir
    $outDir = if ($StageDir) { [IO.Path]::GetFullPath($StageDir) } else { "$build/dist" }
    $name = "WoW-Forever-Bots-$Version-$platform"
    $out = "$outDir/$name"
    $launcherOut = "$build/launcher"; if ($IsMacOS) { $launcherOut = "$build/launcher-osx-arm64" }
}

# ---- 3. launcher ------------------------------------------------------------------------------------------------------------
# -LauncherExe: one built elsewhere, taken as it is (macOS: the .app); -NoLauncher: the one of the last run
$signLauncher = $false
if ($LauncherExe) { $launcher = $LauncherExe }
else {
    if (-not $NoLauncher) {
        if ($IsMacOS) {
            $env:VERSION = $Version
            try { Invoke-LinuxNative 'build-app.sh' { & bash "$repo/tools/mac/build-app.sh" -o $launcherOut --no-sign } } finally { Remove-Item Env:VERSION -ErrorAction SilentlyContinue }
            $signLauncher = $true
        } else {
            # a fresh folder: publishing again into one that holds the last publish makes MSBuild's incremental clean delete files of it
            Remove-Item -LiteralPath $launcherOut -Recurse -Force -ErrorAction SilentlyContinue
            & dotnet publish (Join-Path $repo 'src/WowForeverLauncher.App') -c Release -r $platform --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $launcherOut
            if ($LASTEXITCODE -ne 0) { throw "dotnet publish of the launcher failed (exit code $LASTEXITCODE)." }
        }
    }
    $launcher = if ($IsMacOS) { "$launcherOut/$appName" } elseif ($IsLinux) { "$launcherOut/WowForeverLauncher" } else { "$launcherOut\WowForeverLauncher.exe" }
}
$launcherCheck = $launcher; if ($IsMacOS) { $launcherCheck = "$launcher/Contents/MacOS/WowForeverLauncher" }
if (-not (Test-Path $launcherCheck)) { throw "Launcher not found: $launcherCheck (run without -NoLauncher)." }

# ---- 4. an empty stage ------------------------------------------------------------------------------------------------------
# a folder that holds an installation is never deleted
foreach ($marker in 'mysql-data', 'secrets', 'certs') {
    if (Test-Path "$out/$marker") { throw "$out holds an installation ($marker/): it was installed in the build output. Move or delete it yourself, or use -StageDir." }
}
Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
foreach ($d in 'server/worldserver.conf.d', 'sql', 'config', 'addons', 'mysql', 'tools', 'repack') { New-Item -ItemType Directory -Force "$out/$d" | Out-Null }

# ---- 5. scripts: the entry points in the main folder, the rest of tools/repack in repack/ -------------------------------------
if ($win) { $entries = 'Install.cmd', 'WoW-Forever-Bots.cmd', 'Play-WoWForever.cmd', 'Bug-Report.cmd', 'Host-For-Others.cmd', 'Check-Config.cmd', 'Uninstall.cmd', 'Update-WoWForever.cmd' }
else {
    $entries = @('Install.sh', 'Play-WoWForever.sh', 'WoW-Forever-Bots.sh', 'Update-WoWForever.sh', 'Uninstall.sh', 'Bug-Report.sh', 'Check-Config.sh', 'Host-For-Others.sh')
    if ($IsMacOS) { $entries += @(Get-ChildItem -LiteralPath $repack -Filter '*.command' -File | Sort-Object Name | ForEach-Object { $_.Name }) }
}
foreach ($e in $entries) { Copy-Item "$repack/$e" "$out/$e" -Force }
$skipDirs = 'linux', 'docker', 'patches', 'launcher', 'feedback-repo', '__pycache__'
# never shipped: the dev side and what becomes a root file
$skip = 'build-package.ps1', 'build-server.ps1', 'Check-ClientBuilds.ps1', 'build-database.ps1', 'linux-common.ps1', 'mac-common.ps1', 'package-data.ps1', 'package-source.ps1', 'clean-release.ps1',
    'SOURCE.txt', 'NOTICE.txt', 'README-TESTER.md', 'README-FRIEND.md', 'UPDATER.md', '*.log', '*.bak*', '*.orig', '*~', '.DS_Store'
# Windows: Update-WoWForever.cmd stays in repack\ too, and FirstStart.cmd only there
if ($win) { $skip += @('*.sh', '*.command', 'trust-certs-windows.ps1') + @($entries | Where-Object { $_ -ne 'Update-WoWForever.cmd' }) }
else { $skip += @('*.cmd', '*.command', 'Launcher.ps1', 'unblock.ps1', 'trust-certs-windows.ps1', 'wow-forever.ico') + $entries }
$repackFull = (Resolve-Path -LiteralPath $repack).Path
foreach ($f in Get-ChildItem -LiteralPath $repackFull -Recurse -File) {
    $rel = $f.FullName.Substring($repackFull.Length + 1) -replace '\\', '/'
    $parts = @($rel -split '/')
    if ($parts.Count -gt 1 -and $skipDirs -contains $parts[0]) { continue }
    if (@($skip | Where-Object { $f.Name -like $_ }).Count) { continue }
    $dest = "$out/repack/$rel"
    New-Item -ItemType Directory -Force (Split-Path $dest -Parent) | Out-Null
    Copy-Item -LiteralPath $f.FullName $dest -Force
}
# the player settings template again under a name updates copy (update.ps1 skips every *.conf; WorldUp.ps1 puts this copy back)
Copy-Item "$repack/templates/zz-9-local.conf" "$out/repack/templates/zz-9-local.template" -Force
if (-not $win) {
    Invoke-LinuxNative 'chmod' { & bash -c 'find "$1" \( -name "*.sh" -o -name "*.command" \) -exec chmod 755 {} +' _ $out }
}

# ---- 6. launcher into the package, docs -------------------------------------------------------------------------------------
if ($win) { Copy-Item $launcher "$out\WoWForeverLauncher.exe" -Force }
elseif ($IsLinux) {
    Copy-Item $launcher "$out/WowForeverLauncher" -Force; & chmod 755 "$out/WowForeverLauncher"
    Copy-Item (Join-Path (Split-Path $launcher -Parent) 'forever-launcher.png') "$out/repack/wow-forever.png" -Force
} else {
    Invoke-LinuxNative 'copying the launcher' { & cp -R $launcher "$out/$appName" }
    if ($signLauncher) { Invoke-LinuxNative 'sign-launcher.sh' { & bash "$repo/tools/mac/sign-launcher.sh" "$out/$appName" } }
}
Copy-Item "$repack/README-TESTER.md" "$out/README.md" -Force
Copy-Item "$repack/NOTICE.txt" "$out/NOTICE.txt" -Force
Copy-Item "$src/COPYING" "$out/COPYING" -Force

# ---- 7. server programs, their libraries, settings ---------------------------------------------------------------------------
# The extractors read the encryption key list from TactKeys.txt beside them when the download from raw.githubusercontent.com fails.
Copy-Item "$repack/TactKeys.txt" "$out/server/TactKeys.txt" -Force
if ($win) {
    foreach ($f in $serverBins) { Copy-Item "$binDir/$f.exe" "$out\server\$f.exe" -Force }
    Copy-Item "$binDir/*.dll" "$out\server\" -Force
    # The settings references (.conf.dist) come from the programs' own commit, not from the build folder. Byte for byte through git, with the
    # checkout's line endings. The Register Panel gets its two references beside worldserver.conf.dist, never in worldserver.conf.d.
    foreach ($d in 'src/server/worldserver/worldserver.conf.dist', 'src/server/bnetserver/bnetserver.conf.dist',
                   'src/modules/RegisterPanel/conf/register_panel.conf.dist', 'src/modules/RegisterPanel/conf/register_panel_discord.conf.dist') {
        $dest = Join-Path "$out\server" (Split-Path $d -Leaf)
        $psi = New-Object Diagnostics.ProcessStartInfo 'git'
        $psi.WorkingDirectory = $src
        $psi.Arguments = "cat-file --filters `"$($script:BinFull):$d`""
        $psi.UseShellExecute = $false; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.CreateNoWindow = $true
        $p = [Diagnostics.Process]::Start($psi)
        $errTask = $p.StandardError.ReadToEndAsync()
        $fs = [IO.File]::Create($dest)
        try { $p.StandardOutput.BaseStream.CopyTo($fs) } finally { $fs.Dispose() }
        $p.WaitForExit()
        if ($p.ExitCode -ne 0 -or (Get-Item $dest).Length -lt 1000) { throw "Could not take $d from the programs' commit $($script:BinFull): $($errTask.Result)" }
    }
} else {
    foreach ($f in $serverBins) { Copy-Item "$outBin/bin/$f" "$out/server/$f" -Force; & chmod 755 "$out/server/$f" }
    Copy-Item "$outBin/lib/$lib" "$out/server/" -Force; & chmod 755 "$out/server/$lib"
    Copy-Item "$outBin/etc/worldserver.conf.dist", "$outBin/etc/bnetserver.conf.dist" "$out/server/" -Force
    foreach ($rp in 'register_panel.conf.dist', 'register_panel_discord.conf.dist') {
        $rpSrc = "$outBin/etc/worldserver.conf.d/$rp"
        if (-not (Test-Path $rpSrc)) { throw "$rp missing from the build (configure with -DBUILD_REGISTER_PANEL=1)" }
        Copy-Item $rpSrc "$out/server/" -Force
    }
}
if ($IsLinux) {
    # patchelf: the project puts the build folder into the programs' RPATH; it is replaced by $ORIGIN so no path of this machine remains
    $patchelf = (Get-Command patchelf -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source)
    if (-not $patchelf) {
        if (-not (Test-Path "$cache/patchelf-venv/bin/patchelf")) {
            New-Item -ItemType Directory -Force $cache | Out-Null
            Invoke-LinuxNative 'python3 -m venv' { & python3 -m venv "$cache/patchelf-venv" }
            Invoke-LinuxNative 'pip install patchelf' { & "$cache/patchelf-venv/bin/pip" install -q patchelf }
        }
        $patchelf = "$cache/patchelf-venv/bin/patchelf"
    }
    # Release programs are stripped; RelWithDebInfo and Debug (-BuildType) keep their symbols, which is what they are built for
    $env:FOREVER_PKG_OUT = $out; $env:FOREVER_PKG_PATCHELF = $patchelf; $env:FOREVER_PKG_STRIP = $(if ($BuildType -eq 'Release') { '1' } else { '0' })
    $libs = @'
OUT="$FOREVER_PKG_OUT"; PATCHELF="$FOREVER_PKG_PATCHELF"
[[ "$FOREVER_PKG_STRIP" == 0 ]] || strip --strip-unneeded "$OUT"/server/* 2>/dev/null || true
for f in "$OUT"/server/*; do
    [[ -f "$f" && ( -x "$f" || "$f" == *libopenssl_ed25519.so ) ]] || continue
    "$PATCHELF" --force-rpath --set-rpath '$ORIGIN' "$f" 2>/dev/null || true
done
# every library the programs need except glibc itself travels with them, so the package does not depend on the distribution's versions
for bin in "$OUT"/server/*; do
    [[ -f "$bin" && -x "$bin" && ! "$bin" == *.so ]] || continue
    ldd "$bin" | awk '/=> \//{print $1, $3}'
done | sort -u | while read -r soname path; do
    case "$soname" in
        libc.so.*|libm.so.*|libpthread.so.*|libdl.so.*|librt.so.*|libresolv.so.*|libutil.so.*|*ld-linux*|libnsl.so.*|libanl.so.*) continue ;;
    esac
    [[ "$path" == "$OUT"/* ]] && continue
    install -m 755 "$(readlink -f "$path")" "$OUT/server/$soname"
done
# libraries of those libraries
for lib in "$OUT"/server/lib*.so*; do
    [[ -f "$lib" ]] || continue
    ldd "$lib" 2>/dev/null | awk '/=> \//{print $1, $3}'
done | sort -u | while read -r soname path; do
    case "$soname" in
        libc.so.*|libm.so.*|libpthread.so.*|libdl.so.*|librt.so.*|libresolv.so.*|libutil.so.*|*ld-linux*|libnsl.so.*|libanl.so.*) continue ;;
    esac
    [[ -e "$OUT/server/$soname" || "$path" == "$OUT"/* ]] || install -m 755 "$(readlink -f "$path")" "$OUT/server/$soname"
done
'@
    Invoke-LinuxNative 'collecting the server libraries' { & bash -c $libs }
}
if ($IsMacOS) {
    $legacy = Find-MacOpenSslLegacy "$outBin/bin/worldserver"
    if (-not $legacy) { throw 'legacy.dylib (the OpenSSL legacy provider of the OpenSSL the servers were built with) not found: brew install openssl@3, and run build-server.ps1 again.' }
    Copy-Item $legacy "$out/server/legacy.dylib" -Force
    Add-MacBundledLibraries "$out/server"
    Set-MacAdHocSignature "$out/server"
    $minMac = Assert-MacSelfContained "$out/server"
    Write-Host "Server libraries bundled; the programs need macOS $minMac or later (the highest minimum of the Homebrew libraries and the build)."
}
# managed settings (replaced by every update)
Copy-Item "$repack/templates/realm.conf" "$out/server/worldserver.conf.d/zz-1-wow-forever-realm.conf" -Force
Copy-Item "$src/src/modules/PlayerbotV2/conf/zz-0-playerbot-defaults.conf" "$out/server/worldserver.conf.d/zz-0-playerbot-defaults.conf" -Force

# ---- 8. sql, add-ons, bot bridge ---------------------------------------------------------------------------------------------
# The server applies database changes from the SQL tree (SourceDirectory), so every update must carry it. Two applied auth files carry
# local notes and are left out; 2026_10_15_00_auth_build_info_70205_70291.sql carries their build_info rows.
$notShipped = '2026_10_07_99_auth_pin_client_70205.sql', '2026_10_09_01_auth_forever_move_to_70291.sql'
$sqlFull = (Resolve-Path "$src/sql").Path
foreach ($f in Get-ChildItem -LiteralPath $sqlFull -Recurse -File) {
    $rel = $f.FullName.Substring($sqlFull.Length + 1) -replace '\\', '/'
    if ($rel -match '(^|/)old/' -or $f.Name -like '*.ps1' -or $f.Name -like '*.cnf' -or $notShipped -contains $f.Name) { continue }
    $dest = "$out/sql/$rel"
    [IO.Directory]::CreateDirectory((Split-Path $dest -Parent)) | Out-Null
    [IO.File]::Copy($f.FullName, $dest, $true)
}
# every add-on of the source; ForeverBots is REQUIRED (whispering bots only works through it)
Copy-Item "$src/src/modules/PlayerbotV2/Addon/*" "$out/addons/" -Recurse -Force
foreach ($a in 'ForeverBots', 'ForeverDots') { if (-not (Test-Path "$out/addons/$a/$a.toc")) { throw "$a addon missing from the package" } }
if ((Select-String -Path "$out/addons/ForeverBots/ForeverBots.toc" -Pattern 'ForeverBotsLang' -Quiet) -and -not (Test-Path "$out/addons/ForeverBotsLang/ForeverBotsLang.toc")) { throw 'ForeverBots names ForeverBotsLang, but the ForeverBotsLang add-on is missing from the package' }
# the bot bridge (Playerbot.Bridge.*, off by default): guides and programs, always the copies of the programs' source
New-Item -ItemType Directory -Force "$out/repack/bot-bridge" | Out-Null
foreach ($f in 'BOT_BRIDGE_PLAYERS.txt|README.txt', 'BOT_BRIDGE.md|BOT_BRIDGE.md', 'tools/bot_bridge_ollama.py|bot_bridge_ollama.py', 'tools/bot_bridge_example.py|bot_bridge_example.py', 'tools/bot_bridge_models.txt|models.txt') {
    $a, $b = $f -split '\|'; Copy-Item "$src/src/modules/PlayerbotV2/$a" "$out/repack/bot-bridge/$b" -Force
}
Copy-Item "$src/src/modules/PlayerbotV2/BOT_COMMANDS.md" "$out/repack/" -Force

# ---- 9. MySQL and the tools the scripts need ---------------------------------------------------------------------------------
if ($win) {
    if (Test-Path "$root\mysql-portable\bin\mysqld.exe") {
        robocopy "$root\mysql-portable" "$out\mysql" /E /XD data mysql-data /XF *.log /NFL /NDL /NJH /NJS | Out-Null
    } else { Write-Warning 'mysql-portable missing: testers would have to supply MySQL' }
    if (Test-Path "$root\openssl-portable") { robocopy "$root\openssl-portable" "$out\tools\openssl" /E /NFL /NDL /NJH /NJS | Out-Null }
    if (Test-Path "$root\BOT_COMMANDS.pdf") { Copy-Item "$root\BOT_COMMANDS.pdf" "$out\BOT_COMMANDS.pdf" }
} else {
    New-Item -ItemType Directory -Force $cache, "$out/tools/pwsh" | Out-Null
    if ($IsLinux) {
        # PowerShell 7.6 LTS runs on .NET 10, which starts on x86-64 CPUs without SSE4.2 (7.7 needs x86-64-v2)
        $pwshVersion = '7.6.10'; $pwshSha256 = 'e261cabc91c78a9afe8d1e5f24731ab0d38204735ab2ec94b0af55102652e10d'
        $mysqlCheck = @{}
    } else {
        $pwshVersion = '7.7.0'; $pwshSha256 = '76449f078f30193fce9cdf6610b77fda14f4224cafcbdf230245ec0dab9ef10d'
        $mysqlCheck = @{ Sha256 = $MysqlSha256 }
    }
    $pwshTarball = "powershell-$pwshVersion-$platform.tar.gz"
    Save-Download -Url $MysqlUrl -Path "$cache/$MysqlTarball" @mysqlCheck
    Save-Download -Url "https://github.com/PowerShell/PowerShell/releases/download/v$pwshVersion/$pwshTarball" -Path "$cache/$pwshTarball" -Sha256 $pwshSha256
    Expand-PortableMysql -Dest "$out/mysql"
    Invoke-LinuxNative 'unpacking PowerShell' { & tar -xzf "$cache/$pwshTarball" -C "$out/tools/pwsh" }
    & chmod 755 "$out/tools/pwsh/pwsh"
}

# ---- 10. database dumps ------------------------------------------------------------------------------------------------------
# world.sql and hotfixes.sql (from a FRESH install) out of a zip: a Windows package (-WorldDumpZip) or a db zip (-DbZip)
if ($win -and -not $WorldDumpZip -and -not $DbZip) {
    $DbZip = (Get-ChildItem "$root\release" -Recurse -Filter 'wow-forever-db-*.zip' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
}
$dumpZip = if ($WorldDumpZip) { $WorldDumpZip } else { $DbZip }
if ($dumpZip) {
    "Adding the database dumps from $dumpZip"
    $z = [IO.Compression.ZipFile]::OpenRead((Convert-Path -LiteralPath $dumpZip))
    try {
        foreach ($f in 'world.sql', 'hotfixes.sql') {
            # sql\<f> (a package; Windows zips store backslashes) or <f> in a db zip
            $e = @($z.Entries | Where-Object { ($_.FullName -split '[\\/]')[-1] -eq $f -and $_.FullName -notmatch '(^|[\\/])(base|custom|updates|create)[\\/]' }) | Select-Object -First 1
            if (-not $e) { throw "$f not found in $dumpZip" }
            [IO.Compression.ZipFileExtensions]::ExtractToFile($e, "$out/sql/$f", $true)
        }
    } finally { $z.Dispose() }
} elseif ($win) {
    Write-Warning 'No database dumps found: the full zip is built without them (first start imports the world database itself, slower).'
} else {
    $psExe = [Diagnostics.Process]::GetCurrentProcess().MainModule.FileName
    Invoke-LinuxNative 'build-database.ps1' { & $psExe -NoProfile -File "$repack/build-database.ps1" -SourceDir $src -Worldserver "$out/server/worldserver" -MysqlDir "$out/mysql" -OutDir "$cache/db" }
    foreach ($f in 'world', 'hotfixes') { Copy-Item "$cache/db/$f.sql" "$out/sql/$f.sql" -Force }
}

# ---- 11. what the package says about itself ----------------------------------------------------------------------------------
$utf8 = New-Object Text.UTF8Encoding $false
# the client build chosen is the first line of client-builds.txt; the other builds stay accepted
$cbLines = @(Get-Content "$repack/client-builds.txt" | ForEach-Object { $_.Trim() })
$cb = @($cbLines | Where-Object { $_.StartsWith('#') }) + @($Client) + @($cbLines | Where-Object { $_ -match '^[0-9]+$' -and $_ -ne $Client })
[IO.File]::WriteAllText("$out/repack/client-builds.txt", (($cb -join "`n") + "`n"), $utf8)
$commit = $script:BinFull; $kitCommit = $script:KitHead
$vj = [ordered]@{ version = $Version; client = $Client; dataVersion = '1'; built = (Get-Date -Format s); commit = $commit; kitCommit = $kitCommit }
[IO.File]::WriteAllText("$out/version.json", (($vj | ConvertTo-Json) + "`n"), $utf8)
if ($win) { Copy-Item "$repack/SOURCE.txt" "$out\SOURCE.txt" -Force }
else {
    New-Item -ItemType Directory -Force "$out/repack/source-patches" | Out-Null
    Copy-Item "$repack/patches/*.patch" "$out/repack/source-patches/" -Force
    $how = 'the change in repack/source-patches/ (the programs do not record the operating system of the build machine). Build it again with tools/repack/build-server.ps1.'
    if ($IsMacOS) {
        $how = @'
the changes in repack/source-patches/ (the programs do not record the operating system of the build machine; on macOS the OpenSSL legacy
provider is loaded from the programs' folder). Build it again with tools/repack/build-server.ps1 on an Apple silicon Mac (Apple clang and Homebrew).

The libraries next to the server programs (server/lib*.dylib) are unmodified Homebrew builds of Boost, OpenSSL, the MySQL client library and what
those load; only their install names were changed to @loader_path and they were signed again (ad hoc).
'@
    }
    $srcTxt = @"
SOURCE CODE (GPL v2)

The server in this package is built from https://github.com/Karrz1/TrinityCore, branch forever-bots, commit $commit
(TrinityCore, the advocaite 'forever' fork and the PlayerbotV2 bot module, all GPL v2), with $how

The world and hotfixes databases (sql/world.sql, sql/hotfixes.sql) are built from the "Forever database" release of that project
(TrinityCore TDB plus the project's SQL files) and every file in sql/updates and sql/custom of that commit: tools/repack/build-database.ps1.

The MySQL server in mysql/ is the unmodified MySQL Community Server $MysqlVersion (GPL v2, see mysql/LICENSE and mysql/README).
The launcher is a rewrite in .NET 10 (Avalonia 12) of the original WinForms launcher (src/WowForeverLauncher.App).

No Blizzard client files are included. This is an unofficial fan project and is not endorsed by Blizzard.
"@
    [IO.File]::WriteAllText("$out/SOURCE.txt", ($srcTxt -replace "`r`n", "`n") + "`n")
}

# ---- 12. checks ----------------------------------------------------------------------------------------------------------------
# local backups and editor leftovers never ship
Get-ChildItem $out -Recurse -File -Force | Where-Object { $_.Name -like '*.bak*' -or $_.Name -like '*.orig' -or $_.Name -like '*~' } | Remove-Item -Force
if ($win) {
# The programs carry the build banner (the branch name) as ASCII and as UTF-16. It is replaced by text of the same length, so offsets stay valid.
# The words are written with a bracket so this script does not hold them itself.
$lat = [Text.Encoding]::GetEncoding(28591)
# The words the package must not carry are kept outside the repo, in private\leak-patterns.txt next to repack-tools\ (git-ignored;
# only the release machine has it). Lines: 1 banner regex (ASCII), 2 its replacement of the same length, 3 banner regex (UTF-16), 4 final check
# regex, 5 regex for local notes in our own SQL (sql\custom). A line that matches nothing: (?!)
$leakFile = Join-Path (Split-Path $PSScriptRoot -Parent) 'private\leak-patterns.txt'
if (-not (Test-Path $leakFile)) { throw "Missing $leakFile. The package is not built without its final check." }
$leak = @(Get-Content $leakFile)
$reA = $leak[0]; $toA = $leak[1]
$reW = $leak[2]; $toW = (($toA.ToCharArray()) | ForEach-Object { [string]$_ + [char]0 }) -join ''
foreach ($f in Get-ChildItem $out -Recurse -File -Include *.exe, *.dll | Where-Object { $_.FullName -notmatch '\\(mysql|tools)\\' }) {
    $txt = $lat.GetString([IO.File]::ReadAllBytes($f.FullName))
    $new = [regex]::Replace([regex]::Replace($txt, $reA, $toA), $reW, $toW)
    if ($new -ne $txt) { [IO.File]::WriteAllBytes($f.FullName, $lat.GetBytes($new)); "Rewrote build banner in $($f.FullName.Substring($out.Length + 1))" }
}
# Final check: nothing packed may carry the words (or the dev's user folder / full name), ASCII or UTF-16, except known game data (NPC names in the world data, a word list in MySQL).
$allowed = @('sql\world.sql', 'sql\hotfixes.sql', 'sql\custom\world\2026_09_27_00_world_forever_baseline_01.sql', 'mysql\share\dictionary.txt')
# Three custom SQL files that already shipped carry an old local note. Changing them would make the DB updater run them and every later
# custom file again on players' realms, so they are skipped here only while their content is exactly what shipped (LF or CRLF copy).
$allowedHash = @{
    'sql\custom\auth\2026_10_07_99_auth_pin_client_70205.sql'                   = @('d76c1698cc733ab3492b322b0d2c917ab24aff40033c5d5a7ace50ec421b7716', 'c1816589650d69e8c83ddcc6074d235ad4601cd59c52e0baf71693159aaa8ae6')
    'sql\custom\auth\2026_10_09_01_auth_forever_move_to_70291.sql'              = @('98c0e312acb44c9655042eea7d264fdec8e06df60873e6fbdf70a07253dcb128', '6a3c89612d94fb13072e6f9d27346446ff8be182f1d566782e2a32fd9d398c8e')
    'sql\custom\world\2026_11_11_70_world_forever_tameable_beasts_live_70888.sql' = @('d6064e5094a4f8fa3b1df7dc69f2e50f3fa435e57a4c45cfec0b7ab3a3371992', 'c22df38a26ce0fdc63e3dc8bb5a918b2f83b29d57283b35a2cc26917081afab0')
}
if ($leak.Count -lt 5) { throw "$leakFile needs 5 lines (see the comment above)." }
$reAny = $leak[3]; $reSqlNote = $leak[4]
$hits = New-Object System.Collections.Generic.List[string]
foreach ($f in Get-ChildItem $out -Recurse -File) {
    $rel = $f.FullName.Substring($out.Length + 1)
    if ($allowed -contains $rel -or $f.Length -gt 1GB) { continue }
    if ($allowedHash.ContainsKey($rel) -and ($allowedHash[$rel] -contains (Get-FileHash $f.FullName -Algorithm SHA256).Hash.ToLower())) { continue }
    if ($lat.GetString([IO.File]::ReadAllBytes($f.FullName)) -match $reAny) { $hits.Add($rel) }
    elseif ($rel -like 'sql\custom\*' -and $lat.GetString([IO.File]::ReadAllBytes($f.FullName)) -match $reSqlNote) { $hits.Add($rel) }   # local notes in our own SQL
}
if ($hits.Count) { throw ("Packed files still carry the build-tool words:`n  " + ($hits -join "`n  ")) }
}
if ($IsMacOS) {
    Assert-MacArm64Code $out @('sql')
    Invoke-LinuxNative 'codesign (launcher)' { & codesign --verify --deep --strict "$out/$appName" }
}
Assert-NoRuntimeFiles $out
# A package that lacks one of these is not made: without -PrepareOnly the launcher's start skips every check of Start-WoWForever.ps1.
foreach ($need in @(
        @('repack/Start-WoWForever.ps1', '(?m)^param\(\[switch\]\$PrepareOnly\)', 'the -PrepareOnly switch the launcher starts it with'),
        @('repack/Update-Window.ps1', '(?i)\[switch\]\$Auto\b', 'the -Auto switch the launcher starts it with'),
        @('server/worldserver.conf.d/zz-1-wow-forever-realm.conf', '(?m)^\s*Network\.EnterEncryptedModeDelay\s*=\s*[1-9]', 'Network.EnterEncryptedModeDelay (WOW51900319 after login)'))) {
    if ("$(Get-Content -LiteralPath "$out/$($need[0])" -Raw -ErrorAction SilentlyContinue)" -notmatch $need[1]) { throw "$($need[0]) lacks $($need[2])." }
}
$required = @("server/worldserver$exe", "server/bnetserver$exe", 'server/worldserver.conf.d/zz-0-playerbot-defaults.conf', 'repack/templates/zz-9-local.template',
    'repack/conf-update-0145.ps1', 'addons/ForeverBots/ForeverBots.toc', 'addons/ForeverDots/ForeverDots.toc', 'repack/bot-bridge/models.txt') + @($entries)
if ($win) { $required += 'server/legacy.dll' }
foreach ($need in $required) { if (-not (Test-Path "$out/$need")) { throw "Package file missing: $need" } }
if (-not $win) {
    # no trace of the build machine: user name, host name, home folder and folders of this build must not occur in any file
    # (the SQL dumps hold game data in which a first name can appear, so the user name is not looked for in *.sql or MySQL's word list)
    $script:traces = 0
    function Test-Trace([string]$Label, [string]$Pattern, [string[]]$Opts) {
        if (-not $Pattern -or $Pattern.Length -lt 4) { return }
        $hits = @(& grep -rlaF @Opts -e $Pattern $out 2>$null)
        if ($hits.Count) { [Console]::Error.WriteLine("TRACE ($Label`: $Pattern) in:`n" + ($hits -join "`n")); $script:traces = 1 }
    }
    Test-Trace 'home folder' $env:HOME @()
    Test-Trace 'launcher folder' $repo @()
    Test-Trace 'server source folder' $src @()
    $hosts = @((& hostname 2>$null))
    if ($IsMacOS) { $hosts += @((& hostname -s 2>$null), (& scutil --get ComputerName 2>$null), (& scutil --get LocalHostName 2>$null)) }
    foreach ($h in $hosts) { Test-Trace 'host name' $h @('-i') }
    if ($env:USER -and $env:USER -ne 'root') { Test-Trace 'user name' $env:USER @('-i', '--exclude=*.sql', '--exclude=dictionary.txt') }
    if ($script:traces) { throw 'The package carries traces of this machine (see above).' }
}
if ($IsLinux) {
    $env:FOREVER_PKG_OUT = $out
    $missing = @(& bash -c 'ldd "$FOREVER_PKG_OUT/server/worldserver" "$FOREVER_PKG_OUT/server/bnetserver" 2>/dev/null | grep "not found"')
    if ($missing.Count) { throw ("Shared libraries missing: " + ($missing -join '; ')) }
    # in the container (-Docker) no file may need a newer glibc than the oldest system the package is meant for
    if ($env:FOREVER_MAX_GLIBC) { Invoke-LinuxNative 'glibc check' { & bash "$repack/docker/check-glibc.sh" $out $env:FOREVER_MAX_GLIBC } }
}

# ---- 13. manifest ------------------------------------------------------------------------------------------------------------
# Every file with its size (size, tab, path; no BOM): before the install the launcher compares the folder with this list and asks the
# player to unpack the whole zip again when something is missing or cut short. Written last, after every change to the staged files.
$outFull = (Resolve-Path -LiteralPath $out).Path.TrimEnd('\', '/')
$rels = [string[]]@(Get-ChildItem -LiteralPath $outFull -Recurse -File -Force | ForEach-Object { $_.FullName.Substring($outFull.Length + 1) } |
    Where-Object { ($_ -replace '\\', '/') -ne 'repack/package-files.txt' })
[Array]::Sort($rels, [StringComparer]::Ordinal)
$rows = @($rels | ForEach-Object { "$((New-Object IO.FileInfo (Join-Path $outFull $_)).Length)`t$_" })
[IO.File]::WriteAllText("$out/repack/package-files.txt", (($rows -join "`n") + "`n"), $utf8)

# ---- 14. archives ------------------------------------------------------------------------------------------------------------
if ($NoArchive) { "Package: $out"; return }
if (-not $win) {
    if (-not (Get-Command zip -ErrorAction SilentlyContinue)) { throw 'zip (Info-ZIP) is needed for the archive.' }
    # times are the commit time (UTC) and -X leaves out owner and group: the archive does not name the account or the day it was made.
    # -y keeps symbolic links (mysql/lib); the names are sorted bytewise.
    $epoch = ((& git -C $src log -1 --format=%ct) | Select-Object -First 1).Trim()
    $env:FOREVER_PKG_OUT = $out; $env:FOREVER_PKG_STAGE = $outDir; $env:FOREVER_PKG_NAME = $name
    $env:FOREVER_PKG_STAMP = [DateTimeOffset]::FromUnixTimeSeconds([long]$epoch).UtcDateTime.ToString('yyyyMMddHHmm.ss')   # touch -t wants this form
    Invoke-LinuxNative 'setting file times' { & bash -c 'find "$FOREVER_PKG_OUT" -exec env TZ=UTC touch -h -t "$FOREVER_PKG_STAMP" {} +' }
    Remove-Item "$outDir/$name.zip" -Force -ErrorAction SilentlyContinue
    Invoke-LinuxNative 'zip' { & bash -c 'cd "$FOREVER_PKG_STAGE" && find "$FOREVER_PKG_NAME" | LC_ALL=C sort | TZ=UTC zip -q -X -y -6 "$FOREVER_PKG_NAME.zip" -@' }
    "Archive: $outDir/$name.zip"
    # <zip>.sha256 in `sha256sum -c` format (hash, two spaces, file name; LF, no BOM), next to the zip
    [IO.File]::WriteAllText("$outDir/$name.zip.sha256", "$((Get-FileHash "$outDir/$name.zip" -Algorithm SHA256).Hash.ToLower())  $name.zip`n")
    $friendLauncher = 'WowForeverLauncher'; if ($IsMacOS) { $friendLauncher = $appName }
    Write-FriendZipUnix -Out $out -StageRoot $outDir -Name $name -Launcher @($friendLauncher) -Repack $repack
    "Package: $out"
    return
}
New-Item -ItemType Directory -Force $outDir | Out-Null
# ZipFile (not Compress-Archive: that one fails on archives over 2 GB in Windows PowerShell 5.1)
function New-Zip($dir, $zip) {
    Remove-Item $zip -ErrorAction SilentlyContinue
    [IO.Compression.ZipFile]::CreateFromDirectory($dir, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
    if ((Get-Item $zip).Length -gt 1.95GB) { Write-Warning "$zip is over 2 GB: GitHub will not take it as a release file." }
}
# debug symbols stay with the dev (crash dumps), never in the tester zip
New-Item -ItemType Directory -Force "$outDir\symbols" | Out-Null
Get-ChildItem $binDir -Filter *.pdb | Copy-Item -Destination "$outDir\symbols" -Force
New-Zip $out "$outDir\WoW-Forever-Bots-$Version.zip"
# the friend download: the launcher and the add-ons only, for players who only join a friend's server. friend-mode.txt next to the
# launcher turns its friend mode on. Made from the checked stage, so the launcher in it is the same file as in the full zip.
$friendTmp = Join-Path $outDir '_friend'; Remove-Item $friendTmp -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $friendTmp | Out-Null
Copy-Item "$out\WoWForeverLauncher.exe" "$friendTmp\WoWForeverLauncher.exe" -Force
Copy-Item "$out\addons" "$friendTmp\addons" -Recurse -Force
foreach ($f in 'NOTICE.txt', 'SOURCE.txt', 'COPYING') { if (Test-Path "$out\$f") { Copy-Item "$out\$f" "$friendTmp\$f" -Force } }
Copy-Item "$repack\README-FRIEND.md" "$friendTmp\README.md" -Force
Set-Content "$friendTmp\friend-mode.txt" 'This launcher only joins friends'' servers. Delete this file to see the server controls again.' -Encoding ASCII
New-Zip $friendTmp "$outDir\WoW-Forever-Friend-$Version.zip"
Remove-Item $friendTmp -Recurse -Force
# the add-ons alone, for players who only need the client part, with the core's double-click installer
$addonTmp = Join-Path $outDir '_addon'; Remove-Item $addonTmp -Recurse -Force -ErrorAction SilentlyContinue
Copy-Item "$out\addons" $addonTmp -Recurse -Force
Copy-Item "$src\tools\addon-installer\*" $addonTmp -Force
New-Zip $addonTmp "$outDir\ForeverBots-addon-$Version.zip"
Remove-Item $addonTmp -Recurse -Force
# the update zip: no MySQL, no dumps (players already have them), no installer
foreach ($x in "$out\mysql", "$out\sql\world.sql", "$out\sql\hotfixes.sql", "$out\Install.cmd") { Remove-Item $x -Recurse -Force -ErrorAction SilentlyContinue }
# The launcher goes in as repack\WoWForeverLauncher.exe.new: the Update button runs while the launcher is open, and Windows does not let the
# updater overwrite a running exe. make-shortcuts.ps1, which every updater runs after copying, puts it in place with update-launcher.ps1.
Move-Item "$out\WoWForeverLauncher.exe" "$out\repack\WoWForeverLauncher.exe.new" -Force
New-Zip $out "$outDir\wow-forever-update-$Version.zip"
Copy-Item "$out\repack\client-builds.txt" "$outDir\client-builds.txt" -Force
Get-ChildItem $outDir -File | Where-Object { $_.Name -like 'WoW-Forever-Bots-*.zip' -or $_.Name -like 'WoW-Forever-Friend-*.zip' -or $_.Name -like 'wow-forever-update-*.zip' -or $_.Name -like 'ForeverBots-addon-*.zip' } | ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower())  $($_.Name)" } | Set-Content "$outDir\SHA256SUMS.txt"
Remove-Item $out -Recurse -Force
"Built $outDir. Now package-source.ps1, then test Install.cmd in a clean Windows user or VM before publishing."
