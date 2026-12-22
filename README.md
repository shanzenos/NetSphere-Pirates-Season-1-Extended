# S4 League Season 1 Server Emulator
## Custom Gamemodes & Features Branch
Based on WTFBlub's original version of his season 1 Patch 26 Server Emulator: https://github.com/wtfblub/NetspherePirates

This is a modified version of the main project which is designed to be used with the [S4 Mod Framework EX system](https://github.com/shanzenos/S4-Mod-Framework-EX), allowing for major game changes like botmatches, engine improvements & new game modes.

Special thanks for VV, JuanCMC, Santana5322, Berkan & Wizzardo for helping contribute to the main codebase.

Currently available custom features & game modes:
- Gun-game game mode (customizable)
- Botmatch support in all game modes (customizable)
- Infection game mode (WIP)
- Client & plugin logger
- Quick login plugin
- Admin console

With many more to come, if you want to create your own plugins feel free to PR the [S4 Mod Framework EX](https://github.com/shanzenos/S4-Mod-Framework-EX) and this server branch as needed. Documentation for creating & configuring these can be found below.

[Server Documentation: Custom Game modes & Features](https://github.com/shanzenos/NetSphere-Pirates-Season-1-Extended/wiki/Custom-Game-modes-&-Features)


Here's a quick overview of what's working in the base game, for a more detailed breakdown please refer to the issues tab.
* Deathmatch, TouchDown, BattleRoyale, Captain, Arcade & Chaser game modes are all working
* General gameplay during matches working fine
* Shop, inventory & character system
* Room management & match settings working fine
* Working P2P implemenation


Tutorials, Documentation & Resources are here within the project's wiki:
[Netsphere Pirates S1 Extended Wiki](https://github.com/shanzenos/NetSphere-Pirates-Season-1-Extended/wiki)

Requirements: 
* [MySQL](https://www.mysql.com/) or SQLlite
* [C++ 2015 Redist](https://www.microsoft.com/en-us/download/details.aspx?id=48145) for the game client
* [.NET Framework 4.6](https://www.microsoft.com/en-us/download/details.aspx?id=48130) for the server

Optional:
* [AIO repack](https://github.com/abbodi1406/vcredist)
* [Game Client (Patch 26(EU v1120)](https://archive.org/download/s4lgameclientarchives/S4%20League%20Game%20Client%20Archive/%28MAIN%29%20Season%201%20-%20Patch%2026%28EU%20v1120%29/FumbiClient.7z)
