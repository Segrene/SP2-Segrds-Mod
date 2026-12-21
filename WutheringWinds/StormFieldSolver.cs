// StormFieldSolver.cs - Pure deterministic 3D wind, turbulence, storm cloud cell field, and lightning math.
// Zero scene/MonoBehaviour dependencies so every equation can be verified in offline unit tests.
using System;
using System.Collections.Generic;
using UnityEngine;

public struct StormCell
{
    public Vector3 AbsCenter;        // Absolute world coordinates (X, Z horizontal; Y = mid-altitude)
    public float BaseAlt;            // Cloud base altitude (m)
    public float TopAlt;             // Cloud top altitude (m)
    public float Radius;             // Horizontal radius (m)
    public float UpdraftStrength;    // Core convective updraft (m/s)
    public float Charge;             // Intrinsic electrical activity 0.5..1.5
    public int Seed;                 // Deterministic visual puff seed
    public float Visibility;
    public bool Tower;
}

public struct AtmosphereSample
{
    public Vector3 BaseWind;               // Steady altitude-sheared wind (m/s)
    public Vector3 GustWind;               // Turbulent 3D wind perturbation (m/s)
    public Vector3 ConvectiveDraft;        // Storm cell vertical updraft/downdraft (m/s)
    public Vector3 TotalWind;              // Wind at a world-space sample (m/s)
    public Vector3 LocalAngularBuffet;     // Target angular acceleration (pitch, yaw, roll rad/s^2)
    public float TurbulenceLevel;          // Normalized instantaneous buffeting 0..2+
    public float CloudImmersion;           // 0..1 depth inside nearest 3D storm cell or high cloud deck
    public float DeckImmersion;            // 0..1 immersion specifically inside high-altitude overcast cloud deck
    public float AboveCloudDeck;           // 0..1 clear-sky breakout factor above CloudDeckTopAltM
    public float ElectricHazard;           // 0..1 instantaneous lightning charge environment
    public int NearestCellIndex;           // -1 if no cells
    public float NearestCellDist;          // Distance to nearest cell center (m)
}

public struct StrikeImpulse
{
    public Vector3 WorldLinearImpulse;     // N*s applied cleanly across aircraft mass
    public Vector3 LocalAngularVelocityKick; // rad/s kick (pitch, yaw, roll)
}

public static class StormNoise
{
    static float Hash3(int x, int y, int z)
    {
        int n = x * 374761393 + y * 668265263 + z * 1274126177;
        n = (n ^ (n >> 13)) * 1274126177;
        n ^= (n >> 16);
        return ((n & 0x7fffffff) / 1073741823.5f) - 1f; // -1..1
    }

    static float Fade(float t)
    {
        return t * t * t * (t * (t * 6f - 15f) + 10f);
    }

    // Smooth continuous 3D value noise in [-1, 1].
    public static float Value3D(float x, float y, float z)
    {
        int x0 = Mathf.FloorToInt(x);
        int y0 = Mathf.FloorToInt(y);
        int z0 = Mathf.FloorToInt(z);
        float fx = Fade(x - x0);
        float fy = Fade(y - y0);
        float fz = Fade(z - z0);

        float c000 = Hash3(x0, y0, z0);
        float c100 = Hash3(x0 + 1, y0, z0);
        float c010 = Hash3(x0, y0 + 1, z0);
        float c110 = Hash3(x0 + 1, y0 + 1, z0);
        float c001 = Hash3(x0, y0, z0 + 1);
        float c101 = Hash3(x0 + 1, y0, z0 + 1);
        float c011 = Hash3(x0, y0 + 1, z0 + 1);
        float c111 = Hash3(x0 + 1, y0 + 1, z0 + 1);

        float x00 = c000 + (c100 - c000) * fx;
        float x10 = c010 + (c110 - c010) * fx;
        float x01 = c001 + (c101 - c001) * fx;
        float x11 = c011 + (c111 - c011) * fx;

        float y0v = x00 + (x10 - x00) * fy;
        float y1v = x01 + (x11 - x01) * fy;
        return y0v + (y1v - y0v) * fz;
    }

    // 3-octave FBM in approximately [-1, 1].
    public static float Fbm3D(Vector3 p)
    {
        float sum = 0f;
        float amp = 0.5714286f; // 1 / (1 + 0.5 + 0.25)
        float freq = 1f;
        for (int i = 0; i < 3; i++)
        {
            sum += Value3D(p.x * freq, p.y * freq, p.z * freq) * amp;
            freq *= 2.07f;
            amp *= 0.5f;
        }
        return sum;
    }
}

public class StormCellField
{
    public const int MaxTowers = 3;
    public const int MaxCells = 49 + 9 * 6;
    readonly StormCell[] cells = new StormCell[MaxCells];
    public StormCell[] Cells => cells;
    public int Count { get; private set; }
    public Vector3 WindTravel { get; private set; }
    public Vector3 DeckTravel => WindTravel * 0.85f;
    public Vector3 CellVelocity { get; private set; }
    public Vector3 Origin { get; private set; }

