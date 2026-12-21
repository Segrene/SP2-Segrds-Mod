# Testing

The four plugins passed the automated Fly Solo checks together on SimplePlanes 2 **0.7.11.104** for Windows x64 (Steam), with BepInEx **5.4.23.5**. The desktop run uses Fly Solo and a local FishNet loopback. No live Steam lobby has been validated.

| Plugin | What the checks cover |
| --- | --- |
| FlightHUD 0.5.0 | Flight data, minimap rendering, waypoint progress, route reset and cockpit versus external guidance |
| AceCamera 0.5.0 | Camera switching, profiles, horizon leveling, padlock after target destruction and input restoration |
| ViewDistance 0.1.2 | Visibility and fog presets, respawning, disabling the plugin and restoring defaults |
| WutheringWinds 0.5.0 | Presets, wind, radar, lightning, FishNet loopback, voting and cleanup |

## Desktop rendering and navigation

The test switches between classic text and glyphs, checks the URP pass and projects a test string over the cockpit in external view. Compare `flight.png`, `classic.png` and `text-depth.png`. The depth check depends on the aircraft being in view. A moving platform fixture checks local offset, rotation and hiding. The test also compares visible carrier starts with their live transforms and logs the count.

The strike test exercises all four combinations of false warnings and the 0.16–0.30 second hold times. Compare `route-strike.png` and `route-restored.png`. The test checks that display distortion leaves both waypoint coordinates intact. ViewDistance checks a disabled camera and a distance edited by the game while the camera is inactive.

## Camera and label checks

The Fly Solo test skips consecutive views in both directions and checks that direct and automatic selection still work. It checks the startup override after reboarding, the saved view preference, camera configuration round trips, first-person render scope and menu height. In the cockpit it counts dynamic renderers, checks that the mask is released after drawing and checks that a previously hidden renderer stays hidden. Compare `cockpit-original.png` with `cockpit-mask.png` on aircraft with dynamic text. Aircraft without a cockpit or FT labels cannot exercise all these checks.

For an aircraft with extra cameras, set **Ace FP** on one camera and leave it off on another. Check the two views at speed, during manual zoom and after reloading the aircraft. Verify that manual cycling can skip a custom camera while direct selection still reaches it.

## Weather checks

The smoke test changes the same visibility property as F9 and invokes the Insert toggle in each plugin. It checks the four windows and buttons across hide and restore. It also checks GPU composite execution, particle fallback and recovery. The solver checks cover 16 profiles and 320 wind samples with different observation centres. The game checks require calls through both synchronous wind paths before comparing two translated wing samples with individual point queries. They also check radar and sea telemetry, a direct strike with zero jolt and damage disabled, temporary Funky Trees wrappers, cleanup, cloud and weather restoration and an airborne respawn. The camera test uses stationary markers. If the selected start is airborne, the test temporarily spawns at a runway first.

The rain check holds Tempest overcast while isolating stock rain, no rain and WW precipitation in the same view. Compare `rain-stock.png`, `rain-none.png` and `rain-ww.png`. It checks the canopy pass in cockpit view with GPU and particle clouds, the overlay toggle, dry weather and restoration of stock updates. Inspect `glass.png` and `glass-particles.png` for refraction and cockpit masking. Compare the airborne captures `air-tempest.png` and `air-glass.png` for camera-relative rain and the canopy transition.

The rain test compares peak particle alpha at 55% and 100% with the same particle count. Compare `glass.png` with `glass-full.png`. At 0% it checks that the particles and glass disappear while the rain coverage remains positive. The direct strike checks sample the pilot afterglow, verify its recovery and check that a nearby AI hit leaves no lingering flash on the pilot screen. They also verify that the default HUD interference has no EMP banner and that enabling the banner restores both lines on the next strike.

AI checks cover the local strike rate, low and slow exclusions, cloud-top protection and the AI toggle. The runtime test spawns the stock Super Wasp with sandbox AI at 350 m above the player and 130 m/s. It checks the bolt endpoint, throttle dip, cooldown, recovery and player isolation, then despawns the fixture. With only the fixture in traffic it also supplies a long exposure interval to the automatic strike calculation and enables optional damage for that hit. This checks the automatic code path without measuring live strike frequency. Inspect `ai-lightning.png` for the bolt. The airborne pilot check captures `corona.png`, cancels the warning and checks for leftover arcs and interference.

