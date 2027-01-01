# Forever Launcher (cross-platform)

Avalonia 12 / .NET 10 launcher for the WoW Forever client and server. It runs on Linux, Windows and macOS and replaces the earlier WinForms launcher. It targets .NET 10 (LTS) on purpose: .NET 11 needs an x86-64-v2 CPU (SSE4.2, POPCNT) and does not start on older ones. The Linux package bundles PowerShell 7.6 LTS (.NET 10) for the same reason; the macOS package is Apple silicon only and keeps 7.7.

## Build and run

```
dotnet build
dotnet test
dotnet run --project src/WowForeverLauncher.App            # add --play to start the game at once
```

Projects:

| Project | Role |
|---|---|
| `src/WowForeverLauncher.Core` | All logic, no UI: key patching, game launching, server control, certificates, hosts file, tunnel, bots, client discovery, localization (EN/RU) |
| `src/WowForeverLauncher.App` | Avalonia UI in the original launcher's look (skin, main window, server, hosting, join, bots, game settings, untested builds) |
| `src/WowForeverLauncher.Trust.WinePrefix` | Optional certificate-trust provider for a Wine prefix. Not referenced by the core |
| `tests/WowForeverLauncher.Core.Tests` | xunit tests (fake processes, ports, files; nothing touches the real server) |

Settings live in `~/.config/forever-launcher/settings.json` (`%APPDATA%\forever-launcher` on Windows), logs in `~/.cache/forever-launcher/launcher.log`.

## How the game is started on Linux

The core knows nothing about Wine, Proton or any other layer. The player configures a **launch command** (settings: `LaunchCommand`, `LaunchEnvironment`, `GameProcessName`) with these placeholders:

`{exe}` full path, `{exeName}` file name, `{gameDir}` game folder, `{args}` the game's arguments.

An empty command runs the executable directly. The main window offers presets (`Settings/RunnerPresets.cs`, App layer only) that merely fill the two fields: Wine, Proton (Steam), umu-launcher, or custom.

After starting the command, the launcher looks for a process whose own program is the game executable (`/proc/<pid>/comm` or the file behind `/proc/<pid>/exe`). Wrappers that only carry the game path in their arguments are ignored.

## The login key patch

The client verifies the server's `SMSG_ENTER_ENCRYPTED_MODE` signature with a public key from a table of 12 records it builds in private memory when the player logs in. The launcher finds that table (`KeyTable`) and writes the server's Ed25519 public key into the record of the configured region group (`KeyPatcher`), re-applying it if the client restores the table. It follows the 0.1.36 original:

- A table is written only when it passes the full layout check, there is exactly one, and it is in anonymous read/write memory. A block that passes only the numbers check (records 1-12 in a row) is never written: the game also holds a table of function pointers with the same numbering, and writing there breaks the game. File views are never touched, and the game's watchdog (`Wow_loader.dll`) crashes the game about 40 s after the image is modified. Under Wine/Proton (`WineDetector`: always on Linux) the same look-alike table sits in shared memory with no file behind it (Wow.exe's own mapping); writing it, even with the bytes put back later, made the watchdog crash the game about 30 s after launch (0xC00000E5 "Security Crash", 2026-11-30), so it is never written: the key waits for the private table the game builds when Log in is pressed.
- Backup (`KeyAnchorSearch`, `key-anchors.txt` next to `settings.json`): every time the full check finds the table, the game's own region keys are remembered. When a new client build changes the table layout, the remembered keys are searched and the key is written into the one record that can be proved. A crash with an access violation soon after a backup write switches it off (`key-anchors.txt.off`).
- Certificate key mode (`CertKeys`): clients from build 70425 keep the 12 keys in certificates, unaligned. When there is no table and no key block, every copy of the known keys in private memory becomes the server key and is kept. The keys built into the launcher are used when no key file exists. The written copies are re-read 4 times a second (`CertCheckInterval`); the full memory search runs every 2 s (`CertScanInterval`) only for 3 minutes after certificate key mode started or a new copy was written (`CertFastDuration`: login, a realm change), then every 10 s (`CertSlowScanInterval`) on 2 threads, so a player in the game does not see a busy CPU.
- `KeyScanWriter` appends diagnostics (no key bytes) to `keyscan.txt` when no table shows up after about 20 s and 60 s.
- On Linux the launcher writes `/proc/<pid>/mem`. With `kernel.yama.ptrace_scope = 1` that is allowed for descendants only, so the launcher makes itself a **child subreaper** (`prctl(PR_SET_CHILD_SUBREAPER)`): whatever the launch command leaves orphaned is adopted by the launcher and stays writable. A game started by hand, outside the launcher, cannot be patched without root.
- On Windows the same code uses `ReadProcessMemory`/`WriteProcessMemory`.

