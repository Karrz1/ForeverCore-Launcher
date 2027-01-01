# ForeverCore Launcher

The launcher of the WoW Forever Bots repack. It starts and stops your own server, connects the game to it (or to a friend's server), sets up
bots and server settings, makes backups and updates the repack. It runs on Windows, Linux and macOS (Apple silicon) and is written in C#
with Avalonia and .NET 10.

This is an unofficial fan project. It is not made or endorsed by Blizzard Entertainment, and World of Warcraft is their trademark. No game
files are in this repository, and you need your own copy of the game.

## Just want to play?
Download the repack from the [releases page](https://github.com/Karrz1/Karrz-playerbots-wow-forever/releases). The launcher is inside. That
page is the only official download: a launcher from anywhere else, a fork of this repository included, is not ours and we can't vouch for it.

## Build
You need the .NET 10 SDK or newer.

    dotnet build
    dotnet test
    dotnet run --project src/WowForeverLauncher.App

One program file for Windows (use `linux-x64` for Linux):

    dotnet publish src/WowForeverLauncher.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish

[BUILD.md](BUILD.md) explains how to build a whole Linux, macOS or Windows repack. For the signed Mac app see
[tools/mac/README.md](tools/mac/README.md). Some parts that start the native Mac game are not in this repository, so your own Mac build can't
do that; [this page](src/WowForeverLauncher.Core/Resources/mac-client/README.md) says which and why.

## Where things are
| Folder | What is in it |
|---|---|
| `src/WowForeverLauncher.Core` | All logic, no user interface |
| `src/WowForeverLauncher.App` | The launcher program (Avalonia) |
| `src/WowForeverLauncher.Trust.WinePrefix` | Optional certificate trust for a Wine folder |
| `tests` | xunit tests. They never touch a real server or game |
| `tools/repack` | The PowerShell scripts, documents and settings that go into the repack, and the scripts that build it |
| `tools/art` | Draws some of the launcher's pictures |
| `docs/crossplatform.md` | How the launcher works, in detail |

## Related repositories
- [ForeverCore](https://github.com/Karrz1/ForeverCore): the server
- [Karrz-playerbots-wow-forever](https://github.com/Karrz1/Karrz-playerbots-wow-forever): the repack's downloads, and the place for bug reports

## Safety
- The launcher works with its own server and with servers you choose to join. It writes that server's public login key into the running
  game's memory and doesn't change the game's program.
- To join a server it installs that server's certificate on your PC and adds a line to the hosts file. It asks first, and both can be undone.
- Never post a join code, password or log with your address in it in a public issue.

## Help and licence
[CONTRIBUTING.md](CONTRIBUTING.md) says how to send a change. The launcher is free software under the
[GNU General Public License, version 2](LICENSE) or (at your option) any later version. It comes with no warranty. Parts by others are listed
in [CREDITS.md](CREDITS.md).
