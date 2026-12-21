using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using SgModUi;
using UnityEngine;

public sealed class VdTrack
{
    public bool Has;
    public float BaseValue;
    public float SetValue;

    public void Reset()
    {
        Has = false;
        BaseValue = 0f;
        SetValue = 0f;
    }

    public void Rebase(float current)
    {
        if (!Has || !ViewDistanceMath.Same(current, SetValue))
        {
            BaseValue = current;
            Has = true;
            SetValue = current;
        }
    }

    public float WantScaled(float current, float factor, float max)
    {
        Rebase(current);
        float target = BaseValue * factor;
        if (max > 0f && target > max)
            target = Mathf.Max(max, Mathf.Min(BaseValue, target));
        return target;
    }
}

public sealed class ViewDistanceConfig
{
    public const float MinPercent = 25f;
    public const float MaxPercent = 1000f;
    public const float OptimalPercent = 150f;
    public const float OptimalFogPercent = 1000f;

    public bool Enabled = true;
    public float Percent = 100f;
    // -1 = follow Percent, 0 = fog off (clear), >0 = independent fog visibility %
    public float FogPercent = -1f;

    public bool DoFog = true;
    public bool DoCloudHaze = true;
    public bool DoOcclusion = true;
    public bool DoProximity = true;
    public bool DoCamera = true;
    public bool DoWater = true;
    public bool DoLod = false;

    public float MinOcclusionPx = 1f;
    public float MaxFar = 300000f;
    public float MinCamFar = 1000f;
    public float MinFarFloor = 5000f;
    public float MaxLoad = 150000f;
    public float MinUnloadFloor = 3000f;

    public string[] ProxExclude = { "Cthulhu", "BrownPearl" };

    public bool ShowHud = true;
    public bool ShowButton = true;
    public float UiScale = 0f;
    public Vector2 ButtonPos = new Vector2(-1f, -1f);

    public KeyCode KeyMenu = KeyCode.None;
    public KeyCode KeyButton = KeyCode.Insert;

    public void ResetDistanceDefaults()
    {
        Enabled = true;
        Percent = 100f;
        FogPercent = -1f;
        DoFog = true;
        DoCloudHaze = true;
        DoOcclusion = true;
        DoProximity = true;
        DoCamera = true;
        DoWater = true;
        DoLod = false;
        MinOcclusionPx = 1f;
        MaxFar = 300000f;
        MinCamFar = 1000f;
        MinFarFloor = 5000f;
        MaxLoad = 150000f;
        MinUnloadFloor = 3000f;
    }

    public void ApplyVanillaPreset()
    {
        Enabled = true;
        Percent = 100f;
        FogPercent = -1f;
    }

    public void ApplyOptimalPreset()
    {
        Enabled = true;
        Percent = OptimalPercent;
        FogPercent = OptimalFogPercent;
        DoFog = true;
        DoCloudHaze = true;
        DoOcclusion = true;
        DoProximity = true;
        DoCamera = true;
        DoWater = true;
    }

    public bool IsVanillaPreset()
    {
        return Enabled && Mathf.Approximately(Percent, 100f) && FogPercent < 0f;
    }

    public bool IsOptimalPreset()
    {
        return Enabled && DoFog && DoCloudHaze && DoOcclusion && DoProximity && DoCamera && DoWater &&
            Mathf.Approximately(Percent, OptimalPercent) && Mathf.Approximately(FogPercent, OptimalFogPercent);
    }