## Certificates

The client needs to trust a CA whose name constraints permit only `actual.battle.net`. `WowForeverLauncher.Core.Certificates` generates the CA and server certificate without openssl and trusts the CA through a pluggable `ICertificateTrust`: the Linux system store (`update-ca-certificates`, `update-ca-trust` or `trust`), the Windows machine store, or, optionally, a Wine prefix (`WowForeverLauncher.Trust.WinePrefix`). Hosts entries go through `IHostsFile` (pkexec on Linux, retries and elevation on Windows).

## Friends: host and join (`WowForeverLauncher.Core.Tunnel`, `WowForeverLauncher.App/Hosting`, `WowForeverLauncher.App/Join`)

A host turns hosting on in the host window and gets a **join code** (`WFB-XXXXX-...`, `JoinCode`, versions 1 address / 2 tunnel / 3 all ways; the same wire format as the original). **Turn on** sets up the way picked under **Connection**. The default, Automatic, sets up every way at once: the servers listen on every card and the realm hands out the address (`HostForOthers`), the router ports 1119, 8081, 8085 are forwarded through UPnP (`WowForeverLauncher.Core.Net.Upnp`, a small SSDP + SOAP client, no OS helper), this PC's Radmin VPN / ZeroTier / Tailscale / Hamachi address goes into the code, and a Cloudflare quick tunnel is the backup. The other choices set up the tunnel, port forwarding or the shared network alone.

