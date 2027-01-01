# Shared by build-package.ps1 and build-server.ps1 on macOS (dot-sourced, not run):   . "$PSScriptRoot/mac-common.ps1"
# Helpers of the macOS build steps: the Homebrew prerequisites, and the Mach-O work the packager does so the server programs run on a Mac
# that has no Homebrew (copy the libraries they load next to them, point every reference at that copy, sign again).
# PowerShell 5.1 compatible syntax, but only used on macOS (pwsh). Needs the Xcode command line tools: otool, install_name_tool, codesign, lipo, strip.

# Homebrew prefix of a formula (keg-only ones like openssl@3 and mysql-client@8.4 live outside /opt/homebrew/lib); $null without Homebrew.
function Get-MacBrewPrefix([string]$Formula) {
    $brew = $null
    foreach ($c in '/opt/homebrew/bin/brew', '/usr/local/bin/brew') { if (Test-Path -LiteralPath $c) { $brew = $c; break } }
    if (-not $brew) { $found = Get-Command brew -ErrorAction SilentlyContinue | Select-Object -First 1; if ($found) { $brew = $found.Source } }
    if (-not $brew) { return $null }
    $p = (& $brew --prefix $Formula 2>$null | Select-Object -First 1)
    if ($LASTEXITCODE -ne 0 -or -not $p) { return $null }
    $p
}

# The folders build-server.ps1 hands to cmake, or a stop with the one brew command that installs what is missing.
function Get-MacBuildPrefixes {
    $missing = New-Object Collections.Generic.List[string]
    foreach ($t in 'git', 'cmake') { if (-not (Get-Command $t -ErrorAction SilentlyContinue)) { $missing.Add($t) } }
    $openssl = Get-MacBrewPrefix 'openssl@3'
    $mysql = Get-MacBrewPrefix 'mysql-client@8.4'
    $boost = Get-MacBrewPrefix 'boost'
    $readline = Get-MacBrewPrefix 'readline'
    if (-not ($openssl -and (Test-Path -LiteralPath "$openssl/include/openssl/ssl.h"))) { $missing.Add('openssl@3') }
    $mysqlInclude = $null
    if ($mysql) { foreach ($c in "$mysql/include/mysql", "$mysql/include") { if (Test-Path -LiteralPath "$c/mysql.h") { $mysqlInclude = $c; break } } }
    if (-not ($mysqlInclude -and (Test-Path -LiteralPath "$mysql/lib/libmysqlclient.dylib") -and (Test-Path -LiteralPath "$mysql/bin/mysql"))) { $missing.Add('mysql-client@8.4') }
    if (-not ($boost -and (Test-Path -LiteralPath "$boost/include/boost/version.hpp"))) { $missing.Add('boost') }
    if (-not ($readline -and (Test-Path -LiteralPath "$readline/include/readline/readline.h"))) { $missing.Add('readline') }
    if (-not (Get-Command xcrun -ErrorAction SilentlyContinue) -or -not (& xcrun --find clang++ 2>$null)) { $missing.Add('the Xcode command line tools (xcode-select --install)') }
    if ($missing.Count) {
        throw ("Missing build prerequisites: " + ($missing -join ', ') + ".`n" +
            "Install Homebrew (https://brew.sh), the Xcode command line tools, then:`n" +
            "  brew install cmake boost openssl@3 mysql-client@8.4 readline git`n" +
            "(zlib, bzip2 and ncurses come with the macOS SDK; the package build also wants `brew install sevenzip` or bsdtar for the database base files.)")
    }
    @{ OpenSsl = $openssl; Mysql = $mysql; MysqlInclude = $mysqlInclude; Boost = $boost; Readline = $readline }
}

# ---- Mach-O ---------------------------------------------------------------------------------------------------------------------

# True for a thin or fat Mach-O file (by its magic number).
function Test-MacMachO([string]$Path) {
    $fs = [IO.File]::OpenRead($Path)
    try {
        $b = New-Object byte[] 4
        if ($fs.Read($b, 0, 4) -ne 4) { return $false }
    } finally { $fs.Dispose() }
    $m = ('{0:x2}{1:x2}{2:x2}{3:x2}' -f $b[0], $b[1], $b[2], $b[3])
    $m -eq 'cffaedfe' -or $m -eq 'feedfacf' -or $m -eq 'cafebabe' -or $m -eq 'bebafeca'
}

