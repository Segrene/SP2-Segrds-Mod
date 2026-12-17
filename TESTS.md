# Testing

The three plugins passed a Fly Solo test together on SimplePlanes 2 0.7.10.102f (Windows x64, Steam) with BepInEx 5.4.23.5. This release has not been tested in multiplayer or VR.

| Plugin | Checks passed |
| --- | --- |
| FlightHUD 0.2.1 | Flight instruments, map controls, waypoint progress, route reset and guidance visibility across camera views |
| AceCamera 0.3.1 | View switching, profile settings, horizon leveling and padlock after target destruction |
| ViewDistance 0.1.0 | Visibility and fog presets, restoring defaults and disabling the plugin |

## Run the automated checks

Follow the [build instructions](README.md#build-from-source). Use the default map and a flyable aircraft with the HUD and minimap enabled. Close the game, then run this command from the repository root.

```powershell
.\build.ps1 -TestFlight
```

The script installs the plugins, launches a solo flight with your current aircraft and exits. Keep the game window visible. The game may save preferences and play statistics. Logs and screenshots stay in `_local\tests\`.

The padlock check adds a temporary ground target, turns on Toggle, marks the target dead and removes it from the targeting system. It checks the camera direction before and after deleting the target object, then verifies that the three-second delay expires. Separate tests cover immediate automatic target selection, manual cancellation and floating origin shifts.

The air target check moves a synthetic target 80 m upward after destruction at a range of 300 m. The camera should turn less than 3 degrees during the next 0.6 seconds. This simulates a detached part. A separate test checks a moving aircraft at three physics update rates.

The script checks route calculations. To check the map controls yourself, click **W** on the minimap, add two waypoints and select **Back to flight**. The HUD should show the route between them.
