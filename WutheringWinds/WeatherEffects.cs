using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Audio;
using Assets.Scripts.Flight.Cameras;
using UnityEngine;
using UnityEngine.Rendering;

public partial class WutheringWinds
{
    GameObject effects;
    ParticleSystem clouds, rain;
    ParticleSystemRenderer rainRenderer;
    const int PuffsPerCell = 32;
    readonly ParticleSystem.Particle[] puffs = new ParticleSystem.Particle[StormCellField.MaxCells * PuffsPerCell];
    // Main stroke, three branches, glow and three pre-strike arcs.
    const int Glow = 4, Corona = 5;
    readonly LineRenderer[] bolts = new LineRenderer[Corona + 3];
    readonly List<Vector3> trunk = new List<Vector3>();
    readonly List<List<Vector3>> branches = new List<List<Vector3>>();
    Material cloudInk, lineInk, rainInk;
    Texture2D vapor, streak;
    StormAudioBank bank;
    AudioSource windSound, rainSound, rumble, charge;
    readonly List<(float due, AudioSource source)> thunder = new List<(float, AudioSource)>();
    float skyFlash, rainCoverage, viewAbove, mist, darkness, fog, nextPuffs;
    // Keep visual opacity independent of precipitation, audio and sea telemetry.
    float RainAlpha => cfg.RainOpacity * 0.01f;
    float boltFlash, screenFlashScale, screenFlash;
    bool cockpit;
    Vector3 flashPoint;

    void StartEffects()
    {
        if (effects == null)
        {
            effects = new GameObject("WW Weather");
            effects.transform.SetParent(transform, false);
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
            Debug.Log("[WutheringWinds] Weather shader " + shader);
            if (shader != null)
            {
                vapor = new Texture2D(128, 128, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < 128; y++)
                for (int x = 0; x < 128; x++)
                {
                    float u = (x - 63.5f) / 63.5f, v = (y - 63.5f) / 63.5f;
                    float noise = StormNoise.Fbm3D(new Vector3(u * 4, v * 4, 5.3f));
                    float a = Mathf.Clamp01(1 - u * u - v * v + noise * 0.24f);
                    vapor.SetPixel(x, y, new Color(1, 1, 1, a * a * (0.78f + noise * 0.3f)));
                }
                vapor.Apply(true, true);
                lineInk = new Material(shader) { renderQueue = 3001 };
                lineInk.SetFloat("_Surface", 1);
                lineInk.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                lineInk.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                lineInk.SetFloat("_ZWrite", 0);
                lineInk.SetFloat("_Cull", 0);
                lineInk.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                cloudInk = new Material(lineInk) { mainTexture = vapor, renderQueue = 3000 };
                clouds = Particles("Storm cells", cloudInk, puffs.Length);
                var main = clouds.main;
                main.simulationSpace = ParticleSystemSimulationSpace.Local;
                clouds.GetComponent<ParticleSystemRenderer>().sortMode = ParticleSystemSortMode.Distance;
                // A smooth footprint keeps near streaks from turning into solid bars.
                // Symmetric so either stretch-billboard UV orientation works.
                streak = new Texture2D(32, 32, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < 32; y++)
                for (int x = 0; x < 32; x++)
                {
                    float u = (x - 15.5f) / 15.5f, v = (y - 15.5f) / 15.5f;
                    float a = (1 - u * u) * (1 - v * v);
                    streak.SetPixel(x, y, new Color(1, 1, 1, a));
                }
                streak.Apply(false, true);
                rainInk = new Material(lineInk) { mainTexture = streak };
                rain = Particles("Rain", rainInk, rainDrops.Length);
                var drops = rain.main;
                drops.simulationSpace = ParticleSystemSimulationSpace.World;
                // Positions and velocities are integrated once at camera render time.
                drops.simulationSpeed = 0;
                drops.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
                rainRenderer = rain.GetComponent<ParticleSystemRenderer>();
                rainRenderer.renderMode = ParticleSystemRenderMode.Stretch;
                rainRenderer.velocityScale = 0.025f;
                impactLight = new GameObject("WW impact flash").AddComponent<Light>();
                impactLight.transform.SetParent(effects.transform, false);
                impactLight.type = LightType.Point;
                impactLight.range = 48f;
                impactLight.shadows = LightShadows.None;
                impactLight.color = new Color(0.72f, 0.85f, 1);
                impactLight.enabled = false;
                for (int i = 0; i < bolts.Length; i++)
                {
                    var line = new GameObject("Lightning").AddComponent<LineRenderer>();
                    line.transform.SetParent(effects.transform, false);
                    line.sharedMaterial = lineInk;
                    line.useWorldSpace = false;
                    line.numCapVertices = 2;
                    line.enabled = false;
                    bolts[i] = line;
                }
            }
        }
        effects.SetActive(true);
        nextPuffs = 0;
    }

