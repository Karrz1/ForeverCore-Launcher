# Shared by build-package.ps1, build-server.ps1 and build-database.ps1 on Linux and macOS (dot-sourced, not run):   . "$PSScriptRoot/linux-common.ps1"
# Helpers of the Unix build steps (build-server.ps1, build-database.ps1, build-package.ps1). PowerShell 5.1 compatible syntax, but only used on Linux and macOS (pwsh).
# The macOS-only parts (Homebrew, Mach-O) are in mac-common.ps1.

$ForeverRepackDir = $PSScriptRoot   # tools/repack: the scripts, docs and templates that ship in the package's repack/
$MysqlVersion = '8.4.11'
$MysqlSha256 = $null   # the macOS archive is pinned (the Linux one is not)
if ($IsMacOS) {
    # the macOS archive is the full Community Server build: Expand-PortableMysql keeps the part the package needs
    $MysqlTarball = "mysql-$MysqlVersion-macos15-arm64.tar.gz"
    $MysqlSha256 = 'b96e00493bc3499b9ffd7f08d65c5d64933af0383a8287d9873b64f94c2d6009'
} else {
    $MysqlTarball = "mysql-$MysqlVersion-linux-glibc2.28-x86_64-minimal.tar.xz"
}
$MysqlUrl = "https://dev.mysql.com/get/Downloads/MySQL-8.4/$MysqlTarball"

function Fail([string]$Message) { throw $Message }

# The launcher repository (src/WowForeverLauncher.App is the launcher the package carries): two levels above tools/repack.
function Get-ForeverRepoRoot {
    [IO.Path]::GetFullPath("$ForeverRepackDir/../..")
}

# -Docker of build-server.ps1 and build-package.ps1: the calling script runs again, with the same arguments, in the build image
# (docker/Dockerfile.ubuntu2204: Ubuntu 22.04, glibc 2.35, the oldest cmake/gcc/Boost the server source accepts). The programs need the glibc they
# are linked against and every other library travels in the package, so a package built there runs on Ubuntu 22.04 and on everything newer.
# The repository, the server source and the build folder are mounted; the CMake cache of this machine in <source>/build (<source>/build-<type> for
# RelWithDebInfo and Debug) is hidden behind a folder of its own (build/docker/), because another compiler and glibc must not share it. FOREVER_MAX_GLIBC makes build-package.ps1 refuse a package
# that needs a newer glibc (MAX_GLIBC overrides the 2.35 limit). Paths given as arguments must lie in the repository, the source or the build folder.
# -WithServer (build-package.ps1): build-server.ps1 runs first in the same container (an up-to-date build is a quick no-op), so one command makes the package.
function Invoke-InDocker([string]$Script, [System.Collections.IDictionary]$Params, [string[]]$PathParams = @(), [switch]$WithServer) {
    if (-not $IsLinux) { Fail '-Docker is for the Linux build (it builds on Ubuntu 22.04).' }
    if (-not (Get-Command docker -ErrorAction SilentlyContinue)) { Fail '-Docker needs docker.' }
    $repo = Get-ForeverRepoRoot
    $build = Get-ForeverBuildDir
    $tc = [IO.Path]::GetFullPath($(if ($Params['Source']) { [string]$Params['Source'] } else { Find-TrinityCoreSource }), (Get-Location).Path)
    $maxGlibc = if ($env:MAX_GLIBC) { $env:MAX_GLIBC } else { '2.35' }
    $image = 'wow-forever-build'
    $buildType = if ($Params['BuildType']) { [string]$Params['BuildType'] } else { 'Release' }   # both scripts validate it: Release, RelWithDebInfo or Debug
    $buildFolder = Split-Path -Leaf (Get-ForeverServerBuildDir $tc $buildType)   # build, or build-<type>
    foreach ($d in $tc, "$tc/$buildFolder", "$build/docker/home", "$build/docker/trinitycore-$buildFolder") { New-Item -ItemType Directory -Force $d | Out-Null }

    $mounts = @(@($build, '/work/build'), @($repo, '/work/launcher'), @($tc, '/work/trinitycore'))
    $toContainer = {
        param([string]$p)
        $full = [IO.Path]::GetFullPath($p, (Get-Location).Path)
        foreach ($m in $mounts) {
            $root = $m[0].TrimEnd('/')
            if ($full -eq $root) { return $m[1] }
            if ($full.StartsWith("$root/")) { return "$($m[1])/$($full.Substring($root.Length + 1))" }
        }
        Fail "$p is not inside the repository, the server source or the build folder: the container cannot see it."
    }
    $inner = @()
    foreach ($k in $Params.Keys) {
        if ($k -eq 'Docker' -or $k -eq 'Source') { continue }   # the source is mounted at /work/trinitycore (TRINITYCORE_DIR)
        $v = $Params[$k]
        if ($v -is [switch]) { if ($v.IsPresent) { $inner += "-$k" }; continue }
        $inner += "-$k"
        $inner += $(if ($PathParams -contains $k) { & $toContainer ([string]$v) } else { [string]$v })
    }

    & docker build -t $image -f "$ForeverRepackDir/docker/Dockerfile.ubuntu2204" "$ForeverRepackDir/docker"
    if ($LASTEXITCODE -ne 0) { Fail 'docker build of the build image failed.' }
    # a neutral host name, home and paths: build-package.ps1 refuses to pack a file that names the user, host or folders of the build machine
    $tools = '/work/launcher/tools/repack'
    $command = if ($WithServer) { @('bash', '-ec', "pwsh -NoProfile -File `"`$0/build-server.ps1`" -BuildType $buildType && pwsh -NoProfile -File `"`$0/build-package.ps1`" `"`$@`"", $tools) }
               else { @('pwsh', '-NoProfile', '-File', "$tools/$(Split-Path -Leaf $Script)") }
    $run = @('run', '--rm', '--init', '--user', "$(& id -u):$(& id -g)", '--hostname', 'wfbuild',
        '-e', 'HOME=/home/wfbuild', '-e', 'TRINITYCORE_DIR=/work/trinitycore', '-e', 'FOREVER_BUILD_DIR=/work/build', '-e', "FOREVER_MAX_GLIBC=$maxGlibc",
        '-v', "${repo}:/work/launcher", '-v', "${tc}:/work/trinitycore", '-v', "${build}:/work/build",
        '-v', "$build/docker/trinitycore-${buildFolder}:/work/trinitycore/$buildFolder", '-v', "$build/docker/home:/home/wfbuild",
        '-w', '/work/launcher', $image) + $command + $inner
    & docker @run
    if ($LASTEXITCODE -ne 0) { Fail "$(Split-Path -Leaf $Script) failed in the container (exit $LASTEXITCODE)." }
}

