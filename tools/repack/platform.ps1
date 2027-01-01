# Differences between Windows, Linux and macOS that the repack scripts need. Dot-source it:   . "$PSScriptRoot\platform.ps1"
# The scripts run with PowerShell 7 (pwsh) on Linux and macOS: $IsLinux / $IsMacOS are true there, and $null on Windows PowerShell 5.1
# (so `if ($IsLinux)` works on both). $IsUnixLike is true on both of them: POSIX logic (permissions, signals, ps/kill, /bin/sh) tests
# it; $IsLinux / $IsMacOS are only for what really differs (/proc, ss, pkexec, xdg-open, setsid ... against lsof, osascript, open ...).
# Paths are written with forward slashes everywhere: both systems accept them.
if (Get-Variable -Name PlatformLoaded -Scope Global -ErrorAction SilentlyContinue) { return }
$global:PlatformLoaded = $true

$global:IsUnixLike = [bool]($IsLinux -or $IsMacOS)

# "" on Linux and macOS, ".exe" on Windows: "$root/mysql/bin/mysqld$ExeSuffix"
$global:ExeSuffix = if ($IsUnixLike) { '' } else { '.exe' }

# The PowerShell program running this script, to start another script the same way.
function Get-PsHostPath {
    [Diagnostics.Process]::GetCurrentProcess().MainModule.FileName
}

# The program that listens on a TCP port: @{ Pid; Path } or $null. (Get-NetTCPConnection does not exist on Linux or macOS; ss and lsof
# show only our own processes' owners.)
function Get-ListenerOwner([int]$Port) {
    if ($IsMacOS) {
        $pidLine = (& lsof -nP "-iTCP:$Port" -sTCP:LISTEN -Fp 2>$null | Where-Object { $_ -match '^p\d+$' } | Select-Object -First 1)
        if (-not $pidLine) { return $null }
        $p = [int]$pidLine.Substring(1)
        $exe = $null; try { $exe = (Get-Process -Id $p -ErrorAction Stop).Path } catch { }
        if (-not $exe) { $exe = (& ps -o comm= -p $p 2>$null | Select-Object -First 1); if ($exe) { $exe = "$exe".Trim() } }
        return [pscustomobject]@{ Pid = $p; Path = $exe }
    }
    if ($IsLinux) {
        # ss is in iproute2, which minimal systems and containers can lack ("The term 'ss' is not recognized" stopped the install):
        # without it the kernel's own listener table (/proc/net/tcp, tcp6) and our processes' open sockets give the same answer
        if (-not (Get-Command ss -ErrorAction SilentlyContinue)) { return (Get-ProcListenerOwner $Port) }
        $line = (& ss -H -ltnp "sport = :$Port" 2>$null | Select-Object -First 1)
        if ($line -and $line -match 'pid=(\d+)') {
            $p = [int]$Matches[1]
            $exe = $null; try { $exe = (Get-Item -LiteralPath "/proc/$p/exe" -ErrorAction Stop).LinkTarget } catch { }
            return [pscustomobject]@{ Pid = $p; Path = $exe }
        }
        return $null
    }
    try {
        $c = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction Stop | Select-Object -First 1
        return [pscustomobject]@{ Pid = $c.OwningProcess; Path = (Get-Process -Id $c.OwningProcess -ErrorAction Stop).Path }
    } catch { return $null }
}