The Tempest check exits and reboards twice, once during an active strike. On foot it checks the avatar position, wind query, GPU sky, rain particles, sea telemetry, ambient lightning and aircraft effect cleanup. It verifies the radar returns after boarding. Compare the two `on-foot-*.png` captures with the sky in `tempest.png`.

The check does not establish multiplayer consistency, structural damage replication, missile firing behaviour or flight accuracy. For a visual check, use **WW → Weather** to switch between Clear, Sea Fog and Yinshi. Open the minimap's **W** chart to inspect storm echoes. Check for duplicate shake when switching between Ace Camera and Chase View.

## Multiplayer checks

The normal test runs without opening a Steam lobby. A standalone model exercises three guests, protocol acknowledgements, a lost heartbeat, invalid choices, duplicate ballots, a departed voter, a strict majority, a split decision and the cooldown. Paired pilot states exercise identical spawn protection, charge, landing cancellation and cooldown.

For the game check, the temporary smoke plugin substitutes the WW role selector in Fly Solo. It first runs the host on SP2's Yak connection and checks the local pilot is included, a host ballot is ignored and settings are locked during a synthetic vote. It then runs the guest against a test responder using the same FishNet connection. The responder assigns a synthetic guest identity for the vote. The test sends settings and an acknowledgement, submits a vote, advances the ballot clock and receives the result. Compare `weather-vote.png` and `weather-count.png`. It sends charge, cancellation, wrong-spawn, observer, owner and duplicate events and checks the pilot effect and configuration restore. The smoke plugin unpatches the role selector before resuming Fly Solo.

Before claiming Steam support, use two separate authenticated PCs in a private lobby. Check that each guest receives updates, including after a late join or respawn. Fly alongside one another, compare radar and wind at the same place, then separate beyond the host radar range. Confirm that only the struck pilot loses controls, optional damage replicates, and the observer sees one bolt. Check a guest departure mid-vote, rejoin with a stock client, removal of that client, and restoration after leaving the lobby. Local loopback cannot verify Steam delivery, remote altitude accuracy, latency, ownership transfer or damage replication.

## Run the checks

Use the [build prerequisites](README.md#build-from-source). Select a flyable aircraft on the default map, enable Ace Camera, the HUD and the minimap, then close the game. Run this command from the repository root.

```powershell
.\build.ps1 -TestFlight
```

The script installs all four plugins and temporarily adds `SP2Smoke.dll`. It starts Fly Solo with the selected aircraft and exits after the checks. Keep the game window visible. The game may save preferences and play statistics.

Look for `Flight test passed` in PowerShell. Logs and screenshots are in `_local\tests\`. If the run is interrupted, close the game and remove any remaining `SP2Smoke.dll` from `BepInEx\plugins\` before playing.

## Low-altitude approach probe

Run `.\build.ps1 -TestApproach` with the stock Super Wasp and the default map. It uses the same install and cleanup path as the regular smoke test. It temporarily sets noon, spawns over the runway and records up to six simulated seconds per case. Cases 0 and 1 compare Clear and Tempest at 150 m/s. The remaining Tempest cases cover 85 m/s at low height, 240 m/s with more frequent floating-origin shifts, the opposite direction, a forced lightning strike, a tower selected from 2,048 candidate seeds and a 315 m/s headwind run. The probe restores the time settings and origin threshold on exit.

The CSV files record physics samples every fixed tick down to 4 m AGL or the first sign of airframe damage. Speeds are in m/s. The `gs` column is the magnitude of the world velocity, `tas` is the magnitude of velocity relative to wind, and `climb` is signed world vertical speed. The summary excludes the first 0.1 s of spawn settling. The probe checks for speeds reaching 333.33 m/s or velocity steps reaching 10 m/s (35 m/s for the strike case). These are test thresholds only. Compare the tower seed, time, altitude and wind in the logs when interpreting different runs.

## Coverage and manual checks

- **Route planning** — The automated checks cover route calculations. To check the controls, click **W** on the minimap, add two waypoints at least 1 km apart and select **Back to flight**. Look for a cyan line and square gates in both camera views.
- **Padlock** — The automated checks simulate target destruction and a detached part. To check a real breakup, hold `N` through a kill. With default settings, the camera should stay on the wreck or hold its last direction for about 3 seconds.
