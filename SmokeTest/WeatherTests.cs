using System.Collections;
using Assets.Scripts.Flight;
using Assets.Scripts.Flight.Cameras;
using Assets.Scripts.Input;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using WaveHarmonic.Crest;
using WaveHarmonic.Crest.Internal;

public sealed partial class SmokeTest
{
    void WeatherMath()
    {
        var cfg = WutheringWindsConfig.CreateDefault();
        Require(WutheringWindsConfig.Parse("key_button = F9").KeyButton == KeyCode.Insert, "Reserved F9");
        var legacy = WutheringWindsConfig.Parse("preset = Tempest");
        Require(legacy.RainOpacity == 55 && !legacy.ShowEmpBanner, "Existing rain and EMP defaults");
        Require(WutheringWindsConfig.Parse("rain_opacity = -1").RainOpacity == 0 &&
            WutheringWindsConfig.Parse("rain_opacity = 120").RainOpacity == 100, "Rain opacity bounds");
        float Glow(float age) => StormFieldSolver.PilotAfterglow(age);
        Require(Glow(0) > 0.89f && Glow(0) == Glow(0.16f) && Glow(0.3f) > 0.59f &&
            Glow(0.3f) < Glow(0.16f) && Glow(1f) > 0 && Glow(1f) < 0.06f &&
            Glow(1.25f) == 0 && Glow(100f) == 0, "Pilot afterglow envelope");
        var storm = new AtmosphereSample { CloudImmersion = 1, ElectricHazard = 1 };
        float Rate(float agl, float speed) => StormFieldSolver.ComputeAiStrikeRatePerSecond(storm, agl, speed, legacy);
        float playerRate = StormFieldSolver.ComputePlayerStrikeRatePerSecond(storm, 500, legacy);
        Require(playerRate > 0 && Mathf.Abs(Rate(500, 120) - 0.85f * playerRate) < 0.00001f, "AI strike scaling");
        Require(Rate(54, 120) == 0 && Rate(500, 17) == 0, "Low and slow AI protection");
        storm.AboveCloudDeck = 1;
        Require(Rate(15000, 120) == 0, "AI above cloud deck");
        storm.AboveCloudDeck = 0;
        legacy.AiStrikeEnabled = false;
        Require(Rate(500, 120) == 0, "AI lightning switch");
        cfg.AiStrikeEnabled = false;
        cfg.RainOpacity = 75;
        cfg.ShowEmpBanner = true;
        var a = new StormCellField();
        var b = new StormCellField();
        for (int i = 0; i < WutheringWindsConfig.PresetNames.Length; i++)
        {
            cfg.ApplyPreset(i);
            Require(cfg.RainOpacity == 75 && cfg.ShowEmpBanner, "Preset changed visual preferences");
            cfg.CloudQuality = i % 3;
            cfg.SuppressStockRain = i % 2 == 0;
            cfg.RefractDrops = i % 4 == 0;
            Require(!cfg.StrikePartDamage, "Unsafe preset default");
            var copy = WutheringWindsConfig.Parse(cfg.Serialize(WutheringWinds.Version));
            Require(copy.Preset == i && copy.Serialize("test") == cfg.Serialize("test"), "Weather config " + i);
            for (int k = 0; k < 20; k++)
            {
                Vector3 world = new Vector3(2731 * k - 12300, 345 * k, 50000 - k * 3203);
                a.Sync(world, 5000 + k, 1234, cfg);
                b.Sync(world + Vector3.right * 820, 5000 + k, 1234, copy);
                var expected = StormFieldSolver.Evaluate(world, Vector3.forward * 130, 5000 + k, cfg, a);
                var actual = StormFieldSolver.Evaluate(world, Vector3.zero, 5000 + k, copy, b, true);
                Require(expected.TotalWind.magnitude <= 95.001f && expected.TotalWind == actual.TotalWind, "Wind mismatch " + i);
                if (i == WutheringWindsConfig.PresetClear) Require(expected.TotalWind == Vector3.zero, "Clear wind");
            }
        }
        cfg.ApplyPreset(WutheringWindsConfig.PresetTempest);
        Vector3 hill = new Vector3(2700, 1250, 1700);
        a.Sync(hill, 10, 42, cfg);
        var ground = StormFieldSolver.Evaluate(hill, Vector3.zero, 10, cfg, a, true, 1249);
        var approach = StormFieldSolver.Evaluate(hill, Vector3.zero, 10, cfg, a, true, 1100);
        var free = StormFieldSolver.Evaluate(hill, Vector3.zero, 10, cfg, a, true, 850);
        Require(ground.TotalWind.y == 0 && Mathf.Abs(approach.TotalWind.y) < Mathf.Abs(free.TotalWind.y) * 0.30f,
            "Elevated runway draft attenuation");
        Require(free.TotalWind == StormFieldSolver.Evaluate(hill, Vector3.zero, 10, cfg, a, true).TotalWind,
            "Wind changed above boundary layer");
        Logger.LogInfo("Weather math passed, 16 profiles and 320 samples plus elevated runway");
    }

