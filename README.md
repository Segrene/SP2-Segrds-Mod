# SP2-Segrds-Mod

Three independent BepInEx plugins for the Windows Steam edition of SimplePlanes 2. Install any one or use them together.

[**Project page**](https://segrene.github.io/SP2-Segrds-Mod/) · [**Latest release**](https://github.com/Segrene/SP2-Segrds-Mod/releases/latest) · [Installation](#download-and-install) · [Testing](TESTS.md) · [SimplePlanes 1 mods](https://github.com/Segrene/SP1-Segrds-Mod)

![FlightHUD instruments and minimap in AceCamera during a banking turn over the ocean](docs/flight-hud-ace-camera.png)

> **AI disclosure** — All three plugins contain AI-generated code, and AI helped write the documentation. Bugs and inaccuracies may remain. Please [report any issues](https://github.com/Segrene/SP2-Segrds-Mod/issues).

## Mods

| Plugin | Features | Default controls |
| --- | --- | --- |
| FlightHUD 0.2.1 | Flight instruments, a world map, 3D waypoint guidance and separate cockpit and external layouts | Click **HUD** for settings. Press `Numpad *` to show or hide the HUD. |
| AceCamera 0.3.1 | A chase camera with Rigid, Dynamic and Velocity profiles and optional horizon leveling | Cycle views past **Chase View** or click **CAM**. Hold **N** to follow the selected object. |
| ViewDistance 0.1.0 | Atmospheric fog density, distant cloud haze, building pop-in threshold, city/POI proximity range and camera far clip | Click **VD** for settings. |

Press **Insert** to toggle the on-screen mod buttons. Drag the buttons to reposition them. If another plugin uses Insert, change `key_button` in each configuration file.

When you hide the flight UI with **F9**, FlightHUD keeps the game's target boxes visible, including team colors, distance and lock progress. The boxes ignore clicks while the UI is hidden. Turn off **Show game markers with UI hidden** to hide them, or enable **Hide in screenshot mode / game menu** to hide the entire HUD.

## Download and install

Close SimplePlanes 2. In Steam, open **Manage → Browse local files** and find `SimplePlanes 2.exe`.

| Your setup | What to download | Where to put it |
| --- | --- | --- |
| First BepInEx installation on Windows x64 | The [Windows x64 starter ZIP](https://github.com/Segrene/SP2-Segrds-Mod/releases/latest) with all plugins and BepInEx 5.4.23.5 | Extract its contents directly beside the game executable. The `BepInEx` folder and `winhttp.dll` should be in the same folder as the executable. |
| BepInEx 5 Mono x64 already installed | [FlightHUD.dll](https://github.com/Segrene/SP2-Segrds-Mod/releases/latest/download/FlightHUD.dll), [AceCamera.dll](https://github.com/Segrene/SP2-Segrds-Mod/releases/latest/download/AceCamera.dll), [ViewDistance.dll](https://github.com/Segrene/SP2-Segrds-Mod/releases/latest/download/ViewDistance.dll), or any combination | Place the DLLs in `BepInEx\plugins\`. Replace only the matching files and keep one copy of each. |

If you already have a different loader, check compatibility before extracting the ZIP. GitHub's automatic source archives are for developers. The release includes `SHA256SUMS.txt` for verifying downloads.

To skip a plugin from the ZIP, remove its DLL from `BepInEx\plugins\` before launching the game.

Start a flight. The mod buttons appear on the left by default.

**Multiplayer** — Earlier versions worked in limited multiplayer testing. Check the server rules before using these plugins online. If the rules are unclear, ask the host first.

## Plan a route

Click **W** at the right end of the minimap scale. **A** selects automatic range. The full-screen map faces north and keeps the flight running.

1. Click the map to add a waypoint, or use **Add aircraft position** to start at your current location. Drag open space to pan and scroll to zoom around the pointer.
2. Drag a numbered waypoint to move it. Select a row to center the map on that point. Enter the altitude in metres above sea level or use the 100 m buttons. Scroll the list to reach later points.
3. Add a second point to draw the route. **Fit route** shows the aircraft and route together. **Back to flight** returns to the HUD.

The cyan line passes through the points in order. Square gates measure 150 m per side and appear every 500 m. In first person, route lines, gates and waypoint labels appear in front of the cockpit. In external views, the aircraft hides guidance behind it. Guidance stays visible over instruments and menus. The route follows the entered altitudes and can cross terrain.

Fly within 75 m of a numbered waypoint, including altitude, to mark it **PASSED** on the map. If you miss a waypoint, rejoin the route by flying forward through a later gate or into the next waypoint. The missed waypoint stays unmarked. Completed waypoints and the portion of each leg behind the last gate you crossed fade to gray.

**HUD route** toggles guidance while tracking continues. **Reset progress** and respawning start the route over without deleting the plan. Editing a completed waypoint reopens it and the following points. Up to 64 waypoints are available per flight. Leaving the flight clears them.

## Track a target after destruction

Keep holding **N** or leave Toggle on to follow a destroyed target for 3 seconds. If the wreck disappears, the camera holds its last direction. It then follows the current selection or returns to chase and clears the toggle if no target remains. Release Hold, turn off Toggle or cycle targets to end the delay early.

For aircraft, the camera estimates the wreck's path from its last flight velocity and gravity. It uses nearby position updates but ignores sudden jumps from detached parts.

Set **CAM → Target Hold (Padlock) → After kill** per profile from 0 (off) to 10 seconds. This affects only the camera. Weapon selection can change immediately.

## Keep the horizon level

Open **CAM**, select a profile and turn on **Camera → Keep Horizon Level** beneath the presets. This removes camera roll while preserving the viewing direction. New installations start with leveling off.

The switch at the top enables Ace Camera for all profiles. Each profile stores its own leveling, controls, shortcuts, menu scale and button settings. Earlier global preferences become the defaults for each existing profile. Applying a motion preset preserves those preferences.

## Adjust view distance and fog

ViewDistance starts at `100%` (game defaults). Click **VD** in flight to open settings.

- **Vanilla** restores the game's draw distance and fog. **Optimal** sets visibility to 150% and fog visibility to 1000% (one tenth of the usual fog density).
- **Visibility** changes the camera far clip, the distance at which buildings appear and the loading range for cities and other landmarks. Higher values may use more memory and reduce frame rate.
- **Fog** can follow visibility (**Same**) or be adjusted separately. With visibility at 50%, try **Same** to soften the distant edge of the ocean.

Terrain loading stays at or above the game's default range. Host-only scenery keeps its original range. LOD bias adjustment is off by default.

## Settings and removal

Settings are stored under `%USERPROFILE%\AppData\LocalLow\Jundroo\SimplePlanes 2\` in `FlightHUD\flighthud.cfg`, `AceCamera\acecamera.cfg` and `ViewDistance\viewdistance.cfg`.

To uninstall, close the game and remove the corresponding DLL from the plugins folder. Other plugins may still need BepInEx. With Ace Camera selected, removing the plugin restores Chase View on the tested desktop build. Reinstalling can restore Ace Camera if the saved preference is unchanged.

## Build from source

Requires the Windows Steam game files, PowerShell, .NET SDK 9 and the .NET Framework 4.8 targeting pack. Run from the repository root.

```powershell
.\build.ps1
```

Use `-GameRoot 'D:\SteamLibrary\steamapps\common\SimplePlanes 2'` for a custom install location. The script downloads the pinned BepInEx archive and verifies its SHA-256 on first setup. To build offline, pass `-LoaderZip` with the path to that archive. Game and loader assemblies are local build references.

The three plugin DLLs are written to `release\`. Use `-Install` to install all three into the game. Keep the development test plugin out of your regular installation.

## Compatibility and testing

Automated flight tests ran in Fly Solo on SimplePlanes 2 0.7.10.102f with BepInEx 5.4.23.5. VR remains untested. Game updates may change internal APIs.

See [Testing](TESTS.md) for the checks performed and how to run them locally.

## License

These are unofficial mods. Jundroo, LLC does not sponsor or endorse them and is not affiliated with this project.

FlightHUD, AceCamera and ViewDistance are available under the [MIT License](LICENSE). Each plugin contains the license as an embedded resource. The starter ZIP includes separate notices for BepInEx and its dependencies, including UnityDoorstop 4.5.0 and its corresponding source archive. Game files are not included.