# Linux without ss: the socket inodes listening on TCP $Port (state 0A in /proc/net/tcp and tcp6; the port is the hex after the colon).
function Get-ProcListenInodes([int]$Port) {
    $hex = ':{0:X4}' -f $Port
    foreach ($table in '/proc/net/tcp', '/proc/net/tcp6') {
        foreach ($l in @(Get-Content -LiteralPath $table -ErrorAction SilentlyContinue | Select-Object -Skip 1)) {
            $f = "$l".Trim() -split '\s+'
            if ($f.Count -gt 9 -and $f[3] -eq '0A' -and $f[1].EndsWith($hex)) { $f[9] }
        }
    }
}
# True when something listens on TCP $Port (Linux; also without ss).
function Test-ProcListening([int]$Port) { [bool]@(Get-ProcListenInodes $Port).Count }
# Linux without ss: @{ Pid; Path } of the listener on $Port among the processes we may look into, or $null (like ss -p).
function Get-ProcListenerOwner([int]$Port) {
    $inodes = @(Get-ProcListenInodes $Port | Where-Object { $_ -ne '0' })
    if (-not $inodes.Count) { return $null }
    $want = @($inodes | ForEach-Object { "socket:[$_]" })
    foreach ($d in @(Get-ChildItem -LiteralPath '/proc' -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -match '^\d+$' })) {
        foreach ($fd in @(Get-ChildItem -LiteralPath "$($d.FullName)/fd" -ErrorAction SilentlyContinue)) {
            if ($want -contains $fd.LinkTarget) {
                $exe = $null; try { $exe = (Get-Item -LiteralPath "$($d.FullName)/exe" -ErrorAction Stop).LinkTarget } catch { }
                return [pscustomobject]@{ Pid = [int]$d.Name; Path = $exe }
            }
        }
    }
    $null
}

# Free space of the drive/file system that holds $Path, in GB.
function Get-FreeDiskGB([string]$Path) {
    if ($IsUnixLike) {
        $kb = (& df -Pk -- $Path 2>$null | Select-Object -Last 1) -split '\s+' | Select-Object -Index 3
        return [math]::Round([double]$kb / 1MB)
    }
    [math]::Round((Get-PSDrive ($Path.Substring(0, 1))).Free / 1GB)
}

function Get-TotalMemoryGB {
    if ($IsMacOS) { return [math]::Round([double](& sysctl -n hw.memsize) / 1GB) }
    if ($IsLinux) {
        $m = Select-String -Path /proc/meminfo -Pattern '^MemTotal:\s+(\d+)' | Select-Object -First 1
        return [math]::Round([double]$m.Matches[0].Groups[1].Value / 1MB)
    }
    [math]::Round((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory / 1GB)
}

# A process whose program (Linux: the file behind /proc/<pid>/exe, macOS: proc_pidpath) is $Path; Windows: the same through Get-Process.
function Get-ProcessByProgram([string]$Path) {
    $full = [IO.Path]::GetFullPath($Path)
    foreach ($p in @(Get-Process -ErrorAction SilentlyContinue)) {
        try { if ($p.Path -and [IO.Path]::GetFullPath($p.Path) -eq $full) { $p } } catch { }
    }
}

# The other processes with a word in their command line that ends with $Suffix (a script or program path): Linux reads /proc/<pid>/cmdline,
# macOS the command column of ps (its words are not separated, so the suffix must be followed by a space or the end of the line).
function Get-ProcessByArgument([string]$Suffix) {
    if ($IsMacOS) {
        $re = [regex]::Escape($Suffix) + '(\s|$)'
        foreach ($l in @(& ps -axo 'pid=,command=' 2>$null)) {
            if ("$l" -notmatch '^\s*(\d+)\s+(.*)$') { continue }
            $id = [int]$Matches[1]; $cmd = $Matches[2]
            if ($id -ne $PID -and $cmd -match $re) { try { Get-Process -Id $id -ErrorAction Stop } catch { } }
        }
        return
    }
    foreach ($d in @(Get-ChildItem /proc -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -match '^\d+$' -and [int]$_.Name -ne $PID })) {
        try { if (@([IO.File]::ReadAllText("$($d.FullName)/cmdline") -split "`0" | Where-Object { $_.EndsWith($Suffix) }).Count) { Get-Process -Id ([int]$d.Name) -ErrorAction Stop } } catch { }
    }
}