    ParticleSystem Particles(string title, Material ink, int count)
    {
        var ps = new GameObject(title).AddComponent<ParticleSystem>();
        ps.transform.SetParent(effects.transform, false);
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.maxParticles = count;
        main.playOnAwake = false;
        main.startSpeed = 0;
        var emission = ps.emission;
        emission.enabled = false;
        ps.GetComponent<ParticleSystemRenderer>().sharedMaterial = ink;
        return ps;
    }

    readonly ParticleSystem.Particle[] rainDrops = new ParticleSystem.Particle[3000];
    readonly Vector3[] rainOffsets = new Vector3[3000];
    readonly System.Random rainRandom = new System.Random(27419);
    int liveRain, rainFrame = -1;
    Vector3 previousEye;

    static float WrapRain(float v, float size) => Mathf.Repeat(v + size * 0.5f, size) - size * 0.5f;

    // Keep a periodic volume around the actual eye. Stretch billboards need
    // the same apparent velocity as the drops, including flybys and free look.
    void UpdateRain(Camera cam, Vector3 eye, Vector3 wind)
    {
        if (!rain || rainFrame == Time.frameCount) return;
        rainFrame = Time.frameCount;
        if (rainCoverage <= 0.005f || RainAlpha <= 0f)
        {
            if (liveRain > 0) rain.Clear();
            liveRain = 0;
            return;
        }
        float dt = Time.deltaTime;
        Vector3 travel = eye - previousEye;
        previousEye = eye;
        float limit = 5f + dt * 650f;
        if (liveRain == 0 || dt <= 0 || travel.sqrMagnitude > limit * limit) travel = Vector3.zero;
        Vector3 fall = new Vector3(wind.x, Mathf.Min(-10, wind.y - 24f), wind.z);
        Vector3 drift = fall * dt - travel;
        Vector3 relative = dt > 0 ? Vector3.ClampMagnitude(drift / dt, 340f) : fall;
        int count = Mathf.Clamp(Mathf.RoundToInt(1600 * rainCoverage), 1, rainDrops.Length);
        float alpha = 0.39f * RainAlpha;
        float near = (cockpit ? 3f : 1.5f) + relative.magnitude * rainRenderer.velocityScale;
        float size = Mathf.Clamp(cam.nearClipPlane * 4f, 56f, 320f);
        rain.transform.position = cam.transform.position;
        float Scatter() => ((float)rainRandom.NextDouble() - 0.5f) * size;
        for (int i = 0; i < count; ++i)
        {
            Vector3 v = rainOffsets[i] + drift;
            if (i >= liveRain) v = new Vector3(Scatter(), Scatter(), Scatter());
            v = rainOffsets[i] = new Vector3(WrapRain(v.x, size), WrapRain(v.y, size), WrapRain(v.z, size));
            ref var drop = ref rainDrops[i];
            drop.position = cam.transform.position + v;
            if (dt > 0 || i >= liveRain) drop.velocity = relative;
            float fade = Mathf.InverseLerp(near, near + 4, v.magnitude);
            float scale = 0.7f + (i % 11) * 0.05f;
            drop.startColor = new Color(0.8f, 0.88f, 1f, alpha * fade * scale);
            drop.startSize = 0.023f * scale * (size / 56f);
            drop.startLifetime = drop.remainingLifetime = 1f;
        }
        rain.SetParticles(rainDrops, count);
        liveRain = count;
    }

