using System;
using System.Collections.Generic;
using UnityEngine;

public static class ViewDistanceTests
{
    private static int passed;
    private static int failed;
    private static readonly List<string> failures = new List<string>();

    public static void RunAll()
    {
        passed = 0;
        failed = 0;
        failures.Clear();

        Run("ConfigRoundTripAndDefaults", TestConfigRoundTripAndDefaults);
        Run("RejectNonFiniteConfig", TestRejectNonFiniteConfig);
        Run("FogAndCloudHazeMath", TestFogAndCloudHazeMath);
        Run("OcclusionMinPixelMath", TestOcclusionMinPixelMath);
        Run("ProximityGuardsAndClamps", TestProximityGuardsAndClamps);
        Run("CameraAndCrestSkirtMath", TestCameraAndCrestSkirtMath);
        Run("TrackKeysAndButtonLabel", TestTrackKeysAndButtonLabel);
        Run("OptimalAndVanillaPresets", TestOptimalAndVanillaPresets);

        Debug.Log(string.Format("[ViewDistanceTests] finished: passed={0}, failed={1}", passed, failed));
        if (failed > 0)
        {
            foreach (string f in failures) Debug.LogError("[ViewDistanceTests] FAIL: " + f);
            throw new Exception("ViewDistance tests failed");
        }
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            passed++;
            Debug.Log("[ViewDistanceTests] PASS: " + name);
        }
        catch (Exception e)
        {
            failed++;
            failures.Add(name + ": " + e.Message);
        }
    }

    private static void Check(bool cond, string msg)
    {
        if (!cond) throw new Exception(msg);
    }

    private static void CheckNear(float actual, float expected, float tol, string msg)
    {
        if (float.IsNaN(actual) || float.IsInfinity(actual) || Mathf.Abs(actual - expected) > tol)
            throw new Exception(string.Format("{0} (expected {1}, got {2}, tol {3})", msg, expected, actual, tol));
    }

    private static void TestConfigRoundTripAndDefaults()
    {
        var cfg = new ViewDistanceConfig();
        Check(cfg.Enabled, "default enabled");
        CheckNear(cfg.Percent, 100f, 1e-4f, "default percent");
        CheckNear(cfg.FogPercent, -1f, 1e-4f, "default fogPercent");
        Check(cfg.DoFog && cfg.DoCloudHaze && cfg.DoOcclusion && cfg.DoProximity && cfg.DoCamera && cfg.DoWater, "default toggles");
        Check(!cfg.DoLod, "LOD bias should default off on SP2");

        cfg.Percent = 250f;
        cfg.FogPercent = 0f;
        cfg.DoOcclusion = false;
        cfg.DoLod = true;
        cfg.MinOcclusionPx = 3.5f;
        cfg.ButtonPos = new Vector2(0.125f, 0.25f);
        cfg.KeyMenu = KeyCode.F7;
        cfg.ProxExclude = new[] { "Cthulhu", "BrownPearl", "CustomEgg" };

        string text = cfg.Format("0.1.0");
        var loaded = new ViewDistanceConfig();
        int bad = 0;
        loaded.LoadLines(text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None), _ => bad++);

        Check(bad == 0, "round-trip had bad lines: " + bad);
        CheckNear(loaded.Percent, 250f, 1e-4f, "percent round-trip");
        CheckNear(loaded.FogPercent, 0f, 1e-4f, "fogPercent=0 round-trip");
        Check(!loaded.DoOcclusion && loaded.DoLod, "toggle round-trip");
        CheckNear(loaded.MinOcclusionPx, 3.5f, 1e-4f, "minocclpx round-trip");
        CheckNear(loaded.ButtonPos.x, 0.125f, 1e-4f, "buttonpos x");
        CheckNear(loaded.ButtonPos.y, 0.25f, 1e-4f, "buttonpos y");
        Check(loaded.KeyMenu == KeyCode.F7, "key_menu round-trip");
        Check(loaded.IsExcluded("the_cthulhu_trigger") && loaded.IsExcluded("customegg"), "proxexclude match");
        Check(!loaded.IsExcluded("Bannock"), "proxexclude non-match");

        // Named fogpercent aliases
        loaded.LoadLines(new[] { "fogpercent = same" }, _ => bad++);
        CheckNear(loaded.FogPercent, -1f, 1e-4f, "fogpercent=same");
        loaded.LoadLines(new[] { "fogpercent = clear" }, _ => bad++);
        CheckNear(loaded.FogPercent, 0f, 1e-4f, "fogpercent=clear");
        loaded.LoadLines(new[] { "fogpercent = 300%" }, _ => bad++);
        CheckNear(loaded.FogPercent, 300f, 1e-4f, "fogpercent=300%");
        Check(bad == 0, "aliases had bad lines");
    }

    private static void TestRejectNonFiniteConfig()
    {
        var cfg = new ViewDistanceConfig();
        int bad = 0;
        cfg.LoadLines(new[]
        {
            "percent = NaN",
            "percent = Infinity",
            "maxfar = -Infinity",
            "uiscale = NaN"
        }, _ => bad++);

        Check(bad == 4, "expected 4 bad lines, got " + bad);
        CheckNear(cfg.Percent, 100f, 1e-4f, "percent preserved after bad input");
        CheckNear(cfg.MaxFar, 300000f, 1e-4f, "maxfar preserved after bad input");
        CheckNear(cfg.UiScale, 0f, 1e-4f, "uiscale preserved after bad input");
    }

    private static void TestFogAndCloudHazeMath()
    {
        CheckNear(ViewDistanceMath.EffectiveFogDensityMultiplier(true, true, 100f, -1f), 1f, 1e-5f, "100% same");
        CheckNear(ViewDistanceMath.EffectiveFogDensityMultiplier(true, true, 200f, -1f), 0.5f, 1e-5f, "200% same");
        CheckNear(ViewDistanceMath.EffectiveFogDensityMultiplier(true, true, 50f, -1f), 2f, 1e-5f, "50% same");
        CheckNear(ViewDistanceMath.EffectiveFogDensityMultiplier(true, true, 100f, 0f), 0f, 1e-5f, "fog off");
        CheckNear(ViewDistanceMath.EffectiveFogDensityMultiplier(true, true, 100f, 400f), 0.25f, 1e-5f, "independent fog 400%");
        CheckNear(ViewDistanceMath.EffectiveFogDensityMultiplier(false, true, 200f, 0f), 1f, 1e-5f, "mod off restores 1");
        CheckNear(ViewDistanceMath.EffectiveFogDensityMultiplier(true, false, 200f, 0f), 1f, 1e-5f, "doFog false restores 1");

        // Cloud atmospheric saturate distance (base 8 km, maxRender 50 km)
        CheckNear(ViewDistanceMath.EffectiveCloudSaturateDistance(8000f, 50000f, true, true, true, 100f, -1f), 8000f, 1f, "cloud sat 100%");
        CheckNear(ViewDistanceMath.EffectiveCloudSaturateDistance(8000f, 50000f, true, true, true, 200f, -1f), 16000f, 1f, "cloud sat 200%");
        CheckNear(ViewDistanceMath.EffectiveCloudSaturateDistance(8000f, 50000f, true, true, true, 100f, 0f), 50000f, 1f, "cloud sat fog off -> maxRender");
        CheckNear(ViewDistanceMath.EffectiveCloudSaturateDistance(8000f, 50000f, true, true, true, 1000f, -1f), 50000f, 1f, "cloud sat clamped to maxRender");
        CheckNear(ViewDistanceMath.EffectiveCloudSaturateDistance(8000f, 50000f, true, true, false, 200f, 0f), 8000f, 1f, "doCloudHaze false keeps base");
    }

    private static void TestOcclusionMinPixelMath()
    {
        CheckNear(ViewDistanceMath.EffectiveOcclusionMinPixelSize(15f, 1f, true, true, 1f), 15f, 1e-4f, "100%");
        CheckNear(ViewDistanceMath.EffectiveOcclusionMinPixelSize(15f, 2f, true, true, 1f), 7.5f, 1e-4f, "200%");
        CheckNear(ViewDistanceMath.EffectiveOcclusionMinPixelSize(15f, 3f, true, true, 1f), 5f, 1e-4f, "300%");
        CheckNear(ViewDistanceMath.EffectiveOcclusionMinPixelSize(15f, 20f, true, true, 1f), 1f, 1e-4f, "lower clamp");
        CheckNear(ViewDistanceMath.EffectiveOcclusionMinPixelSize(0.8f, 2f, true, true, 1f), 0.8f, 1e-4f, "never reduce visibility at high settings");
        CheckNear(ViewDistanceMath.EffectiveOcclusionMinPixelSize(15f, 0.5f, true, true, 1f), 30f, 1e-4f, "50%");
        CheckNear(ViewDistanceMath.EffectiveOcclusionMinPixelSize(15f, 0.1f, true, true, 1f), 60f, 1e-4f, "upper clamp");
        CheckNear(ViewDistanceMath.EffectiveOcclusionMinPixelSize(15f, 2f, false, true, 1f), 15f, 1e-4f, "mod off");
        CheckNear(ViewDistanceMath.EffectiveOcclusionMinPixelSize(15f, 2f, true, false, 1f), 15f, 1e-4f, "doOcclusion off");
    }

    private static void TestProximityGuardsAndClamps()
    {
        float s, a, u;

        // Standard city (Bannock: 5/8/10 km) at 200% -> 10/16/20 km
        ViewDistanceMath.ComputeProximitySquared(
            5000f * 5000f, 8000f * 8000f, 10000f * 10000f,
            2f, true, true, false, false, false, 150000f, 3000f,
            out s, out a, out u);
        CheckNear(Mathf.Sqrt(s), 10000f, 1f, "city 200% sync");
        CheckNear(Mathf.Sqrt(a), 16000f, 1f, "city 200% async");
        CheckNear(Mathf.Sqrt(u), 20000f, 1f, "city 200% unload");

        // Terrain tiles (100/125/150 km) must NEVER shrink below 100%
        ViewDistanceMath.ComputeProximitySquared(
            100000f * 100000f, 125000f * 125000f, 150000f * 150000f,
            0.5f, true, true, true, false, false, 150000f, 3000f,
            out s, out a, out u);
        CheckNear(Mathf.Sqrt(u), 150000f, 1f, "terrain never shrinks");

        // HostOnly items must remain untouched at both 200% and 50%
        ViewDistanceMath.ComputeProximitySquared(
            5000f * 5000f, 8000f * 8000f, 10000f * 10000f,
            2f, true, true, false, true, false, 150000f, 3000f,
            out s, out a, out u);
        CheckNear(Mathf.Sqrt(u), 10000f, 1f, "hostOnly never scales");

        // Excluded easter egg must not expand, but may shrink
        ViewDistanceMath.ComputeProximitySquared(
            5000f * 5000f, 8000f * 8000f, 10000f * 10000f,
            3f, true, true, false, false, true, 150000f, 3000f,
            out s, out a, out u);
        CheckNear(Mathf.Sqrt(u), 10000f, 1f, "excluded never expands");

        // Shrinking a short city (Daland: 3/4/5 km) at 25% respects minUnloadFloor=3000 m
        ViewDistanceMath.ComputeProximitySquared(
            3000f * 3000f, 4000f * 4000f, 5000f * 5000f,
            0.25f, true, true, false, false, false, 150000f, 3000f,
            out s, out a, out u);
        CheckNear(Mathf.Sqrt(u), 3000f, 1f, "minUnloadFloor protects short city");

        ViewDistanceMath.ComputeProximitySquared(
            250000f, 1000000f, 4000000f, 0.5f, true, true, false, false, false, 150000f, 3000f,
            out s, out a, out u);
        CheckNear(Mathf.Sqrt(u), 2000f, 1f, "preserve native ranges below the unload floor");

        // Expanding caps at maxLoad=150 km proportionally
        ViewDistanceMath.ComputeProximitySquared(
            15000f * 15000f, 40000f * 40000f, 50000f * 50000f,
            5f, true, true, false, false, false, 150000f, 3000f,
            out s, out a, out u);
        CheckNear(Mathf.Sqrt(u), 150000f, 1f, "maxLoad cap on unload");
        CheckNear(Mathf.Sqrt(s), 45000f, 1f, "maxLoad cap scales sync proportionally");
    }

    private static void TestCameraAndCrestSkirtMath()
    {
        CheckNear(ViewDistanceMath.ComputeCameraFarClip(80000f, 0.1f, 2f, true, true, 300000f, 5000f), 160000f, 1f, "cam 200%");
        CheckNear(ViewDistanceMath.ComputeCameraFarClip(80000f, 0.1f, 5f, true, true, 300000f, 5000f), 300000f, 1f, "cam maxFar cap");
        CheckNear(ViewDistanceMath.ComputeCameraFarClip(80000f, 0.1f, 0.25f, true, true, 300000f, 5000f), 20000f, 1f, "cam 25%");
        CheckNear(ViewDistanceMath.ComputeCameraFarClip(80000f, 0.1f, 0.01f, true, true, 300000f, 5000f), 5000f, 1f, "cam minFarFloor");

        // High water (LodLevels=9, minScale=8, mult=100): radius ~720 km, so 200 km far clip must NOT change mult.
        float highMult = ViewDistanceMath.ComputeCrestExtentsMultiplier(100f, 8f, 9, 200000f, true, true, true);
        CheckNear(highMult, 100f, 1e-4f, "high water does not rebuild");

        // Low water / RiversAndWaves=False (LodLevels=4, minScale=4, mult=100): radius ~19.2 km.
        // At 160 km far clip, multiplier should increase so radius covers >= 160*1.15 km.
        float lowMult = ViewDistanceMath.ComputeCrestExtentsMultiplier(100f, 4f, 4, 160000f, true, true, true);
        Check(lowMult > 100f, "low water widens skirt when far exceeds radius");
        float covered = ViewDistanceMath.EstimateCrestSkirtRadiusMeters(4f, 4, lowMult);
        Check(covered >= 160000f * 1.15f, "widened skirt covers target far clip");
    }

    private static void TestTrackKeysAndButtonLabel()
    {
        var cfg = new ViewDistanceConfig();
        Check(cfg.KeyButton == KeyCode.Insert, "default key_button is Insert");
        Check(cfg.KeyMenu == KeyCode.None, "default key_menu is None");

        // Legacy step/hotkey keys in older configs are ignored without errors.
        int bad = 0;
        cfg.LoadLines(new[] { "key_up = PageUp", "key_down = PageDown", "key_reset = End", "steps = 50, 100, 200" }, _ => bad++);
        Check(bad == 0, "legacy keys ignored cleanly");

        var t = new VdTrack();
        CheckNear(t.WantScaled(80000f, 2f, 300000f), 160000f, 1f, "initial scale");
        t.SetValue = 160000f;
        CheckNear(t.WantScaled(160000f, 2f, 300000f), 160000f, 1f, "no double scaling");
        // External game change to 40000 triggers rebase
        CheckNear(t.WantScaled(40000f, 2f, 300000f), 80000f, 1f, "rebased after external change");

        Check(ViewDistanceMath.ButtonLabel(false, 200f, -1f, true) == "VD off", "off label");
        Check(ViewDistanceMath.ButtonLabel(true, 100f, -1f, true) == "VD 100%", "100% label");
        Check(ViewDistanceMath.ButtonLabel(true, 100f, 0f, true) == "VD Clear", "clear label");
        Check(ViewDistanceMath.ButtonLabel(true, 200f, 0f, true) == "VD 200%*", "custom fog label");
    }

    private static void TestOptimalAndVanillaPresets()
    {
        var cfg = new ViewDistanceConfig();
        Check(cfg.IsVanillaPreset() && !cfg.IsOptimalPreset(), "default starts at vanilla preset");

        cfg.Enabled = false;
        cfg.DoFog = false;
        cfg.DoOcclusion = false;
        cfg.ApplyOptimalPreset();
        Check(cfg.Enabled && cfg.IsOptimalPreset() && !cfg.IsVanillaPreset(), "optimal preset state");
        CheckNear(cfg.Percent, 150f, 1e-4f, "optimal percent");
        CheckNear(cfg.FogPercent, 1000f, 1e-4f, "optimal fogPercent");
        Check(!cfg.DoLod, "optimal keeps GPU-heavy LOD bias off");
        CheckNear(ViewDistanceMath.EffectiveFogDensityMultiplier(cfg.Enabled, cfg.DoFog, cfg.Percent, cfg.FogPercent), 0.1f, 1e-4f, "optimal fogMod");
        CheckNear(ViewDistanceMath.EffectiveCloudSaturateDistance(8000f, 50000f, cfg.Enabled, cfg.DoFog, cfg.DoCloudHaze, cfg.Percent, cfg.FogPercent), 50000f, 1f, "optimal cloudSat");
        CheckNear(ViewDistanceMath.EffectiveOcclusionMinPixelSize(15f, 1.5f, cfg.Enabled, cfg.DoOcclusion, cfg.MinOcclusionPx), 10f, 1e-4f, "optimal minPx");

        cfg.DoCamera = false;
        Check(!cfg.IsOptimalPreset(), "custom component selection is not the Optimal preset");
        cfg.ApplyVanillaPreset();
        Check(cfg.IsVanillaPreset() && !cfg.IsOptimalPreset(), "vanilla preset restores 100% + same");
        CheckNear(cfg.Percent, 100f, 1e-4f, "vanilla percent");
        CheckNear(cfg.FogPercent, -1f, 1e-4f, "vanilla fogPercent");
    }
}
