// Temporary wrappers for built-in Funky Trees sensors.
using Assets.Scripts.Craft;
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

public enum FtVarKind
{
    Skip = 0,
    Airspeed,
    Altitude,
    AltitudeAgl,
    AeroAngle,
    PitchAngle,
    RollAngle,
    Heading,
    AngularRate,
    GForce,
    Coordinate,
    UnitRatio,
    TargetDist,
    TargetElevation,
    TargetHeading,
    Ammo,
    ControlAxisSigned,
    ControlAxisUnit,
    GenericFloat
}

public static class FtEmpMath
{
    public static FtVarKind ClassifyVariable(string name)
    {
        if (string.IsNullOrEmpty(name)) return FtVarKind.Skip;
        switch (name)
        {
            // Never scramble Time (breaks rate/PID/timers) or weapon/gear/AG switches (prevents accidental missile fire or gear rip)
            case "Time":
            case "FireGuns":
            case "FireWeapons":
            case "LaunchCountermeasures":
            case "LandingGear":
            case "GearDown":
            case "Activate1":
            case "Activate2":
            case "Activate3":
            case "Activate4":
            case "Activate5":
            case "Activate6":
            case "Activate7":
            case "Activate8":
                return FtVarKind.Skip;

            case "IAS":
            case "TAS":
            case "GS":
                return FtVarKind.Airspeed;

            case "Altitude":
                return FtVarKind.Altitude;
            case "AltitudeAgl":
                return FtVarKind.AltitudeAgl;

            case "AngleOfAttack":
            case "AngleOfSlip":
                return FtVarKind.AeroAngle;

            case "PitchAngle":
                return FtVarKind.PitchAngle;
            case "RollAngle":
                return FtVarKind.RollAngle;
            case "Heading":
                return FtVarKind.Heading;

            case "PitchRate":
            case "RollRate":
            case "YawRate":
                return FtVarKind.AngularRate;

            case "GForce":
            case "VerticalG":
                return FtVarKind.GForce;

            case "Latitude":
            case "Longitude":
                return FtVarKind.Coordinate;

            case "Fuel":
            case "Rpm1":
            case "Rpm2":
            case "Rpm3":
            case "Rpm4":
                return FtVarKind.UnitRatio;

            case "TargetDistance":
                return FtVarKind.TargetDist;
            case "TargetElevation":
                return FtVarKind.TargetElevation;
            case "TargetHeading":
                return FtVarKind.TargetHeading;

            case "ammo":
                return FtVarKind.Ammo;

            case "Pitch":
            case "Roll":
            case "Yaw":
            case "Trim":
            case "VTOL":
            case "Vtol":
                return FtVarKind.ControlAxisSigned;

            case "Throttle":
            case "Brake":
                return FtVarKind.ControlAxisUnit;

            default:
                return FtVarKind.GenericFloat;
        }
    }

    public static bool ShouldCorruptBool(string name)
    {
        return name == "TargetLocked" || name == "TargetLocking" || name == "TargetSelected";
    }

    public static bool ShouldCorruptString(string name)
    {
        return name == "SelectedWeapon";
    }

    static float Hash01(int a, int b)
    {
        int n = a * 374761393 + b * 668265263;
        n = (n ^ (n >> 13)) * 1274126177;
        n ^= (n >> 16);
        return (n & 0x7fffffff) / 2147483647f;
    }

    static float HashSigned(int a, int b)
    {
        return Hash01(a, b) * 2f - 1f;
    }

