# Testing

The three plugins passed the automated Fly Solo checks together on SimplePlanes 2 **0.7.10.102f** for Windows x64 (Steam), with BepInEx **5.4.23.5**. This run covered desktop single-player only.

| Plugin | What the checks cover |
| --- | --- |
| FlightHUD 0.2.1 | Flight data, minimap rendering, waypoint progress, route reset and cockpit versus external guidance |
| AceCamera 0.3.1 | Camera switching, profiles, horizon leveling, padlock after target destruction and input restoration |
| ViewDistance 0.1.0 | Visibility and fog presets, respawning, disabling the plugin and restoring defaults |

## Run the checks

Use the [build prerequisites](README.md#build-from-source). Select a flyable aircraft on the default map, enable Ace Camera, the HUD and the minimap, then close the game. Run this command from the repository root.

```powershell
.\build.ps1 -TestFlight
```

The script installs all three plugins and temporarily adds `SP2Smoke.dll`. It starts Fly Solo with the selected aircraft and exits after the checks. Keep the game window visible. The game may save preferences and play statistics.

Look for `Flight test passed` in PowerShell. Logs and screenshots are in `_local\tests\`. If the run is interrupted, close the game and remove any remaining `SP2Smoke.dll` from `BepInEx\plugins\` before playing.

## Coverage and manual checks

- **Route planning** — The automated checks cover route calculations. To check the controls, click **W** on the minimap, add two waypoints at least 1 km apart and select **Back to flight**. Look for a cyan line and square gates in both camera views.
- **Padlock** — The automated checks simulate target destruction and a detached part. To check a real breakup, hold `N` through a kill. With default settings, the camera should stay on the wreck or hold its last direction for about 3 seconds.