# Install id, dependencies (name, weak), rpaths and minimum macOS version of an arm64 Mach-O file, read from otool -l.
function Get-MacMachOInfo([string]$Path) {
    $archs = (& lipo -archs $Path 2>&1 | Out-String).Trim()
    if ($archs -ne 'arm64') { throw "$Path is not an arm64-only Mach-O file (lipo: $archs)." }
    $deps = New-Object Collections.Generic.List[object]
    $rpaths = New-Object Collections.Generic.List[string]
    $id = $null; $minos = $null; $cmd = ''
    foreach ($line in @(& otool -l $Path)) {
        if ($line -match '^\s+cmd (\S+)') { $cmd = $Matches[1]; continue }
        if ($cmd -eq 'LC_ID_DYLIB') {
            if ($line -match '^\s+name (.+) \(offset \d+\)$') { $id = $Matches[1]; $cmd = '' }
        } elseif ($cmd -eq 'LC_LOAD_DYLIB' -or $cmd -eq 'LC_LOAD_WEAK_DYLIB' -or $cmd -eq 'LC_REEXPORT_DYLIB' -or $cmd -eq 'LC_LOAD_UPWARD_DYLIB' -or $cmd -eq 'LC_LAZY_LOAD_DYLIB') {
            if ($line -match '^\s+name (.+) \(offset \d+\)$') { $deps.Add([pscustomobject]@{ Name = $Matches[1]; Weak = ($cmd -eq 'LC_LOAD_WEAK_DYLIB') }); $cmd = '' }
        } elseif ($cmd -eq 'LC_RPATH') {
            if ($line -match '^\s+path (.+) \(offset \d+\)$') { $rpaths.Add($Matches[1]); $cmd = '' }
        } elseif ($cmd -eq 'LC_BUILD_VERSION') {
            if ($line -match '^\s+minos (\S+)') { $minos = $Matches[1]; $cmd = '' }
        } elseif ($cmd -eq 'LC_VERSION_MIN_MACOSX') {
            if ($line -match '^\s+version (\S+)') { $minos = $Matches[1]; $cmd = '' }
        }
    }
    [pscustomobject]@{ Id = $id; Deps = $deps.ToArray(); Rpaths = $rpaths.ToArray(); MinOs = $minos }
}

# What macOS itself provides: the loader never needs these in the package.
function Test-MacSystemLibrary([string]$Name) { $Name.StartsWith('/usr/lib/') -or $Name.StartsWith('/System/') }

function Expand-MacRpath([string]$Rpath, [string]$LoaderPath, [string]$ExecDir) {
    if ($Rpath -eq '@loader_path') { return (Split-Path -Parent $LoaderPath) }
    if ($Rpath.StartsWith('@loader_path/')) { return ((Split-Path -Parent $LoaderPath) + '/' + $Rpath.Substring(13)) }
    if ($Rpath -eq '@executable_path') { return $ExecDir }
    if ($Rpath.StartsWith('@executable_path/')) { return ($ExecDir + '/' + $Rpath.Substring(17)) }
    $Rpath
}

# The file a load command names, the way dyld finds it (@rpath: the first rpath that holds it); $null when it is not there.
function Resolve-MacLibrary([string]$Name, [string]$LoaderPath, [string]$ExecDir, [string[]]$Rpaths) {
    if ($Name.StartsWith('@rpath/')) {
        $rel = $Name.Substring(7)
        foreach ($r in $Rpaths) {
            $c = "$r/$rel"
            if (Test-Path -LiteralPath $c -PathType Leaf) { return $c }
        }
        return $null
    }
    $c = $Name
    if ($Name.StartsWith('@loader_path/')) { $c = (Split-Path -Parent $LoaderPath) + '/' + $Name.Substring(13) }
    elseif ($Name.StartsWith('@executable_path/')) { $c = $ExecDir + '/' + $Name.Substring(17) }
    if (Test-Path -LiteralPath $c -PathType Leaf) { return $c }
    $null
}

function Invoke-MacTool([string]$Tool, [string[]]$Arguments) {
    $o = & $Tool @Arguments 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) { throw "$Tool $($Arguments -join ' ') failed (exit $LASTEXITCODE): $o" }
}

function Get-MacFileSha256([string]$Path) {
    $sha = [Security.Cryptography.SHA256]::Create()
    $fs = [IO.File]::OpenRead($Path)
    try { ([BitConverter]::ToString($sha.ComputeHash($fs)) -replace '-', '').ToLowerInvariant() } finally { $fs.Dispose(); $sha.Dispose() }
}

