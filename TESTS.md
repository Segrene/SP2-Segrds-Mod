# Testing

FlightHUD and AceCamera passed a Fly Solo test together on SimplePlanes 2 0.7.10.102f (Windows x64, Steam) with BepInEx 5.4.23.5. Checks covered HUD readings, camera switching, profile settings and respawning.

To repeat the automated checks, follow the build instructions in the [README](README.md) and run `.\build.ps1 -TestFlight` with the game closed. Use the default map and a flyable aircraft with the HUD and minimap enabled. Keep the game window visible.

The script installs both plugins and starts a solo flight. The game may save preferences and play statistics. Multiplayer and VR compatibility remain unverified.
