# WutheringWinds 0.5.0 for SimplePlanes 2

For SimplePlanes 2 **0.7.11.104** on Windows x64 (Steam). Follow the [installation guide](../README.md#download-and-install) or, with BepInEx 5 Mono already installed, copy [WutheringWinds.dll](https://github.com/Segrene/SP2-Segrds-Mod/releases/download/v0.5.0/WutheringWinds.dll) to `BepInEx\plugins\` with the game closed. FlightHUD and AceCamera are optional.

## First flight

- Open **WW → Weather** on the left during Fly Solo. Yinshi starts with a shifting 28 kt wind. Try Clear for still air, Crosswind for a steady heading, Jet Stream near 8.5 km or Supercell for local showers. A tower can be several kilometres away.
- **Weather active** switches the plugin off and restores the environment. **Override stock weather & wind** replaces the synchronous wind samples, controls the host's weather and cloud heights and links Crest waves to the surface wind. With override off, wind adds to the game's samples. Select Clear with override on to remove wind.
- **Lightning Strikes → Trigger Lightning Strike Now** bypasses altitude and chance checks. It can upset controls and throttle, interrupt lock acquisition, scramble sensors, shake the view and cause a crash. **Airframe electrical damage** is off by default and persists across preset changes. Turn down **Jolt** and switch off control, engine and EMP effects for a visual check. Lightning and interference produce flashing effects.
- **Lightning Strikes → HUD banner: EMP / AVIONICS** defaults to off. Turn it on to label the next FlightHUD interference burst. The charge and strike warnings, HUD distortion and instrument faults have independent settings.
- FlightHUD 0.5.0 adds a **Minimap → Weather radar (WXR)** toggle, chart echoes, a wind vector, cell entry predictions and strike interference. Lightning can also distort the guidance gates and cause false STALL and PULL UP alerts until the interference clears. AceCamera 0.5.0 reads camera motion directly. Both companions are optional. ViewDistance retains control of its own visibility multipliers.
- `Insert` hides the mod buttons and open settings windows together. Press it again to restore them. `F9` leaves those controls alone. Fly Solo changes are saved under `%USERPROFILE%\AppData\LocalLow\Jundroo\SimplePlanes 2\WutheringWinds\wutheringwinds.cfg`. Editing the file reloads it in flight. In a partial config, preset values load first and individual keys take precedence.

## Experimental multiplayer

Install the same WW build on the Windows host and every guest. Use SP2's normal multiplayer menu. WW uses the game's existing FishNet connection. It does not open a second port or require an extra Steam API key. Use private test sessions. The Steam transport and remote aircraft still need a live two-machine check.

- **Host** opens WW and adjusts the session settings. The session starts from the host's own configuration. **Reload** restores that starting copy. A guest sees the current preset and the voting panel. Menu position, scaling and key bindings stay local. No multiplayer settings or votes are saved to the Fly Solo file.
- **Guests** can choose one of 16 presets when shared weather is enabled. The first ballot starts a 30-second vote. Each guest has one vote, with no changes or repeat votes. A preset needs more than half of all connected guests at close. Departing guests lose their ballots. Without a majority the current weather stays. The next round opens after 60 seconds.
- The host can watch the counts. The server excludes the host from voting and locks WW settings during the vote. The winning preset is applied automatically. The host can edit weather again after the round. These rules assume an unmodified host.
- The host sends the full settings on changes and every two seconds. Every guest must acknowledge the protocol. Weather stays off while waiting for a compatible host or guest, and falls back to stock after ten seconds without updates. A mixed lobby can keep playing. WW resumes once all current guests respond.
- Players share a world seed and physics clock. Equal conditions mean equal player strike rates, the same 35 m protection and the same cooldown. Each aircraft gets an independent roll. Only the host selects hits. The manual pilot strike is unavailable in multiplayer. AI retains the separate 85% rule. A player on foot cannot receive a pilot strike.
- The pilot gets the charge warning, electrical interference, control effects, jolt and optional part damage. Observers within 16 km see the bolt and hear distance-dependent thunder. The aircraft owner applies the effects once for the matching spawn. Network delay and terrain streaming can affect position and clearance. The owner checks landing clearance again on arrival.
- Rain, cloud rendering, radar, shake and audio follow the local camera or aircraft. Optional FlightHUD and AceCamera integrations require those plugins on each PC. Local graphics support, view position and game interpolation can produce different pictures of the same storm.

## Rain and cockpit glass

**3D Clouds & Rain → Rain opacity** controls outside WW streaks and both canopy effects. It defaults to 55% for better visibility in heavy rain. Set it to 100% for the previous appearance or 0% to hide WW rain without changing storm intensity, cloud cover or rain audio. Preset changes preserve the slider and the EMP banner preference.

**Cockpit canopy rain** enables wet glass in aircraft first-person views. **Refractive droplets** is on by default. Fine beads cling to the glass while larger drops slide with gravity and airflow. Refraction samples a copy of the scene after precipitation and before the HUD. It costs one full-size color copy per wet cockpit frame. Turn off refraction for the lightweight streak overlay, or turn off canopy rain to keep just the outside rain.

The effect uses screen depth to protect nearby instruments and frames. It cannot identify every transparent pane or distinguish open cockpits. It works with both particle and GPU clouds.

**Hide stock rain during weather override** defaults to on. SP2 can draw its own rain during heavy overcast using a different wind vector. This option skips the stock rain handler's frame update while WW controls the weather. Disabling the override or WW returns control to SP2. Outside WW streaks follow the local wind and the camera's motion. Set **Rain dens** to zero to isolate stock rain when comparing the two.

## AI lightning in Fly Solo

**Lightning Strikes → Include airborne AI within 12 km** is on by default and persists across preset changes. **Direct aircraft strikes** controls automatic hits on both the player and AI. Turn off just the AI option to keep player strikes. **Strike Nearest Airborne AI** skips the random roll but still checks range from the flight camera, weather, cooldown and target eligibility. It needs lightning, direct strikes and AI strikes enabled, with nonzero storm intensity and hit risk.

Every quarter second WW checks locally simulated traffic against the storm at each aircraft. The rate is 85% of the player rate under the same conditions. AI needs at least 55 m of ground clearance and altitude, and at least 18 m/s of speed. Each struck aircraft gets its own cooldown of 1.25 times the selected interval, with a six-second minimum. Parked, critically damaged, unloading and player-controlled aircraft are excluded from AI selection.

The pilot's pre-strike warning includes blue electrical arcs across the airframe. Nearby AI strikes have no pilot warning. Bolts have a luminous core, a blue halo and a second return stroke. A direct hit briefly lights the impact area. The cloud flash and delayed thunder depend on distance. **Jolt**, **Brief throttle dip** and **Airframe electrical damage** also apply to AI. The optional throttle dip uses 12% of the pre-strike command for a random duration between **EMP min** and **EMP max**. Damage defaults to off. An AI hit leaves the player's controls, sensors, lock and warning indicators alone.

## Weather on foot

When you leave the aircraft in Fly Solo, the storm keeps moving. Wind and weather audio follow the player, and the camera still sees rain, cloud cover and lightning. The weather controls work on foot. Boarding resumes the radar feed and aircraft effects. Nearby AI aircraft can still be struck while you are on foot. Leaving clears its input overrides and instrument interference. The mod applies no extra forces to the walking character.

## Tempest and low-altitude flight

The GPU renderer dims the scene under thick overcast, with stronger attenuation inside the cloud and a separate light level for nearby surfaces. Lightning briefly illuminates the cloud. A direct hit on your aircraft leaves a pale blue afterglow that fades in about 1.2 seconds. Distant flashes and hits on other aircraft keep their shorter flash. The game clock and HUD brightness are unchanged.

Vertical gusts and drafts fade out over the last 400 m of descent and reach zero at 12 m. The local aircraft and its wing samples share an estimate of surface elevation from SP2's AGL reading. That correction fades back to the sea-level model between 100 and 300 m horizontally from the player. Buffet applies torque to connected bodies. Automatic lightning rechecks the 35 m exclusion height during its warning.

For a sudden acceleration, look for `[WutheringWinds] Speed trace` in `Player.log` in the SimplePlanes 2 data folder. The event compares physics speed, wind and airspeed over 20 physics ticks. It also includes vertical velocity in the middle component of each vector. It can fire during ordinary fast passes and does not imply a fault. No continuous flight log is saved during normal play.

## Scope

The solver places moving cells on a seeded world grid and uses SP2 physics time. Each aircraft and wing query sees wind at its sample points, including global position shifts and the optional wing transform. Harmony patches the two synchronous WindQueryManager overloads in memory. The asynchronous job path and game files are untouched. Wind is spatial and can affect other locally simulated objects. Additional continuous buffet and instrument EMP apply only to the primary local aircraft.

Under **3D Clouds & Rain**, choose **GPU** (default) or **GPU High** for the high deck, distant banks and fly-through storm cells. The GPU samples the same moving cells as the wind and radar. The distant banks add scenery only. The main flight camera renders the volume at reduced resolution and composites it against scene depth. GPU High increases both resolution and sample count. **Particles** keeps stock skies and uses soft local puffs. This is also the fallback for unsupported cameras and shader load failures. Rain uses particles. Lightning flashes also use an overlay.

The shader and density texture are embedded in the DLL. Normal builds use the included Windows bundle. After editing the shader, run `.\WeatherShaders\build.ps1` with Unity CLI and Unity 2022.3.9f1 installed, then rebuild the plugin. SP2 0.7.11.104 rejected a bundle built with Unity 6000.6.8f1.

This release omits the ship motion features of WutheringTides. The wave link uses Crest when its wind is not supplied by a WindZone. Funky Trees interference wraps built-in properties and recompiles the variable system. Independently compiled expressions and Lua displays may continue to read normal data.

Custom weather fronts and a timeline editor are outside this release. VR and split-screen remain unverified. A scripted Fly Solo test interrupted a missile lock and blocked a shot during interference. Other weapons and networked firing still need testing.