# Starts a game server (bnetserver / worldserver) detached, working directory $WorkDir. Windows: its own minimized window.
# Linux, macOS: no window; the console output goes to $ConsoleLog and the console input is a FIFO the server itself holds open, so a
# command can be typed into it later (Linux: through /proc/<pid>/fd/0; macOS has no /proc, so the FIFO keeps a file in the temp folder
# named after the server's process id, see Get-ServerConsoleFifo) and the server never sees end-of-file. See console-send.ps1.
# Returns after starting; the caller finds the process with Get-Process.
function Start-ServerProgram([string]$ExePath, [string[]]$Arguments, [string]$WorkDir, [string]$ConsoleLog) {
    if (-not $IsUnixLike) {
        Start-Process $ExePath -ArgumentList $Arguments -WorkingDirectory $WorkDir -WindowStyle Minimized
        return
    }
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.UseShellExecute = $false
    $psi.WorkingDirectory = $WorkDir
    if ($IsMacOS) {
        # the wrapper's process id becomes the server's (exec), so $$ names the FIFO; the file is removed by the next start once that process is gone
        $script = 'dir=$1; log=$2; shift 2; fifo="$dir/forever-stdin-$$"; rm -f "$fifo"; mkfifo -m 600 "$fifo" || exit 127; exec 0<>"$fifo" || exit 127; exec >>"$log" 2>&1; trap "" HUP; if command -v perl >/dev/null 2>&1; then exec perl -MPOSIX -e "POSIX::setsid(); exec { \$ARGV[0] } @ARGV or exit 127" "$@"; fi; exec "$@"'
        Remove-StaleConsoleFifo
        $psi.FileName = '/bin/sh'
        foreach ($x in (@('-c', $script, 'forever-server', (Get-ConsoleFifoFolder), $ConsoleLog, $ExePath) + $Arguments)) { $psi.ArgumentList.Add($x) }
    } else {
        $script = 'fifo=$1; log=$2; shift 2; mkfifo -m 600 "$fifo" || exit 127; exec 0<>"$fifo" || exit 127; rm -f "$fifo"; exec >>"$log" 2>&1; exec "$@"'
        $fifo = "/tmp/forever-stdin-$([guid]::NewGuid().ToString('N'))"
        # setsid: the server must not die with this script's terminal; the wrapper sets up its own stdin/stdout right away
        $psi.FileName = 'setsid'
        foreach ($x in (@('/bin/sh', '-c', $script, 'forever-server', $fifo, $ConsoleLog, $ExePath) + $Arguments)) { $psi.ArgumentList.Add($x) }
    }
    $null = [Diagnostics.Process]::Start($psi)
}

# macOS: where the console FIFOs of the servers are (the temp folder of this user; there is no /proc/<pid>/fd/0 to reach them through).
function Get-ConsoleFifoFolder { [IO.Path]::GetTempPath().TrimEnd('/') }
function Get-ServerConsoleFifo([int]$ProcessId) { "$(Get-ConsoleFifoFolder)/forever-stdin-$ProcessId" }
function Remove-StaleConsoleFifo {
    foreach ($f in @(Get-ChildItem -LiteralPath (Get-ConsoleFifoFolder) -Filter 'forever-stdin-*' -Force -ErrorAction SilentlyContinue)) {
        if ($f.Name -match '^forever-stdin-(\d+)$') {
            & kill -0 $Matches[1] 2>$null
            if ($LASTEXITCODE -ne 0) { Remove-Item -LiteralPath $f.FullName -Force -ErrorAction SilentlyContinue }
        }
    }
}

# The command line of a game server: its conf file and the conf.d folder next to it (the servers only look for that folder at the path they were built with).
function Get-ServerArguments([string]$ConfPath) {
    $a = @('-c', $ConfPath)
    if ($IsUnixLike -and (Test-Path -LiteralPath "$ConfPath.d" -PathType Container)) { $a += @('--config-dir', "$ConfPath.d") }
    $a
}

