# Credits

ForeverCore Launcher, copyright (c) 2026 Karrz (Karrz1), Ashendris, Revod and contributors. GPL-2.0-or-later.

## People
- Karrz (Karrz1): the launcher and the repack scripts
- Ashendris: the Linux and macOS versions, and the shared build scripts
- Revod: the work on the native Mac game that the Mac version builds on, the hook that gives it the server's key, and the
  certificate library (`Resources/mac-client`, `Client/Mac`, `tools/mac/build-trust.py`)
- StRaFIK: idea and mock-up of the GM rights window
- assistof: found out how the game reaches a server on another PC in the home network
- DadsMmoLab: Steam Deck notes that the Proton support follows
- Translations: Nekorasu77 (French), androidcuba (Spanish), y83800211 (Simplified Chinese), EgodPrime (Traditional Chinese), ionball (Korean)

## Code and data by others
| Part | From | Licence |
|---|---|---|
| Parts of the login key search (`Core/Keys/CertKeys.cs`) | [ForeverLauncher](LICENSE-ForeverLauncher.txt) by defexnicolas | MIT |
| `tools/repack/TactKeys.txt` | [wowdev/TACTKeys](https://github.com/wowdev/TACTKeys) (WoW.txt) | public list |
| Fonts in `Assets/Fonts` and `tools/art/fonts` | their authors, named in the OFL files next to them | SIL Open Font License 1.1 |
| Avalonia (NuGet package) | [AvaloniaUI](https://github.com/AvaloniaUI/Avalonia) | MIT |
| xunit (NuGet package, tests only) | [xunit](https://github.com/xunit/xunit) | Apache-2.0 |

The launcher can download cloudflared (Apache-2.0) and Ollama (MIT) from their own makers when you turn those features on. They are not in this
repository.

Credits for the server, the bots and the add-ons in the repack are in [tools/repack/NOTICE.txt](tools/repack/NOTICE.txt).
