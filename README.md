# Shogun Showdown mods

BepInEx 5 plugins for Shogun Showdown (Unity 2021.3, Mono). Built and tested on macOS (soon to be tested on Win10/11 & Debian/Arch/Fedora Linux.)

| Mod | What it does | Settings (`BepInEx/config/`) |
|---|---|---|
| CoinMultiplier | Multiplies coins picked up (x1.0 to x5.0). Adds a fully responsive slider with label to the pause menu. | `com.flargington.shogunshowdown.coinmultiplier.cfg` |
| DevMode | Turns on the game's built-in developer mode (hotkeys H, K, N, M, T, R, Q and the C panel). Off until you set `Enabled = true` in its config, since the hotkeys are single-key cheats that can change your save. | `com.flargington.shogunshowdown.devmode.cfg` |
| Performance | Filters routine Unity logging, caps the frame rate (with VSync off) and turns off anti-aliasing. | `com.flargington.shogunshowdown.performance.cfg` |
| WeaponRebalances | Per-weapon starting cooldown, damage and upgrade slots, the cooldown each enchantment adds, and the maximum cooldown. Enemies keep the game's damage, and tiles in a saved run keep their saved stats. Replaces WeaponCooldowns: delete `WeaponCooldowns.dll` from `BepInEx/plugins` if you have it. | `com.flargington.shogunshowdown.weaponrebalances.cfg` |

Each config file is created the first time the game starts with that mod installed. Edit it with the game closed; changes apply on the next launch. WeaponRebalances adds each enchantment's setting the first time that enchantment is offered in a run.

## Requirements

- Shogun Showdown installed through Steam
- [BepInEx 5](https://github.com/BepInEx/BepInEx/releases) for your platform, installed in the game folder and launched once so it creates `BepInEx/plugins`
- [.NET SDK](https://dotnet.microsoft.com/download) 8 or newer, only for building from source (`brew install dotnet` on macOS, `winget install Microsoft.DotNet.SDK.8` on Windows, your distro's `dotnet-sdk` package on Linux)

## Installing

Download the zip (or the DLL for each mod you want) from [Releases](https://github.com/tristaaaa/shogun-showdown-mods/releases), copy the DLLs into the game's `BepInEx/plugins` folder and restart the game. The DLLs are the same for every platform.

## Building

Building compiles each mod against the game's DLLs and BepInEx's core DLLs, then copies it into the game's `BepInEx/plugins` folder.

macOS and Linux:

```
./build.sh                   # build all mods
./build.sh WeaponRebalances  # build one mod
```

Windows (or any platform):

```
dotnet build -c Release                   # build all mods
dotnet build WeaponRebalances -c Release  # build one mod
```

Restart the game to load the new builds. On Windows, close the game before building: Windows locks the mod files while the game is running, so changed mods cannot be copied in.

### Where it looks for the game

The game folder is found automatically in the default Steam library:

| Platform | Game folder |
|---|---|
| macOS | `~/Library/Application Support/Steam/steamapps/common/Shogun Showdown` |
| Windows | `C:\Program Files (x86)\Steam\steamapps\common\Shogun Showdown` |
| Linux | `~/.local/share/Steam/...`, `~/.steam/steam/...` or Flatpak Steam `~/.var/app/com.valvesoftware.Steam/.local/share/Steam/...` |

If the game is in another Steam library, point the build at the game folder (the one containing `ShogunShowdown.app` or `ShogunShowdown_Data`):

```
SHOGUN_SHOWDOWN_DIR="/path/to/Shogun Showdown" ./build.sh
dotnet build -c Release -p:GameDir="D:/SteamLibrary/steamapps/common/Shogun Showdown"
```

BepInEx's DLLs are taken from the BepInEx installed in the game folder. To build against a different copy, extract a BepInEx release into `downloads/bepinex/` next to this README. All of these paths are set in `Directory.Build.props`.

### Making a release

Commit and push first, then on macOS or Linux, with the [GitHub CLI](https://cli.github.com) signed in:

```
./release.sh 1.0.1 notes.md
```

This builds every mod and publishes GitHub release v1.0.1 from the pushed commit, with `notes.md` as the release text and the DLLs attached one by one and as a zip.

## Screenshots

| Mod | Image(s) |
|---|---|
| CoinMultiplier | <img width="2056" height="1329" alt="Screenshot 2026-11-19 at 7 59 45 PM" src="https://github.com/user-attachments/assets/e7cf05fe-8827-45a0-bdc5-ac2a2c586b5c" /><br>(v1.0, when the max was 3x.) |
| DevMode | <img width="416" height="582" alt="image" src="https://github.com/user-attachments/assets/031f7c7b-e682-4242-98bb-1979c6b534f5" /><br><img width="2056" height="1329" alt="Screenshot 2026-11-19 at 8 32 21 PM" src="https://github.com/user-attachments/assets/f3d06fa5-149e-4398-8db8-d29bc147d4a9" /> |
| Performance | (The only visual difference affected is FPS)<br><img width="116" height="25" alt="Screenshot 2026-11-19 at 7 57 46 PM" src="https://github.com/user-attachments/assets/24506a83-8f59-4c4e-9837-311972e24c0b" /> |
| WeaponRebalances | <img width="984" height="521" alt="Screenshot 2026-11-19 at 8 01 43 PM" src="https://github.com/user-attachments/assets/3e7a39a0-f27c-4489-bd8e-0a9ca320ad2b" /><br>(Old .cfg formatting.) |
