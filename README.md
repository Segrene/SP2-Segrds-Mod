# SimplePlanes 2 Mods

Plan a route with **FlightHUD**, hold the horizon steady with **AceCamera**, extend the view with **ViewDistance** and fly through storms with **WutheringWinds**. Each plugin works independently on Windows x64 (Steam).

[**Previews**](https://segrene.github.io/SP2-Segrds-Mod/#plugins) · [Releases](https://github.com/Segrene/SP2-Segrds-Mod/releases/latest) · [Tests](TESTS.md) · [SimplePlanes 1 mods](https://github.com/Segrene/SP1-Segrds-Mod)

[![AceCamera frames a banking jet over the runway. FlightHUD shows storm cells on radar, WutheringWinds lights up the coast and ViewDistance reveals the snowy ridge.](docs/images/storm-flight.jpg)](docs/storm-flight.png)

**New in [v0.5.0](https://github.com/Segrene/SP2-Segrds-Mod/releases/tag/v0.5.0)** — [WutheringWinds](WutheringWinds/README.md) brings moving storm cells, gusts, canopy rain and lightning to Fly Solo. FlightHUD shows weather radar and AceCamera responds to turbulence. [Shared weather and guest voting](WutheringWinds/README.md#experimental-multiplayer) are experimental.

## Download and install

Close the game. In Steam, select **Manage → Browse local files** to find `SimplePlanes 2.exe`.

- **First install** — [Download the Windows x64 starter ZIP for v0.5.0](https://github.com/Segrene/SP2-Segrds-Mod/releases/download/v0.5.0/SP2-Segrds-Mod-v0.5.0-win-x64.zip). Extract it beside the game executable. You should see `winhttp.dll` and the `BepInEx` folder there. The ZIP includes BepInEx 5.4.23.5 and all four plugins.
- **Already using BepInEx 5 Mono x64** — Download the DLLs you want below. Put them in `BepInEx\plugins\`, replacing older copies. If you use another loader, check compatibility before installing BepInEx.

| Plugin | What it adds | Download |
| --- | --- | --- |
| [WutheringWinds](https://segrene.github.io/SP2-Segrds-Mod/#panel-weather) | Volumetric clouds, rain, wind, waves and lightning strikes on pilots and AI | [WutheringWinds.dll](https://github.com/Segrene/SP2-Segrds-Mod/releases/latest/download/WutheringWinds.dll) |
| [FlightHUD](https://segrene.github.io/SP2-Segrds-Mod/#panel-route) | Flight instruments, weather radar with WW and 3D waypoint gates | [FlightHUD.dll](https://github.com/Segrene/SP2-Segrds-Mod/releases/latest/download/FlightHUD.dll) |
| [AceCamera](https://segrene.github.io/SP2-Segrds-Mod/#panel-horizon) | Chase profiles, horizon leveling and target tracking after a kill | [AceCamera.dll](https://github.com/Segrene/SP2-Segrds-Mod/releases/latest/download/AceCamera.dll) |
| [ViewDistance](https://segrene.github.io/SP2-Segrds-Mod/#panel-vd) | Separate controls for draw distance and fog | [ViewDistance.dll](https://github.com/Segrene/SP2-Segrds-Mod/releases/latest/download/ViewDistance.dll) |

[SHA-256 checksums](https://github.com/Segrene/SP2-Segrds-Mod/releases/latest/download/SHA256SUMS.txt)

## First flight

The **HUD**, **CAM**, **VD** and **WW** buttons appear on the left. Drag to move them. `Insert` hides and restores the buttons and open windows for all four mods. They stay visible when you press `F9`. The flight instruments still follow the HUD profile.

- **WutheringWinds** — Open **WW → Weather**. Start with Yinshi, try Tempest for a storm or select Clear for still air. Under **3D Clouds & Rain**, adjust rain opacity for cockpit visibility.
- **FlightHUD** — Press `Numpad *` to toggle the HUD. Click **W** on the minimap to plan a route. The flight continues while the map is open. With WW installed, enable **Minimap → Weather radar (WXR)** to see storm cells.
- **AceCamera** — Choose **CAM → Switch to Ace Camera** or cycle past Chase View. Hold `N` to follow a target. Set **Target Hold (Padlock) → After kill** to 0–10 seconds per profile. The default is 3 seconds.
- **ViewDistance** — Open **VD** and try **Optimal** for 150% visibility and lighter fog. **Vanilla** restores game defaults.

### Camera and label options

In **CAM → View cycle & first person**, use **Skip** to leave views out of manual next and previous cycling. Direct selection and automatic view changes still work. If every active view is skipped, cycling falls back to the game order. **Start flights in Ace Camera** selects Ace on boarding and leaves your saved game preference intact.

Enable **Ace first person on cockpit** for the pilot view or **Ace FP** beside an individual aircraft camera. **Head motion** controls the response to acceleration, rotation and weather. **Speed FOV** adds up to 12 degrees at speed and pauses during manual zoom. View settings are shared across Ace profiles. Custom camera selections are stored per aircraft.

In **HUD**, select **First person** or **Third person**, then enable **Hide aircraft FT labels with HUD**. This hides dynamic Funky Trees text on your aircraft while that HUD is visible. Static markings remain visible. Turning off the HUD or opening the route planner releases the labels. Each view defaults to off. Both plugins work without WutheringWinds.

### Desktop HUD updates

FlightHUD uses the aircraft silhouette to mask overlapping heading and pitch text. Select **HUD → Advanced (all views) → Classic text (IMGUI)** to restore the previous renderer. Both modes support independent cockpit and external HUD settings.

The minimap and World Map follow moving carrier starts when their platforms are available. The icons turn with the deck. Stored waypoints keep their original coordinates.

**Flashing lights** — With WutheringWinds, lightning interference can temporarily distort route gates and labels and show false **STALL** or **PULL UP** warnings. Both warnings can overlap. The route itself stays intact.

## Settings and removal

The game stores settings under `%USERPROFILE%\AppData\LocalLow\Jundroo\SimplePlanes 2\`. See [controls and configuration files](https://segrene.github.io/SP2-Segrds-Mod/#settings) for paths and key bindings.

To skip or remove a plugin, close the game and delete its DLL from `BepInEx\plugins\`. This keeps your settings and the other plugins.

## Build from source

You need the Windows Steam game, PowerShell, .NET SDK 9 and the .NET Framework 4.8 targeting pack. Run the build script from the repository root.

```powershell
.\build.ps1
```

The script verifies the BepInEx download on first setup and writes the four DLLs to `release\`.

| Option | Effect |
| --- | --- |
| `-GameRoot` | Specify the folder containing `SimplePlanes 2.exe` for a custom Steam library. |
| `-LoaderZip` | Supply the path to `BepInEx_win_x64_5.4.23.5.zip` for offline setup. |
| `-Install` | Install all four plugins with the game closed. |
| `-TestFlight` | Install the plugins and run the [Fly Solo checks](TESTS.md). |

## Compatibility and license

Tested together on SP2 **0.7.11.104** in Fly Solo. For private multiplayer tests, install the same WutheringWinds build on the host and every guest. The host sets the weather and guests can vote on presets. Local FishNet loopback tests passed. Live Steam lobbies remain unverified. Check server rules before joining.

Unofficial mods released under the [MIT License](LICENSE). The starter ZIP includes separate third-party notices and the UnityDoorstop source archive. Game files are excluded.

All four plugins contain AI-generated code. AI also helped write the documentation. [Report a problem](https://github.com/Segrene/SP2-Segrds-Mod/issues).
