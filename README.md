# SP2-Segrds-Mod

Two independent BepInEx plugins for the Windows Steam edition of SimplePlanes 2. Install either one or use them together.

| Plugin | Features | Default controls |
| --- | --- | --- |
| FlightHUD 0.1.2 | Flight instruments, a minimap, and separate cockpit and external HUD layouts | Click **HUD** for settings. Press `Numpad *` to show or hide the HUD. |
| AceCamera 0.1.1 | A chase camera with Rigid, Dynamic, and Velocity profiles | Cycle views past **Chase View** or click **CAM**. Hold **N** to follow the selected object. |

Press **Insert** to toggle the on-screen mod buttons. Drag the buttons to reposition them. If another plugin uses Insert, change `key_button` in each configuration file.

## Install or update

1. Close the game. In Steam, open the local files for SimplePlanes 2.
2. If BepInEx 5 Mono x64 is already installed, skip this step. Otherwise extract [BepInEx_win_x64_5.4.23.5.zip](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.5) alongside `SimplePlanes 2.exe`.
3. Copy the desired plugin files from the build output into `BepInEx\plugins\`. For updates, replace only the matching DLL. Keep a single copy of each plugin.
4. Start a solo flight. The mod buttons appear on the left by default.

Settings are stored under `%USERPROFILE%\AppData\LocalLow\Jundroo\SimplePlanes 2\` in `FlightHUD\flighthud.cfg` and `AceCamera\acecamera.cfg`.

To uninstall, close the game and remove the corresponding DLL from the plugins folder. Other plugins may still need BepInEx. With Ace Camera selected, removing the plugin restores Chase View on the tested desktop build. Reinstalling can restore Ace Camera if the saved preference is unchanged.

## Build from source

Requires the Windows Steam game files, PowerShell, .NET SDK 9 and the .NET Framework 4.8 targeting pack. Run from the repository root.

```powershell
.\build.ps1
```

Use `-GameRoot 'D:\SteamLibrary\steamapps\common\SimplePlanes 2'` for a custom install location. The script downloads the pinned BepInEx archive and verifies its SHA-256 on first setup. To build offline, pass `-LoaderZip` with the path to that archive. Game and loader assemblies are local build references.

The two plugin DLLs are written to `release\`. Use `-Install` to install both into the game. Keep the development test plugin out of your regular installation.

## Compatibility and testing

Tested in Fly Solo on SimplePlanes 2 0.7.10.102f with BepInEx 5.4.23.5. Game updates may change internal APIs. VR and multiplayer compatibility are unverified. Check server rules before using mods online.

For development, `.\build.ps1 -TestFlight` installs both plugins, launches the game, runs the solo test with the current craft, and exits. Use the default map with the HUD and minimap enabled. The game may save preferences and play statistics. Local screenshots and logs go under `_local\tests\`. See [test results](TESTS.md).