    // Computes chaotic yet strictly finite corrupted float sensor value during lightning EMP.
    public static float CorruptFloat(float orig, FtVarKind kind, float intensity, float simTime, int seed, int varSalt)
    {
        if (kind == FtVarKind.Skip || intensity <= 0.001f) return orig;
        if (float.IsNaN(orig) || float.IsInfinity(orig)) orig = 0f;

        float g = Mathf.Clamp(intensity, 0f, 2f);
        float blend = Mathf.Clamp01(g);

        // Stepped random hold (~10-14 Hz digital ADC glitch) + continuous high-freq electrical buzz
        int tick = Mathf.FloorToInt(simTime * 11.5f);
        int key = seed ^ (tick * 265443576) ^ (varSalt * 1597334677);
        float stepR = HashSigned(key, varSalt + 17);
        float modeR = Hash01(key, varSalt + 53);
        float buzz = Mathf.Sin(simTime * (37f + (varSalt & 15) * 3.1f) + varSalt) * 0.35f
                   + Mathf.Cos(simTime * (61f + (varSalt & 7) * 4.7f)) * 0.2f;
        float wave = Mathf.Clamp(stepR * 0.8f + buzz * 0.45f, -1.35f, 1.35f);

        // Quadratic probability scaling keeps default ~45% FT noise tense and recoverable,
        // while 100-200% still unleashes frequent full wild overwrites and dropouts.
        float quad = blend * blend;
        bool wildOverwrite = modeR < 0.16f * quad;
        bool dropout = !wildOverwrite && modeR > (1f - 0.10f * quad);

        float val;
        switch (kind)
        {
            case FtVarKind.Airspeed:
                if (dropout) val = Mathf.Lerp(orig, 1.5f, blend);
                else if (wildOverwrite) val = Mathf.Lerp(orig, Hash01(key, 91) * 380f + 5f, blend);
                else val = orig + wave * 95f * g;
                return Mathf.Clamp(val, 0.5f, 650f); // Strictly > 0 so 1/IAS never divides by zero

            case FtVarKind.Altitude:
                if (dropout) val = Mathf.Lerp(orig, 0f, blend);
                else if (wildOverwrite) val = Mathf.Lerp(orig, Hash01(key, 92) * 14000f, blend);
                else val = orig + wave * 850f * g;
                return Mathf.Clamp(val, -500f, 25000f);

            case FtVarKind.AltitudeAgl:
                if (dropout) val = Mathf.Lerp(orig, 0f, blend);
                else if (wildOverwrite) val = Mathf.Lerp(orig, Hash01(key, 93) * 8000f, blend);
                else val = orig + wave * 650f * g;
                return Mathf.Clamp(val, 0f, 25000f);

            case FtVarKind.AeroAngle:
                if (dropout) val = Mathf.Lerp(orig, 0f, blend);
                else if (wildOverwrite) val = Mathf.Lerp(orig, HashSigned(key, 94) * 42f, blend);
                else val = orig + wave * 24f * g;
                return Mathf.Clamp(val, -90f, 90f);

            case FtVarKind.PitchAngle:
                if (wildOverwrite) val = Mathf.Lerp(orig, HashSigned(key, 95) * 65f, blend);
                else val = orig + wave * 36f * g;
                return Mathf.Clamp(val, -90f, 90f);

            case FtVarKind.RollAngle:
                if (wildOverwrite) val = Mathf.Lerp(orig, HashSigned(key, 96) * 145f, blend);
                else val = orig + wave * 82f * g;
                return Mathf.Clamp(val, -180f, 180f);

            case FtVarKind.Heading:
                val = wildOverwrite ? Mathf.Lerp(orig, Hash01(key, 97) * 360f, blend) : orig + wave * 115f * g;
                return Mathf.Repeat(val, 360f);

            case FtVarKind.AngularRate:
                if (dropout) val = Mathf.Lerp(orig, 0f, blend);
                else if (wildOverwrite) val = Mathf.Lerp(orig, HashSigned(key, 98) * 145f, blend);
                else val = orig + wave * 95f * g;
                return Mathf.Clamp(val, -360f, 360f);

            case FtVarKind.GForce:
                if (dropout) val = Mathf.Lerp(orig, 0f, blend);
                else if (wildOverwrite) val = Mathf.Lerp(orig, HashSigned(key, 99) * 8f + 1.5f, blend);
                else val = orig + wave * 5.2f * g;
                return Mathf.Clamp(val, -8f, 16f);

            case FtVarKind.Coordinate:
                val = orig + wave * 6500f * g;
                return Mathf.Clamp(val, -500000f, 500000f);

            case FtVarKind.UnitRatio:
                if (dropout) val = Mathf.Lerp(orig, 0f, blend);
                else if (wildOverwrite) val = Mathf.Lerp(orig, Hash01(key, 100), blend);
                else val = orig + wave * 0.35f * g;
                return Mathf.Clamp01(val);

            case FtVarKind.TargetDist:
                if (dropout) val = Mathf.Lerp(orig, 0f, blend);
                else if (wildOverwrite) val = Mathf.Lerp(orig, Hash01(key, 101) * 22000f, blend);
                else val = orig + wave * 3200f * g;
                return Mathf.Clamp(val, 0f, 30000f);

            case FtVarKind.TargetElevation:
                val = wildOverwrite ? Mathf.Lerp(orig, HashSigned(key, 102) * 65f, blend) : orig + wave * 32f * g;
                return Mathf.Clamp(val, -90f, 90f);

            case FtVarKind.TargetHeading:
                val = wildOverwrite ? Mathf.Lerp(orig, Hash01(key, 103) * 360f, blend) : orig + wave * 110f * g;
                return Mathf.Repeat(val, 360f);

            case FtVarKind.Ammo:
                if (dropout) val = Mathf.Lerp(orig, 0f, blend);
                else val = orig + wave * 28f * g;
                return Mathf.Clamp(val, 0f, 999f);

            case FtVarKind.ControlAxisSigned:
                val = orig + wave * 0.32f * g;
                return Mathf.Clamp(val, -1f, 1f);

            case FtVarKind.ControlAxisUnit:
                val = orig + wave * 0.26f * g;
                return Mathf.Clamp01(val);

            default:
                val = orig + wave * Mathf.Max(5f, Mathf.Abs(orig) * 0.65f) * g;
                return Mathf.Clamp(val, -100000f, 100000f);
        }
    }