# True when this process runs as administrator (Windows) or root (Linux, macOS).
function Test-IsAdmin {
    if ($IsUnixLike) { return ((& id -u) -eq '0') }
    ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

# Runs a command with more rights, for that one command only (the installer itself never runs elevated, so the database, the servers and
# the files it makes belong to the normal user). Windows: one UAC prompt per call, the command runs in its own hidden administrator
# process, so its text does not come back (a caller that needs it writes it to a file); returns the exit code, 1223 when the prompt was
# answered No. Linux: pkexec in a graphical session, else sudo. macOS: sudo in a terminal, else the system password window (osascript ...
# with administrator privileges). Plain when already root. Linux and macOS return the exit code after the text the command printed.
function Invoke-AsRoot([string]$Program, [string[]]$Arguments) {
    if (-not $IsUnixLike) {
        if (Test-IsAdmin) { & $Program @Arguments | Out-Host; return $LASTEXITCODE }
        $quoted = @($Arguments | ForEach-Object { if ("$_" -match '[\s"]') { '"' + ("$_" -replace '"', '\"') + '"' } else { "$_" } })
        try {
            $p = Start-Process $Program -ArgumentList $quoted -Verb RunAs -Wait -PassThru -WindowStyle Hidden
            $null = $p.Handle   # keeps the exit code readable after the process ended
            return $p.ExitCode
        } catch { return 1223 }
    }
    if ((& id -u) -eq '0') { & $Program @Arguments | Out-Host; return $LASTEXITCODE }
    if ($IsMacOS -and [Console]::IsInputRedirected) {
        # no terminal for sudo to ask in: the system window asks; the command runs through /bin/sh, so every word is quoted for it, then for AppleScript
        $words = @($Program) + @($Arguments) | ForEach-Object { "'" + ("$_" -replace "'", "'\''") + "'" }
        $cmd = ($words -join ' ').Replace('\', '\\').Replace('"', '\"')
        & osascript -e "do shell script `"$cmd`" with administrator privileges" 2>&1 | Out-Host
        return $LASTEXITCODE
    }
    $tool = if ($IsLinux -and ($env:DISPLAY -or $env:WAYLAND_DISPLAY)) { Get-Command pkexec -ErrorAction SilentlyContinue } else { $null }
    if (-not $tool) { $tool = Get-Command sudo -ErrorAction SilentlyContinue }
    if (-not $tool) { throw "Root rights are needed for: $Program $($Arguments -join ' ')  (install sudo$(if ($IsLinux) { ' or pkexec' }), or run the script as root)." }
    & $tool.Source $Program @Arguments | Out-Host   # its text goes to the screen; the function returns only the exit code
    $LASTEXITCODE
}

# Opens a file in the user's editor (Windows: Notepad) or a URL/folder in the default program.
function Open-InEditor([string]$Path) {
    if ($IsUnixLike) {
        $ed = if ($env:VISUAL) { $env:VISUAL } elseif ($env:EDITOR) { $env:EDITOR } else { $null }
        if ($ed -and [Console]::IsInputRedirected -eq $false) { & $ed $Path; return }
        if ($IsMacOS) { & open -t $Path 2>$null; return }   # the default text editor (TextEdit)
        & xdg-open $Path 2>$null
        return
    }
    Start-Process notepad.exe -ArgumentList "`"$Path`""
}
function Open-Default([string]$Target) {
    if ($IsMacOS) { & open $Target 2>$null | Out-Null; return }
    if ($IsLinux) { Start-Process -FilePath xdg-open -ArgumentList $Target -RedirectStandardError /dev/null | Out-Null; return }
    Start-Process $Target
}

function Get-DesktopFolder {
    if ($IsMacOS) {
        if (Test-Path -LiteralPath "$HOME/Desktop") { return "$HOME/Desktop" }
        return $HOME
    }
    if ($IsLinux) {
        $d = $null; try { $d = (& xdg-user-dir DESKTOP 2>$null) } catch { }
        if ($d -and (Test-Path -LiteralPath $d)) { return $d }
        if (Test-Path -LiteralPath "$HOME/Desktop") { return "$HOME/Desktop" }
        return $HOME
    }
    [Environment]::GetFolderPath('Desktop')
}

# A path to hand to a native program (mysql, mysqldump...): forward slashes work on both systems.
function ConvertTo-FwdPath([string]$Path) { $Path -replace '\\', '/' }

# ".sh" on Linux, ".command" on macOS (double-click in Finder), ".cmd" on Windows: the entry files of the package folder in messages ("Install$CmdSuffix").
$global:CmdSuffix = if ($IsMacOS) { '.command' } elseif ($IsLinux) { '.sh' } else { '.cmd' }

# "/" on Linux, "\" on Windows: folder names in messages the player reads ("server${PathSep}logs").
$global:PathSep = [IO.Path]::DirectorySeparatorChar

# The running processes called $Name. On Linux and macOS a server that ended but whose parent (this PowerShell) has not collected it yet
# is a zombie: it is still listed, Get-Process still returns it, but it is not running (Linux: /proc/<pid>/stat, macOS: ps).
function Get-ServerProcess([string]$Name) {
    foreach ($p in @(Get-Process -Name $Name -ErrorAction SilentlyContinue)) {
        if ($IsUnixLike -and (Test-ProcessGone $p)) { continue }
        $p
    }
}

# True when $Process (from Get-Process / Get-ServerProcess / Start-Process -PassThru) has ended; a Linux or macOS zombie counts as ended.
function Test-ProcessGone($Process) {
    if (-not $IsUnixLike) { return $Process.HasExited }
    if ($IsMacOS) {
        $stat = (& ps -o stat= -p $Process.Id 2>$null | Select-Object -First 1)
        return (-not $stat -or "$stat".Trim().StartsWith('Z'))
    }
    try { return [bool]((Get-Content -LiteralPath "/proc/$($Process.Id)/stat" -ErrorAction Stop) -match '\) Z ') } catch { return $true }
}

# The backup folders <Root>/backups/<Filter> ('pre-*', 'pre-manual-*'), newest first. Windows: by creation time. Linux, macOS: by the date
# in the name (...-yyyyMMdd-HHmmss), because file times do not survive a copy or a restore of the folder.
function Get-BackupFolder([string]$Root, [string]$Filter) {
    $dirs = @(Get-ChildItem (Join-Path $Root 'backups') -Directory -Filter $Filter -ErrorAction SilentlyContinue)
    if (-not $IsUnixLike) { return @($dirs | Sort-Object CreationTime -Descending) }
    @($dirs | Sort-Object -Property @{ Expression = { if ($_.Name -match '(\d{8}-\d{6})$') { $Matches[1] } else { '' } } }, Name -Descending)
}

# Starts a program detached from this terminal and returns its Process object: Windows a hidden window; Linux, macOS its own session (setsid,
# on macOS perl's POSIX::setsid when perl is there: closing the terminal does not stop it), no input, its output appended to $Log. mysqld and
# the first server start use it.
function Start-DetachedProgram([string]$ExePath, [string[]]$Arguments, [string]$WorkDir, [string]$Log) {
    if (-not $IsUnixLike) {
        return (Start-Process $ExePath -ArgumentList $Arguments -WorkingDirectory $WorkDir -WindowStyle Hidden -PassThru)
    }
    $script = 'log=$1; shift; exec </dev/null >>"$log" 2>&1; trap "" HUP; if command -v setsid >/dev/null 2>&1; then exec setsid "$@"; fi; if command -v perl >/dev/null 2>&1; then exec perl -MPOSIX -e "POSIX::setsid(); exec { \$ARGV[0] } @ARGV or exit 127" "$@"; fi; exec "$@"'
    $psi = New-Object Diagnostics.ProcessStartInfo '/bin/sh'
    $psi.UseShellExecute = $false
    $psi.WorkingDirectory = $WorkDir
    foreach ($x in (@('-c', $script, 'forever-detached', $Log, $ExePath) + $Arguments)) { $psi.ArgumentList.Add($x) }
    [Diagnostics.Process]::Start($psi)
}

# Only one install/extraction at a time: two of them writing the same database, data folder and install.log (the second one's text
# overwrote the first one's in install.log, both ran the map tools in the same folder and one removed the other's stage markers).
# Takes an exclusive lock on repack/<Name>.lock for the life of this process; throws with a plain message when another process holds it.
# Calling it again in the same process (install.ps1 runs first-run.ps1 and extract-data.ps1) is fine.
function Enter-SingleInstance([string]$Name = 'install', [string]$What = 'Install') {
    if (-not $global:SingleInstanceLocks) { $global:SingleInstanceLocks = @{} }
    if ($global:SingleInstanceLocks.ContainsKey($Name)) { return }
    $path = Join-Path $PSScriptRoot "$Name.lock"
    try {
        $fs = [IO.File]::Open($path, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
    } catch [IO.IOException] {
        $who = ''; try { $who = (Get-Content -LiteralPath $path -ErrorAction Stop | Select-Object -First 1) } catch { }
        throw "Another $What is already running$(if ($who) { " (process $who)" }). Wait until it has finished (the map extraction takes 10 to 20 minutes), or close it, then run this again. Running two at once would damage the database and the game data."
    }
    $fs.SetLength(0)
    $b = [Text.Encoding]::ASCII.GetBytes("$PID"); $fs.Write($b, 0, $b.Length); $fs.Flush()
    $global:SingleInstanceLocks[$Name] = $fs   # released when the process ends
}