    static bool EmpBannerMatches(bool visible)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        string Text(string field) => (string)typeof(FlightHud).GetField(field, flags).GetValue(null);
        return Text("extGlitchLabel") == (visible ? "EMP" : "") &&
            Text("extGlitchSublabel") == (visible ? "AVIONICS" : "");
    }

    IEnumerator CheckWalkingWeather(WutheringWinds winds, WutheringWindsConfig cfg, FlightScenePlayer player)
    {
        var scene = FlightSceneScript.Instance;
        var ac = player.Aircraft;
        var env = scene.Environment;
        var volume = typeof(WutheringWinds).GetProperty("VolumeActive", Fields);
        var trigger = typeof(WutheringWinds).GetMethod("TriggerManualStrikeNow", Fields);
        var ambient = typeof(WutheringWinds).GetField("ambient", Fields);
        cfg.ApplyPreset(WutheringWindsConfig.PresetTempest);
        cfg.PlayerStrikeEnabled = false;
        cfg.CloudQuality = 2;
        yield return new WaitForSecondsRealtime(0.5f);
        var seed = Read<int>(winds, "sessionSeed");
        for (int i = 0; i < 2; i++)
        {
            if (i == 1)
            {
                // Leave with an active EMP to check input and instrument cleanup.
                cfg.ShowEmpBanner = true;
                cfg.StrikeJoltStrength = 0;
                cfg.StrikePartDamage = false;
                trigger.Invoke(winds, null);
                yield return new WaitForFixedUpdate();
                Require(Read<object>(winds, "controls") != null, "No active strike before exit");
                Require(EmpBannerMatches(true), "EMP banner opt-in");
                cfg.ShowEmpBanner = false;
            }
            ambient.SetValue(winds, 30f);
            player.ExitAircraft(null, null);
            yield return new WaitForSecondsRealtime(0.9f);
            Require(player.Aircraft == null && player.AvatarActive && winds.Active, "Weather stopped on foot");
            Require(Read<float>(winds, "ambient") > 20f && Read<int>(winds, "sessionSeed") == seed,
                "Weather restarted on exit");
            Require(!env.DynamicWeatherEnabled && env.WeatherValue > 2 && (bool)volume.GetValue(winds),
                "Missing Tempest sky on foot");
            Require(!FlightHud.HasExternalWeatherRadar && FlightHud.ExternalGlitchLevel == 0 &&
                Read<object>(winds, "controls") == null && !Read<bool>(winds, "cockpit") &&
                !(bool)typeof(WutheringWinds).GetProperty("GlassActive", Fields).GetValue(winds), "Aircraft effects leaked on foot");
            var field = Read<StormCellField>(winds, "cellField");
            Vector3 global = player.GlobalPosition;
            global.y -= Assets.Scripts.GameWorld.Instance.SeaLevel.GetValueOrDefault();
            var wind = scene.WindQueryManager.QueryWindVelocity(player.FramePosition);
            var rain = Read<ParticleSystem>(winds, "rain");
            Logger.LogInfo($"On foot {i}: player={global} field={field.Origin} wind={wind} rain={rain.particleCount} weather={env.WeatherValue}");
            Require(Vector3.Distance(field.Origin, global) < 1 && wind.magnitude > 0.1f &&
                rain.isPlaying && rain.particleCount > 0, "Missing avatar wind or rain");
            Require(WutheringWinds.TrySampleSeaWeather(player.GlobalPosition, out _, out _, out _, out _, out _, out _),
                "Missing sea weather on foot");
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, $"on-foot-{i}.png"));
            yield return new WaitForSecondsRealtime(0.25f);
            trigger.Invoke(winds, null);
            Require(!Read<bool>(winds, "manual"), "Direct strike armed on foot");
            ambient.SetValue(winds, 0f);
            yield return new WaitForFixedUpdate();
            Require(Read<float>(winds, "ambient") > 0 && Read<float>(winds, "skyFlash") > 0, "No ambient lightning on foot");
            player.EnterPreviousAircraft();
            yield return new WaitForSecondsRealtime(0.6f);
            Require(player.Aircraft == ac && winds.Active && (bool)volume.GetValue(winds) &&
                FlightHud.HasExternalWeatherRadar && Read<int>(winds, "sessionSeed") == seed, "Weather failed on re-entry");
        }
        Logger.LogInfo("Tempest exit and re-entry passed twice");
    }

    IEnumerator CheckRain(WutheringWinds winds, WutheringWindsConfig cfg)
    {
        var manager = CameraManagerScript.Instance;
        var original = manager.Controller;
        string key = GameInputs.Instance.NextView.Id;
        bool saved = PlayerPrefs.HasKey(key);
        string value = PlayerPrefs.GetString(key);
        var glass = typeof(WutheringWinds).GetProperty("GlassActive", Fields);
        var rain = Read<ParticleSystem>(winds, "rain");
        bool Suppressed() => Read<int>(winds, "stockRainSkippedFrame") >= Time.frameCount - 1;
        void Capture(string name) => ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, name + ".png"));
        try
        {
            cfg.ApplyPreset(WutheringWindsConfig.PresetTempest);
            cfg.PlayerStrikeEnabled = false;
            cfg.CloudQuality = 1;
            cfg.LocalShowers = false;
            cfg.RainIntensity = 0;
            cfg.SuppressStockRain = false;
            manager.SwitchToViewMode("Orbit View", false, false);
            yield return new WaitForSecondsRealtime(1f);
            var handler = FindFirstObjectByType<ParticleHandler>();
            var scene = FlightSceneScript.Instance;
            Require(handler && Read<bool>(handler, "_isRaining") && !Suppressed() && rain.particleCount == 0, "Stock rain only");
            Logger.LogInfo($"Stock rain active at {scene.Environment.WeatherValue}, stock wind={scene.WindManager.WindVelocity}, WW wind={scene.WindQueryManager.QueryWindVelocity(manager.MainCamera.transform.position)}");
            Capture("rain-stock");
            yield return new WaitForSecondsRealtime(0.25f);
            cfg.SuppressStockRain = true;
            yield return new WaitForSecondsRealtime(0.5f);
            Require(Suppressed() && rain.particleCount == 0, "Rain suppression");
            Capture("rain-none");
            yield return new WaitForSecondsRealtime(0.25f);
            cfg.RainIntensity = 160;
            yield return new WaitForSecondsRealtime(0.5f);
            Require(Suppressed() && rain.particleCount > 0 && !(bool)glass.GetValue(winds), "WW exterior rain");
            Capture("rain-ww");
            yield return new WaitForSecondsRealtime(0.25f);
            var views = Read<System.Collections.Generic.List<CameraController>>(manager, "_cameraControllers");
            var cockpit = views.Find(v => v is CockpitCameraController || v.IsFirstPerson);
            Require(cockpit != null, "No cockpit for glass test");
            manager.SwitchToCamera(cockpit);
            yield return new WaitForSecondsRealtime(1.5f);
            Require((bool)glass.GetValue(winds), "No canopy pass");
            Capture("glass");
            var particles = new ParticleSystem.Particle[rain.main.maxParticles];
            int PeakAlpha()
            {
                int count = rain.GetParticles(particles);
                int peak = 0;
                for (int i = 0; i < count; i++) peak = Mathf.Max(peak, particles[i].startColor.a);
                return peak;
            }
            int reduced = PeakAlpha(), density = rain.particleCount;
            float savedOpacity = cfg.RainOpacity;
            yield return new WaitForSecondsRealtime(0.3f);
            cfg.RainOpacity = 100;
            yield return new WaitForSecondsRealtime(0.3f);
            int full = PeakAlpha();
            Logger.LogInfo($"Rain opacity {savedOpacity}% vs 100%: peak alpha {reduced}/{full}, drops {density}/{rain.particleCount}");
            Require(full > 0 && Mathf.Abs(reduced - full * 0.55f) <= 2 && density == rain.particleCount,
                "Rain opacity or density");
            Capture("glass-full");
            yield return new WaitForSecondsRealtime(0.25f);
            cfg.RainOpacity = 0;
            yield return new WaitForSecondsRealtime(0.3f);
            Require(!(bool)glass.GetValue(winds) && rain.particleCount == 0 && Read<float>(winds, "rainCoverage") > 0,
                "Invisible rain changed weather or still rendered");
            cfg.RainOpacity = savedOpacity;
            cfg.CloudQuality = 0;
            yield return new WaitForSecondsRealtime(0.6f);
            Require((bool)glass.GetValue(winds), "Glass with particle clouds");
            Capture("glass-particles");
            yield return new WaitForSecondsRealtime(0.25f);
            cfg.RefractDrops = false;
            yield return new WaitForSecondsRealtime(0.3f);
            Require(!(bool)glass.GetValue(winds), "Glass toggle");
            cfg.RefractDrops = true;
            cfg.RainEnabled = false;
            yield return new WaitForSecondsRealtime(0.3f);
            Require(!(bool)glass.GetValue(winds) && rain.particleCount == 0, "Dry glass");
            cfg.ControlWeather = false;
            yield return new WaitForSecondsRealtime(0.3f);
            Require(!Suppressed(), "Stock rain not restored");
            Logger.LogInfo("Stock, suppressed, WW rain and cockpit refraction passed");
        }
        finally
        {
            cfg.ControlWeather = true;
            manager.SwitchToCamera(original);
            if (saved) PlayerPrefs.SetString(key, value); else PlayerPrefs.DeleteKey(key);
        }
    }

    IEnumerator CheckWeather(WutheringWinds winds, WutheringWindsConfig cfg, FlightScenePlayer player)
    {
        var scene = FlightSceneScript.Instance;
        var ac = player.Aircraft;
        Logger.LogInfo($"Weather active={winds.Active} point={winds.PointQueries} wing={winds.WingSamples} radar={FlightHud.ExternalWeatherCellCount} state={Read<string>(winds, "status")}");
        Require(winds.Active && winds.PointQueries > 0 && winds.WingSamples > 0, "Missing wind queries");
        Require(FlightHud.ExternalWeatherCellCount > 0 && Read<Material>(winds, "cloudInk") != null, "Radar or particles");
        Require(WutheringWinds.TrySampleSeaWeather(ac.GlobalPosition, out var sea, out _, out _, out _, out _, out _) && sea.magnitude > 0, "Sea contract");
        Logger.LogInfo($"Physics pos={ac.Position} cached pivot={ac.CenterOfMass.CenterOfMass} velocity={ac.Velocity.magnitude} damage={ac.Damage} MSL={ac.Altitude} worldY={ac.GlobalPosition.y}");
        Require(!ac.CriticallyDamaged && ac.Velocity.magnitude < 300, "Unstable initial flight");
        var env = scene.Environment;
        Require(!env.DynamicWeatherEnabled && env.WeatherValue > 1, "Storm weather");
        var water = ManagerBehaviour<WaterRenderer>.Instance;
        Require(water != null, "Crest missing");
        Logger.LogInfo($"Crest speed={water.WindSpeed} expected={sea.magnitude * 3.6f} direction={water.WindDirection} zone={water.WindZone != null}");
        Require(Mathf.Abs(water.WindSpeed - sea.magnitude * 3.6f) < 0.1f &&
            Mathf.Abs(Mathf.DeltaAngle(water.WindDirection, Mathf.Atan2(sea.y, sea.x) * Mathf.Rad2Deg)) < 0.25f, "Wave link");
        Require(Mathf.Abs(env.CloudBottomHeight - cfg.CloudDeckBaseAltM) < 1f &&
            Mathf.Abs(env.CloudTopHeight - cfg.CloudDeckTopAltM) < 1f, "Cloud heights");
        var volume = typeof(WutheringWinds).GetProperty("VolumeActive", Fields);
        Require((bool)volume.GetValue(winds), "No Render Graph composite");
        var rainChecks = CheckRain(winds, cfg);
        while (rainChecks.MoveNext()) yield return rainChecks.Current;
        cfg.ApplyPreset(WutheringWindsConfig.PresetTempest);
        cfg.PlayerStrikeEnabled = false;
        cfg.CloudQuality = 2;
        yield return new WaitForSecondsRealtime(0.5f);
        var camera = Assets.Scripts.Flight.Cameras.CameraManagerScript.Instance.MainCamera;
        var prior = camera.transform.rotation;
        float pitch = -24;
        void Sky(UnityEngine.Rendering.ScriptableRenderContext context, System.Collections.Generic.List<Camera> cameras)
        {
            camera.transform.rotation = Quaternion.Euler(pitch, prior.eulerAngles.y, 0);
        }
        UnityEngine.Rendering.RenderPipelineManager.beginContextRendering += Sky;
        try
        {
            yield return new WaitForSecondsRealtime(0.5f);
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, "tempest.png"));
            yield return new WaitForSecondsRealtime(0.5f);
            Require((bool)volume.GetValue(winds), "GPU High");
            cfg.Clouds3DEnabled = false;
            cfg.RainEnabled = false;
            pitch = -35;
            yield return new WaitForSecondsRealtime(0.5f);
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, "deck.png"));
            yield return new WaitForSecondsRealtime(0.5f);
            pitch = -24;
            cfg.Clouds3DEnabled = true;
            cfg.RainEnabled = true;
            cfg.CloudQuality = 0;
            yield return new WaitForSecondsRealtime(0.4f);
            Require(!(bool)volume.GetValue(winds) && Read<ParticleSystem>(winds, "clouds").gameObject.activeSelf, "Particle fallback");
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, "particles.png"));
            yield return new WaitForSecondsRealtime(0.4f);
        }
        finally
        {
            UnityEngine.Rendering.RenderPipelineManager.beginContextRendering -= Sky;
            camera.transform.rotation = prior;
        }
        cfg.CloudQuality = 1;
        cfg.ApplyPreset(WutheringWindsConfig.PresetYinshi);
        cfg.PlayerStrikeEnabled = false;
        yield return new WaitForSecondsRealtime(0.5f);
        Require((bool)volume.GetValue(winds), "GPU restore");
        Logger.LogInfo("GPU, GPU High and particle fallback passed");
        var hud = FindFirstObjectByType<FlightHud>();
        typeof(FlightHud).GetMethod("OpenPlanner", Fields).Invoke(hud, null);
        yield return new WaitForSecondsRealtime(0.9f);
        Require(Read<bool>(hud, "worldOpen") && FlightHud.HasExternalWeatherRadar, "WXR chart");
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, "weather-map.png"));
        yield return new WaitForSecondsRealtime(0.3f);
        typeof(FlightHud).GetMethod("ClosePlanner", Fields).Invoke(hud, null);
        var query = scene.WindQueryManager;
        var position = ac.Position + Vector3.up * 550;
        var points = new NativeArray<float3>(2, Allocator.Temp);
        var results = new NativeArray<float3>(2, Allocator.Temp);
        try
        {
            points[0] = float3.zero;
            points[1] = new float3(27, 2200, -55);
            query.QueryWindVelocity(points, results, float4x4.Translate(position));
            for (int i = 0; i < 2; i++)
                Require((query.QueryWindVelocity(position + (Vector3)points[i]) - (Vector3)results[i]).magnitude < 0.001f, "Wing transform");
            Require(math.distance(results[0], results[1]) > 0.1f, "Uniform wind");
        }
        finally { points.Dispose(); results.Dispose(); }

        var aiCheck = CheckAiLightning(winds, cfg, player);
        while (aiCheck.MoveNext()) yield return aiCheck.Current;
        cfg.PlayerStrikeEnabled = true;
        typeof(WutheringWinds).GetField("countdown", Fields).SetValue(winds, 0.001f);
        yield return new WaitForFixedUpdate();
        yield return new WaitForFixedUpdate();
        Require(Read<float>(winds, "countdown") < 0 && Read<float>(winds, "strikeAge") > 1, "Landing strike cancellation");
        cfg.PlayerStrikeEnabled = false;
        var controls = ac.Controls;
        controls.Throttle = 0.10f;
        float ambientRate = cfg.AmbientStrikeRate;
        cfg.AmbientStrikeRate = 0;
        cfg.StrikeGaugeGlitch = true;
        cfg.StrikeJoltStrength = 0;
        cfg.StrikeEmpMinSec = cfg.StrikeEmpMaxSec = 1.5f;
        float damage = ac.Damage;
        var baselineThrottle = ac.Controls.Throttle;
        typeof(WutheringWinds).GetMethod("TriggerManualStrikeNow", Fields).Invoke(winds, null);
        yield return new WaitForSecondsRealtime(0.3f);
        var emp = typeof(WutheringWinds).GetField("emp", Fields).GetValue(winds);
        Require(Mathf.Abs(controls.Throttle - baselineThrottle * 0.35f) < 0.01f, "Throttle dip");
        int count = (int)emp.GetType().GetProperty("Count").GetValue(emp);
        Logger.LogInfo("Lightning HUD=" + FlightHud.ExternalGlitchLevel + " FT sensor count=" + count);
        float flash = Read<float>(winds, "screenFlash");
        Logger.LogInfo($"Pilot afterglow at {Read<float>(winds, "strikeAge"):F3}s screen={flash:F3}");
        Require(flash > 0.2f && Read<float>(winds, "skyFlash") > flash, "Missing pilot afterglow");
        Require(EmpBannerMatches(false), "Unexpected EMP banner");
        Require(count > 0 && FlightHud.ExternalGlitchLevel > 0 && damage == ac.Damage, "Direct lightning effects");
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, "strike.png"));
        yield return new WaitForSecondsRealtime(1.6f);
        Require((int)emp.GetType().GetProperty("Count").GetValue(emp) == 0 && Read<object>(winds, "controls") == null, "EMP recovery");
        Require(Read<float>(winds, "screenFlash") == 0 && Read<float>(winds, "skyFlash") == 0, "Lingering pilot afterglow");
        cfg.AmbientStrikeRate = ambientRate;
        Logger.LogInfo($"Throttle before={baselineThrottle} after={ac.Controls.Throttle}");
        Require(Mathf.Abs(controls.Throttle - baselineThrottle) < 0.01f, "Throttle restore");
        controls.Throttle = 0;
        var walking = CheckWalkingWeather(winds, cfg, player);
        while (walking.MoveNext()) yield return walking.Current;
        cfg.ApplyPreset(WutheringWindsConfig.PresetClear);
        yield return new WaitForSecondsRealtime(0.4f);
        Require(query.QueryWindVelocity(position) == Vector3.zero && FlightHud.ExternalWeatherCellCount == 0, "Clear preset");
        cfg.Enabled = false;
        yield return new WaitForSecondsRealtime(0.25f);
        Require(!winds.Active && !FlightHud.HasExternalWeatherRadar && FlightHud.ExternalGlitchLevel == 0, "Weather cleanup");
        float baseline = env.WeatherValue;
        float originalSpeed = water.WindSpeed, originalDirection = water.WindDirection;
        float bottom = env.CloudBottomHeight, top = env.CloudTopHeight;
        bool dynamic = env.DynamicWeatherEnabled;
        cfg.Enabled = true;
        cfg.ApplyPreset(WutheringWindsConfig.PresetGale);
        yield return new WaitForSecondsRealtime(0.3f);
        cfg.ControlWeather = false;
        yield return null;
        Require(env.DynamicWeatherEnabled == dynamic && Mathf.Abs(env.WeatherValue - baseline) < 0.05f, "Weather restore");
        Require(Mathf.Abs(water.WindSpeed - originalSpeed) < 0.1f && Mathf.Abs(Mathf.DeltaAngle(water.WindDirection, originalDirection)) < 0.1f &&
            Mathf.Abs(bottom - env.CloudBottomHeight) < 1 && Mathf.Abs(top - env.CloudTopHeight) < 1, "Cloud and wave restore");
        cfg.ControlWeather = true;
        Logger.LogInfo("Weather runtime passed");
    }
}