    public static bool CorruptBool(bool orig, float intensity, float simTime, int seed, int varSalt)
    {
        if (intensity <= 0.05f) return orig;
        int tick = Mathf.FloorToInt(simTime * 13f);
        float r = Hash01(seed ^ (tick * 265443576), varSalt + 303);
        float flipProb = Mathf.Clamp01(intensity * 0.62f);
        return r < flipProb ? !orig : orig;
    }

    static readonly string[] GlitchWeaponStrings = { "ERR//EMP", "---", "???", "SNSR FLT", "NO DATA" };

    public static string CorruptString(string orig, float intensity, float simTime, int seed, int varSalt)
    {
        if (intensity <= 0.05f) return orig;
        int tick = Mathf.FloorToInt(simTime * 10f);
        float r = Hash01(seed ^ (tick * 265443576), varSalt + 409);
        if (r > Mathf.Clamp01(intensity * 0.85f)) return orig;
        int idx = Mathf.Abs(seed + tick + varSalt) % GlitchWeaponStrings.Length;
        return GlitchWeaponStrings[idx];
    }
}

internal class FtEmpState
{
    public bool Active;
    public float Intensity;
    public float SimTime;
    public int Seed;
}

internal class FtFloatProxy
{
    readonly Func<float> orig;
    readonly FtEmpState state;
    readonly FtVarKind kind;
    readonly int salt;

    public static readonly MethodInfo ReadMethod = typeof(FtFloatProxy).GetMethod("Read", BindingFlags.Instance | BindingFlags.Public);

    public FtFloatProxy(Func<float> orig, FtEmpState state, FtVarKind kind, int salt)
    {
        this.orig = orig;
        this.state = state;
        this.kind = kind;
        this.salt = salt;
    }

    public float Read()
    {
        float v = orig();
        if (!state.Active || state.Intensity <= 0.001f) return v;
        return FtEmpMath.CorruptFloat(v, kind, state.Intensity, state.SimTime, state.Seed, salt);
    }
}

internal class FtBoolProxy
{
    readonly Func<bool> orig;
    readonly FtEmpState state;
    readonly int salt;