    // A window on an infinite grid. Neither the route flown nor frame count enters
    // the hash. Even at maximum radius the draft skirt ends inside the window.
    public void Sync(Vector3 origin, float time, int seed, WutheringWindsConfig cfg)
    {
        Origin = origin;
        Count = 0;
        // Advect with the prevailing wind, leaving short gusts to the wind solver.
        Vector3 prevailing = StormFieldSolver.HeadingAndKnotsToWindVector(cfg.WindHeadingDeg,
            cfg.WindSpeedKts) * (cfg.Intensity * 0.01f);
        WindTravel = prevailing * time;
        CellVelocity = prevailing * 0.22f;
        if (!cfg.Enabled || !cfg.Clouds3DEnabled) return;
        Vector3 travel = CellVelocity * time;
        Populate(Mathf.Sqrt(144000000f / cfg.CloudCellCount), 3, seed, false);
        if (cfg.StormTower) Populate(28000f / Mathf.Sqrt(cfg.TowerCount), 1, seed ^ 53299, true);

        void Populate(float spacing, int extent, int salt, bool tower)
        {
            int ix = Mathf.FloorToInt((origin.x - travel.x) / spacing);
            int iz = Mathf.FloorToInt((origin.z - travel.z) / spacing);
            for (int z = iz - extent; z <= iz + extent; z++)
            for (int x = ix - extent; x <= ix + extent; x++)
            {
                int key = unchecked(salt ^ (x * 73856093) ^ (z * 19349663));
                Vector3 center = travel + new Vector3((x + 0.1f + 0.8f * Hash01(key, 5)) * spacing,
                    0f, (z + 0.1f + 0.8f * Hash01(key, 7)) * spacing);
                float dx = origin.x - center.x, dz = origin.z - center.z;
                float range = Mathf.Sqrt(dx * dx + dz * dz);
                float fade = tower ? Mathf.InverseLerp(16000f, 12500f, range)
                                   : Mathf.InverseLerp(7300f, 5700f, range);
                if (fade <= 0) continue;
                if (!tower)
                {
                    var c = CreateCellAt(center, cfg, key, (int)((uint)key % 5));
                    c.Visibility = fade;
                    cells[Count++] = c;
                }
                else SpawnTower(center, cfg, key, fade);
            }
        }
    }

    void SpawnTower(Vector3 center, WutheringWindsConfig cfg, int nextSeed, float fade)
    {
        Vector3 heading = Quaternion.Euler(0, Hash01(nextSeed, 13) * 360f, 0) * Vector3.forward;
        Vector3 side = Vector3.Cross(Vector3.up, heading);
        float lean = HashSigned(nextSeed, 93);
        float shoulder = HashSigned(nextSeed, 97);
        void Put(int index, float x, float z, float radius, float bottom, float top)
        {
            StormCell c = CreateCellAt(center + side * x + heading * z, cfg, nextSeed + index);
            c.Tower = true;
            c.BaseAlt = bottom;
            c.TopAlt = top;
            c.AbsCenter.y = (bottom + top) * 0.5f;
            c.Radius = radius;
            c.Charge = 1.4f;
            c.UpdraftStrength = 13f;
            c.Visibility = fade;
            cells[Count++] = c;
        }
        Put(0, 0, 0, 3000, 0, 12500);
        Put(1, 0, 0, 4200, -800, 3400);
        Put(2, -2350, 250 + lean * 1150, 2300 + shoulder * 450, 1600, 9200 + shoulder * 1800);
        Put(3, 2200, -300 - lean * 950, 2350 - shoulder * 450, 400, 8600 - shoulder * 1800);
        Put(4, lean * 1100, 0, 5300, 8100, 12800);
        Put(5, lean * 1450, -650, 2100, 4600, 11400);
    }

    // Alternate low banks, vertically developed cells and elevated clusters.
    static void Dimensions(WutheringWindsConfig cfg, int seed, int slot, out float bottom, out float top, out float radius)
    {
        bottom = Mathf.Max(140f, cfg.CloudBaseAltM + HashSigned(seed, 11) * 160f);
        radius = Mathf.Clamp(cfg.CloudRadiusM * (0.78f + 0.44f * Hash01(seed, 37)), 300f, 2600f);
        float span = cfg.CloudTopAltM - bottom;
        if (span < 4000f || (cfg.Preset != WutheringWindsConfig.PresetYinshi && cfg.Preset != WutheringWindsConfig.PresetTempest
            && cfg.Preset != WutheringWindsConfig.PresetMonsoon && cfg.Preset != WutheringWindsConfig.PresetDryStorm
            && cfg.Preset != WutheringWindsConfig.PresetSupercell))
        {
            top = Mathf.Clamp(cfg.CloudTopAltM + HashSigned(seed, 23) * 320f, bottom + 400f, 10000f);
            return;
        }
        int tier = slot % 5;
        float h = Hash01(seed, 23);
        float fraction = tier == 0 ? 0.39f + h * 0.24f : tier == 1 ? 0.25f + h * 0.13f
            : tier == 2 ? 1f : tier == 3 ? 0.68f + h * 0.2f : 0.90f + h * 0.1f;
        top = bottom + span * fraction;
        if (tier >= 3) bottom += span * (tier == 3 ? 0.22f : 0.49f) * (0.8f + h * 0.4f);
        if (tier == 2 || tier == 4) radius = Mathf.Min(2600f, radius * 1.34f);
    }

