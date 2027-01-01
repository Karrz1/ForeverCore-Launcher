# WoW Forever + Bots: playtest build (Windows, Linux and macOS)

Unofficial fan project, not endorsed by Blizzard. Playtest software: it will break. Play on a private local server only.
Your feedback is the point: please report what goes wrong (see the end).

One package per system: **WoW-Forever-Bots-<version>.zip** (Windows), **WoW-Forever-Bots-<version>-linux-x64.zip** (Linux) and **WoW-Forever-Bots-<version>-osx-arm64.zip** (macOS, Apple Silicon). Same layout and same
`repack/*.ps1` scripts: on Windows they run with the PowerShell 5.1 that comes with Windows; on Linux and macOS with the bundled PowerShell 7 (`tools/pwsh`).
Linux and macOS have the same programs built for that system: the server (`server/`), a portable MySQL (`mysql/`, its own port 3307, nothing is installed on your system)
and the cross-platform launcher (`WowForeverLauncher`; on macOS `WoW Forever Launcher.app`). The `.sh` files in the main folder start the matching script, like the `.cmd` files on Windows; on macOS double-click the `.command` files (they open Terminal and run the `.sh`).

## You need
**Windows:**
- Windows 10/11 64-bit, 16 GB RAM (8 GB works with the small bot preset), 4+ cores, about 25 GB free disk.
- Your own WoW Forever client at the build this release names (shown in the release notes and by the installer, which also warns if your client has another build). Copy the client folder first and do not let Battle.net patch the copy; a client of another build logs in to Battle.net but sees no realms.
- Windows asks for permission when a step of the install needs it (the local certificate and the hosts entry; the add-on only if your game folder is protected).
- The **ForeverBots addon** (included; Install.cmd installs it). It is required: this client cannot whisper bots without it. **ForeverDots** comes with it: countdown bars for your own damage-over-time spells (`/dots` for options).

**Linux:**
- Linux x86-64 with glibc 2.35 or newer (Ubuntu 22.04, Debian 12, Fedora, Arch ...; the programs are built on Ubuntu 22.04, every other library they need is in `server/` and `mysql/`),
  16 GB RAM (8 GB works with the small bot preset), 4+ cores, about 25 GB free disk (about 50 GB while the game data is built).
- Your own WoW Forever client at the build this release names (same rules as above: copy the folder, no Battle.net patching), and a way to run it: **Wine, Proton (Steam) or umu-launcher**. The launcher's main window has presets for them.
- `openssl`, `tar`, `unzip`, `ss` (iproute2), `pkexec` (polkit) or `sudo` (PowerShell 7 comes with the package). Root rights are asked once: for the hosts line and the local certificate authority.
- The **ForeverBots addon** (included; Install.sh installs it). Required, see above; **ForeverDots** comes with it.
- A folder path without spaces, for example `~/WoWForever`.

**macOS (Apple Silicon):**
- A Mac with an M1 or newer chip and a current macOS, 16 GB RAM (8 GB works with the small bot preset), about 25 GB free disk (about 50 GB while the game data is built).
- The **Mac game**, installed with Battle.net (product WoW Forever, `wowf`; it lands in `/Applications/World of Warcraft`), at the build this release names (same rules as above: no Battle.net patching past it). It runs natively on Apple Silicon: no Wine, no Rosetta, nothing else to install for the game. The server and the launcher are native too.
  The first time you press Play the launcher makes a one-time copy of the game app, `World of Warcraft Forever.app`, next to Blizzard's `World of Warcraft.app` (an APFS clone: it takes almost no extra disk space) and re-signs it, so the launcher can apply the server's login key. Blizzard's app is never modified, so Battle.net can still repair and update it. The copy is made again after a game update.
