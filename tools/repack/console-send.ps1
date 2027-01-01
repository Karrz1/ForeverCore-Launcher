# Sends a line to the console of the running worldserver, as if typed there (the Windows worldserver reads its console
# only through the console window, so a pipe or redirect does not work). Dot-source this file: . .\console-send.ps1
#   Send-WorldserverCommand "bnetaccount create name@local password"
# Nothing is written to the database by this script: the server itself carries the command out.
# Linux, macOS: a server started by Start-ServerProgram (platform.ps1) reads its console from a FIFO it holds open itself; a line written to
# /proc/<pid>/fd/0 (Linux) or to the FIFO file in the temp folder (macOS, Get-ServerConsoleFifo) reaches it.
. "$PSScriptRoot/platform.ps1"
if (-not $IsUnixLike -and -not ('WfConsoleSend' -as [type])) {
    # Add-Type runs the C# compiler, which reads the LIB variable: a folder in LIB that no longer exists (an old FFmpeg or
    # WinGet entry) makes it warn, and with ErrorActionPreference Stop that ends the script. Only existing folders are kept
    # while it compiles (a player, 2026-11-07).
    $wfLib = $env:LIB
    $env:LIB = (@($env:LIB -split ';') | Where-Object { $_ -and (Test-Path -LiteralPath $_) }) -join ';'
    try {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class WfConsoleSend
{
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool FreeConsole();
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AttachConsole(uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AllocConsole();
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "WriteConsoleInputW")]
    static extern bool WriteConsoleInput(IntPtr h, INPUT_RECORD[] buffer, uint length, out uint written);

    [StructLayout(LayoutKind.Explicit, Size = 20)]
    struct INPUT_RECORD
    {
        [FieldOffset(0)] public ushort EventType;      // 1 = key event
        [FieldOffset(4)] public int bKeyDown;
        [FieldOffset(8)] public ushort wRepeatCount;
        [FieldOffset(10)] public ushort wVirtualKeyCode;
        [FieldOffset(12)] public ushort wVirtualScanCode;
        [FieldOffset(14)] public char UnicodeChar;
        [FieldOffset(16)] public uint dwControlKeyState;
    }

    static INPUT_RECORD Key(char c, ushort vk, bool down)
    {
        INPUT_RECORD r = new INPUT_RECORD();
        r.EventType = 1; r.bKeyDown = down ? 1 : 0; r.wRepeatCount = 1; r.wVirtualKeyCode = vk; r.UnicodeChar = c;
        return r;
    }

    public static string Send(uint pid, string text)
    {
        INPUT_RECORD[] recs = new INPUT_RECORD[(text.Length + 1) * 2];
        int n = 0;
        foreach (char c in text) { recs[n++] = Key(c, 0, true); recs[n++] = Key(c, 0, false); }
        recs[n++] = Key('\r', 0x0D, true); recs[n++] = Key('\r', 0x0D, false);
        string error = null;
        FreeConsole();
        try
        {
            if (!AttachConsole(pid)) { error = "AttachConsole failed (" + Marshal.GetLastWin32Error() + ")"; }
            else
            {
                // 0xC0000000 = read+write, 3 = share read+write, 3 = open existing
                IntPtr h = CreateFile("CONIN$", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (h == new IntPtr(-1)) { error = "CONIN$ failed (" + Marshal.GetLastWin32Error() + ")"; }
                else
                {
                    uint written;
                    if (!WriteConsoleInput(h, recs, (uint)n, out written) || written != (uint)n) { error = "WriteConsoleInput failed (" + Marshal.GetLastWin32Error() + ")"; }
                    CloseHandle(h);
                }
            }
        }
        finally
        {
            FreeConsole();
            if (!AttachConsole(0xFFFFFFFF)) { AllocConsole(); }   // back to our own window
        }
        return error;
    }
}
'@
    } finally { $env:LIB = $wfLib }
}

function Send-WorldserverCommand([string]$Line) {
    $p = Get-ServerProcess worldserver | Select-Object -First 1
    if (-not $p) { throw 'The server is not running.' }
    if ($IsUnixLike) {
        if ($IsMacOS) {
            $in = Get-ServerConsoleFifo $p.Id
            if (-not (Test-Path -LiteralPath $in)) { throw 'Could not reach the server console: worldserver has no console input (it was not started by this package).' }
        } else {
            $in = "/proc/$($p.Id)/fd/0"
            $target = (Get-Item -LiteralPath $in -ErrorAction SilentlyContinue).LinkTarget
            if (-not $target -or $target -eq '/dev/null') { throw 'Could not reach the server console: worldserver has no console input (it was not started by this package).' }
        }
        try {
            $fs = New-Object IO.FileStream $in, ([IO.FileMode]::Open), ([IO.FileAccess]::Write), ([IO.FileShare]::ReadWrite)
            try { $b = (New-Object Text.UTF8Encoding $false).GetBytes($Line + "`n"); $fs.Write($b, 0, $b.Length); $fs.Flush() } finally { $fs.Dispose() }
        } catch { throw "Could not reach the server console: cannot write to $in ($($_.Exception.Message))" }
        return
    }
    $err = [WfConsoleSend]::Send([uint32]$p.Id, $Line)
    if ($err) { throw "Could not reach the server console: $err" }
}

# Stops the worldserver the way the "server exit" console command does: the server leaves its update loop, saves and logs out
# every player and bot, and lets the database finish writing before it closes. Closing its window instead (what Stop did
# before) only looks clean: Windows ends a console program as soon as it has been told about the close, so nothing was saved
# and everything since the last autosave was lost (a player rollback report, 2026-11-07). The window is only closed when the
# console cannot be reached. Returns 'not running', 'stopped' or 'timeout' (the server is still running after $TimeoutSec).
function Stop-WorldserverSaved([int]$TimeoutSec = 600) {
    $p = Get-ServerProcess worldserver | Select-Object -First 1
    if (-not $p) { return 'not running' }
    try { Send-WorldserverCommand 'server exit' }
    catch {
        if ($IsUnixLike) {
            # no console to type into: SIGTERM, which the server also saves on
            Write-Warning "$($_.Exception.Message) Sending SIGTERM to the worldserver instead of the console command."
            & kill -TERM $p.Id 2>$null
        } else {
            Write-Warning "$($_.Exception.Message) Closing the worldserver window instead; characters may not be saved."
            $null = $p.CloseMainWindow()
        }
    }
    if ($IsUnixLike) {
        # the server is not a child of this script, so it cannot be waited for: look at it until it is gone
        $end = (Get-Date).AddSeconds($TimeoutSec)
        while ((Get-Date) -lt $end) { if (Test-ProcessGone $p) { return 'stopped' }; Start-Sleep -Milliseconds 500 }
        if (Test-ProcessGone $p) { return 'stopped' }
        return 'timeout'
    }
    if ($p.WaitForExit($TimeoutSec * 1000)) { return 'stopped' }
    return 'timeout'
}
