# One-click updater for the repack. Checks the latest GitHub Release, downloads and verifies it, stops the server cleanly,
# backs up the databases and the old program files, swaps in the new files and add-on, and starts the server again so the
# database updates apply. Your characters, accounts, bots (databases), certificates, secrets and your own settings are kept.
#   .\update.ps1                 -> check, update, restart
#   .\update.ps1 -CheckOnly      -> only say whether a newer version exists
#   .\update.ps1 -NoStart        -> update but do not start the server afterwards
#   .\update.ps1 -Quiet          -> check only, no text; exit code 0 = up to date, 10 = update available, 1 = could not check
#   .\update.ps1 -FromZip <file> -> update from an update package you already have (the release's .zip, on Linux also .tar.zst): no download, no checksum;
#                                   a package older than the installed version is refused
# Windows PowerShell 5.1, no administrator rights needed.
# Linux (PowerShell 7): the release must carry WoW-Forever-Bots-*-linux-x64.zip (unpacked with unzip; an older release's .tar.zst works too, with tar --zstd)
# besides SHA256SUMS.txt; a newer release without one is reported and nothing is changed (exit code 0; -Quiet gives 10 only when a Linux file is newer).
# macOS (PowerShell 7): the same with WoW-Forever-Bots-*-osx-arm64.zip.
[CmdletBinding()]
param(
    [switch]$CheckOnly,
    [switch]$Quiet,
    [switch]$NoStart,
    [switch]$AcceptDbReset,      # only when the release notes say [DB-RESET] and you accept losing characters
    [string]$Repo,               # default: repack\release-source.txt
    [string]$ApiUrl,             # tests only: replaces https://api.github.com/repos/<repo>/releases/latest (Linux, macOS: .../releases?per_page=30)
    [string]$Root,               # tests only: default is the folder above repack\
    [switch]$SkipDatabase,       # tests only: skip the MySQL dump (never use on a real install)
    [switch]$NoAddon,            # do not copy the add-ons into the game folder (also: a file config\no-addon.txt, for test installs)
    [string]$FromZip             # an update package on this PC, used instead of the release download (the launcher's "From a zip" choice)
)
$ErrorActionPreference = 'Stop'
# Write-Warning itself can stop a script: run hidden by the launcher, Windows PowerShell 5.1 sometimes cannot read the console it
# writes the warning to ("invalid handle" 0x6, GetConsoleScreenBufferInfo) and the warning becomes the error that ends the update
# (a player, 0.1.43 update, 16 Dec 2026). A warning must never stop anything: when the console fails, it goes out as plain text.
function Write-Warning { param([Parameter(Position = 0, ValueFromPipeline = $true)][string]$Message) process { try { Microsoft.PowerShell.Utility\Write-Warning $Message } catch { "WARNING: $Message" } } }
$ProgressPreference = 'SilentlyContinue'   # the progress bar makes downloads in Windows PowerShell 5.1 very slow
try { [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12 } catch { }
if (-not $Root) { $Root = Split-Path $PSScriptRoot -Parent }
$onWindows = ($env:OS -eq 'Windows_NT')
$exe = if ($onWindows) { '.exe' } else { '' }
. "$PSScriptRoot/platform.ps1"

function Say($m) { if (-not $Quiet) { Write-Host $m } }
function Join($a, $b) { Join-Path $a $b }

function ConvertTo-Ver($s) {
    if ($s -match '(\d+(?:\.\d+){1,3})') { try { return [version]$Matches[1] } catch { } }
    return $null
}

# Linux, macOS: the package name part of this platform; its release zip is WoW-Forever-Bots-<version>-<tag>.zip (older releases: .tar.zst)
$platTag = if ($IsMacOS) { 'osx-arm64' } else { 'linux-x64' }
function Get-PlatformAsset($release) {
    @($release.assets | Where-Object { $_.name -like "WoW-Forever-Bots-*-$platTag.zip" } | Select-Object -First 1) +
        @($release.assets | Where-Object { $_.name -like "WoW-Forever-Bots-*-$platTag.tar.zst" } | Select-Object -First 1) | Where-Object { $_ } | Select-Object -First 1
}

# The release to install. Windows: the latest release (every release has a Windows package). Linux, macOS: the newest release, by version,
# that carries this platform's package: a Windows-only hotfix (0.1.43.1, 0.1.43.2) has none, and taking only "latest" left these players
# on "nothing to install" until the next full release (a player 12-17). Drafts and pre-releases never count.
function Get-Latest {
    $url = $ApiUrl
    if (-not $url) {
        $r = $Repo
        if (-not $r) { $r = (Get-Content (Join $PSScriptRoot 'release-source.txt') -TotalCount 1).Trim() }
        $url = if ($IsUnixLike) { "https://api.github.com/repos/$r/releases?per_page=30" } else { "https://api.github.com/repos/$r/releases/latest" }
    }
    $answer = $null
    for ($i = 1; $i -le 3; $i++) {
        try { $answer = Invoke-RestMethod $url -Headers @{ 'User-Agent' = 'wow-forever-updater'; 'Accept' = 'application/vnd.github+json' } -UseBasicParsing; break }
        catch {
            if ($i -eq 3) { throw "Could not reach the release page ($url): $($_.Exception.Message)" }
            Start-Sleep (3 * $i)
        }
    }
    $list = @($answer | Where-Object { $_ -and -not $_.draft -and -not $_.prerelease })
    if (-not $IsUnixLike -or $list.Count -le 1) { return $list | Select-Object -First 1 }
    $withPackage = @($list | Where-Object { Get-PlatformAsset $_ } |
        Sort-Object @{ Expression = { $v = ConvertTo-Ver ([string]$_.tag_name); if ($v) { $v } else { [version]'0.0' } }; Descending = $true })
    # none of them has this platform's package: the newest release, so the message below says it has no package yet
    if ($withPackage.Count -gt 0) { return $withPackage[0] } else { return $list[0] }
}

# --- version check ------------------------------------------------------------------------------------------------
$verFile = Join $Root 'version.json'
if (-not (Test-Path $verFile)) { throw "version.json not found in $Root (is this the repack folder?)" }
$localInfo = Get-Content $verFile -Raw | ConvertFrom-Json
$local = [string]$localInfo.version
if ($FromZip) {
    # a package the player chose: no release lookup, no download and no checksum (the file is theirs). Its own version.json says what it is,
    # read after it is unpacked; nothing is stopped or changed before that.
    if (-not (Test-Path -LiteralPath $FromZip -PathType Leaf)) { throw "The file was not found: $FromZip" }
    $zipItem = Get-Item -LiteralPath $FromZip
    if ($zipItem.Name -notlike '*.zip' -and -not ($IsUnixLike -and $zipItem.Name -like '*.tar.zst')) { throw "Choose the package's .zip file (not $($zipItem.Name))." }
    $rel = $null; $sums = $null; $remote = $null
    $core = [pscustomobject]@{ name = $zipItem.Name; size = $zipItem.Length }
    Say "Installed: $local   Package file: $($zipItem.Name)"
} else {
    try { $rel = Get-Latest } catch {
        if ($Quiet) { exit 1 }
        throw
    }
    $remote = ([string]$rel.tag_name).TrimStart('v', 'V')
    $lv = ConvertTo-Ver $local; $rv = ConvertTo-Ver $remote
    if ($lv -and $rv) { $newer = ($rv -gt $lv) } else { $newer = ($remote -ne $local) }
    # Linux, macOS: the release's own package (WoW-Forever-Bots-<version>-linux-x64.zip, or .tar.zst of older releases; macOS: -osx-arm64.zip); a release without one has nothing to install here
    $platName = if ($IsMacOS) { 'macOS' } else { 'Linux' }
    $unixAsset = if ($IsUnixLike) { Get-PlatformAsset $rel } else { $null }
    Say "Installed: $local   Latest: $remote"
    if ($Quiet) { try { Set-Content (Join $PSScriptRoot 'latest-version.txt') $(if ($IsUnixLike -and $newer -and -not $unixAsset) { $local } else { $remote }) -Encoding ascii } catch { } }   # read by the launcher window for its update notice (Linux, macOS: only a version that can be installed here is announced)
    if (-not $newer) { Say 'You are up to date.'; if ($Quiet) { exit 0 } else { return } }
    if ($IsUnixLike -and -not $unixAsset) { Say "Version $remote is released, but it has no $platName package yet (a file named WoW-Forever-Bots-*-$platTag.zip), so there is nothing to install on this PC. Nothing was changed."; if ($Quiet) { exit 0 } else { return } }
    if ($Quiet) { exit 10 }
    Say "`nWhat is new:`n$($rel.body)`n"
    if ($CheckOnly) { Say "An update is available. Run $(if ($IsUnixLike) { 'repack/update.ps1' } else { 'repack\update.ps1' }) (or Update-WoWForever$CmdSuffix) to install it."; return }
    if (([string]$rel.body) -match '\[DB-RESET\]' -and -not $AcceptDbReset) {
        throw 'This update resets the database (characters and bots are lost). Your data is not touched. If you accept that, run again with -AcceptDbReset. A backup is made first.'
    }

    # the small update zip first; the full one-zip package and the old core zip work too
    $core = $unixAsset
    foreach ($pat in $(if ($IsUnixLike) { @() } else { @('wow-forever-update-*.zip', 'WoW-Forever-Bots-*.zip', 'wow-forever-core-*.zip') })) {
        $core = @($rel.assets | Where-Object { $_.name -like $pat })[0]
        if ($core) { break }
    }
    $sums = @($rel.assets | Where-Object { $_.name -eq 'SHA256SUMS.txt' })[0]
}
if (-not $core -or (-not $FromZip -and -not $sums)) { throw 'The release has no update zip or no SHA256SUMS.txt, nothing was changed.' }
if ($IsUnixLike -and $core.name -like '*.zip' -and -not (Get-Command unzip -ErrorAction SilentlyContinue)) { throw 'unzip is needed to unpack the update. Install it (package "unzip") and try again.' }
if ($IsUnixLike -and $core.name -like '*.tar.zst' -and -not (Get-Command zstd -ErrorAction SilentlyContinue)) { throw 'zstd is needed to unpack the update. Install it (package "zstd") and try again.' }

# --- single instance + log ----------------------------------------------------------------------------------------
$tmp = Join $Root 'update-tmp'
$dl = Join $Root 'update-download'   # keeps a broken-off download for the next run (Get-Download)
$lock = Join $Root 'update.lock'
if (Test-Path $lock) {
    $age = (Get-Date) - (Get-Item $lock).LastWriteTime
    if ($age.TotalHours -lt 6) { throw "Another update seems to be running ($lock). If not, delete that file and try again." }
}
Set-Content $lock (Get-Date -Format s)
try { Start-Transcript -Path (Join $PSScriptRoot 'update.log') -Force | Out-Null } catch { }

function Stop-Servers {
    New-Item -ItemType File -Force (Join $PSScriptRoot 'stop.flag') | Out-Null   # ends a running auto-restart so it does not start the server again mid-update
    foreach ($name in 'worldserver', 'bnetserver') {
        $p = Get-ServerProcess $name
        if (-not $p) { continue }
        Say "Stopping $name (saves characters; can take a minute)..."
        # worldserver: the "server exit" console command, which saves every character. Closing its window let Windows end it
        # before anything was saved (see Stop-WorldserverSaved in console-send.ps1).
        $sent = $false
        if ($name -eq 'worldserver') {
            try { . (Join $PSScriptRoot 'console-send.ps1'); Send-WorldserverCommand 'server exit'; $sent = $true }
            catch { Say "Could not reach the worldserver console ($($_.Exception.Message)); $(if ($IsUnixLike) { 'sending it a stop signal' } else { 'closing its window' }) instead." }
        }
        if (-not $sent) { if ($IsUnixLike) { foreach ($q in @($p)) { & kill -TERM $q.Id } } else { $null = $p | ForEach-Object { $_.CloseMainWindow() } } }
        # never kill it: a hard kill can lose the last minutes of characters. Give it 10 minutes, then give up and change nothing.
        $deadline = (Get-Date).AddMinutes(10)
        while ((Get-ServerProcess $name) -and (Get-Date) -lt $deadline) { Start-Sleep 2 }
        if (Get-ServerProcess $name) { throw "$name did not stop. $(if ($IsUnixLike) { 'Stop it' } else { 'Close its window' }) yourself, wait until it is gone, then run the update again. Nothing was changed." }
    }
}

# Copies a folder tree; skips files matching $skipFiles (wildcards) and any folder whose name is in $skipDirs.
function Copy-Tree($src, $dst, $skipFiles, $skipDirs) {
    $src = (Resolve-Path $src).Path.TrimEnd('\', '/')
    New-Item -ItemType Directory -Force $dst | Out-Null
    if ($IsUnixLike) {   # tar keeps symbolic links, permissions and times and replaces a running program by a new file; --exclude matches at any depth
        $ex = @(@($skipFiles) + @($skipDirs) | ForEach-Object { "--exclude=$_" })
        # bsdtar (macOS) prints the -v list on stderr, GNU tar on stdout: the list is what is counted
        $tarOut = if ($IsMacOS) { ' 2>&1' } else { '' }
        $out = @(& /bin/bash -c ('set -o pipefail; src=$1; dst=$2; shift 2; tar -C "$src" -cf - "$@" . | tar -C "$dst" --no-same-owner -xvf -' + $tarOut) bash $src $dst @ex)
        if ($LASTEXITCODE) { throw "Copying $src to $dst failed." }
        return @($out | Where-Object { $_ -and -not "$_".EndsWith('/') }).Count
    }
    $n = 0
    foreach ($f in Get-ChildItem $src -Recurse -File -Force) {
        $rel = $f.FullName.Substring($src.Length).TrimStart('\', '/')
        $parts = $rel -split '[\\/]'
        if ($parts.Count -gt 1 -and (@($parts[0..($parts.Count - 2)] | Where-Object { $skipDirs -contains $_ }).Count)) { continue }
        $skip = $false
        foreach ($w in $skipFiles) { if ($f.Name -like $w) { $skip = $true; break } }
        if ($skip) { continue }
        $target = Join $dst $rel
        New-Item -ItemType Directory -Force (Split-Path $target -Parent) | Out-Null
        # A program that is open (the launcher window that started this update) cannot be overwritten, but it can be renamed.
        # The first try must not throw: the transcript (update.log) records every thrown error, even one caught here, and a
        # "used by another process" line before the success line reads as a failed update.
        $cpErr = $null
        Copy-Item $f.FullName $target -Force -ErrorAction SilentlyContinue -ErrorVariable cpErr
        if ($cpErr) {
            if (-not (Test-Path $target)) { throw $cpErr[0] }
            Remove-Item "$target.old" -Force -ErrorAction SilentlyContinue
            $aside = if (Test-Path "$target.old") { "$target.old-$(Get-Date -Format yyyyMMddHHmmss)" } else { "$target.old" }   # an older one still open
            Move-Item $target $aside -Force
            Copy-Item $f.FullName $target -Force
        }
        $n++
    }
    return $n
}

# Downloads $url to $dest through $dest.part. GitHub's file servers drop long downloads when they are busy (players 11-08:
# "(504) Gateway Timeout" from DownloadFile), so a drop is tried again a few times, and every try, also the next press of
# Update, carries on from the bytes already in the .part instead of starting over. The server's ETag is kept next to it and
# sent as If-Range, so a file that changed on the server is fetched from the start. The checksum check after it catches the rest.
function Get-Download($url, $dest, [long]$size) {
    $part = "$dest.part"; $tagFile = "$dest.etag"
    $waits = 3, 8, 15, 30, 60
    for ($try = 1; ; $try++) {
        try {
            $have = 0L
            if (Test-Path $part) { $have = (Get-Item $part).Length }
            $tag = ''
            if ($have -gt 0 -and (Test-Path $tagFile)) { $tag = ([string](Get-Content $tagFile -Raw)).Trim() }
            if ($have -gt 0 -and (-not $tag -or ($size -gt 0 -and $have -gt $size))) { Remove-Item $part -Force; $have = 0L }
            if ($size -gt 0 -and $have -eq $size) { Move-Item $part $dest -Force; Remove-Item $tagFile -Force -ErrorAction SilentlyContinue; return }
            $rq = [Net.HttpWebRequest]::Create($url)
            $rq.UserAgent = 'wow-forever-updater'; $rq.Timeout = 30000; $rq.ReadWriteTimeout = 120000
            if ($have -gt 0) { $rq.AddRange($have); $rq.Headers['If-Range'] = $tag; Say ("Carrying on from {0} MB..." -f [math]::Round($have / 1MB)) }
            try { $rsp = $rq.GetResponse() }
            catch {
                $wex = $_.Exception; if ($wex.InnerException) { $wex = $wex.InnerException }   # PowerShell wraps the WebException
                $er = if ($wex -is [Net.WebException]) { $wex.Response } else { $null }
                if ($er -and [int]$er.StatusCode -eq 416) { $er.Close(); Remove-Item $part -Force -ErrorAction SilentlyContinue }
                throw
            }
            try {
                $resumed = $have -gt 0 -and $rsp.StatusCode -eq [Net.HttpStatusCode]::PartialContent
                if (-not $resumed) { $have = 0L }
                Set-Content $tagFile ([string]$rsp.Headers['ETag']) -Encoding ascii
                $mode = if ($resumed) { [IO.FileMode]::Append } else { [IO.FileMode]::Create }
                $in = $rsp.GetResponseStream()
                $out = New-Object IO.FileStream($part, $mode, [IO.FileAccess]::Write)
                try {
                    $buf = New-Object byte[] 262144
                    # progress every 3 seconds: the share done (the bytes already in the .part count), the speed of this run, the time left
                    $got = $have; $clock = [Diagnostics.Stopwatch]::StartNew(); $shown = 0.0
                    while (($n = $in.Read($buf, 0, $buf.Length)) -gt 0) {
                        $out.Write($buf, 0, $n); $got += $n
                        $secs = $clock.Elapsed.TotalSeconds
                        if ($secs - $shown -ge 3) {
                            $shown = $secs
                            $rate = ($got - $have) / [math]::Max($secs, 0.001)
                            if ($size -gt 0 -and $rate -gt 0) {
                                $left = [TimeSpan]::FromSeconds([math]::Ceiling([math]::Max(0, $size - $got) / $rate))
                                Say ("  {0}% - {1} of {2} MB - {3:N1} MB/s - about {4} left" -f [math]::Min(99, [math]::Floor(100.0 * $got / $size)),
                                    [math]::Round($got / 1MB), [math]::Round($size / 1MB), ($rate / 1MB), $left.ToString('hh\:mm\:ss'))
                            } elseif ($rate -gt 0) {
                                Say ("  {0} MB - {1:N1} MB/s" -f [math]::Round($got / 1MB), ($rate / 1MB))
                            }
                        }
                    }
                }
                finally { $out.Close(); $in.Close() }
            }
            finally { $rsp.Close() }
            if ($size -gt 0 -and $got -ne $size) { throw ("the download stopped at {0} of {1} MB" -f [math]::Round($got / 1MB), [math]::Round($size / 1MB)) }
            Move-Item $part $dest -Force
            Remove-Item $tagFile -Force -ErrorAction SilentlyContinue
            return
        }
        catch {
            $why = $_.Exception.Message
            if ($try -gt $waits.Count) { throw "Download failed after $try tries: $why Press Update again later; it carries on where it stopped." }
            $w = $waits[$try - 1]
            Say ("Download broke off ({0}). Trying again in {1} s (try {2} of {3})..." -f $why, $w, ($try + 1), ($waits.Count + 1))
            Start-Sleep -Seconds $w
        }
    }
}

function Set-ConfLine($file, $key, $value) {
    if (-not (Test-Path $file)) { return }
    $lines = @(Get-Content $file)
    $hit = $false
    $out = foreach ($l in $lines) { if ($l -match ('^\s*' + [regex]::Escape($key) + '\s*=')) { $hit = $true; "$key = $value" } else { $l } }
    if (-not $hit) { $out = @($lines) + "$key = $value" }
    Set-Content $file $out -Encoding ascii
}

$ok = $false
$swapped = $false
$wasRunning = [bool](Get-ServerProcess 'worldserver') -or [bool](Get-ServerProcess 'bnetserver')
# A package whose server was never installed (its launcher only joins other PCs: no secrets\first-login.txt) has no database to back up and no
# server to start: only its files are updated. It used to stop at the backup, so such a launcher never got newer (a player, 0.1.37).
# A database (mysql-data\auth) also means a server of its own: an install that stopped after it (at the add-on, the shortcuts or the first
# account) has no first-login.txt but has data to back up (18 Nov).
$joinOnly = -not (Test-Path (Join (Join $Root 'secrets') 'first-login.txt')) -and -not (Test-Path (Join (Join $Root 'mysql-data') 'auth'))
if ($joinOnly) { Say 'No server is installed in this folder (the launcher only joins other servers): only the files are updated.'; $NoStart = $true }
$bk = $null
try {
    # --- download + verify (nothing is stopped or changed until the file is checked) -------------------------------
    $needGb = [math]::Round(($core.size * 4) / 1GB, 1)
    $drive = if ($IsUnixLike) { $null } else { (Get-Item $Root).PSDrive }
    if ($IsUnixLike -and (Get-FreeDiskGB $Root) -lt [math]::Round($core.size * 4 / 1GB)) { throw "Not enough free disk space: about $needGb GB needed on the drive of $Root." }
    if ($drive -and $drive.Free -and $drive.Free -lt ($core.size * 4)) { throw "Not enough free disk space: about $needGb GB needed on $($drive.Name):." }
    if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force }
    New-Item -ItemType Directory -Force $tmp | Out-Null
    # the download itself lives in its own folder that survives a failed run, so the next run carries on; a part left by an
    # older release (another file name) is cleared out first
    New-Item -ItemType Directory -Force $dl | Out-Null
    Get-ChildItem $dl -File | Where-Object { -not $_.Name.StartsWith($core.name) } | Remove-Item -Force -ErrorAction SilentlyContinue
    if ($FromZip) {
        $coreFile = $zipItem.FullName   # unpacked where it lies: the player's file is never moved or deleted
        Say ("Using {0} ({1} MB), chosen by you. There is no checksum to compare it with, so it is used as it is." -f $zipItem.Name, [math]::Round($zipItem.Length / 1MB))
    } else {
        $zip = Join $dl $core.name
        if (Test-Path $zip) { Remove-Item $zip -Force }
        Say ("Downloading {0} ({1} MB)..." -f $core.name, [math]::Round($core.size / 1MB))
        Get-Download $core.browser_download_url $zip $core.size
        $coreFile = Join $tmp $(if ($IsUnixLike) { if ($core.name -like '*.zip') { 'core.zip' } else { 'core.tar.zst' } } else { 'core.zip' })
        Move-Item $zip $coreFile
        Get-Download $sums.browser_download_url (Join $tmp 'SHA256SUMS.txt') 0
        $want = $null
        foreach ($l in Get-Content (Join $tmp 'SHA256SUMS.txt')) { $t = $l.Trim() -split '\s+', 2; if ($t.Count -eq 2 -and $t[1].TrimStart('*') -eq $core.name) { $want = $t[0] } }
        if (-not $want) { throw "SHA256SUMS.txt has no entry for $($core.name)" }
        $have = (Get-FileHash $coreFile -Algorithm SHA256).Hash
        if ($have -ne $want.ToUpper()) { throw 'The download is damaged (checksum does not match). Nothing was changed; try again.' }
    }
    Say $(if ($FromZip) { 'Unpacking...' } else { 'Checksum OK. Unpacking...' })
    if ($IsUnixLike) {
        New-Item -ItemType Directory -Force (Join $tmp 'core') | Out-Null
        if ($core.name -like '*.zip') { & unzip -q -o $coreFile -d (Join $tmp 'core') } else { & tar --zstd -xf $coreFile -C (Join $tmp 'core') --no-same-owner }
        if ($LASTEXITCODE) { throw 'The package could not be unpacked, nothing was changed.' }
    } else {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [IO.Compression.ZipFile]::ExtractToDirectory($coreFile, (Join $tmp 'core'))
    }
    $new = Join $tmp 'core'
    if (($IsUnixLike -or $FromZip) -and -not (Test-Path (Join $new 'version.json'))) {   # the package may carry everything inside one folder
        $inner = @(Get-ChildItem $new -Directory | Where-Object { Test-Path (Join $_.FullName 'version.json') })[0]
        if ($inner) { $new = $inner.FullName }
    }
    if (-not (Test-Path (Join $new 'version.json'))) { throw 'The package has no version.json, nothing was changed.' }
    if (-not (Test-Path (Join (Join $new 'server') ('worldserver' + $exe)))) { throw 'The package has no server\worldserver, nothing was changed.' }
    $newInfo = Get-Content (Join $new 'version.json') -Raw | ConvertFrom-Json
    if ($FromZip) {
        # the TortoiseBots beta is a server of its own, in its own folder: over this one its programs would not fit the bots and settings here
        $newBeta = Test-Path (Join $new 'tortoisebots-beta.txt'); $hereBeta = Test-Path (Join $Root 'tortoisebots-beta.txt')
        if ($newBeta -and -not $hereBeta) { throw 'This is the TortoiseBots beta package, which has its own folder, so nothing was changed. Use the TortoiseBots beta button in the launcher''s Settings.' }
        if ($hereBeta -and -not $newBeta) { throw 'This folder is the TortoiseBots beta and the package is not, so nothing was changed.' }
        $remote = ([string]$newInfo.version).TrimStart('v', 'V')
        if (-not $remote) { throw 'The package has no version in its version.json, nothing was changed.' }
        $lv = ConvertTo-Ver $local; $rv = ConvertTo-Ver $remote
        if ($lv -and $rv -and $rv -lt $lv) { throw "This package is version $remote, older than the installed $local. An older package could break the database, so nothing was changed." }
        Say "Package version: $remote (installed: $local). If this version's release notes say [DB-RESET], characters and bots are lost; a backup is made first."
    }

    # --- stop, back up ---------------------------------------------------------------------------------------------
    Stop-Servers
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $bk = Join (Join $Root 'backups') "pre-$remote-$stamp"
    New-Item -ItemType Directory -Force $bk | Out-Null
    if (-not $SkipDatabase -and -not $joinOnly) {
        $mysqlBin = Join (Join $Root 'mysql') 'bin'
        $ini = Join (Join $Root 'config') 'my.ini'
        # The same start as the server start: repairs a moved folder or a port Windows now keeps for itself, waits for a MySQL that is
        # still repairing its files instead of starting a second one, and says the reason from MySQL's own log when it fails.
        # (It used to start a new mysqld every few seconds; each one found the files locked by the first and the reason got lost.)
        . (Join $PSScriptRoot 'mysql-helpers.ps1')
        try { Start-OurMySql $Root | ForEach-Object { Say $_ } }
        catch { throw "Your data could not be backed up, so nothing was changed. $($_.Exception.Message) If you cannot fix that, $(if ($IsUnixLike) { 'run' } else { 'double-click' }) Bug-Report$CmdSuffix in the main folder and send us the $(if ($IsUnixLike) { 'archive' } else { 'zip' })." }
        $eapSaved = $ErrorActionPreference; $ErrorActionPreference = 'Continue'   # Windows PowerShell 5.1 turns a native program's error text into a stop under 'Stop'
        $ready = $false
        for ($i = 0; $i -lt 30 -and -not $ready; $i++) {
            $ping = & (Join $mysqlBin ('mysqladmin' + $exe)) "--defaults-file=$ini" -u root ping 2>&1
            if ($LASTEXITCODE -eq 0) { $ready = $true } else { Start-Sleep 2 }
        }
        $ErrorActionPreference = $eapSaved
        if (-not $ready) { throw "MySQL is running but does not answer, so your data could not be backed up and nothing was changed. MySQL said: $(($ping | Out-String).Trim()). Restart the PC and run the update again." }
        foreach ($db in 'auth', 'characters', 'playerbot') {
            Say "Backing up database $db..."
            $sql = Join $bk "$db.sql"
            $ErrorActionPreference = 'Continue'
            $dumpOut = & (Join $mysqlBin ('mysqldump' + $exe)) "--defaults-file=$ini" -u root --single-transaction --routines --result-file="$sql" $db 2>&1
            $ErrorActionPreference = $eapSaved
            if ($LASTEXITCODE -ne 0 -or -not (Test-Path $sql) -or (Get-Item $sql).Length -lt 100) { throw "Backup of database $db failed, nothing was changed. MySQL said: $(($dumpOut | Out-String).Trim()). Start the server with option 1 in the WoW Forever Bots menu, wait until it is up, close it with option 2 and run the update again." }
            $gz = [IO.File]::Create("$sql.gz")
            $gzs = New-Object IO.Compression.GZipStream($gz, [IO.Compression.CompressionMode]::Compress)
            $in = [IO.File]::OpenRead($sql); $in.CopyTo($gzs); $in.Dispose(); $gzs.Dispose(); $gz.Dispose()
            Remove-Item $sql
        }
    }
    # old program files and settings, so a restore (restore-backup.ps1) matches the database backup
    $null = Copy-Tree (Join $Root 'server') (Join $bk 'server') @('*.pdb', '*.log') @('logs', 'data', 'Crashes')
    Copy-Item $verFile (Join $bk 'version.json') -Force
    Say "Backup saved in $bk"
    Get-BackupFolder $Root 'pre-*' | Where-Object { $_.FullName -ne (Resolve-Path $bk).Path } | Select-Object -Skip 2 | Remove-Item -Recurse -Force   # newest by date (a name sort puts pre-0.1.10 below pre-0.1.5 and deleted the backup just made); the new one always stays, so 3 are kept

    # --- swap files -------------------------------------------------------------------------------------------------
    # Kept: your settings (*.conf), certificates, secrets, MySQL and its data, maps (server\data), logs, backups, the bot chat
    # program's folder (server\BotBridge: your bots' memories; 0.1.34 to 0.1.39.1 packages carried the build PC's copy).
    # The release's own realm settings file is replaced; put your own changes in server\worldserver.conf.d\zz-9-local.conf.
    Say 'Installing the new files...'
    $swapped = $true
    $skipFiles = @('*.conf', 'my.ini', 'version.json')
    $skipDirs = @('data', 'logs', 'Crashes', 'mysql', 'mysql-data', 'config', 'secrets', 'certs', 'backups', 'update-tmp', 'BotBridge')
    $count = Copy-Tree $new $Root $skipFiles $skipDirs
    # The setting templates (repack\templates\*.conf) are ours, not the player's: the *.conf skip above left the old ones, and the
    # start then had no new settings to add to zz-9-local.conf. Replace them with the new release's.
    $newTpl = Join (Join $new 'repack') 'templates'
    if (Test-Path $newTpl) {
        $tplDir = Join (Join $Root 'repack') 'templates'
        New-Item -ItemType Directory -Force $tplDir | Out-Null
        foreach ($t in @(Get-ChildItem $newTpl -Filter '*.conf' -File)) { Copy-Item $t.FullName (Join $tplDir $t.Name) -Force }
    }
    # The two managed settings files (ours, replaced by every release); zz-9-local.conf is the player's own and stays.
    foreach ($mf in 'zz-0-playerbot-defaults.conf', 'zz-1-wow-forever-realm.conf') {
        $managed = Join (Join (Join $new 'server') 'worldserver.conf.d') $mf
        if (Test-Path $managed) {
            $cd = Join (Join $Root 'server') 'worldserver.conf.d'
            New-Item -ItemType Directory -Force $cd | Out-Null
            Copy-Item $managed (Join $cd $mf) -Force
        }
    }
    $localConf = Join (Join (Join $Root 'server') 'worldserver.conf.d') 'zz-9-local.conf'
    # The server only reads a settings file that starts a section: without a [worldserver] line every setting in it is ignored.
    # The file is not created here: one with only the section line and comments counts as an "empty file" for the 0.1.15 server,
    # which then does not start. Menu S creates it when you want your own settings; the start sets aside one without settings.
    if ((Test-Path $localConf) -and -not (Select-String -Path $localConf -Pattern '^\s*\[' -Quiet)) {
        $old = Get-Content $localConf -Raw
        Set-Content $localConf ("[worldserver]$(if ($IsUnixLike) { "`n" } else { "`r`n" })" + $old) -Encoding ascii
    }
    # 0.1.38: low-level fast respawns are off by default. A zz-9-local.conf written from the older template holds 50/70/85 as copies of
    # that template, not as a choice: when all three still have exactly those values and the launcher's Fast respawns button never wrote
    # them, they become 100 (normal). A player who changed any of them keeps every value. The old file is kept as zz-9-local.conf.bak.
    if (Test-Path $localConf) {
        $lines = @(Get-Content $localConf)
        if (-not ($lines | Where-Object { $_ -match '^\s*# Fast respawns: ' })) {
            $oldPct = @{ 'Classic.Respawn.Level1to10Pct' = '50'; 'Classic.Respawn.Level11to20Pct' = '70'; 'Classic.Respawn.Level21to30Pct' = '85' }
            $seen = @{}
            foreach ($l in $lines) { if ($l -match '^\s*(Classic\.Respawn\.Level\d+to\d+Pct)\s*=\s*"?(\d+)"?\s*$') { $seen[$Matches[1]] = $Matches[2] } }
            if (@($oldPct.Keys | Where-Object { $seen[$_] -ne $oldPct[$_] }).Count -eq 0) {
                Copy-Item $localConf "$localConf.bak" -Force
                $lines = foreach ($l in $lines) { if ($l -match '^(\s*)(Classic\.Respawn\.Level(1to10|11to20|21to30)Pct)\s*=') { "$($Matches[1])$($Matches[2]) = 100" } else { $l } }
                Set-Content $localConf $lines -Encoding ascii
                Say 'Low-level fast respawns are now off by default (zz-9-local.conf: 100 = normal time). Turn them back on with the launcher''s Fast respawns button.'
            }
        }
    }
    # the database updater reads the SQL files from the package and needs the MySQL client; keep both paths current
    # a settings file left empty (no [bnetserver] line) is written again from its .dist first, so the two lines below do not
    # turn it into a file of a few lines the server cannot read (a player 0.1.33)
    try { . (Join (Join $Root 'repack') 'WorldUp.ps1'); Repair-ServerConf (Join $Root 'server') | ForEach-Object { Say $_ } } catch { Write-Warning "Could not check the server settings files: $($_.Exception.Message)" }
    $fwd = { param($p) '"' + ($p -replace '\\', '/') + '"' }
    foreach ($c in 'worldserver.conf', 'bnetserver.conf') {
        $cf = Join (Join $Root 'server') $c
        Set-ConfLine $cf 'SourceDirectory' $(if ($IsUnixLike) { '".."' } else { & $fwd $Root })   # Linux: relative to the server folder, where the servers run
        Set-ConfLine $cf 'MySQLExecutable' (& $fwd (Join (Join (Join $Root 'mysql') 'bin') ('mysql' + $exe)))
    }
    Copy-Item (Join $new 'version.json') $verFile -Force   # last: an interrupted update is simply repeated
    Say "Installed version $remote ($count files)."

    # macOS: the swap replaced the launcher bundle, so its signature (ad hoc, with the entitlements the Wine game needs) is made again;
    # the entitlements are read from the signature the package shipped with. A failure is a warning: the old bundle stays usable.
    $appBundle = Join $Root 'WoW Forever Launcher.app'
    if ($IsMacOS -and (Test-Path $appBundle)) {
        $ent = Join $tmp 'launcher.entitlements'
        try {
            & /usr/bin/xattr -dr com.apple.quarantine $appBundle 2>$null
            $plist = @(& /usr/bin/codesign -d --entitlements - --xml $appBundle 2>$null) -join "`n"
            $csArgs = @('--force', '--options', 'runtime', '--sign', '-')
            if ($plist -match '<plist') { Set-Content $ent $plist -Encoding utf8; $csArgs += @('--entitlements', $ent) }
            else { Write-Warning 'The launcher carries no entitlements to keep; signing it without.' }
            $csOut = & /usr/bin/codesign @csArgs $appBundle 2>&1
            if ($LASTEXITCODE) { throw ($csOut | Out-String).Trim() }
            $csOut = & /usr/bin/codesign --verify --strict $appBundle 2>&1
            if ($LASTEXITCODE) { throw ($csOut | Out-String).Trim() }
            Say 'Launcher signed again.'
        } catch { Write-Warning "Could not sign WoW Forever Launcher.app again: $($_.Exception.Message)" }
    }

    # --- add-on -----------------------------------------------------------------------------------------------------
    # A test install points at the same game folder as the real one, and its update used to put its own (test) add-ons into the
    # player's game (2026-11-13). -NoAddon or config\no-addon.txt leave the game folder alone; Play in the launcher still installs them.
    $clientFile = Join (Join $Root 'config') 'client.txt'
    $noAddonFile = Join (Join $Root 'config') 'no-addon.txt'
    if ($NoAddon -or (Test-Path $noAddonFile)) {
        Say "Add-ons not copied into the game folder ($(if ($NoAddon) { '-NoAddon' } else { 'config\no-addon.txt' }))."
    } elseif (Test-Path $clientFile) {
        $client = (Get-Content $clientFile -TotalCount 1).Trim()
        try { & (Join $PSScriptRoot 'install-addon.ps1') -Client $client } catch { Write-Warning "Could not update the add-on: $($_.Exception.Message)" }
    } else {
        Write-Warning 'The game folder is not known yet: run repack\install-addon.ps1 -Client "<your WoW folder>" once. After that updates install the add-on themselves.'
    }
    # bot pathing: if the game data is not finished, build it in its own window (it takes about 10 to 20 minutes; the update itself is done)
    if (-not $joinOnly -and -not (Test-Path (Join (Join (Join $Root 'server') 'data') '.extract-complete'))) {
        try {
            if ($IsUnixLike) {
                # with a server start after the update, the start finishes the data itself; without one it is built in the background
                if ($NoStart) {
                    $log = Join (Join (Join $Root 'server') 'logs') 'ensure-data.log'
                    New-Item -ItemType Directory -Force (Split-Path $log -Parent) | Out-Null
                    $null = Start-DetachedProgram (Get-PsHostPath) @('-NoProfile', '-File', (Join $PSScriptRoot 'ensure-data.ps1')) $Root $log
                    Say 'Installing bot pathing in the background (the game data was not finished); see server/logs/ensure-data.log. Start the server after it is installed.'
                }
            } else {
                Start-Process powershell.exe -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$(Join $PSScriptRoot 'ensure-data.ps1')`""; Say 'Installing bot pathing in a new window (the game data was not finished). Start the server after it says it is installed.'
            }
        } catch { Write-Warning "Could not start the pathing install: $($_.Exception.Message)" }
    }
    # one shortcut only: removes the older separate ones this repack made and makes sure "WoW Forever Bots" exists
    try { & (Join $PSScriptRoot 'make-shortcuts.ps1') | Out-Null } catch { Write-Warning "Could not tidy the shortcuts: $($_.Exception.Message)" }
    if ($newInfo.dataVersion -and $localInfo.dataVersion -and ([string]$newInfo.dataVersion -ne [string]$localInfo.dataVersion)) {
        Write-Warning "This release needs new map data (version $($newInfo.dataVersion)). Download wow-forever-data-*$(if ($IsLinux) { '.tar.zst' } else { '.zip' }) from the release page and unpack it into $(if ($IsUnixLike) { 'server/data' } else { 'server\data' })."
    }
    if ($rel) { ($rel.body | Out-String) | Set-Content (Join $Root 'last-update-notes.txt') -Encoding utf8 }
    $ok = $true
    if (Test-Path $dl) { Remove-Item $dl -Recurse -Force -ErrorAction SilentlyContinue }
}
catch {
    Write-Host "`nUpdate stopped: $($_.Exception.Message)" -ForegroundColor Red
    if ($swapped) {
        Write-Host "The update was only partly installed. Run it again (it starts over safely). Your database backup is in $bk." -ForegroundColor Yellow
    } else {
        Write-Host 'Nothing was changed. Details: repack\update.log'
        if ($wasRunning -and -not (Get-ServerProcess 'worldserver')) {
            Write-Host 'Starting the server again as it was...'
            try { & (Join $PSScriptRoot 'Start-WoWForever.ps1') } catch { Write-Host 'Start it with repack\Start-WoWForever.ps1.' }
        }
    }
}
finally {
    if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }
    Remove-Item $lock -Force -ErrorAction SilentlyContinue
}

if ($ok -and -not $NoStart) {
    Say 'Starting the server. The first start after an update applies the database changes and can take several minutes...'
    & (Join $PSScriptRoot 'Start-WoWForever.ps1')
}
elseif ($ok -and $joinOnly) { Say 'Updated. Open the launcher again to join with the new version.' }
elseif ($ok) { Say 'Updated. Start the server with repack\Start-WoWForever.ps1.' }
try { Stop-Transcript | Out-Null } catch { }
if (-not $ok) { exit 1 }