- Nothing else to install: PowerShell 7, MySQL and the server come with the package, `openssl` with macOS. Administrator rights are asked once (hosts line and the local certificate in the System keychain): macOS shows its password window, or `sudo` asks in Terminal.
- The **ForeverBots addon** (included; Install.command installs it). Required, see above; **ForeverDots** comes with it.
- A folder path without non-English letters, for example `~/WoWForever`.
- The package is not signed by Apple. Browser downloads are quarantined by Gatekeeper: before the first start run `xattr -dr com.apple.quarantine <the unpacked folder>` in Terminal (Install.command and Install.sh do it too, but macOS may refuse to open the `.command` file itself the first time: right-click it, **Open**, **Open**).
- Optional, only if you only have the Windows client: it runs under **Wine** (Rosetta 2, x86-64 Wine): `softwareupdate --install-rosetta --agree-to-license` and `brew install --cask --no-quarantine gcenx/wine/wine-stable` (or CrossOver, Whisky or Game Porting Toolkit; the launcher's main window has presets). Applying the login key to a Wine game needs developer tools allowed once: `sudo DevToolsSecurity -enable` in Terminal, and press **Allow** when macOS asks (System Settings, Privacy and Security, Developer Tools). The native Mac game does not need this.

## Install
Windows:
1. Download **WoW-Forever-Bots-<version>.zip** from the Releases page and unzip it into a folder with no spaces, for example `C:\WoWForever`.
2. Open **WoWForeverLauncher.exe** and choose **Install my server** in its first window (the **Install** button on the realm card does the same later), or double-click **Install.cmd**. Both run the same install as your normal user and Windows asks for permission only when a step needs it: the local certificate and the hosts line, and the add-on if your game folder is protected. It then does everything: sets up the database, finds your game folder (or asks you to pick it), extracts the maps from your own client (the slow part: about 10 to 20 minutes on a modern PC, longer on an older one), makes the certificate, installs the ForeverBots add-on, creates two shortcuts on the Desktop and in the Start Menu ("WoW Forever" opens the launcher window, "WoW Forever Bots" the control panel), starts the server and prints how to log in. In the launcher you see each of the 8 steps and the last lines of the install, and you can cancel. If it is interrupted, run it again: finished steps are skipped.
3. The installer offers to create your account (name, password typed twice, optional GM): say yes. Later, menu key A does it. Then start the game with Play-WoWForever.cmd (or P in the control panel), keep its window open, log in, realm Trinity. At character select, open AddOns and make sure ForeverBots is ticked.
Details if you prefer to do it by hand: `repack\first-run.ps1` (database and settings), `repack\extract-data.ps1 -Client <game folder>` (maps), `repack\make-certs.ps1` (asks for administrator rights itself), `repack\install-addon.ps1`, `repack\Start-WoWForever.ps1`. No game data (maps) is included in the package; nothing from Blizzard is downloaded or shipped.

Linux:
1. Unpack **WoW-Forever-Bots-<version>-linux-x64.zip** (`unzip WoW-Forever-Bots-<version>-linux-x64.zip`; it keeps the permissions and symbolic links) into a folder with no spaces and `cd` into it.
2. Run **`./Install.sh`**. It does everything: sets up the database, finds your game folder (or asks you for it), extracts the maps from your own client (the slow part: about 10 to 20 minutes on a modern PC, longer on an older one), makes the certificate and trusts it (asks for root once), installs the ForeverBots add-on, creates the menu entries, starts the server, opens the menu and prints how to log in. If it is interrupted, run Install.sh again: finished steps are skipped.
   The launcher can do the same: choose **Install my server** in its first window (or press **Install** on the realm card). It runs this install with the 8 steps and the last lines shown, and a Cancel button; your system asks for your password when the certificate and hosts line are added.
3. The installer offers to create your account (name, password typed twice, optional GM): say yes. Later, menu key A does it. Then start the game with `./Play-WoWForever.sh` (or P in the control panel), keep its window open, log in, realm Trinity. At character select, open AddOns and make sure ForeverBots is ticked.
Details if you prefer to do it by hand: `repack/run-ps.sh first-run.ps1` (database and settings), `repack/run-ps.sh extract-data.ps1 -Client <game folder>` (maps), `make-certs.ps1`, `install-addon.ps1`, `Start-WoWForever.ps1` the same way. No game data (maps) is included in the package; nothing from Blizzard is downloaded or shipped.

macOS:
1. Install the Mac game with Battle.net (WoW Forever), then unpack **WoW-Forever-Bots-<version>-osx-arm64.zip** (double-click it in Finder, or `unzip` in Terminal) into a folder such as `~/WoWForever`, and run `xattr -dr com.apple.quarantine ~/WoWForever` in Terminal once (see above).
2. Double-click **Install.command** (or run `./Install.sh` in Terminal). It does everything the Linux install does: database, game folder (found in `/Applications/World of Warcraft`, else a Finder window asks for it; a Windows client in a Wine, CrossOver or Whisky bottle is found too), maps (10 to 20 minutes), certificate (trusted in the System keychain: macOS asks for your password once) and hosts line, add-on, shortcuts ("WoW Forever" in `~/Applications` and on the Desktop, "WoW Forever Bots" on the Desktop), starts the server, prints how to log in. If it is interrupted, run it again: finished steps are skipped.
   The launcher can do the same: choose **Install my server** in its first window (or press **Install** on the realm card). It runs this install with the 8 steps and the last lines shown, and a Cancel button; macOS asks for your password in its own window when the certificate is added.
3. Create your account when the installer offers it, then double-click **Play-WoWForever.command** (or the "WoW Forever" app) and press Play; the launcher starts the Mac game itself. Keep the launcher open while you play, log in, realm Trinity. At character select, open AddOns and make sure ForeverBots is ticked.

## The menu
`WoW-Forever-Bots.cmd` (Linux: `./WoW-Forever-Bots.sh`; macOS: `WoW-Forever-Bots.command`; on Windows the one "WoW Forever Bots" shortcut on the Desktop / Start Menu) is a control panel in one window that stays open: banner, a status line (version, core, server RUNNING/STOPPED, players online, restarter on/off) and keys **1** Start server, **2** Stop server, **3** Restart server, **T** Restarter mode (restarts the server by itself if it crashes; gives up after 5 crashes in 10 minutes), **A** Create account (name, password, optional GM; the running server creates it, nothing is written to the database by hand), **S** Server settings (opens your own override file in Notepad, on Linux and macOS in your text editor; survives updates), **B** Backup now / restore, **U** Update, **D** Join our Discord, **H** Help, **0** Exit (the server keeps running).

## Play with bots
`.summon all` calls your bots; the addon has Call and role buttons. To talk to a bot use `/w`, `/whisper`, `/t`, `/tell` or `/cw` (they work through the addon; without it nothing happens). Commands: see BOT_COMMANDS.pdf (Linux: `repack/BOT_COMMANDS.md`).

## Joining a friend's server
The launcher window has a server list: **Add...** a server by name and address, pick it, press **PLAY**. The friend's certificate is installed by hand, once (on Linux the launcher does it when you join with a code); the steps (and how to let friends join you) are in `repack\JOIN-A-FRIEND.md` (Linux: `repack/JOIN-A-FRIEND.md`).

## Update
Windows: double-click **Update-WoWForever.cmd** in the main folder (or key **U** in the control panel; updates also tidy the shortcuts down to the single "WoW Forever Bots" one). A window shows whether a newer version exists; click **Update now**.
Linux: run **`./Update-WoWForever.sh`** (or key **U** in the control panel); it shows whether a newer version exists and asks before it updates. macOS: double-click **Update-WoWForever.command** (the same, in Terminal).
It downloads the newest release, checks it, stops the server cleanly, backs up your characters, accounts and bots (folder `backups\`, on Linux `backups/`; the newest three are kept), installs the new files and the new add-on, and starts the server again. The first start after an update applies database changes and can take a few minutes.
Kept: your characters, accounts, bots, certificates, secrets, maps and your own settings. Your own settings go in `server\worldserver.conf.d\zz-9-local.conf` (Linux: `server/worldserver.conf.d/zz-9-local.conf`; never changed by updates); `zz-1-wow-forever-realm.conf` is replaced by every update so the server always plays like the main realm.
If something goes wrong: `repack\restore-backup.ps1` (Linux: `repack/run-ps.sh restore-backup.ps1`) lists the backups and puts one back. Command line: `repack\update.ps1 -CheckOnly`, `repack\update.ps1`.

## Stop / remove
`repack\Stop-WoWForever.ps1` (Linux, macOS: `repack/run-ps.sh Stop-WoWForever.ps1`). To remove it from the PC: double-click `Uninstall.cmd` (shortcuts, add-ons, certificates, hosts lines, firewall rules; it asks whether to delete the folder too). Linux: `./Uninstall.sh` (menu entries, add-ons, certificate, hosts lines; it asks whether to delete the folder too). macOS: double-click `Uninstall.command` (shortcuts, add-ons, certificate in the System keychain, hosts lines; the same questions).

## Community
Discord: https://discord.gg/7kJH4YyvZf

## Report a bug
Run `repack\bug-bundle.ps1` (Linux: `./Bug-Report.sh`, macOS: double-click `Bug-Report.command`; makes a zip, on Linux and macOS an archive, on your Desktop with logs, names and IPs masked) and send it with what happened: class, level, place, what you expected.

## Licence
GPL v2 (TrinityCore and derivatives). Source: see SOURCE.txt. Credits: NOTICE.txt. No Blizzard files are included.