- The tunnel is a hidden copy of the launcher (`--tunnel-host`, `TunnelHost`) that runs `TunnelBridge` (token-checked WebSocket relay to the local game ports) and the pinned, SHA-256-checked `cloudflared` (`CloudflaredInstaller`, one binary per OS and CPU). Its state is `config/tunnel-host.txt`; the stop file is `config/tunnel-host.stop`.
- `HostState` keeps the way, the code and the mapped ports in `config/friends-launcher.txt` (the original's file); `HostingState` (`hosting.json`) keeps what the window's second page edits.
- **Join a friend** (`JoinResolver`) tries the home network address, the internet address, the tunnel and the shared network, in that order. A way counts only when the host's login port sends the CA named in the code (limited to `actual.battle.net`, signer of the server certificate); the player is asked once before that CA goes to the certificate store, and removing the server takes it out again. A tunnelled server is played through `TunnelJoin`, which listens on 127.0.0.1:1119/8081/8085.
- **Connection choice** (0.1.37): the host window's row of four buttons Automatic / Cloudflare tunnel / Port forwarding / Shared VPN (`HostPick`, saved as `pick=` in `friends-launcher.txt`; without a server folder of this PC only the tunnel is offered) decides what the next Turn on sets up; it can change only while nothing is on. The folders, certificate and hosts page moved to the **Settings...** button. Before the tunnel starts, `CloudflaredEdge` checks a TCP connection to `region1/region2.v2.argotunnel.com:7844`. The host process restarts cloudflared with `--protocol http2` when no connection registers within 20 s (QUIC over UDP is often blocked), writes cloudflared's output to `tunnel/cloudflared.log`, and `TunnelHost.WaitReadyAsync` shows what the tunnel is doing (`tunnel.wait.*`) and ends after 75 s with cloudflared's last error. `TunnelState` carries `proto=` and `started=` besides the original's keys.
- **zapret, GoodbyeDPI, ByeDPI, SpoofDPI** (`Core.Net.DpiBypass`, `DpiStrings`): these change secure connections on the network card, so the game works against this PC's own server but fails (BLZ51901016, "SSL Handshake failed") against another PC's. The host window names a running tool once when Turn on is pressed; PLAY to another PC's server asks before it starts the game.

## The original's look (`src/WowForeverLauncher.App/Skin`)

The UI reproduces the original WinForms launcher: bitmap art, golden frame, same layout and colours. The art (`Assets/Art/*.png`, drawn by `tools/art/gen_art.py`) is cut into states exactly as the original cut it (`ArtSheet`: 96x32 button states drawn nine-sliced with a 9 px cap, 150x72 tab states, 40x40 icons, 264x82 play states, 26x26 window-button cells, 24x24 check cells).

| Piece | Role |
|---|---|
| `SkinPalette` | the original's colours and the two looks: `slate` (blue, Alliance, default) and `ember` (red, Horde); `SkinPalette.Set` switches, `Look` in `settings.json` remembers |
| `SkinFonts` | Segoe UI / Segoe UI Semibold / Consolas as fallback lists (`Segoe UI, Open Sans, Noto Sans, ...`); no font is shipped. Sizes are the original's points drawn at 96 dpi (`Px(9)` = 12 px) |
| `FButton` (`BtnKind` Nav, Small, Play, Win), `TabButton`, `PlayButton`, `WinButton`, `FCheck`, `Lamp`, `OutlineText` | the original's custom controls, drawn at design size with the original's black text outline |
| `ForeverWindow` | base class of every window: borderless, framed by the window art (`ArtName` `window` 840x652 or `setup` 680x520) and logo, draggable header, minimize and close buttons, optional EN/RU buttons (`ShowLanguageButtons`), Alt+F4. XAML content is laid out in original coordinates at `DesignWidth` x `DesignHeight` (a `Canvas` is the usual content) and scaled by `UiZoom` |
| `UiZoom` | the original's Zoom.cs: scale 1.2 at most, never below 1, shrunk so the main window fits 96% x 94% of the work area |
| `Theme.axaml`, `ThemeResources.axaml` | global styles: Fluent palette in the original's colours, art buttons/check boxes (`Button`, `ToggleButton`, `CheckBox`), classic scroll bars, dark text boxes, combo boxes, lists, tabs, tool tips. Windows that are not `ForeverWindow` get the dark brown background and these controls without edits |

The language is `Localizer.Current` (EN, RU, and FR/ZH/KO from the players' string files), kept in `settings.json` (`Language`); `ForeverWindow.SetLanguage` switches it for all open windows. The gold toast over the game's login screen (`LoginNote`) was removed in 0.1.39.

### Main window tabs

`MainWindow` keeps the original's five tabs. NEWS and PATCH NOTES show the project's GitHub releases (`WowForeverLauncher.Core.News`: `ReleaseFeed` parses and cleans them, `ReleaseFeedClient` fetches them through an injectable `HttpClient`, caches the last page in `releases-cache.json` next to `settings.json` and writes `client-builds-latest.txt`). SERVER (`ServerTab`), AI BOTS (`AiBotsTab`) and SETTINGS (`SettingsTab`) are controls of their own, given to the window like this:

```csharp
window.SetTabContent(TabId.Server, new MyServerTab());   // any Control, laid out in a 420 x 354 design-unit body
```

A control may implement `ITabContent` to hear about tab selection, language changes and settings changes. Every tab is built; nothing interim is left.

### The play button

`Main/MainWindow.Play.cs` follows the original's `DoPlay` step by step: the game folder (saved, found in the background at start, or picked once; `GameFinders`, `GameFolderPicker`), a game that already runs (`RunningGame`, any process of the machine), the login server's hosts problem (`LoginCheck.UnresolvedLoginName`, `HostsMissingDialog`; also watched every 10 s while the server starts), the "server offline" question, a friend's server whose CA this PC does not trust (`HostCaCheck`), the hosts line (`IHostsFile`, asked first), the login self-test (`LoginCheck`), the friend's tunnel (`PlaySession.Tunnel`; this PC's own server is stopped first, asked), the game's config with the launcher's language (`ClientLanguages.ForLauncherLanguage`), the add-ons, the build checks (`BuildCatalog`: untested builds, other builds), and last the game and the key patcher. The status lamps probe the login port with the TLS handshake the game makes (`LoginPortProbe`), a tunnelled server through the host's own report.

`MainStrings` holds the texts of these flows (the original's `login.check.*` and `hosts.*` keys; a `.linux` twin replaces a text that names Windows). A `discord-link.txt` in the config folder (first line starting with https://) shows the Discord card.

`docs/reference/` holds screenshots of the original (every tab, EN/RU, both looks, the start form, the toast) and side-by-side comparisons with this UI.

## Updating the launcher itself

A launcher without a server package next to it updates itself (`WowForeverLauncher.Core.Update.SelfUpdate`, same rules as the original): the newest GitHub release must carry the program of this platform (`forever-launcher-linux-x64`, `forever-launcher-win-x64.exe`, ...) and `<program>.sig`, an RSA-SHA256 signature made with the release key the original launcher verified with (public half in `SelfUpdate.ReleasePublicKey`). A release without the `.sig` is never installed. The program is new when its SHA-256 (the asset digest, else a `<program>.sha256` asset) differs from the running one. Install: download, verify, rename the running program to `.old`, move the new one in (executable bit kept on Linux), start it, close; the new program deletes the `.old` file. Only a single-file published program updates itself; a build started with `dotnet run` never does. The check follows the "check for updates" setting and the UPDATE button installs it.

Update button, nothing new: when the release check ran and found nothing newer (no newer package, no newer signed program), the SERVER tab's Update button says "you already have the newest version (x)" and asks nothing, stops nothing, opens nothing (`MainWindow.NothingNewVersion`). The launcher reopens only after a real self-update: `SelfUpdate.InstallAsync` starts the new program only after `Replace` swapped it in, and an old `.old` file left behind triggers nothing.

## AI bots, bot count, realm type

`WowForeverLauncher.Core.Bots` holds the logic of the AI BOTS tab, the Bots window and the Realm type window; `WowForeverLauncher.App/Bots` and `Tabs/AiBotsTab` are their UI.

- **AI bots**: tiers (`AiTiers`, overridable by the repack's `models.txt`: `tier = model | GB | video memory GB | workers` and, since 0.1.36, `extra = model | GB | VRAM | workers | note | note in Russian` lines for the Model list), the saved choice (`ai-bots.txt` in the launcher's `ai-bots` folder: tier, model, workers, swearing, models this launcher pulled), Ollama (found on PATH or installed from the official release archive on Linux; the Windows installer is checked by its Authenticode signer), models by Ollama's HTTP API, a Python for the bridge program (a venv of the system `python3` on Linux, python.org's embeddable zip on Windows) and the bridge program's supervisor. The Model list takes any Ollama model name (`AiTiers.ValidModel`).
- **AI service** (`AI service...` button of the AI BOTS tab, `AiServiceWindow`; since 0.1.37): who answers for the bots, kept as `service`, `apiurl`, `apimodel`, `remoteurl` in `ai-bots.txt` (`AiService`, `AiServicePick`). **This PC** is the default. **Another PC with Ollama** (`remote`, address with port 11434 when none is given, `AiService.NormalizeRemote`): the tiers and Model list work as on this PC, but the models are listed and pulled through that PC's `/api/tags` and `/api/pull` (`OllamaClient` made per address by `AiBotsServices.RemoteClient`); nothing is installed or started here for Ollama, the bridge program gets `--url <address>/v1`, the realm gets `Playerbot.ChatModel.Host/Port`, and the tab watches that PC every 10 s (`/api/version`, `/api/tags`, `/api/ps`; the AI BOTS box turns red when it stops answering: `AiBotsTab.Box`, `AiBox`). **My own AI service** (`api`, any OpenAI-style address, model, key): turning it on asks `GET <address>/models` once (`AiServiceCheck`, 10 s; no answer, 401 or 403 stops there) and writes `server/BotBridge/api.txt` (`AiApiFile`; the key is kept only there, mode 600 on Linux; a file the launcher did not write is never deleted). **My own program** (`program`): the bridge and its actions are turned on, our chat model is off and our program is not started. Remove models leaves another PC's models alone.
- **Bot count and master switch**: `BotCountSetting`, `BotSwitchSetting` write the plain `Bots.*` lines and `Playerbot.Enable` into the launcher's drop-in `worldserver.conf.d/zz-9-local.conf` (`LocalConfEditor`). `BotStartupChecks` (glue: `BotStartup`) migrates the old six numbers and picks Low on a PC under 16 GB when the launcher starts, and asks once per setting before a server start when the count is too big for the memory.
- **Realm type**: `RealmTypeSetting` writes `GameType` the same way.
- **Day and night speed** (Settings tab, own server only): `DayCycleSetting` writes `Forever.DayCycle.Speed = N` (1, 2 or 3; no line means 1) the same way; `Settings/DayNightWindow` is the window. One day takes 24, 12 or 8 hours; players can type `.time day`, `.time night` or `.time auto` for their own character. The server reads the speed at start, so a running server restarts when the window closes after a change.

## MySQL of the repack

When the server folder has a repack's MySQL beside it (`mysql/bin/mysqld` and `config/my.ini` next to `server/`), the SERVER tab shows a **MySQL** button under the others. It shows the state (running on the port from `my.ini`, stopped, port used by another program) and opens a window with Start, Stop and Restart and the tail of `mysql-data/mysql-error.log`. `Forever.Core.Server.MySqlController` does the work natively, like `Start-OurMySql` and `Stop-WoWForever.ps1`: only the mysqld of that folder counts, another program on the port is reported and never touched, and a stop goes through `mysqladmin -u root shutdown`. Stopping or restarting while the game servers run asks first. A server folder without that MySQL (the database is the player's own) shows no button. Start server (the SERVER tab, the console menu, the start at launcher open) checks MySQL first: when the repack's MySQL is down it asks "Start MySQL too?"; Yes starts MySQL, waits until it answers, then starts the servers; No starts the servers alone. Nothing is asked when MySQL already runs or another program holds its port.

## AI bots choice in a package

In a repack package (a `repack` folder beside the server folder) the AI BOTS choice is also written to `config/ai-bots.txt` (`PackageChoice`), because the package's `BotChat.ps1` reads it from there when the server is started from the menu or by the auto-restarter. Beside `on`, `model`, `workers` and `swearing` the copy has:
- `service=` (ollama, remote, api, program) and, for Ollama on another PC, `bridgeurl=` (the address the AI program gets with `--url`). The player's own AI service needs nothing more, the program reads `server/BotBridge/api.txt` itself. Only the player's own program is written as `on=0`: nothing of ours is started for it.
- `python=`, `ollama=` and `home=`: the Python and the Ollama the launcher set up in its own data folder, and the folder whose `program.log` the launcher shows. `BotChat.ps1` uses them before its own default places.
- `config/bot-chat.txt` is copied from the launcher's marker when the launcher installed Ollama, so the stop script shuts it down with the realm.

For Ollama on another PC and for the player's own AI service `BotChat.ps1` starts the program but no Ollama. The bridge program is looked for in `repack/bot-bridge` too.

## Settings of the earlier launcher

On the first start without a `settings.json` of its own, a launcher that sits in a repack package (a `repack` folder beside it) copies the old launcher's `config` folder: `launcher-settings.txt` (tray, check for updates, start the server, look, language, the bot warning), `launcher-servers.json` (the friends' servers with their certificate hash and tunnel, and the chosen server), `server.json` (the player's own server), `client.txt` (the game folder), `ai-bots.txt` and `bot-chat.txt` (the mark of an Ollama the old launcher installed, which then runs only while the server runs). Nothing in the old folder is changed, the first-run wizard is skipped, and the first status line says what moved over (`LegacyLauncherImport`).

## Checks before anything is set up

`PackageCheck` tells the player once, in plain words, and closes the launcher (an install from such a place stops later or ends with an empty world database):
- **Temporary folder:** the launcher runs from the system's temporary folder, which happens when it is opened from inside the archive.
- **Incomplete package:** `repack/package-files.txt` lists every file of the package with its size. A package that was never installed (no `secrets/first-login.txt`) and has no database yet (no `mysql-data`) is checked against it, and files that are missing or short are named. The launcher program itself is not checked.
- **Path the install refuses:** a package that still has to be installed sits in a folder the install would reject: on Windows a path with white space (the server scripts cannot run there), on Linux a path with letters other than plain English ones (MySQL cannot open it; spaces are fine there).

## Installing from the launcher

A package that was unpacked but never installed (`PackageCheck.NeedsInstall`: `repack/install.ps1` and MySQL are there, `HasOwnServer` is false) is installed from the launcher on every system, with the same script as `Install.cmd` / `Install.sh`:
- **Where it shows.** The first choice of the Welcome form becomes **Install my server** (`WelcomeWindow`; Back from the install shows the form again). The realm card says *Not installed*, its button is **Install**, the line at the bottom tells the same and PLAY is greyed (`MainWindow.NeedsInstall`; the Server tab's Start server and Auto-restart are greyed too). The card's button is also the way back for a player who closed Welcome or chose Join first.
- **The window** (`Setup/InstallWindow`). *Ready*: the package folder, the game folder (found by `GameFinders`, judged by `GameDirectoryFinder.Evaluate`; Browse picks another; Install stays off while the build is not one the server accepts), the free room (`DiskSpace`: about 50 GB are needed while the game data is built) and what will ask for rights. *Running*: the 8 steps of `install.ps1` as it announces them (`[n/8] title`), a bar, the last lines it printed, Cancel (asks first). *Done*: Create account (`CreateAccountWindow`) and Close. *Failed*: the step and the script's own reason (`Install stopped: ...`), Try again, Open log (`repack/install.log`). Cancelling returns to *Ready*: the steps that are done stay done.
- **How it runs** (`Core/Setup/InstallRunner`). Linux and macOS start `bash Install.sh -Gui -Client <game folder>` (it makes the programs executable, takes the macOS quarantine mark off and starts the package's PowerShell); Windows starts `powershell.exe -File repack\install.ps1 -Gui -Client <game folder>`. `-Gui`: nothing is asked and nothing waits for a key. stdout and stderr are read line by line; cancel kills the process tree. The result is *Finished* only when the script exits 0 **and** the package has its own server (`secrets/first-login.txt` is written last).
- **Rights.** `install.ps1` runs as the normal user on every system, so the database, the servers and the game data belong to the player and the normal Stop and Update buttons work. The steps that need more rights ask for them one at a time: `make-certs.ps1` (the certificate store and the hosts line: Windows runs `trust-certs-windows.ps1` in a hidden administrator process, one UAC prompt, its text comes back through a file; Linux pkexec or sudo; macOS the password window) and, on Windows only, `install-addon.ps1` when the game folder is protected (an elevated copy, only after access was denied). `Invoke-AsRoot` in `platform.ps1` is the one helper (it returns 1223 when the Windows prompt was refused).
- **After it.** A finished install saves the game folder and sets `SetupDone`, so the first-run wizard does not ask again.

## Publish and icon

```
dotnet publish src/WowForeverLauncher.App -c Release -r linux-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

Publish the application project, not the solution (the single-file options do not apply to libraries and tests). On Windows (`-r win-x64`) the icon is embedded in the exe (`ApplicationIcon`). An ELF program on Linux cannot carry an icon: `publish/` also holds `forever-launcher.png` and `install-desktop-entry.sh`; run the script once to get the menu entry, the icon in the file manager and the taskbar (the window class `WowForeverLauncher` matches `StartupWMClass`). The window itself always shows the icon at run time.

## macOS (Apple Silicon)

The launcher runs natively (`-r osx-arm64`, `tools/mac/build-app.sh`, `tools/mac/README.md`). Settings, logs and data use the same `~/.config`, `~/.cache`, `~/.local/share` places as on Linux.

- **Game.** The client is the native Mac program of the Battle.net install (`ClientLayout.MacExe`: `World of Warcraft.app/Contents/MacOS/World of Warcraft`; the build is read from its `Info.plist`, else from `.build.info`). The launch command is empty. Blizzard's program is hardened and without `get-task-allow`, so macOS refuses its task port. The launcher prepares an isolated workspace (`~/.config/forever-launcher/clients/trials/<version>/workspace`) that holds a copy of the app stripped to arm64 and signed ad hoc without the hardened runtime but with the original's entitlements plus `get-task-allow`. The workspace is rebuilt when the original changes. With that, `MacProcessMemory` (Mach: `task_for_pid`, region walk, `mach_vm_read_overwrite`/`mach_vm_write`) needs no root and no prompt. The original is never modified.
- **Windows client under Wine** (`WineDetector.GameUnderWine` is true only for a Wine process; `MacGameProcessFinder` matches Wine's loader by its arguments, since Wine does not rename its process): the launcher needs `task_for_pid` through root or the `com.apple.security.cs.debugger` entitlement (`tools/mac/sign-launcher.sh`, `sudo DevToolsSecurity -enable`), and a Wine build that is not hardened.
- **Process and port code.** `MacProcessTree` (libproc, `sysctl KERN_PROCARGS2`), `UnixServerController` (the Linux controller, now shared; the server console is a named pipe because macOS has no `/proc/<pid>/fd`), `MacPortInspector` and `MacPortOwner` (`lsof`).
- **Certificates and hosts.** `MacKeychainTrust` puts the CA into the System keychain (`security add-trusted-cert`), `Trust.WinePrefix` adds it to Wine prefixes (default, CrossOver, Whisky); the hosts file is written through `osascript ... with administrator privileges` (`OsascriptHostsWriter`, fixed script, SHA-256-checked staged file, DNS cache flush). One password dialog each.
- **Other.** cloudflared comes from the pinned `.tgz` (two SHA-256 values); Ollama from `ollama-darwin.tgz`, Python from Homebrew (`brew install python`); hardware probe through `sysctl` (Apple Silicon: unified memory counts as video memory); the self-update re-signs the new program ad hoc (`MacProgramSigning`) and records the release in `self-update-installed.txt`; `PackageCheck` also reports App Translocation, a read-only disk image and a quarantined package.
- **Not verified here** (no server, no login): that the native client trusts the System keychain for the friend's CA, that the login key table sits in ordinary private memory of the native process (`Core/Keys` was not changed), that Wine builds allow `task_for_pid`, and the whole flow with a real realm.

## Origin

The launcher is a rewrite in .NET 10 (Avalonia 12) of the original WinForms launcher, which was removed from the tree once the port reached parity.