    StormCell CreateCellAt(Vector3 absHorizPos, WutheringWindsConfig cfg, int seed, int slot = 0)
    {
        Dimensions(cfg, seed, slot, out float baseAlt, out float topAlt, out float radius);

        var cell = new StormCell();
        cell.AbsCenter = new Vector3(absHorizPos.x, 0.5f * (baseAlt + topAlt), absHorizPos.z);
        cell.Visibility = 1f;
        cell.BaseAlt = baseAlt;
        cell.TopAlt = topAlt;
        cell.Radius = radius;
        cell.UpdraftStrength = Mathf.Lerp(5.5f, 13.5f, Hash01(seed, 53));
        cell.Charge = Mathf.Lerp(0.65f, 1.45f, Hash01(seed, 71));
        cell.Seed = seed;
        return cell;
    }

    // Smooth footprint below and inside a shower. No rain above the parent cell.
    public float ShowerCoverage(Vector3 pos)
    {
        float coverage = 0f;
        for (int i = 0; i < Count; i++)
        {
            StormCell c = cells[i];
            float x = pos.x - c.AbsCenter.x, z = pos.z - c.AbsCenter.z;
            float radial = Mathf.InverseLerp(1.44f, 0.16f, (x * x + z * z) / (c.Radius * c.Radius));
            float vertical = Mathf.InverseLerp(c.TopAlt, c.AbsCenter.y, pos.y);
            coverage = Mathf.Max(coverage, Mathf.SmoothStep(0f, 1f, radial) * Mathf.SmoothStep(0f, 1f, vertical) * c.Visibility);
        }
        return coverage;
    }

    public void EvaluatePoint(Vector3 absPos, out float immersion, out float convectiveDraftY, out float electricCharge, out int nearestIdx, out float nearestDist)
    {
        immersion = 0f;
        convectiveDraftY = 0f;
        float towerUp = 0f, towerDown = 0f;
        electricCharge = 0f;
        nearestIdx = -1;
        nearestDist = float.MaxValue;

        if (Count == 0) return;

        for (int i = 0; i < Count; i++)
        {
            StormCell c = cells[i];
            float dx = absPos.x - c.AbsCenter.x;
            float dz = absPos.z - c.AbsCenter.z;
            float distSq = dx * dx + dz * dz;
            if (distSq < nearestDist * nearestDist)
            {
                nearestDist = Mathf.Sqrt(distSq);
                nearestIdx = i;
            }

            // Skip cells far away
            float outerLimit = c.Radius * 1.65f;
            if (distSq > outerLimit * outerLimit) continue;
            float horizDist = Mathf.Sqrt(distSq);

            float halfH = Mathf.Max(150f, 0.5f * (c.TopAlt - c.BaseAlt));
            float midY = c.AbsCenter.y;
            float dy = (absPos.y - midY) / halfH;

            // Ellipsoidal horizontal/vertical normalized distance with anvil taper at top
            float rNorm = horizDist / Mathf.Max(100f, c.Radius);
            float shape = rNorm * rNorm + dy * dy;

            // Cloud immersion inside shape < 1.15 with smooth soft boundary
            if (shape < 1.25f)
            {
                // Add slight 3D noise to break perfect geometric ellipsoid boundary
                float edgeNoise = StormNoise.Value3D(absPos.x * 0.0022f, absPos.y * 0.0028f, absPos.z * 0.0022f) * 0.22f;
                float eff = Mathf.Clamp01(1f - (shape + edgeNoise) / 1.15f);
                eff = eff * eff * (3f - 2f * eff);
                if (eff > immersion) immersion = eff;
            }

            // Convective vertical draft: updraft inside core (rNorm < 0.72), compensating downdraft ring (0.72..1.55)
            float vertBand = Mathf.Clamp01(1f - Mathf.Max(0f, Mathf.Abs(dy) - 0.85f) * 1.1f);
            if (vertBand > 0f)
            {
                float radialProfile;
                if (rNorm < 0.72f)
                {
                    float u = 1f - (rNorm / 0.72f);
                    radialProfile = u * u * (3f - 2f * u); // positive updraft
                }
                else
                {
                    float ringT = (rNorm - 0.72f) / 0.85f;
                    float bell = Mathf.Sin(Mathf.Clamp01(ringT) * Mathf.PI);
                    radialProfile = -0.58f * bell; // outer downdraft skirt
                }
                float draft = c.UpdraftStrength * radialProfile * vertBand;
                if (!c.Tower) convectiveDraftY += draft;
                else
                {
                    towerUp = Mathf.Max(towerUp, draft);
                    towerDown = Mathf.Min(towerDown, draft);
                }
            }

            // Electrical hazard peaks inside cloud and right below cloud base (lightning corridor)
            float chargeVert = (absPos.y >= c.BaseAlt - 450f && absPos.y <= c.TopAlt + 350f)
                ? Mathf.Clamp01(1f - Mathf.Abs(absPos.y - (c.BaseAlt + halfH * 0.7f)) / (halfH + 650f))
                : 0f;
            float chargeHoriz = Mathf.Clamp01(1f - horizDist / (c.Radius * 1.45f));
            float cellCharge = chargeHoriz * chargeHoriz * chargeVert * c.Charge;
            if (cellCharge > electricCharge) electricCharge = cellCharge;
        }

        convectiveDraftY += towerUp + towerDown * (1f - Mathf.Clamp01(towerUp / 13f));
        immersion = Mathf.Clamp01(immersion);
        electricCharge = Mathf.Clamp01(electricCharge);
    }

