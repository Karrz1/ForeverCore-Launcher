# The launcher on macOS (Apple Silicon)

The launcher is a native arm64 program, and so is the game it starts: the **Mac client** (`World of Warcraft.app`, a universal arm64 + x86_64 program from Battle.net) runs by itself, no Wine and no Rosetta. The default launch command is therefore empty ("Mac client (native)", the first preset). A **Windows client** (`Wow.exe`) is still possible under Wine: the presets *Windows client under Wine (Homebrew / Gcenx wine-stable)*, *... under CrossOver*, *... under Game Porting Toolkit* and *... under Whisky* appear when that runner is installed; the Intel Wine builds are started through `arch -x86_64` (Rosetta 2). Settings, logs and data keep the Linux places: `~/.config/forever-launcher`, `~/.cache/forever-launcher`, `~/.local/share/forever-launcher`.

## Build

The files that prepare the native Mac game are not all in this repository: see [which and why](../../src/WowForeverLauncher.Core/Resources/mac-client/README.md). Without them `build-app.sh` stops; with `ALLOW_NO_MAC_CLIENT=1` it makes an app that can do everything except start the native Mac game.

```
tools/mac/build-app.sh                  # publish/mac/WoW Forever Launcher.app, signed (ad hoc)
tools/mac/build-app.sh -o /some/folder  # elsewhere
tools/mac/build-app.sh --no-sign        # without the signing step
```

The script needs the .NET 10 SDK (or newer), `sips` and `iconutil` (both part of macOS). It publishes the application project as one self-contained `osx-arm64` program (the `.sh` desktop-entry files of the Linux publish are left out), makes `forever-launcher.icns` from `Assets/forever-launcher.png`, writes `Contents/Info.plist` (bundle id `com.wowforever.launcher`, macOS 13 or newer) and signs the bundle. `VERSION=1.2.3 tools/mac/build-app.sh` sets the version in `Info.plist`.

Publishing by hand gives a bare program without icon: `dotnet publish src/WowForeverLauncher.App -c Release -r osx-arm64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish`.

## Sign

```
tools/mac/sign-launcher.sh                        # the app that build-app.sh made
tools/mac/sign-launcher.sh /path/to/WowForeverLauncher        # a bare program
tools/mac/sign-launcher.sh "/path/to/WoW Forever Launcher.app"
SIGN_IDENTITY="Developer ID Application: Your Name (TEAMID)" tools/mac/sign-launcher.sh ...
```

It signs with the hardened runtime and `forever-launcher.entitlements`, removes the download quarantine flag and checks the result. Without `SIGN_IDENTITY` the signature is ad hoc: free, valid on this Mac only. Sign again after anything replaced the file (the launcher's own update, a copy that lost the signature): an arm64 program without a valid signature is killed at start.

The entitlements: the four that .NET needs under the hardened runtime (`allow-jit`, `allow-unsigned-executable-memory`, `disable-library-validation` because the single-file program unpacks its native libraries at start, and `allow-dyld-environment-variables`), and `com.apple.security.cs.debugger`. The debugger entitlement is **only needed for a Windows client under Wine** (see below); the native Mac client does not use it. It stays in the file because it is harmless: it grants nothing until the user has allowed Developer Tools access.

## First start (Gatekeeper)

A program from a download carries the quarantine flag and an ad-hoc signature is not trusted by Gatekeeper: "cannot be opened because the developer cannot be verified". Remove the flag once:

```
xattr -dr com.apple.quarantine "/path/to/WoW Forever Launcher.app"
```

or, after the first refusal, press **Open Anyway** for it in System Settings > Privacy & Security. Building it yourself with `build-app.sh` never has the flag. Move a downloaded app out of the Downloads folder before the first start; from there macOS may run a temporary copy of it (App Translocation), and the launcher says so and closes.

## Playing with the Mac client (the default)

Nothing to set up: leave the launch command empty (or pick "Mac client (native)") and press PLAY. The game folder is the `_forever_` folder of the Battle.net install (`/Applications/World of Warcraft/_forever_`).

Blizzard's program is signed with the hardened runtime and without `get-task-allow`, so macOS refuses any other process its task port, even to root, and the login key could not be written into the game. The launcher therefore prepares an **isolated workspace**: the first time (and again after Battle.net updated the game) it creates a copy of the app in `~/.config/forever-launcher/clients/trials/<version>/workspace/World of Warcraft/`, stripped to arm64 and signed ad hoc without the hardened runtime but with the original's entitlements plus `get-task-allow`. The status line says *"Preparing the game workspace (one time)..."* meanwhile. Blizzard's app is never modified, so Battle.net's repair and update keep working.

No `sudo`, no `DevToolsSecurity` and no Developer Tools prompt are needed for this. If the key still cannot be set, the game was started outside the launcher or the workspace could not be prepared: close the game and press PLAY in the launcher (a game started by hand from Battle.net is the original, and cannot be patched).

## A Windows client under Wine (secondary)

Pick one of the "Windows client under ..." presets (Settings > Start game, or the setup wizard). Wine's own process is the game here, and it has to give the launcher its task port:

1. **Signed app.** Sign the launcher with `sign-launcher.sh` (the debugger entitlement) and run, once:

   ```
   sudo DevToolsSecurity -enable
   ```

   The first time the launcher looks into the game, macOS shows the **Developer Tools Access** prompt ("... wants to be allowed to analyze other processes"): enter your password and allow it. The setting stays until you disable it. Your user must be an administrator.
2. **Root.** Start the launcher with `sudo "/path/to/WoW Forever Launcher.app/Contents/MacOS/WowForeverLauncher"`. Its files then belong to root: prefer way 1.

The Wine build must be one that accepts being inspected: a Wine signed with the hardened runtime and not made for debugging can refuse the task port (Homebrew's and Gcenx's builds, CrossOver, Whisky and the Game Porting Toolkit were not checked here).

## Not verified

Nothing in this folder was run against the real game, Wine or a server: the app builds, `codesign --verify --deep --strict` passes, `Info.plist` lints, and the program starts under the hardened runtime. The behaviour of the prepared copy, the Developer Tools prompt and each Wine build have to be tried on a Mac with the game.