# Makes the Mach-O programs and libraries directly in $Dir run on a Mac without Homebrew:
#  - every library they load that macOS does not provide (Homebrew's Boost, OpenSSL, MySQL client, ICU ...; @rpath and @loader_path names are
#    followed through the rpaths the files carry) is copied into $Dir, and so are the libraries those load, recursively
#  - every reference to them becomes @loader_path/<file name> and every library's id the same, so no path of the build machine stays
#  - the files that were in $Dir to begin with (the programs, our libraries) lose their local symbols and debug maps (like strip on Linux), all rpaths of the build go and the one rpath left is @loader_path
# install_name_tool breaks the code signature, which arm64 will not run without: call Set-MacAdHocSignature afterwards.
function Add-MacBundledLibraries([string]$Dir) {
    $queue = New-Object Collections.Generic.Queue[object]
    $plan = New-Object Collections.Generic.List[object]
    $have = @{}   # file name in $Dir -> the file it was taken from
    foreach ($f in @(Get-ChildItem -LiteralPath $Dir -File | Sort-Object Name)) {
        if (-not (Test-MacMachO $f.FullName)) { continue }
        $have[$f.Name] = $f.FullName
        $queue.Enqueue([pscustomobject]@{ Name = $f.Name; File = $f.FullName; Source = $f.FullName; Inherited = @(); Root = $true })
    }
    while ($queue.Count) {
        $it = $queue.Dequeue()
        $info = Get-MacMachOInfo $it.File
        $rpaths = @()
        foreach ($r in $info.Rpaths) { $rpaths += Expand-MacRpath $r $it.Source $Dir }
        $rpaths += $it.Inherited
        $changes = New-Object Collections.Generic.List[object]
        foreach ($d in $info.Deps) {
            if (Test-MacSystemLibrary $d.Name) { continue }
            $leaf = $d.Name.Substring($d.Name.LastIndexOf('/') + 1)
            $found = Resolve-MacLibrary $d.Name $it.Source $Dir $rpaths
            if (-not $found) {
                if ($d.Weak) { continue }
                throw "$($it.Name) needs $($d.Name), which was not found (rpaths: $($rpaths -join ', '))."
            }
            $real = (& readlink -f $found | Select-Object -First 1)
            if ($have.ContainsKey($leaf)) {
                if ($have[$leaf] -ne $real -and (Get-MacFileSha256 $have[$leaf]) -ne (Get-MacFileSha256 $real)) {
                    throw "Two different libraries are both called $leaf ($($have[$leaf]) and $real); the package cannot carry both under one name."
                }
            } else {
                Copy-Item -LiteralPath $real -Destination "$Dir/$leaf" -Force
                & chmod 644 "$Dir/$leaf"
                $have[$leaf] = $real
                $queue.Enqueue([pscustomobject]@{ Name = $leaf; File = "$Dir/$leaf"; Source = $real; Inherited = $rpaths; Root = $false })
            }
            $changes.Add([pscustomobject]@{ Old = $d.Name; New = "@loader_path/$leaf" })
        }
        $plan.Add([pscustomobject]@{ Name = $it.Name; File = $it.File; IsLibrary = [bool]$info.Id; Root = $it.Root; Changes = $changes.ToArray(); Rpaths = $info.Rpaths })
    }
    foreach ($p in $plan) {
        & chmod u+w $p.File
        if ($p.Root) { & strip -S -x $p.File 2>&1 | Out-Null }   # our own files only: the libraries from Homebrew stay as they are
        if ($p.Rpaths.Count) {
            $a = @(); foreach ($r in $p.Rpaths) { $a += '-delete_rpath'; $a += $r }
            Invoke-MacTool 'install_name_tool' ($a + $p.File)
        }
        $a = @()
        if ($p.IsLibrary) { $a += '-id'; $a += "@loader_path/$($p.Name)" }
        foreach ($c in $p.Changes) { $a += '-change'; $a += $c.Old; $a += $c.New }
        if ($a.Count) { Invoke-MacTool 'install_name_tool' ($a + $p.File) }
        Invoke-MacTool 'install_name_tool' @('-add_rpath', '@loader_path', $p.File)
    }
}

