# SP2-Segrds-Mod

Two independent BepInEx plugins for the Windows Steam edition of SimplePlanes 2. Install either one or use them together.

![FlightHUD instruments and minimap in AceCamera during a banking turn over the ocean](docs/flight-hud-ace-camera.png)

> **AI disclosure** — Both plugins contain AI-generated code, and AI helped write the documentation. Bugs and inaccuracies may remain. Please [report any issues](https://github.com/Segrene/SP2-Segrds-Mod/issues).

| Plugin | Features | Default controls |
| --- | --- | --- |
| FlightHUD 0.1.3 | Flight instruments, a minimap, and separate cockpit and external HUD layouts | Click **HUD** for settings. Press `Numpad *` to show or hide the HUD. |
| AceCamera 0.1.1 | A chase camera with Rigid, Dynamic, and Velocity profiles | Cycle views past **Chase View** or click **CAM**. Hold **N** to follow the selected object. |

Press **Insert** to toggle the on-screen mod buttons. Drag the buttons to reposition them. If another plugin uses Insert, change `key_button` in each configuration file.

## Download and install

[**Get the latest release**](https://github.com/Segrene/SP2-Segrds-Mod/releases/latest) · [Test results](TESTS.md)

Close SimplePlanes 2. In Steam, open **Manage → Browse local files** and find `SimplePlanes 2.exe`.

| Your setup | What to download | Where to put it |
| --- | --- | --- |
| First BepInEx installation on Windows x64 | The **win-x64.zip** asset with both mods and BepInEx 5.4.23.5 | Extract its contents directly beside the game executable. The `BepInEx` folder and `winhttp.dll` should be in the same folder as the executable. |
| BepInEx 5 Mono x64 already installed | [FlightHUD.dll](https://github.com/Segrene/SP2-Segrds-Mod/releases/latest/download/FlightHUD.dll), [AceCamera.dll](https://github.com/Segrene/SP2-Segrds-Mod/releases/latest/download/AceCamera.dll), or both | Place the DLLs in `BepInEx\plugins\`. Replace only the matching files and keep one copy of each. |

If you already have a different loader, check compatibility before extracting the ZIP. GitHub's automatic source archives are for developers. The release includes `SHA256SUMS.txt` for verifying downloads.

To use just one mod from the ZIP, remove the other mod's DLL before launching the game.

Start a flight. The mod buttons appear on the left by default.

**Multiplayer** — Both plugins worked in limited multiplayer testing. Check the server rules before using them online. If the rules are unclear, ask the host first.

## Settings and removal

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

Automated flight tests ran in Fly Solo on SimplePlanes 2 0.7.10.102f with BepInEx 5.4.23.5. VR remains untested. Game updates may change internal APIs.

For development, `.\build.ps1 -TestFlight` installs both plugins, launches the game, runs the solo test with the current craft, and exits. Use the default map with the HUD and minimap enabled. The game may save preferences and play statistics. Local screenshots and logs go under `_local\tests\`. See [test results](TESTS.md).

## License

FlightHUD and AceCamera are available under the [MIT License](LICENSE). Each plugin contains the license as an embedded resource. The starter ZIP includes separate notices for BepInEx and its dependencies, including UnityDoorstop 4.5.0 and its corresponding source archive. Game files are not included.