# cache/ (downloads, database dumps) and dist/ (packages); never in git.
function Get-ForeverBuildDir {
    if ($env:FOREVER_BUILD_DIR) { return [IO.Path]::GetFullPath($env:FOREVER_BUILD_DIR) }
    "$(Get-ForeverRepoRoot)/build"
}

function Get-ForeverCacheDir { "$(Get-ForeverBuildDir)/cache" }

# The CMake folder of the server build, one per build type so each stays incremental: <source>/build for Release (as always), <source>/build-<type>
# for RelWithDebInfo and Debug. The programs are in <that folder>/bin/<type>.
function Get-ForeverServerBuildDir([string]$Source, [string]$BuildType) {
    if ($BuildType -eq 'Release') { "$Source/build" } else { "$Source/build-$BuildType" }
}

# The server source: https://github.com/Karrz1/TrinityCore, branch forever-bots. $env:TRINITYCORE_DIR, else a karrz1-TrinityCore folder
# next to the repository or one level above it (with a .git), else (build-server.ps1 clones it there) next to the repository.
function Find-TrinityCoreSource {
    if ($env:TRINITYCORE_DIR) { return $env:TRINITYCORE_DIR }
    $repo = Get-ForeverRepoRoot
    foreach ($c in @("$repo/../karrz1-TrinityCore", "$repo/../../karrz1-TrinityCore")) {
        if (Test-Path -LiteralPath "$c/.git") { return [IO.Path]::GetFullPath($c) }
    }
    [IO.Path]::GetFullPath("$repo/../karrz1-TrinityCore")
}

function Get-Sha256Hex([string]$Path) {
    $sha = [Security.Cryptography.SHA256]::Create()
    $fs = [IO.File]::OpenRead($Path)
    try { ([BitConverter]::ToString($sha.ComputeHash($fs)) -replace '-', '').ToLowerInvariant() } finally { $fs.Dispose(); $sha.Dispose() }
}

# Into the cache once; a partial download never takes the place of the file. With -Sha256 the file is checked every time (a download that
# does not match is deleted, a cached one is left for the user to look at).
function Save-Download([string]$Url, [string]$Path, [string]$Sha256 = '') {
    if (-not ((Test-Path -LiteralPath $Path) -and (Get-Item -LiteralPath $Path).Length -gt 0)) {
        $dir = Split-Path -Parent $Path
        if ($dir) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
        Write-Host "Downloading $Url"
        & curl -fL --retry 3 -o "$Path.part" $Url
        if ($LASTEXITCODE -ne 0) { Remove-Item -LiteralPath "$Path.part" -Force -ErrorAction SilentlyContinue; Fail "download of $Url failed." }
        if ($Sha256 -and (Get-Sha256Hex "$Path.part") -ne $Sha256) { Remove-Item -LiteralPath "$Path.part" -Force; Fail "$Url does not match its SHA-256 ($Sha256)." }
        Move-Item -LiteralPath "$Path.part" -Destination $Path -Force
    }
    if ($Sha256 -and (Get-Sha256Hex $Path) -ne $Sha256) { Fail "$Path does not match its SHA-256 ($Sha256); delete it and run again." }
}

