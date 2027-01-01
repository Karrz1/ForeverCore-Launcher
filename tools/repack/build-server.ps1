# Fetches https://github.com/Karrz1/TrinityCore (branch forever-bots) into -Source (default: $env:TRINITYCORE_DIR, else a karrz1-TrinityCore folder
# next to the repository), applies the patches in patches/ and builds the servers and the extraction tools there (Release unless -BuildType says otherwise).
#
#   pwsh build-server.ps1 [-Jobs N] [-Source <dir>] [-BuildType Release|RelWithDebInfo|Debug] [-Docker]
#
# -Docker (Linux): the same build inside the Ubuntu 22.04 image of docker/Dockerfile.ubuntu2204, so the programs run on 22.04 and newer (glibc 2.35).
#
# Since 0da7e584 the branch builds with BUILD_PLAYERBOT_V2=1 by itself (the hired bots code is gone from it). The patches left: no OS/kernel
# of the build host in the programs, auth build number.
#
# Needs: cmake, gcc 13+ (C++20), boost, openssl, a MySQL 8 client library, readline, zlib, bzip2. Output: <source>/build/bin/Release.
# Windows: Visual Studio 2022 (Desktop development with C++), cmake, git, Boost (BOOST_ROOT), OpenSSL 3 for Win64 and MySQL Server 8 with its
# development files. The programs and the DLLs they need are put into <source>\build\bin\Release.
# -BuildType RelWithDebInfo or Debug keeps the debug symbols (programs much larger than the stripped Release ones of about 58 MB) and builds in a
# cmake folder of its own, <source>/build-<type> (output <source>/build-<type>/bin/<type>), so every type stays incremental next to the others.
# macOS (Apple silicon): Apple clang from the Xcode command line tools and Homebrew: brew install cmake boost openssl@3 mysql-client@8.4 readline git
# (the script checks them and says what is missing). The programs are built for arm64, macOS 13 and later.
param(
    [int]$Jobs = 0,
    [string]$Source = '',
    [ValidateSet('Release', 'RelWithDebInfo', 'Debug')][string]$BuildType = 'Release',
    [switch]$Docker
)
$win = -not ($IsLinux -or $IsMacOS)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/linux-common.ps1"
if ($Docker) { Invoke-InDocker -Script $PSCommandPath -Params $PSBoundParameters; return }
if ($IsMacOS) { . "$PSScriptRoot/mac-common.ps1" }

if (-not $Source) { $Source = Find-TrinityCoreSource }
$Source = [IO.Path]::GetFullPath($Source)
$BuildDir = Get-ForeverServerBuildDir $Source $BuildType   # <source>/build for Release, <source>/build-<type> for the others
if ($Jobs -le 0) { $Jobs = if ($IsMacOS) { [int](& sysctl -n hw.ncpu) } else { [Environment]::ProcessorCount } }
if ($IsMacOS) { $mac = Get-MacBuildPrefixes }   # stops here, with the brew command, when something is missing

if (-not (Test-Path -LiteralPath "$Source/.git")) {
    & git clone --depth 1 -b forever-bots https://github.com/Karrz1/TrinityCore $Source
    if ($LASTEXITCODE -ne 0) { Fail "git clone into $Source failed." }
}

if ($win -and -not (Get-Command cmake -ErrorAction SilentlyContinue)) { Fail 'cmake not found: install it (or the Visual Studio C++ CMake tools) and put it in PATH.' }

# git writes to stderr when a check fails, which Windows PowerShell 5.1 would turn into a stop; a Windows checkout may have CRLF line ends
function Test-GitApply([string[]]$Arguments) {
    $ErrorActionPreference = 'Continue'
    & git -C $Source apply --ignore-whitespace @Arguments 2>&1 | Out-Null
    $LASTEXITCODE -eq 0
}
foreach ($patch in @(Get-ChildItem -LiteralPath "$PSScriptRoot/patches" -Filter '*.patch' | Sort-Object Name)) {
    if (Test-GitApply '--reverse', '--check', $patch.FullName) {
        Write-Host "Already applied: $($patch.Name)"
    } else {
        & git -C $Source apply --ignore-whitespace $patch.FullName
        if ($LASTEXITCODE -ne 0) { Fail "patch $($patch.Name) does not apply to $Source." }
        Write-Host "Applied: $($patch.Name)"
    }
}

