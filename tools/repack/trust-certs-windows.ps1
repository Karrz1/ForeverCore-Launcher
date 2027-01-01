# Windows only. Run with administrator rights by make-certs.ps1 (one Windows prompt): trusts the CA that make-certs.ps1 made for this PC
# and adds the hosts line. These two steps are the only part of the install that needs administrator rights.
#   trust-certs-windows.ps1 -Certs <folder with ca.pem> -Log <file that receives what this script prints>
# The process is hidden and not the caller's, so its text comes back through the log file: "WARNING: ..." lines are warnings, an
# "ERROR: ..." line says why the certificate was not trusted (exit code 1).
param([Parameter(Mandatory)][string]$Certs, [Parameter(Mandatory)][string]$Log)
$ErrorActionPreference = 'Stop'
try {
    & {
        Import-Certificate -FilePath "$Certs\ca.pem" -CertStoreLocation Cert:\LocalMachine\Root | Out-Null
        $hosts = "$env:SystemRoot\System32\drivers\etc\hosts"
        # An antivirus that guards the hosts file (Kaspersky, some others) refuses the write. That used to stop the whole install at
        # this step (a player, 2026-11-07): now it is tried a few times, and if it still fails the install goes on and says how to add
        # the line by hand. Without the line the login server cannot start.
        # Some PCs have no hosts file at all (a "cleaner" or tweak tool removed it, or a custom Windows build): reading it then stopped
        # the install with "Cannot find path ...\hosts" (a player, 2026-11-08). A missing file is simply made, with Windows' own header.
        $hasLine = $false
        if (Test-Path -LiteralPath $hosts -PathType Leaf) {
            try { $hasLine = [bool](Select-String -LiteralPath $hosts -Pattern 'trinity.actual.battle.net' -SimpleMatch -Quiet -ErrorAction Stop) }
            catch { Write-Warning "Could not read the hosts file ($($_.Exception.Message)); trying to add the line anyway." }
        } else {
            Write-Host "There is no hosts file on this PC ($hosts); making a new one."
            try {
                New-Item -ItemType Directory -Force (Split-Path $hosts -Parent) | Out-Null
                Set-Content -LiteralPath $hosts -Encoding ascii -ErrorAction Stop -Value @(
                    '# Copyright (c) 1993-2009 Microsoft Corp.', '#',
                    '# This is a sample HOSTS file used by Microsoft TCP/IP for Windows.', '#',
                    '# localhost name resolution is handled within DNS itself.',
                    '#      127.0.0.1       localhost', '#      ::1             localhost')
            } catch { Write-Warning "Could not make the hosts file ($($_.Exception.Message))." }
        }
        if (-not $hasLine) {
            $hostsLine = "127.0.0.1 trinity.actual.battle.net # wow-forever-local"
            $written = $false; $why = ''
            for ($try = 1; $try -le 3 -and -not $written; $try++) {
                try { Add-Content -LiteralPath $hosts "`r`n$hostsLine" -Encoding ascii -ErrorAction Stop; $written = $true }
                catch { $why = $_.Exception.Message; Start-Sleep -Seconds 2 }
            }
            if (-not $written) {
                Write-Warning "Windows did not let us write the hosts file ($why). Usually an antivirus protects it, or the file is set to Read-only."
                Write-Host "Fix: allow the WoW Forever Bots folder in your antivirus (or turn its hosts file protection off for a minute) and run"
                Write-Host "Install.cmd again, or add this line yourself at the end of $hosts (Notepad, run as administrator):"
                Write-Host "    127.0.0.1 trinity.actual.battle.net"
            }
        }
        "Done. bnetserver.conf must point CertificatesFile at $Certs\chain.pem and PrivateKeyFile at $Certs\server.key (the package's bnetserver.conf.dist uses these relative paths)."
    } *>&1 | ForEach-Object { if ($_ -is [Management.Automation.WarningRecord]) { "WARNING: $($_.Message)" } else { "$_" } } | Set-Content -LiteralPath $Log -Encoding utf8
} catch {
    "ERROR: $($_.Exception.Message)" | Set-Content -LiteralPath $Log -Encoding utf8
    exit 1
}