# arm64 refuses unsigned code and install_name_tool breaks signatures: every Mach-O file directly in $Dir gets a fresh ad-hoc signature
# (no certificate, so no name of anybody is in it; no hardened runtime, so the ad-hoc libraries load).
function Set-MacAdHocSignature([string]$Dir) {
    foreach ($f in @(Get-ChildItem -LiteralPath $Dir -File | Sort-Object Name)) {
        if (-not (Test-MacMachO $f.FullName)) { continue }
        Invoke-MacTool 'codesign' @('--force', '--sign', '-', $f.FullName)
        & chmod 755 $f.FullName
    }
}

# Stops unless every Mach-O file directly in $Dir is arm64, loads only macOS libraries and files next to it, has no rpath but @loader_path,
# and a valid signature (a debug map or any other trace of the build folders is found by the packager's search of the strings). Returns the highest macOS version the files require.
function Assert-MacSelfContained([string]$Dir) {
    $problems = New-Object Collections.Generic.List[string]
    $maxMin = [version]'0.0'
    foreach ($f in @(Get-ChildItem -LiteralPath $Dir -File | Sort-Object Name)) {
        if (-not (Test-MacMachO $f.FullName)) { continue }
        $info = Get-MacMachOInfo $f.FullName
        foreach ($d in $info.Deps) {
            if (Test-MacSystemLibrary $d.Name) { continue }
            if ($d.Name.StartsWith('@loader_path/') -and (Test-Path -LiteralPath "$Dir/$($d.Name.Substring(13))" -PathType Leaf) -and $d.Name.IndexOf('/', 13) -lt 0) { continue }
            $problems.Add("$($f.Name) loads $($d.Name)")
        }
        foreach ($r in $info.Rpaths) { if ($r -ne '@loader_path') { $problems.Add("$($f.Name) has the rpath $r") } }
        if ($info.Id -and $info.Id -ne "@loader_path/$($f.Name)") { $problems.Add("$($f.Name) has the install name $($info.Id)") }
        & codesign --verify --strict $f.FullName 2>$null
        if ($LASTEXITCODE -ne 0) { $problems.Add("$($f.Name) has no valid signature") }
        if ($info.MinOs) { try { $v = [version]$info.MinOs; if ($v -gt $maxMin) { $maxMin = $v } } catch { } }
    }
    if ($problems.Count) { throw ("The server folder is not self-contained:`n  " + ($problems -join "`n  ")) }
    $maxMin
}

# The OpenSSL legacy provider (legacy.dylib) that belongs to the libcrypto a program links: it sits in <openssl>/lib/ossl-modules.
# The servers load it from their own folder (patch 0004), so it has to be that build's.
function Find-MacOpenSslLegacy([string]$Program) {
    $info = Get-MacMachOInfo $Program
    $rpaths = @(); foreach ($r in $info.Rpaths) { $rpaths += Expand-MacRpath $r $Program (Split-Path -Parent $Program) }
    foreach ($d in $info.Deps) {
        if (-not ($d.Name -match '/libcrypto[^/]*\.dylib$')) { continue }
        $lib = Resolve-MacLibrary $d.Name $Program (Split-Path -Parent $Program) $rpaths
        if (-not $lib) { continue }
        $real = (& readlink -f $lib | Select-Object -First 1)
        $c = (Split-Path -Parent $real) + '/ossl-modules/legacy.dylib'
        if (Test-Path -LiteralPath $c -PathType Leaf) { return $c }
    }
    $null
}

# Stops when a Mach-O file anywhere under $Root (except the folders in $SkipTop, relative to $Root) has no arm64 code: the package is for Apple
# silicon, an Intel-only program in it would be a stray build. (PowerShell's own libpsl-native.dylib is universal; that is fine.)
function Assert-MacArm64Code([string]$Root, [string[]]$SkipTop) {
    $bad = New-Object Collections.Generic.List[string]
    foreach ($f in @(Get-ChildItem -LiteralPath $Root -Recurse -File -Force)) {
        $rel = $f.FullName.Substring($Root.Length + 1)
        $skip = $false
        foreach ($s in $SkipTop) { if ($rel.StartsWith("$s/")) { $skip = $true; break } }
        if ($skip -or $f.LinkTarget -or $f.Length -lt 4 -or -not (Test-MacMachO $f.FullName)) { continue }
        $archs = (& lipo -archs $f.FullName 2>&1 | Out-String).Trim()
        if ($archs -notmatch '\barm64\b') { $bad.Add("$rel ($archs)") }
    }
    if ($bad.Count) { throw ("Mach-O files without arm64 code in the package:`n  " + ($bad -join "`n  ")) }
}