# -DEMBED_BUILD_PATHS=0: the source and build folders, and (patch 0002) the OS and kernel of this machine, are not stored in the programs;
# the confs set SourceDirectory themselves (install.ps1 / make-tester-configs.ps1 write "..")
$cmakeArgs = @('-S', $Source, '-B', $BuildDir, '-DSERVERS=1', '-DTOOLS=1', '-DSCRIPTS=static', '-DBUILD_PLAYERBOT_V2=1', '-DBUILD_REGISTER_PANEL=1', '-DEMBED_BUILD_PATHS=0')
if ($win) {
    $cmakeArgs += @('-A', 'x64')   # Visual Studio generator: the build type is chosen at build time
} else {
    # Reproducible, anonymous output: no absolute path of this machine may end up in the programs (assertion texts and __FILE__ carry the
    # source path, the install prefix is the default config folder).
    #  - -ffile-prefix-map: source and build folders are written as src/ and build/ (the later map wins, so build/ is listed last; a build-<type> folder is build/ too)
    #  - a neutral install prefix and config folder
    # The extra rpath entry makes the programs find libopenssl_ed25519.so and the bundled libraries next to them (the project only sets the build
    # folder, which build-package.ps1 then removes from the RPATH). --disable-new-dtags makes it an RPATH, which also applies to the libraries those
    # libraries load.
    $maps = "-ffile-prefix-map=$Source=src -ffile-prefix-map=$BuildDir=build"
    $cmakeArgs += @("-DCMAKE_BUILD_TYPE=$BuildType", '-DCMAKE_INSTALL_PREFIX=/usr/local', '-DCONF_DIR=/usr/local/etc', "-DCMAKE_C_FLAGS=$maps", "-DCMAKE_CXX_FLAGS=$maps")
}
if ($IsMacOS) {
    # macOS: for arm64 and macOS 14+ (std::to_chars for double, used by RoadValidation.cpp, needs 13.3; 14.0 leaves margin), with @loader_path instead of $ORIGIN (Mach-O has no RPATH/RUNPATH difference). Homebrew's
    # openssl@3, mysql-client@8.4 and readline are keg-only, so cmake gets their folders. -headerpad_max_install_names leaves room for
    # build-package.ps1's install_name_tool, which rewrites every library reference to @loader_path/<name>.
    $cmakeArgs += @('-DCMAKE_OSX_ARCHITECTURES=arm64', '-DCMAKE_OSX_DEPLOYMENT_TARGET=14.0',
        "-DOPENSSL_ROOT_DIR=$($mac.OpenSsl)", "-DBOOST_ROOT=$($mac.Boost)", "-DREADLINE_ROOT_DIR=$($mac.Readline)",
        "-DMYSQL_CONFIG_PREFER_PATH=$($mac.Mysql)/bin", "-DMYSQL_ADD_INCLUDE_PATH=$($mac.MysqlInclude)", "-DMYSQL_INCLUDE_DIR=$($mac.MysqlInclude)",
        "-DMYSQL_LIBRARY=$($mac.Mysql)/lib/libmysqlclient.dylib", "-DMYSQL_EXECUTABLE=$($mac.Mysql)/bin/mysql",
        '-DCMAKE_EXE_LINKER_FLAGS=-Wl,-rpath,@loader_path -Wl,-headerpad_max_install_names', '-DCMAKE_SHARED_LINKER_FLAGS=-Wl,-headerpad_max_install_names')
} elseif ($IsLinux) {
    $cmakeArgs += '-DCMAKE_EXE_LINKER_FLAGS=-Wl,-rpath,$ORIGIN -Wl,--disable-new-dtags'
}
& cmake @cmakeArgs
if ($LASTEXITCODE -ne 0) { Fail 'cmake configure failed.' }
& cmake --build $BuildDir --config $BuildType -j $Jobs
if ($LASTEXITCODE -ne 0) { Fail 'cmake build failed.' }
if ($IsMacOS) {
    # The servers load the OpenSSL legacy provider from their own folder (patch 0004); without it they print an OpenSSL warning.
    # Copy the one that belongs to the libcrypto they link (Homebrew keeps it in a versioned Cellar folder).
    $out = "$BuildDir/bin/$BuildType/bin"
    $prog = Join-Path $out 'worldserver'
    $legacy = if (Test-Path -LiteralPath $prog) { Find-MacOpenSslLegacy $prog }
    if ($legacy) { Copy-Item $legacy "$out/legacy.dylib" -Force; Write-Host "Copied legacy.dylib from $legacy" }
    else { Write-Warning "legacy.dylib not found next to $prog; the servers will print an OpenSSL legacy provider warning." }
}
if ($win) {
    # Visual Studio leaves the MySQL and OpenSSL DLLs where they are installed: copy the ones cmake built against next to the programs
    $out = "$BuildDir/bin/$BuildType"
    $cache = Get-Content -LiteralPath "$BuildDir/CMakeCache.txt"
    function Get-CacheValue([string]$Name) {
        $line = $cache | Where-Object { $_ -match "^${Name}(:[A-Z]+)?=" } | Select-Object -First 1
        if (-not $line) { Fail "$Name is not in $BuildDir/CMakeCache.txt" }
        ($line -split '=', 2)[1]
    }
    $mysqlLib = Split-Path (Get-CacheValue 'MYSQL_LIBRARY') -Parent
    $openssl = Split-Path (Get-CacheValue 'OPENSSL_INCLUDE_DIR') -Parent
    foreach ($want in @(@($mysqlLib, 'libmysql.dll'), @($openssl, 'libcrypto-3*.dll'), @($openssl, 'libssl-3*.dll'), @($openssl, 'legacy.dll'))) {
        $dll = Get-ChildItem -LiteralPath $want[0] -Recurse -Filter $want[1] -File -ErrorAction SilentlyContinue | Select-Object -First 1
        if (-not $dll) { Fail "$($want[1]) not found under $($want[0])." }
        Copy-Item -LiteralPath $dll.FullName "$out/$($dll.Name)" -Force
        Write-Host "Copied $($dll.Name) from $($dll.DirectoryName)"
    }
}
Write-Host "Built ($BuildType): $BuildDir/bin/$BuildType"