    void UpdateClouds(Vector3 offset)
    {
        if (clouds == null) return;
        clouds.transform.position = -offset;
        if (Time.unscaledTime < nextPuffs) return;
        nextPuffs = Time.unscaledTime + 0.10f;
        int n = 0;
        for (int i = 0; i < cellField.Count; i++)
        {
            var c = cellField.Cells[i];
            uint state = (uint)c.Seed;
            float Rand()
            {
                state = unchecked(state * 1664525u + 1013904223u);
                return (state >> 8) / 16777216f;
            }
            for (int k = 0; k < PuffsPerCell; k++)
            {
                float h = (k + Rand()) * (1.75f / PuffsPerCell) - 0.875f;
                float r = Mathf.Sqrt((1 - h * h) * Rand()) * c.Radius * 0.76f;
                float angle = Rand() * Mathf.PI * 2;
                float size = c.Radius * (1.5f + Rand() * 0.95f);
                size = Mathf.Min(size, (c.TopAlt - c.BaseAlt) * 1.3f);
                float shade = (cfg.SkyStormOverride ? 0.33f : 0.74f) + h * 0.16f;
                var color = new Color(shade, shade + 0.035f, shade + 0.085f, c.Visibility * 0.68f * Mathf.Clamp01(cfg.Intensity * 0.01f));
                puffs[n++] = new ParticleSystem.Particle
                {
                    position = c.AbsCenter + new Vector3(r * Mathf.Cos(angle), h * (c.TopAlt - c.BaseAlt) * 0.5f, r * Mathf.Sin(angle)),
                    startSize = size, rotation = Rand() * 360f, startColor = color,
                    remainingLifetime = 5, startLifetime = 5, randomSeed = state
                };
            }
        }
        clouds.SetParticles(puffs, n);
        if (!clouds.isPlaying) clouds.Play();
    }

    void Bolt(int index, bool direct)
    {
        Vector3 pos = cellField.Origin;
        var cell = index >= 0 && index < cellField.Count ? cellField.Cells[index] : default;
        Vector3 start = cell.Radius > 0 ? cell.AbsCenter : pos + Vector3.up * 1500;
        if (direct) start.y = Mathf.Max(start.y, pos.y + 850);
        Vector3 end = direct ? pos : new Vector3(start.x + 200, 0, start.z - 530);
        float distance = (end - pos).magnitude;
        RenderBolt(start, end, cell.Seed, distance, direct ? 1 : Mathf.Lerp(0.55f, 0.12f, distance / 8500f), random.Next(), direct);
    }

    // Geometry and cloud flashes use absolute weather coordinates. Only the
    // transform carrying the lines moves when the game shifts its origin.
    void RenderBolt(Vector3 start, Vector3 end, int cellSeed, float distance, float brightness, int seed, bool direct, float screenScale = 0.56f)
    {
        flashSeed = cellSeed;
        flashPoint = start;
        boltFlash = skyFlash = brightness;
        screenFlashScale = screenScale;
        if (lineInk != null)
        {
            StormFieldSolver.BuildBoltGeometry(start, end, 5, 3, seed, trunk, branches);
            BeginStroke(end, distance, direct);
        }
        if (cfg.AudioEnabled && bank != null)
        {
            var sound = Source(distance < 1000 ? bank.ThunderClose : bank.ThunderDistant, false);
            sound.volume = cfg.MasterVolume * cfg.ThunderVolume * 0.0001f * StormFieldSolver.ComputeThunderVolume(distance);
            thunder.Add((simTime + StormFieldSolver.ComputeThunderDelay(distance), sound));
        }
    }

