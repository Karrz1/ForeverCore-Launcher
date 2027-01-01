# Sending a change

- One fix or feature per pull request, against `main`. Say what was wrong, what you changed and how you tried it.
- `dotnet build` and `dotnet test` have to pass. Add a test for a bug when you can.
- New texts go in the English table first. Say so when you have no translation; don't guess one.
- Keep the texts plain: the reader is a player, not a programmer.
- Changes to the login key code (`src/WowForeverLauncher.Core/Keys`), certificates, the hosts file or joining a friend's server get a closer
  look, because a mistake there can hurt a player.
- No game files, no pictures from the game, no passwords, keys, addresses or join codes, in tests either.
- By sending a change you agree that it is published under GPL-2.0-or-later, and that you have the right to do so. Name the source and its
  licence when a part is not your own.

Bugs and wishes: [issues of the repack](https://github.com/Karrz1/Karrz-playerbots-wow-forever/issues). A security problem that could harm
players does not belong in a public issue: use "Report a vulnerability" on this repository's Security tab.
