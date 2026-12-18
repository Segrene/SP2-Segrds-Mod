# SimplePlanes 2 Mods

Plan a route with **FlightHUD**, follow a target with **AceCamera** or adjust fog and draw distance with **ViewDistance**. Each plugin works independently on Windows x64 (Steam).

[**Previews and controls**](https://segrene.github.io/SP2-Segrds-Mod/#plugins) · [Releases](https://github.com/Segrene/SP2-Segrds-Mod/releases/latest) · [Tests](TESTS.md) · [SimplePlanes 1 mods](https://github.com/Segrene/SP1-Segrds-Mod)

[![FlightHUD and AceCamera in a banking turn over the ocean](docs/images/flight-hud-ace-camera.jpg)](docs/flight-hud-ace-camera.png)
> A storm is coming.

## Download and install

Close the game. In Steam, select **Manage → Browse local files** to find `SimplePlanes 2.exe`.

- **First install** — [Download the Windows x64 starter ZIP for v0.3.1](https://github.com/Segrene/SP2-Segrds-Mod/releases/download/v0.3.1/SP2-Segrds-Mod-v0.3.1-win-x64.zip). Extract it beside the game executable. You should see `winhttp.dll` and the `BepInEx` folder there. The ZIP includes BepInEx 5.4.23.5 and all three plugins.
- **Already using BepInEx 5 Mono x64** — Download the DLLs you want below. Put them in `BepInEx\plugins\`, replacing older copies. If you use another loader, check compatibility before installing BepInEx.

| Plugin | What it adds | Download |
| --- | --- | --- |
| [FlightHUD](https://segrene.github.io/SP2-Segrds-Mod/#panel-route) | Cockpit and external instruments, a minimap and 3D waypoint gates | [FlightHUD.dll](https://github.com/Segrene/SP2-Segrds-Mod/releases/latest/download/FlightHUD.dll) |
| [AceCamera](https://segrene.github.io/SP2-Segrds-Mod/#panel-horizon) | Chase profiles, horizon leveling and target tracking after a kill | [AceCamera.dll](https://github.com/Segrene/SP2-Segrds-Mod/releases/latest/download/AceCamera.dll) |
| [ViewDistance](https://segrene.github.io/SP2-Segrds-Mod/#panel-vd) | Separate controls for draw distance and fog | [ViewDistance.dll](https://github.com/Segrene/SP2-Segrds-Mod/releases/latest/download/ViewDistance.dll) |

[SHA-256 checksums](https://github.com/Segrene/SP2-Segrds-Mod/releases/latest/download/SHA256SUMS.txt)

## First flight

The **HUD**, **CAM** and **VD** buttons appear on the left. Drag to move them or press `Insert` to hide or show them.

- **FlightHUD** — Press `Numpad *` to toggle the HUD. Click **W** on the minimap to plan a route. The flight continues while the map is open.
- **AceCamera** — Choose **CAM → Switch to Ace Camera** or cycle past Chase View. Hold `N` to follow a target. Set **Target Hold (Padlock) → After kill** to 0–10 seconds per profile. The default is 3 seconds.
- **ViewDistance** — Open **VD** and try **Optimal** for 150% visibility and lighter fog. **Vanilla** restores game defaults.

## Settings and removal

The game stores settings under `%USERPROFILE%\AppData\LocalLow\Jundroo\SimplePlanes 2\`. See [controls and configuration files](https://segrene.github.io/SP2-Segrds-Mod/#settings) for paths and key bindings.

To skip or remove a plugin, close the game and delete its DLL from `BepInEx\plugins\`. This keeps your settings and the other plugins.

## Build from source

You need the Windows Steam game, PowerShell, .NET SDK 9 and the .NET Framework 4.8 targeting pack. Run the build script from the repository root.

```powershell
.\build.ps1
```

The script verifies the BepInEx download on first setup and writes the three DLLs to `release\`.

| Option | Effect |
| --- | --- |
| `-GameRoot` | Specify the folder containing `SimplePlanes 2.exe` for a custom Steam library. |
| `-LoaderZip` | Supply the path to `BepInEx_win_x64_5.4.23.5.zip` for offline setup. |
| `-Install` | Install all three plugins with the game closed. |
| `-TestFlight` | Install the plugins and run the [Fly Solo checks](TESTS.md). |

## Compatibility and license

Tested together in Fly Solo. Check server rules before joining a multiplayer session.

Unofficial mods released under the [MIT License](LICENSE). The starter ZIP includes separate third-party notices and the UnityDoorstop source archive. Game files are excluded.

All three plugins contain AI-generated code. AI also helped write the documentation. [Report a problem](https://github.com/Segrene/SP2-Segrds-Mod/issues).