    AudioSource Source(AudioClip clip, bool loop = true)
    {
        var source = effects.AddComponent<AudioSource>();
        source.clip = clip;
        source.loop = loop;
        source.playOnAwake = false;
        source.outputAudioMixerGroup = AudioStore.Environments;
        source.volume = 0;
        return source;
    }

    void UpdateSound()
    {
        if (cfg.AudioEnabled && bank == null)
        {
            bank = new StormAudioBank();
            bank.BuildAll();
            windSound = Source(bank.WindLoop);
            rainSound = Source(bank.RainLoop);
            rumble = Source(bank.StormRumbleLoop);
            charge = Source(bank.StaticLoop);
        }
        if (bank == null) return;
        float master = cfg.AudioEnabled && Time.timeScale > 0 ? cfg.MasterVolume * 0.01f : 0;
        float volume = master * cfg.RainWindVolume * 0.01f;
        Loop(windSound, volume * Mathf.Clamp01(lastSample.TotalWind.magnitude / 45f) * 0.6f);
        Loop(rainSound, volume * rainCoverage * 0.7f);
        Loop(rumble, cfg.LightningEnabled ? volume * lastSample.ElectricHazard * 0.6f : 0);
        Loop(charge, countdown > 0 ? master * 0.34f : 0);
        for (int i = thunder.Count - 1; i >= 0; i--)
        {
            var item = thunder[i];
            if (cfg.AudioEnabled)
            {
                if (item.due >= 0 && simTime < item.due) continue;
                if (item.due >= 0)
                {
                    item.source.Play();
                    thunder[i] = (-1, item.source);
                    continue;
                }
                if (item.source.isPlaying) continue;
            }
            Destroy(item.source);
            thunder.RemoveAt(i);
        }
    }

    static void Loop(AudioSource source, float volume)
    {
        source.volume = Mathf.Clamp01(volume);
        if (volume > 0 && !source.isPlaying) source.Play();
        else if (volume <= 0 && source.isPlaying) source.Stop();
    }

    void UpdateEffects()
    {
        var manager = CameraManagerScript.Instance;
        if (manager == null || manager.MainCamera == null) return;
        var camera = manager.MainCamera;
        cockpit = aircraft != null && manager.Controller != null && manager.Controller.IsFirstPerson;
        Vector3 offset = WeatherOffset;
        Vector3 eye = camera.transform.position + offset;
        var field = FieldAt(eye);
        darkness = StormFieldSolver.ViewExtinction(eye, field, cfg, out mist, out viewAbove);
        fog = Mathf.Clamp01(1 - eye.y / 650f) * cfg.SeaFog * 0.01f;
        rainCoverage = cfg.RainEnabled ? cfg.RainIntensity * cfg.Intensity * 0.0001f *
            (cfg.LocalShowers ? field.ShowerCoverage(eye) : 1 - viewAbove) : 0;
        float blend = 1 - Mathf.Exp(-Time.deltaTime * 7);
        gustSmoothed = Vector3.Lerp(gustSmoothed, lastSample.GustWind, blend);
        turbShakeSmoothed = Mathf.Lerp(turbShakeSmoothed, lastSample.TurbulenceLevel, blend);
        strikeShakeAmp = Mathf.Clamp01(1 - strikeAge * 0.8f);
        if (clouds != null && clouds.gameObject.activeSelf == VolumeActive) clouds.gameObject.SetActive(!VolumeActive);
        if (!VolumeActive) UpdateClouds(offset);
        if (rain != null)
        {
            if (rainRenderer.forceRenderingOff != VolumeActive)
            {
                rainRenderer.forceRenderingOff = VolumeActive;
                foreach (var line in bolts) line.forceRenderingOff = VolumeActive;
            }
            if (!rain.isPlaying) rain.Play();
        }
        // Only a hit on the local pilot starts the long exposure. Other bolts
        // keep their own brightness and distance attenuation during recovery.
        boltFlash = Mathf.Max(0, boltFlash - Time.deltaTime * 3.5f);
        float afterglow = StormFieldSolver.PilotAfterglow(strikeAge);
        skyFlash = Mathf.Max(boltFlash, afterglow);
        screenFlash = Mathf.Max(boltFlash * screenFlashScale, afterglow * 0.71f);
        if (lineInk)
        {
            UpdateStroke(offset);
            UpdateCorona();
        }
        UpdateSound();
    }