    static float Hash01(int seed, int salt)
    {
        int n = seed ^ (salt * 1103515245 + 12345);
        n = (n ^ (n >> 13)) * 1274126177;
        n ^= (n >> 16);
        return (n & 0x7fffffff) / 2147483647f;
    }

    static float HashSigned(int seed, int salt)
    {
        return Hash01(seed, salt) * 2f - 1f;
    }
}

public static class StormFieldSolver
{
    public const float KnotsToMps = 0.514444f;
    public const float MpsToKnots = 1.943844f;
    public const float SpeedOfSoundMps = 343f;

    // Aviation wind heading = direction wind blows FROM (e.g., 270 = west wind blowing toward east +X).
    public static Vector3 HeadingAndKnotsToWindVector(float fromHeadingDeg, float speedKnots)
    {
        if (speedKnots <= 0f) return Vector3.zero;
        float toRad = (fromHeadingDeg + 180f) * Mathf.Deg2Rad;
        float mps = speedKnots * KnotsToMps;
        return new Vector3(Mathf.Sin(toRad) * mps, 0f, Mathf.Cos(toRad) * mps);
    }

    // Calmer right on the ground/runway (0.45x at 0 m), ramping cleanly to 1.0x by 400 m AGL/MSL.
    public static float AltitudeWindShearFactor(float altitudeMeters)
    {
        float t = Mathf.Clamp01(altitudeMeters / 400f);
        return Mathf.Lerp(0.45f, 1f, t * (2f - t));
    }

    public static Vector3 FreeWind(float simTime, WutheringWindsConfig cfg)
    {
        float heading = cfg.WindHeadingDeg;
        if (cfg.AutoShiftWind)
            heading += Mathf.Sin(simTime * 0.017f) * 14f + Mathf.Cos(simTime * 0.0073f) * 7f;
        float speed = cfg.WindSpeedKts;
        if (cfg.Preset == WutheringWindsConfig.PresetGale)
        {
            float gust = Mathf.Max(0f, Mathf.Sin(simTime * 0.18f + 0.7f * Mathf.Sin(simTime * 0.059f)));
            speed *= 1f + 0.48f * gust * gust * gust;
        }
        return HeadingAndKnotsToWindVector(heading, speed) * (cfg.Intensity * 0.01f);
    }

    // Shared sea-level wind without runway friction, aircraft gusts or altitude shear.
    public static void SampleSurface(Vector3 pos, Vector3 stock, float time, WutheringWindsConfig cfg,
        StormCellField field, out Vector2 wind, out float intensity, out float rain, out float shade)
    {
        Vector3 v = FreeWind(time, cfg) * 0.9f;
        if (!cfg.ControlWeather) v += stock;
        wind = new Vector2(v.x, v.z);
        intensity = Mathf.Clamp(cfg.Intensity * 0.01f, 0f, 2f);
        float coverage = cfg.Clouds3DEnabled && field != null ? field.ShowerCoverage(pos) : 0f;
        rain = cfg.RainEnabled ? Mathf.Clamp(cfg.RainIntensity * 0.01f * intensity
            * (cfg.LocalShowers ? coverage : 1f), 0f, 2f) : 0f;
        float overcast = cfg.SkyStormOverride ? 0.72f : 0f;
        float shadow = coverage * (cfg.StormTower ? 0.88f : 0.34f);
        shade = Mathf.Clamp01(Mathf.Max(overcast, shadow) * intensity + cfg.SeaFog * 0.002f);
    }