# The portable MySQL 8.4 (the programs the scripts use and what they load) unpacked into $Dest (an empty or missing folder).
function Expand-PortableMysql([string]$Dest) {
    $tar = "$(Get-ForeverCacheDir)/$MysqlTarball"
    Save-Download -Url $MysqlUrl -Path $tar -Sha256 $MysqlSha256
    New-Item -ItemType Directory -Force -Path $Dest | Out-Null
    if ($IsMacOS) {
        # Oracle's own signed build, used unchanged (its programs load @loader_path/../lib and bin/libprotobuf-lite): the programs the scripts
        # run, the libraries those load, the plugins (without the debug and full-text mecab ones), share/ and the licence
        & tar -xzf $tar -C $Dest --strip-components=1 `
            '--exclude=*/include' '--exclude=*/man' '--exclude=*/docs' '--exclude=*/lib/mecab' '--exclude=*/lib/plugin/debug' '--exclude=*/libpluginmecab.so' '--exclude=*/lib/pkgconfig' '--exclude=*.a' '--exclude=*/support-files'
        if ($LASTEXITCODE -ne 0) { Fail "could not unpack $tar." }
        $keep = 'mysqld', 'mysql', 'mysqldump', 'mysqladmin', 'my_print_defaults', 'libprotobuf-lite.24.4.0.dylib'
        foreach ($f in @(Get-ChildItem -LiteralPath "$Dest/bin" -Force)) { if ($keep -notcontains $f.Name) { Remove-Item -LiteralPath $f.FullName -Recurse -Force } }
        # the client library and the C API are only for building programs against MySQL (lib/plugin and bin/libprotobuf-lite link into the rest of lib/)
        foreach ($f in @(Get-ChildItem -LiteralPath "$Dest/lib" -Force -Filter 'libmysqlclient*')) { Remove-Item -LiteralPath $f.FullName -Force }
        & chmod -R 'u+rwX' $Dest
        return
    }
    & tar -xJf $tar -C $Dest --strip-components=1 `
        '--exclude=*/include' '--exclude=*/man' '--exclude=*/lib/mecab' '--exclude=*/lib/plugin/debug' '--exclude=*/libpluginmecab.so' '--exclude=*/support-files' '--exclude=*/lib/pkgconfig' '--exclude=*.a'
    if ($LASTEXITCODE -ne 0) { Fail "could not unpack $tar." }
    foreach ($f in 'mysql_config', 'mysqld_multi', 'mysqld_safe', 'mysqldumpslow', 'mysqlslap', 'mysql_migrate_keyring', 'mysql_secure_installation', 'mysql_config_editor', 'myisam_ftdump', 'myisamlog', 'myisampack') {
        Remove-Item -LiteralPath "$Dest/bin/$f" -Force -ErrorAction SilentlyContinue
    }
    # mysqld wants libaio.so.1 + libnuma.so.1 and the mysql client libncurses.so.6 + libtinfo.so.6; a plain desktop install has none of the first two,
    # and some distributions (Arch) no longer ship the ncurses ones (ncursesw is a drop-in). mysqld finds them through its RUNPATH $ORIGIN/../lib/private.
    # (Arch keeps them in /usr/lib, Debian/Ubuntu in /usr/lib/x86_64-linux-gnu or /lib/x86_64-linux-gnu, Fedora in /usr/lib64)
    New-Item -ItemType Directory -Force -Path "$Dest/lib/private" | Out-Null
    $libDirs = '/usr/lib', '/usr/lib/x86_64-linux-gnu', '/lib/x86_64-linux-gnu', '/usr/lib64'
    $private = @(@{ Name = 'libtinfo.so.6'; From = 'libtinfo.so.6' }, @{ Name = 'libncurses.so.6'; From = 'libncursesw.so.6' },
        @{ Name = 'libaio.so.1'; From = 'libaio.so.1' }, @{ Name = 'libnuma.so.1'; From = 'libnuma.so.1' })
    foreach ($p in $private) {
        if (Test-Path -LiteralPath "$Dest/lib/private/$($p.Name)") { continue }
        $real = $null
        foreach ($d in $libDirs) {
            if (Test-Path -LiteralPath "$d/$($p.From)") { $real = (& readlink -f "$d/$($p.From)"); break }
        }
        if (-not $real -or -not (Test-Path -LiteralPath $real -PathType Leaf)) { Fail "$($p.From) not found in $($libDirs -join ', ') (install ncurses, libaio and numactl: Debian/Ubuntu libncurses6 libaio1 libnuma1, Arch ncurses libaio numactl)." }
        Copy-Item -LiteralPath $real -Destination "$Dest/lib/private/$($p.Name)"
        & chmod 755 "$Dest/lib/private/$($p.Name)"
    }
    & chmod -R 'u+rwX' $Dest
}