    void DrawOverlays()
    {
        if (!weatherActive || Event.current.type != EventType.Repaint) return;
        var old = GUI.color;
        float strength = Mathf.Clamp01(cfg.Intensity * 0.01f);
        var screen = new Rect(0, 0, Screen.width, Screen.height);
        if (!VolumeActive)
        {
            float grey = 0.74f - darkness * 0.42f;
            float haze = cfg.SkyStormOverride ? cfg.StormFogBoost * 0.0012f * (1 - viewAbove) : 0;
            if (cfg.SkyStormOverride) grey = Mathf.Lerp(0.25f, grey, Mathf.Clamp01(mist * 3f));
            GUI.color = new Color(grey, grey + 0.04f, grey + 0.09f,
                strength * Mathf.Max(mist * cfg.CloudWhiteout * 0.01f, Mathf.Max(fog * 0.62f, haze)));
            GUI.DrawTexture(screen, Texture2D.whiteTexture);
        }
        if (cockpit && cfg.CanopyRain && RainAlpha > 0f && rainCoverage > 0.005f && vapor != null &&
            (!cfg.RefractDrops || volumeFailed || volume == null || volume.Glass.NeedsOverlay))
        {
            GUI.color = new Color(0.82f, 0.94f, 1, RainAlpha * Mathf.Min(0.48f, rainCoverage * 0.32f));
            for (int i = 0; i < 115; i++)
            {
                float t = Mathf.Repeat(i * 0.618f + simTime * (0.4f + i % 7 * 0.11f), 1);
                float x = Mathf.Repeat(i * 0.4142f + t * 0.038f, 1);
                GUI.DrawTexture(new Rect(x * screen.width, t * screen.height, 3 + i % 6, 10 + i % 24), vapor);
            }
        }
        if (screenFlash > 0)
        {
            GUI.color = new Color(0.84f, 0.91f, 1, screenFlash);
            GUI.DrawTexture(screen, Texture2D.whiteTexture);
        }
        if (strikeAge < 3 && cfg.StrikeHudGlitch && !hud.GlitchActive)
        {
            GUI.color = new Color(0.7f, 1, 0.9f, (3 - strikeAge) * 0.07f);
            for (int i = 0; i < 22; i++)
                GUI.DrawTexture(new Rect(0, Mathf.Repeat(i * 0.618f + simTime * 2, 1) * screen.height,
                    screen.width, 1 + i % 3), Texture2D.whiteTexture);
        }
        if (alertPhase > 0 && !hud.AlertHandled)
        {
            GUI.color = alertPhase == 1 ? Color.yellow : new Color(1, 0.35f, 0.15f);
            GUI.Label(new Rect(screen.width / 2 - 70, screen.height * 0.32f, 180, 32),
                alertPhase == 1 ? "STATIC CHARGE" : "LIGHTNING STRIKE");
        }
        GUI.color = old;
    }

    void StopEffects()
    {
        volume?.Glass.Clear();
        liveRain = 0;
        if (effects != null) effects.SetActive(false);
        foreach (var line in bolts) if (line != null) line.enabled = false;
        if (impactLight) impactLight.enabled = false;
        coronaReady = false;
        strokeDuration = 0;
        foreach (var item in thunder) Destroy(item.source);
        thunder.Clear();
        gustSmoothed = Vector3.zero;
        turbShakeSmoothed = strikeShakeAmp = 0;
    }

    void DisposeEffects()
    {
        volume?.Dispose();
        bank?.Dispose();
        if (cloudInk != null) Destroy(cloudInk);
        if (lineInk != null) Destroy(lineInk);
        if (rainInk != null) Destroy(rainInk);
        if (streak != null) Destroy(streak);
        if (vapor != null) Destroy(vapor);
    }
}