    // First intersection with a moving ellipsoid along a constant-velocity 3D track.
    // This is a forecast of the nominal cell, not its noisy immersion boundary.
    public static float CellEntryTime(StormCell cell, Vector3 pos, Vector3 relativeVelocity)
    {
        float halfH = (cell.TopAlt - cell.BaseAlt) * 0.5f;
        if (cell.Radius <= 0f || halfH <= 0f) return -1f;
        Vector3 scale = new Vector3(1f / cell.Radius, 1f / halfH, 1f / cell.Radius);
        Vector3 p = Vector3.Scale(pos - cell.AbsCenter, scale);
        Vector3 v = Vector3.Scale(relativeVelocity, scale);
        float c = p.sqrMagnitude - 1f;
        if (c <= 0f) return 0f;
        float b = Vector3.Dot(p, v);
        float disc = b * b - v.sqrMagnitude * c;
        if (b >= 0f || disc <= 0f) return -1f;
        float t = c / (-b + Mathf.Sqrt(disc));
        return t <= 30f ? t : -1f;
    }

    public static float DeckRipple(float x, float z)
    {
        return StormNoise.Value3D(x * 0.00028f, 3.7f, z * 0.00028f) * 140f;
    }

    // Evaluates thick high-altitude overcast cloud deck immersion and clear-sky breakout above its ceiling.
    public static void EvaluateCloudDeck(Vector3 absPos, WutheringWindsConfig cfg, out float deckImmersion, out float aboveDeck)
    {
        deckImmersion = 0f;
        aboveDeck = 0f;
        if (cfg == null || !cfg.CloudDeckEnabled || cfg.CloudDeckDensity <= 0.5f) return;

        float baseAlt = cfg.CloudDeckBaseAltM;
        float topAlt = Mathf.Max(baseAlt + 600f, cfg.CloudDeckTopAltM);

        // Gentle undulating top & bottom surface ripples so cloud sea looks organic rather than flat
        float ripple = DeckRipple(absPos.x, absPos.z);
        float effBase = baseAlt + ripple;
        float effTop = topAlt + ripple * 0.85f;
        float alt = absPos.y;

        // Smooth thick cloud wall: ramps 0->1 entering bottom, solid 1 inside deck, 1->0 breaking out top
        float enterT = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((alt - (effBase - 260f)) / 520f));
        float exitT = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(((effTop + 180f) - alt) / 420f));
        deckImmersion = Mathf.Clamp01(enterT * exitT) * Mathf.Clamp01(cfg.CloudDeckDensity / 60f);

        // Clear-sky breakout smoothly engages as aircraft climbs above the cloud deck top
        aboveDeck = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((alt - (effTop - 80f)) / 420f));
    }

    // Only local cells can obscure the high deck. Sampling the combined
    // immersion here would make the deck erase itself while crossing its base.
    public static float CellVeil(Vector3 eye, StormCellField field, WutheringWindsConfig cfg)
    {
        if (!cfg.Clouds3DEnabled || field == null) return 0f;
        field.EvaluatePoint(eye, out float local, out _, out _, out _, out _);
        return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.06f, 0.48f, local));
    }

    // Camera-space visibility is independent of the aircraft sampling point (fly-by cameras).
    public static float ViewExtinction(Vector3 eye, StormCellField field, WutheringWindsConfig cfg, out float immersion)
    {
        return ViewExtinction(eye, field, cfg, out immersion, out _);
    }

    public static float ViewExtinction(Vector3 eye, StormCellField field, WutheringWindsConfig cfg, out float immersion, out float above)
    {
        float cell = 0f;
        if (cfg.Clouds3DEnabled && field != null)
            field.EvaluatePoint(eye, out cell, out _, out _, out _, out _);
        EvaluateCloudDeck(eye - (field != null ? field.DeckTravel : Vector3.zero), cfg, out float deck, out above);
        if (cfg.StormTower) above *= 1f - cell;
        immersion = Mathf.Max(cell, deck);
        if (!cfg.DarkCloudInteriors || !cfg.SkyStormOverride || immersion <= 0f) return 0f;
        float overhead = Mathf.InverseLerp(cfg.CloudDeckTopAltM, cfg.CloudDeckBaseAltM, eye.y);
        float depth = Mathf.Max(cell, deck * Mathf.SmoothStep(0.15f, 1f, overhead * 1.6f));
        return Mathf.Clamp01(depth * cfg.Intensity * 0.01f);
    }

    // Hold the initial bloom, then fade to black at about 1.24 s of simulation time.
    public static float PilotAfterglow(float age)
    {
        if (!(age >= 0f && age < 1.25f)) return 0f;
        return Mathf.Max(0f, 0.96f * Mathf.Exp(-2.6f * Mathf.Max(0f, age - 0.16f)) - 0.058f);
    }

    public static int AlertPhase(WutheringWindsConfig cfg, bool charging, float remaining, float duration)
    {
        if (charging && cfg.ShowChargeWarning) return 1;
        return cfg.ShowStrikeWarning && remaining > 0f && duration - remaining < 2.5f ? 2 : 0;
    }

    public static AtmosphereSample Evaluate(
        Vector3 absPos,
        Vector3 aircraftVel,
        float simTime,
        WutheringWindsConfig cfg,
        StormCellField cellField, bool windOnly = false, float surfaceMsl = 0f)
    {
        var s = new AtmosphereSample();
        s.NearestCellIndex = -1;
        s.NearestCellDist = float.MaxValue;
        if (cfg == null || !cfg.Enabled || cfg.Intensity <= 0.01f) return s;

        float intensity = cfg.Intensity * 0.01f;

        float clearance = Mathf.Max(0f, absPos.y - surfaceMsl);
        float shear = AltitudeWindShearFactor(clearance);
        float jet = 0f;
        if (cfg.Preset == WutheringWindsConfig.PresetJetStream)
            jet = Mathf.SmoothStep(1f, 0f, Mathf.Abs(absPos.y - 8500f) / 2600f);
        s.BaseWind = FreeWind(simTime, cfg) * (shear + 5f * jet);

        // Evaluate 3D thunderhead cloud cells
        float cellImmersion = 0f;
        float draftY = 0f;
        float cellCharge = 0f;
        int nearestIdx = -1;
        float nearestDist = float.MaxValue;
        if (cellField != null && cfg.Clouds3DEnabled)
            cellField.EvaluatePoint(absPos, out cellImmersion, out draftY, out cellCharge, out nearestIdx, out nearestDist);

        // Evaluate thick high-altitude overcast cloud deck (8-12+ km) & clear sky above top
        float deckImmersion, aboveDeck;
        EvaluateCloudDeck(cellField != null ? absPos - cellField.DeckTravel : absPos, cfg, out deckImmersion, out aboveDeck);

        float immersion = Mathf.Max(cellImmersion, deckImmersion);
        s.CloudImmersion = immersion;
        s.DeckImmersion = deckImmersion;
        if (cfg.StormTower) aboveDeck *= 1f - cellImmersion;
        s.AboveCloudDeck = aboveDeck;
        s.NearestCellIndex = nearestIdx;
        s.NearestCellDist = nearestDist;

        float stormAir = 1f - aboveDeck;

        // Electric charge exists in storm air & peaks inside thunderheads/deck, dropping to 0 in clear sky above deck
        float openStormCharge = cfg.SkyStormOverride ? (0.18f * Mathf.Clamp01(intensity)) : 0.05f;
        float deckCharge = deckImmersion * 0.85f * Mathf.Clamp(intensity, 0.5f, 1.8f);
        s.ElectricHazard = Mathf.Clamp01(Mathf.Max(openStormCharge, Mathf.Max(cellCharge * Mathf.Clamp(intensity, 0.5f, 1.8f), deckCharge)) * stormAir);

        // Cloud turbulence surge inside cells/deck; smooth laminar air above cloud deck top
        float cloudMult = Mathf.Lerp(1f, cfg.CloudTurbulenceMult, immersion);
        float aboveCalm = Mathf.Lerp(1f, 0.10f, aboveDeck);
        float turbGain = (cfg.TurbulenceStrength * 0.01f) * intensity * cloudMult * aboveCalm;
        // Clear-air turbulence peaks on the flanks of the jet.
        turbGain *= 1f + 12f * jet * (1f - jet);
        float draftGain = (cfg.VerticalDrafts * 0.01f) * intensity * Mathf.Lerp(1f, 1.55f, immersion) * stormAir;

        // Advected 3D spatial coordinates (wind carries turbulent eddies across the sky)
        Vector3 advected = cellField != null ? absPos - cellField.WindTravel * 0.65f : absPos;
        Vector3 macroP = advected * 0.0028f + new Vector3(0f, simTime * 0.09f, 0f);
        Vector3 chopP = advected * 0.0145f + new Vector3(simTime * 0.42f, -simTime * 0.31f, simTime * 0.27f);

        // Macro wind gusts (m/s) + higher-frequency Dryden-like chop
        float gx = StormNoise.Fbm3D(macroP + new Vector3(11.3f, 0f, 3.7f)) * 7.5f
                 + StormNoise.Value3D(chopP.x + 5.1f, chopP.y, chopP.z) * 3.4f;
        float gy = StormNoise.Fbm3D(macroP + new Vector3(29.7f, 14.2f, 19.1f)) * 5.2f
                 + StormNoise.Value3D(chopP.x, chopP.y + 8.3f, chopP.z) * 2.8f;
        float gz = StormNoise.Fbm3D(macroP + new Vector3(47.1f, 6.4f, 31.8f)) * 7.5f
                 + StormNoise.Value3D(chopP.x, chopP.y, chopP.z + 12.9f) * 3.4f;

        // Use the same 400 m boundary layer as the prevailing wind. The
        // previous ramp reached full tower strength at just 152 m MSL.
        float groundVerticalDamp = Mathf.SmoothStep(0f, 1f, (clearance - 12f) / 388f);
        s.GustWind = new Vector3(gx * turbGain, gy * draftGain * groundVerticalDamp, gz * turbGain);
        s.ConvectiveDraft = new Vector3(0f, draftY * draftGain * groundVerticalDamp, 0f);

        // Hard clamp total storm wind vector for numerical safety
        Vector3 total = s.BaseWind + s.GustWind + s.ConvectiveDraft;
        float maxWind = 95f;
        if (total.sqrMagnitude > maxWind * maxWind)
            total = total.normalized * maxWind;
        s.TotalWind = total;
        if (windOnly) return s;

        // Differential wingspan shear -> rotational buffeting torque (local pitch, yaw, roll rad/s^2)
        float ias = (aircraftVel - total).magnitude;
        float qScale = Mathf.Clamp(Mathf.Pow(ias / 105f, 1.2f), 0f, 2.2f);
        float airborneFade = Mathf.Clamp01((ias - 15f) / 28f);
        float buffetGain = (cfg.BuffetTorque * 0.01f) * turbGain * qScale * airborneFade;

        Vector3 rotP = advected * 0.022f + new Vector3(simTime * 0.95f, simTime * 0.72f, -simTime * 0.83f);
        float pitchBuffet = StormNoise.Value3D(rotP.x + 101f, rotP.y, rotP.z) * 0.36f;
        float yawBuffet = StormNoise.Value3D(rotP.x, rotP.y + 211f, rotP.z) * 0.24f;
        float rollBuffet = StormNoise.Value3D(rotP.x, rotP.y, rotP.z + 307f) * 0.85f;
        s.LocalAngularBuffet = new Vector3(pitchBuffet, yawBuffet, rollBuffet) * buffetGain;

        // Normalized turbulence magnitude for camera shake & UI readout
        float gustMag = (s.GustWind.magnitude + Mathf.Abs(s.ConvectiveDraft.y)) / 14f;
        s.TurbulenceLevel = Mathf.Clamp(gustMag * Mathf.Lerp(0.35f, 1.35f, airborneFade), 0f, 2.5f);
        return s;
    }

    // Probability per second of initiating a direct aircraft lightning strike.
    public static float ComputePlayerStrikeRatePerSecond(AtmosphereSample sample, float altitudeM, WutheringWindsConfig cfg)
    {
        if (cfg == null || !cfg.Enabled || !cfg.LightningEnabled || !cfg.PlayerStrikeEnabled) return 0f;
        if (cfg.Intensity <= 0.01f || cfg.PlayerStrikeRisk <= 0.01f) return 0f;

        // Suppress automatic strikes below 35 m of clearance and above the storm.
        float altMask = Mathf.Clamp01((altitudeM - 35f) / 120f) * Mathf.Clamp01(1f - sample.AboveCloudDeck);
        if (altMask <= 0f) return 0f;

        float risk = (cfg.PlayerStrikeRisk * 0.01f) * (cfg.Intensity * 0.01f);

        // Reduce the hazard itself so existing saved percentages also benefit.
        float rate = 0.007f + sample.CloudImmersion * 0.065f + sample.ElectricHazard * 0.032f;
        return Mathf.Clamp(rate * risk * altMask, 0f, 0.35f) / 3f;
    }

    // SP1 excludes slow or low AI before rolling 85% of the local player rate.
    // Use the lower of AGL and MSL so elevated runways are protected too.
    public static float ComputeAiStrikeRatePerSecond(AtmosphereSample sample, float clearance, float speed, WutheringWindsConfig cfg)
    {
        if (cfg == null || !cfg.AiStrikeEnabled || !(clearance >= 55f && speed >= 18f)) return 0f;
        return 0.85f * ComputePlayerStrikeRatePerSecond(sample, clearance, cfg);
    }

    // Ambient background storm bolt interval (seconds).
    public static float ComputeAmbientBoltInterval(WutheringWindsConfig cfg, float rand01)
    {
        if (cfg == null || !cfg.Enabled || !cfg.LightningEnabled) return 999f;
        float rate = (cfg.AmbientStrikeRate * 0.01f) * (cfg.Intensity * 0.01f);
        if (rate <= 0.02f) return 999f;
        float meanSec = Mathf.Clamp(13f / rate, 1.625f, 112.5f);
        return meanSec * Mathf.Lerp(0.45f, 1.75f, Mathf.Clamp01(rand01));
    }

    public static float ComputeThunderDelay(float distanceMeters)
    {
        return Mathf.Clamp(Mathf.Max(0f, distanceMeters) / SpeedOfSoundMps, 0.02f, 20f);
    }

    public static float ComputeThunderVolume(float distanceMeters)
    {
        // Inverse-distance acoustic rolloff: 1.0 at <= 180 m, audible up to ~6 km
        float d = Mathf.Max(0f, distanceMeters);
        return Mathf.Clamp01(1f / (1f + Mathf.Pow(d / 1150f, 1.35f)));
    }

    // Mass-normalized strike jolt so light props and heavy jets both feel an authentic AC7 wrench without NaN/explosions.
    public static StrikeImpulse ComputeStrikeImpulse(float totalMassKg, float joltStrengthPct, int seed)
    {
        var imp = new StrikeImpulse();
        float gain = Mathf.Clamp(joltStrengthPct * 0.01f, 0f, 2f);
        if (gain <= 0.001f) return imp;

        float safeMass = Mathf.Clamp(totalMassKg, 250f, 250000f);

        int s = seed * 747796405 + 289133645;
        float r1 = SignedRand(ref s);
        float r2 = SignedRand(ref s);
        float r3 = SignedRand(ref s);
        float r4 = SignedRand(ref s);

        // Strong downward + lateral delta-v kick: ~7.5..14.0 m/s at 100% strength
        float dvDown = Mathf.Lerp(7.2f, 13.8f, 0.5f + 0.5f * r1) * gain;
        float dvSide = r2 * 7.8f * gain;
        imp.WorldLinearImpulse = new Vector3(dvSide, -dvDown, r3 * 4.2f * gain) * safeMass;

        // Sharp roll/pitch/yaw angular velocity kick (rad/s): roll is strongest (AC7 signature!)
        float rollKick = (r4 >= 0f ? 1f : -1f) * Mathf.Lerp(1.45f, 2.45f, Mathf.Abs(r4)) * gain;
        float pitchKick = Mathf.Lerp(-0.95f, 0.55f, 0.5f + 0.5f * r1) * gain;
        float yawKick = r2 * 0.85f * gain;
        imp.LocalAngularVelocityKick = new Vector3(pitchKick, yawKick, rollKick);
        return imp;
    }

    // Recursive midpoint displacement for jagged 3D lightning trunk + secondary branches.
    public static void BuildBoltGeometry(
        Vector3 start,
        Vector3 end,
        int subdivisions,
        int branchCount,
        int seed,
        List<Vector3> mainPoints,
        List<List<Vector3>> branches)
    {
        mainPoints.Clear();
        branches.Clear();

        int sub = Mathf.Clamp(subdivisions, 2, 5);
        int segs = 1 << sub;
        float totalLen = Vector3.Distance(start, end);
        if (totalLen < 0.5f)
        {
            mainPoints.Add(start);
            mainPoints.Add(end);
            return;
        }

        Vector3[] pts = new Vector3[segs + 1];
        pts[0] = start;
        pts[segs] = end;

        Vector3 axis = (end - start).normalized;
        Vector3 upRef = Mathf.Abs(Vector3.Dot(axis, Vector3.up)) > 0.92f ? Vector3.right : Vector3.up;
        Vector3 ortho1 = Vector3.Cross(axis, upRef).normalized;
        Vector3 ortho2 = Vector3.Cross(axis, ortho1).normalized;

        int rng = seed * 1664525 + 1013904223;
        float disp = totalLen * 0.16f;
        int step = segs;
        while (step > 1)
        {
            int half = step >> 1;
            for (int i = 0; i < segs; i += step)
            {
                Vector3 mid = 0.5f * (pts[i] + pts[i + step]);
                float j1 = SignedRand(ref rng) * disp;
                float j2 = SignedRand(ref rng) * disp;
                pts[i + half] = mid + ortho1 * j1 + ortho2 * j2;
            }
            disp *= 0.54f;
            step = half;
        }

        for (int i = 0; i <= segs; i++) mainPoints.Add(pts[i]);

        int bCount = Mathf.Clamp(branchCount, 0, 5);
        for (int b = 0; b < bCount; b++)
        {
            // Anchor branch between 18% and 78% down the main bolt
            float tAnchor = Mathf.Lerp(0.18f, 0.78f, (b + 0.5f) / Mathf.Max(1, bCount));
            int anchorIdx = Mathf.Clamp(Mathf.RoundToInt(tAnchor * segs), 1, segs - 1);
            Vector3 bStart = pts[anchorIdx];

            float bLen = totalLen * Mathf.Lerp(0.22f, 0.46f, 0.5f + 0.5f * SignedRand(ref rng));
            Vector3 sideDir = (ortho1 * SignedRand(ref rng) + ortho2 * SignedRand(ref rng)).normalized;
            Vector3 bDir = (axis * 0.78f + sideDir * 0.62f).normalized;
            Vector3 bEnd = bStart + bDir * bLen;

            var bPts = new List<Vector3>(5);
            bPts.Add(bStart);
            Vector3 cur = bStart;
            int bSegs = 4;
            for (int k = 1; k < bSegs; k++)
            {
                float frac = (float)k / bSegs;
                Vector3 target = Vector3.Lerp(bStart, bEnd, frac);
                float jag = bLen * 0.11f;
                cur = target + ortho1 * (SignedRand(ref rng) * jag) + ortho2 * (SignedRand(ref rng) * jag);
                bPts.Add(cur);
            }
            bPts.Add(bEnd);
            branches.Add(bPts);
        }
    }

    static float SignedRand(ref int state)
    {
        state = state * 1664525 + 1013904223;
        return (((state >> 8) & 0x00ffffff) / 8388608f) - 1f;
    }
}