    public bool IsExcluded(string name)
    {
        if (ProxExclude == null || string.IsNullOrEmpty(name)) return false;
        for (int i = 0; i < ProxExclude.Length; i++)
        {
            string entry = ProxExclude[i];
            if (!string.IsNullOrEmpty(entry) && name.IndexOf(entry, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }
        return false;
    }

    public void LoadLines(IEnumerable<string> lines, Action<string> onBadLine)
    {
        if (lines == null) return;
        foreach (string raw in lines)
        {
            string key, value;
            if (!Cfg.Split(raw, out key, out value)) continue;
            try
            {
                ApplyKey(key, value);
            }
            catch (Exception)
            {
                if (onBadLine != null) onBadLine(raw);
            }
        }
    }

    private void ApplyKey(string key, string value)
    {
        switch (key)
        {
            case "enabled": Enabled = Cfg.B(value); break;
            case "uiscale":
                float s = ViewDistanceMath.ParseFinite(value);
                UiScale = s <= 0f ? 0f : Mathf.Clamp(s, 0.5f, 4f);
                break;
            case "button": ShowButton = Cfg.B(value); break;
            case "buttonpos": ButtonPos = ParseButtonPos(value); break;
            case "key_menu":
            case "key_window": KeyMenu = Keys.Parse(value); break;
            case "key_button": KeyButton = Keys.VisibilityKey(value); break;
            case "key_up":
            case "key_down":
            case "key_reset":
            case "steps": break; // Ignored legacy keys.

            case "percent":
                Percent = Mathf.Clamp(ViewDistanceMath.ParsePercent(value), MinPercent, MaxPercent);
                break;
            case "fogpercent":
                FogPercent = ParseFogPercent(value);
                break;
            case "fog": DoFog = Cfg.B(value); break;
            case "cloudhaze": DoCloudHaze = Cfg.B(value); break;
            case "occlusion": DoOcclusion = Cfg.B(value); break;
            case "minocclpx":
                MinOcclusionPx = Mathf.Clamp(ViewDistanceMath.ParseFinite(value), 0f, 30f);
                break;
            case "proximity": DoProximity = Cfg.B(value); break;
            case "camera": DoCamera = Cfg.B(value); break;
            case "water": DoWater = Cfg.B(value); break;
            case "lod": DoLod = Cfg.B(value); break;

            case "maxfar":
                MaxFar = Mathf.Clamp(ViewDistanceMath.ParseFinite(value), 10000f, 2000000f);
                break;
            case "mincamfar":
                MinCamFar = Mathf.Clamp(ViewDistanceMath.ParseFinite(value), 100f, 50000f);
                break;
            case "minfarfloor":
                MinFarFloor = Mathf.Clamp(ViewDistanceMath.ParseFinite(value), 1000f, 80000f);
                break;
            case "maxload":
                MaxLoad = Mathf.Clamp(ViewDistanceMath.ParseFinite(value), 10000f, 1000000f);
                break;
            case "minunloadfloor":
                MinUnloadFloor = Mathf.Clamp(ViewDistanceMath.ParseFinite(value), 500f, 50000f);
                break;

            case "hud": ShowHud = Cfg.B(value); break;
            case "proxexclude": ProxExclude = SplitList(value); break;
        }
    }

    public string Format(string version)
    {
        var ic = CultureInfo.InvariantCulture;
        var sb = new StringBuilder(2048);
        sb.AppendLine(Cfg.Header("ViewDistance", version, "Edit and save; the game picks changes up within 1 second."));
        sb.AppendLine("# Click the VD button to open settings, or press " + Cfg.KeyName(KeyButton) + " to hide/restore mod buttons and open windows.");
        sb.AppendLine("# ---- common settings ----");
        Cfg.Line(sb, "enabled", Cfg.Bs(Enabled), "false = restore game defaults");
        Cfg.Line(sb, "uiscale", UiScale.ToString("0.##", ic), "menu size, 0 = auto (by screen height, 2 on 4K), or 0.5 - 4");
        Cfg.Line(sb, "button", Cfg.Bs(ShowButton), "on-screen VD button that opens settings (drag to move)");
        Cfg.Line(sb, "buttonpos", Cfg.V2s(ButtonPos), "button position as a fraction of the screen from top-left, -1, -1 = default slot");
        Cfg.Line(sb, "key_menu", Cfg.KeyName(KeyMenu), "hotkeys: Unity KeyCode names or None (ignored while modifiers are held or typing)");
        Cfg.Line(sb, "key_button", Cfg.KeyName(KeyButton), "hide/restore mod buttons and open windows");
        sb.AppendLine("# ---- ViewDistance (SP2) ----");
        Cfg.Line(sb, "percent", ViewDistanceMath.FormatPct(Percent), "overall visibility %, 100 = game default (" + ViewDistanceMath.FormatPct(MinPercent) + " - " + ViewDistanceMath.FormatPct(MaxPercent) + ")");
        Cfg.Line(sb, "fogpercent", FormatFogPercentCfg(FogPercent), "separate fog visibility %: -1 = follow percent, 0 = off (clear), or 25 - 1000");
        Cfg.Line(sb, "fog", Cfg.Bs(DoFog), "scale Enviro 3 atmospheric fog density");
        Cfg.Line(sb, "cloudhaze", Cfg.Bs(DoCloudHaze), "scale distant cloud atmospheric saturation distance with fog");
        Cfg.Line(sb, "occlusion", Cfg.Bs(DoOcclusion), "scale OcclusionManager building pop-in pixel threshold while keeping terrain occlusion");
        Cfg.Line(sb, "minocclpx", MinOcclusionPx.ToString("0.##", ic), "lower clamp for OcclusionManager minPixelSize when raising visibility (px)");
        Cfg.Line(sb, "proximity", Cfg.Bs(DoProximity), "scale city / POI proximity load distance (terrain tiles are never shrunk; HostOnly items untouched)");
        Cfg.Line(sb, "camera", Cfg.Bs(DoCamera), "scale main camera far clip plane (game default 80 km)");
        Cfg.Line(sb, "water", Cfg.Bs(DoWater), "widen Crest ocean horizon skirt only when camera far exceeds current skirt radius");
        Cfg.Line(sb, "lod", Cfg.Bs(DoLod), "scale Unity QualitySettings.lodBias (default false; game already uses 2.0 and raising it is GPU-heavy)");
        Cfg.Line(sb, "maxfar", MaxFar.ToString("0.###", ic), "upper limit for camera far clip (m)");
        Cfg.Line(sb, "mincamfar", MinCamFar.ToString("0.###", ic), "cameras with a shorter default far clip (overlays, cockpit) are left alone (m)");
        Cfg.Line(sb, "minfarfloor", MinFarFloor.ToString("0.###", ic), "minimum camera far clip when shrinking below 100% (m)");
        Cfg.Line(sb, "maxload", MaxLoad.ToString("0.###", ic), "upper limit for proximity load distance (m)");
        Cfg.Line(sb, "minunloadfloor", MinUnloadFloor.ToString("0.###", ic), "minimum proximity unload distance when shrinking below 100% (m)");
        Cfg.Line(sb, "hud", Cfg.Bs(ShowHud), "short on-screen status messages");
        Cfg.Line(sb, "proxexclude", string.Join(", ", ProxExclude), "objects whose proximity distance is never raised (case-insensitive substring match)");
        return sb.ToString();
    }

    private static string FormatFogPercentCfg(float fogPercent)
    {
        if (fogPercent < 0f) return "-1";
        if (fogPercent == 0f) return "0";
        return ViewDistanceMath.FormatPct(fogPercent);
    }

    private static float ParseFogPercent(string value)
    {
        string trimmed = (value ?? "").Trim();
        if (trimmed.Equals("same", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("auto", StringComparison.OrdinalIgnoreCase))
            return -1f;
        if (trimmed.Equals("off", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("clear", StringComparison.OrdinalIgnoreCase))
            return 0f;
        float v = ViewDistanceMath.ParsePercent(trimmed);
        if (v < 0f) return -1f;
        if (v == 0f) return 0f;
        return Mathf.Clamp(v, MinPercent, MaxPercent);
    }

    private static Vector2 ParseButtonPos(string value)
    {
        var parts = value.Split(',');
        if (parts.Length < 2) throw new FormatException("buttonpos expects x, y");
        float x = ViewDistanceMath.ParseFinite(parts[0]);
        float y = ViewDistanceMath.ParseFinite(parts[1]);
        return x < 0f || y < 0f ? new Vector2(-1f, -1f) : new Vector2(Mathf.Clamp01(x), Mathf.Clamp01(y));
    }

    private static string[] SplitList(string value)
    {
        var list = new List<string>();
        foreach (string part in (value ?? "").Split(','))
        {
            string t = part.Trim();
            if (t.Length > 0) list.Add(t);
        }
        return list.ToArray();
    }
}

public static class ViewDistanceMath
{
    private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

    public static bool Same(float a, float b)
    {
        if (float.IsNaN(a) || float.IsNaN(b) || float.IsInfinity(a) || float.IsInfinity(b)) return false;
        return Mathf.Abs(a - b) <= 1e-5f * Mathf.Max(1f, Mathf.Abs(a));
    }

    public static float ParseFinite(string text)
    {
        float v = float.Parse((text ?? "").Trim(), NumberStyles.Float, IC);
        if (float.IsNaN(v) || float.IsInfinity(v)) throw new FormatException("Non-finite value");
        return v;
    }

    public static float ParsePercent(string text)
    {
        return ParseFinite((text ?? "").Trim().TrimEnd('%'));
    }

    public static string FormatPct(float p)
    {
        return p.ToString("0.#", IC);
    }

    public static float RoundSliderPercent(float p)
    {
        return p < 100f ? Mathf.Round(p) : Mathf.Round(p / 5f) * 5f;
    }

    public static float EffectiveFactor(bool modEnabled, float percent)
    {
        return modEnabled ? Mathf.Clamp(percent, ViewDistanceConfig.MinPercent, ViewDistanceConfig.MaxPercent) / 100f : 1f;
    }

    public static float EffectiveFogDensityMultiplier(bool modEnabled, bool doFog, float percent, float fogPercent)
    {
        if (!modEnabled || !doFog) return 1f;
        if (fogPercent == 0f) return 0f;
        float visPct = fogPercent > 0f ? fogPercent : percent;
        float visFactor = Mathf.Clamp(visPct, ViewDistanceConfig.MinPercent, ViewDistanceConfig.MaxPercent) / 100f;
        return 1f / visFactor;
    }

    public static float EffectiveCloudSaturateDistance(
        float baseSatDist,
        float maxRenderDist,
        bool modEnabled,
        bool doFog,
        bool doCloudHaze,
        float percent,
        float fogPercent)
    {
        if (baseSatDist <= 0f || !modEnabled || !doFog || !doCloudHaze) return baseSatDist;
        float cap = maxRenderDist > 0f ? Mathf.Max(maxRenderDist, baseSatDist) : baseSatDist * 6f;
        if (fogPercent == 0f) return cap;
        float visPct = fogPercent > 0f ? fogPercent : percent;
        float visFactor = Mathf.Clamp(visPct, ViewDistanceConfig.MinPercent, ViewDistanceConfig.MaxPercent) / 100f;
        float floor = Mathf.Min(baseSatDist, 1000f);
        return Mathf.Clamp(baseSatDist * visFactor, floor, cap);
    }

    public static float EffectiveOcclusionMinPixelSize(
        float baseMinPx,
        float factor,
        bool modEnabled,
        bool doOcclusion,
        float minClampPx)
    {
        if (!modEnabled || !doOcclusion || baseMinPx <= 0f) return baseMinPx;
        float target = baseMinPx / Mathf.Max(0.01f, factor);
        if (factor > 1f)
            return Mathf.Min(baseMinPx, Mathf.Max(minClampPx, target));
        if (factor < 1f)
            return Mathf.Min(Mathf.Max(baseMinPx * 4f, 60f), Mathf.Max(baseMinPx, target));
        return baseMinPx;
    }

    public static float ComputeCameraFarClip(
        float baseFar,
        float nearClip,
        float factor,
        bool modEnabled,
        bool doCamera,
        float maxFar,
        float minFarFloor)
    {
        if (!modEnabled || !doCamera) return baseFar;
        float target = baseFar * factor;
        if (factor > 1f && maxFar > 0f)
            target = Mathf.Min(target, Mathf.Max(maxFar, baseFar));
        if (factor < 1f)
        {
            float floor = Mathf.Min(baseFar, Mathf.Max(minFarFloor, nearClip * 100f));
            target = Mathf.Max(target, floor);
        }
        return target;
    }

    public static void ComputeProximitySquared(
        float baseSyncSq,
        float baseAsyncSq,
        float baseUnloadSq,
        float factor,
        bool modEnabled,
        bool doProximity,
        bool isTerrain,
        bool isHostOnly,
        bool isExcluded,
        float maxLoadMeters,
        float minUnloadFloorMeters,
        out float syncSq,
        out float asyncSq,
        out float unloadSq)
    {
        float effective = (modEnabled && doProximity) ? factor : 1f;
        if (isHostOnly) effective = 1f;
        if (isTerrain && effective < 1f) effective = 1f;
        if (isExcluded && effective > 1f) effective = 1f;

        float sqFactor = effective * effective;
        float maxBaseSq = Mathf.Max(baseUnloadSq, Mathf.Max(baseAsyncSq, baseSyncSq));
        if (sqFactor > 1f && maxLoadMeters > 0f && maxBaseSq > 0f)
        {
            float maxSq = maxLoadMeters * maxLoadMeters;
            if (maxBaseSq * sqFactor > maxSq)
                sqFactor = Mathf.Max(1f, maxSq / maxBaseSq);
        }
        else if (sqFactor < 1f && minUnloadFloorMeters > 0f && baseUnloadSq > 0f)
        {
            float minSq = minUnloadFloorMeters * minUnloadFloorMeters;
            if (baseUnloadSq * sqFactor < minSq)
                sqFactor = Mathf.Min(1f, minSq / baseUnloadSq);
        }

        syncSq = baseSyncSq * sqFactor;
        asyncSq = baseAsyncSq * sqFactor;
        unloadSq = baseUnloadSq * sqFactor;
    }

    public static float EstimateCrestSkirtRadiusMeters(float scale, int lodLevels, float extentsMultiplier)
    {
        if (scale <= 0f || lodLevels < 1) return 0f;
        float lodSpan = scale * Mathf.Pow(2f, lodLevels - 1);
        float skirtFactor = 1.5f + 0.5f * extentsMultiplier * Mathf.Max(0, 16 - lodLevels);
        return lodSpan * skirtFactor;
    }

    public static float ComputeCrestExtentsMultiplier(
        float baseMultiplier,
        float minScale,
        int lodLevels,
        float targetFarMeters,
        bool modEnabled,
        bool doWater,
        bool doCamera)
    {
        if (!modEnabled || !doWater || !doCamera) return baseMultiplier;
        if (minScale <= 0f || lodLevels < 1 || lodLevels >= 16 || targetFarMeters <= 0f) return baseMultiplier;

        float neededRadius = targetFarMeters * 1.15f;
        float baseRadius = EstimateCrestSkirtRadiusMeters(minScale, lodLevels, baseMultiplier);
        if (baseRadius >= neededRadius) return baseMultiplier;

        float lodSpan = minScale * Mathf.Pow(2f, lodLevels - 1);
        float denom = 0.5f * (16 - lodLevels);
        if (lodSpan <= 0f || denom <= 0f) return baseMultiplier;

        float needed = ((neededRadius / lodSpan) - 1.5f) / denom;
        float rounded = Mathf.Ceil(needed / 10f) * 10f;
        return Mathf.Clamp(Mathf.Max(baseMultiplier, rounded), baseMultiplier, 1000f);
    }

    public static string ButtonLabel(bool modEnabled, float percent, float fogPercent, bool doFog)
    {
        if (!modEnabled) return "VD off";
        if (doFog && fogPercent == 0f && Mathf.Approximately(percent, 100f)) return "VD Clear";
        string suffix = (doFog && fogPercent >= 0f) ? "*" : "";
        return "VD " + FormatPct(percent) + "%" + suffix;
    }
}