    public static readonly MethodInfo ReadMethod = typeof(FtBoolProxy).GetMethod("Read", BindingFlags.Instance | BindingFlags.Public);

    public FtBoolProxy(Func<bool> orig, FtEmpState state, int salt)
    {
        this.orig = orig;
        this.state = state;
        this.salt = salt;
    }

    public bool Read()
    {
        bool v = orig();
        if (!state.Active || state.Intensity <= 0.001f) return v;
        return FtEmpMath.CorruptBool(v, state.Intensity, state.SimTime, state.Seed, salt);
    }
}

internal class FtStringProxy
{
    readonly Func<string> orig;
    readonly FtEmpState state;
    readonly int salt;

    public static readonly MethodInfo ReadMethod = typeof(FtStringProxy).GetMethod("Read", BindingFlags.Instance | BindingFlags.Public);

    public FtStringProxy(Func<string> orig, FtEmpState state, int salt)
    {
        this.orig = orig;
        this.state = state;
        this.salt = salt;
    }

    public string Read()
    {
        string v = orig();
        if (!state.Active || state.Intensity <= 0.001f) return v;
        return FtEmpMath.CorruptString(v, state.Intensity, state.SimTime, state.Seed, salt);
    }
}

internal sealed class FtEmpHook
{
    readonly FtEmpState state = new FtEmpState();
    readonly Dictionary<string, (MethodInfo, object)> originals = new Dictionary<string, (MethodInfo, object)>();
    AircraftScript owner;
    public int Count => originals.Count;

    public void Start(AircraftScript craft, int seed)
    {
        Stop();
        owner = craft;
        state.Seed = seed;
        var properties = craft.ExpressionContext.Properties;
        foreach (var name in new List<string>(properties.Keys))
        {
            var pair = properties[name];
            var method = pair.Item1;
            var target = pair.Item2;
            if (method == null || !(target is AircraftScript || target is AircraftControls)) continue;
            int salt = name.GetHashCode();
            if (method.ReturnType == typeof(float))
            {
                var kind = FtEmpMath.ClassifyVariable(name);
                if (kind == FtVarKind.Skip) continue;
                var read = Delegate.CreateDelegate(typeof(Func<float>), target, method, false) as Func<float>;
                if (read == null) continue;
                properties[name] = (FtFloatProxy.ReadMethod, new FtFloatProxy(read, state, kind, salt));
            }
            else if (method.ReturnType == typeof(bool) && FtEmpMath.ShouldCorruptBool(name))
            {
                var read = Delegate.CreateDelegate(typeof(Func<bool>), target, method, false) as Func<bool>;
                if (read == null) continue;
                properties[name] = (FtBoolProxy.ReadMethod, new FtBoolProxy(read, state, salt));
            }
            else if (method.ReturnType == typeof(string) && FtEmpMath.ShouldCorruptString(name))
            {
                var read = Delegate.CreateDelegate(typeof(Func<string>), target, method, false) as Func<string>;
                if (read == null) continue;
                properties[name] = (FtStringProxy.ReadMethod, new FtStringProxy(read, state, salt));
            }
            else continue;
            originals.Add(name, pair);
        }
        if (Count > 0) craft.VariableSystem?.RecompileAll();
    }

    public void Update(float time, float intensity)
    {
        state.SimTime = time;
        state.Intensity = intensity;
        state.Active = true;
    }

    public void Stop()
    {
        state.Active = false;
        var craft = owner;
        owner = null;
        if (craft != null && Count > 0)
        {
            var props = craft.ExpressionContext.Properties;
            foreach (var item in originals)
                if (props.TryGetValue(item.Key, out var pair) &&
                    (pair.Item2 is FtFloatProxy || pair.Item2 is FtBoolProxy || pair.Item2 is FtStringProxy))
                    props[item.Key] = item.Value;
            originals.Clear();
            if (craft.IsInitialized && craft.VariableSystem != null) craft.VariableSystem.RecompileAll();
        }
        originals.Clear();
    }
}
