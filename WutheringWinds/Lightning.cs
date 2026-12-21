using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts.Craft;
using Assets.Scripts.Craft.Parts;
using Assets.Scripts.Craft.Parts.Modifiers;
using Assets.Scripts.Input;
using UnityEngine;

public partial class WutheringWinds
{
    readonly System.Random random = new System.Random();
    readonly FtEmpHook emp = new FtEmpHook();
    readonly List<Renderer> labels = new List<Renderer>();
    static readonly FieldInfo dynamicText = typeof(LabelScript).GetField("_dynamicText", BindingFlags.Instance | BindingFlags.NonPublic);
    readonly AircraftControls.InputOverride roll = new AircraftControls.InputOverride();
    readonly AircraftControls.InputOverride pitch = new AircraftControls.InputOverride();
    readonly AircraftControls.InputOverride throttle = new AircraftControls.InputOverride();
    AircraftControls controls;
    float cooldown, ambient, countdown = -1, strikeAge = 100, ftEmpTimer, originalThrottle;
    int alertPhase, strikeSeed, flashSeed;
    bool manual;

    void ResetAircraftStrike()
    {
        coronaReady = false;
        RestoreWidgets();
        ReleaseControls();
        RestoreLabels();
        emp.Stop();
        strikeAge = 100;
        cooldown = 5;
        countdown = -1;
        ftEmpTimer = 0;
        alertPhase = 0;
        manual = false;
    }

    void TriggerManualStrikeNow()
    {
        if (Multiplayer) return;
        if (!weatherActive) Show("Enable weather in flight first");
        else if (aircraft == null) Show("Board an aircraft for a direct strike");
        else manual = true;
    }

    void StepStrike(float dt)
    {
        ambient -= dt;
        if (!Multiplayer && cfg.LightningEnabled && cfg.AmbientStrikeRate > 0 && cfg.Intensity > 0 && ambient <= 0 && strokeDuration <= 0)
        {
            ambient = StormFieldSolver.ComputeAmbientBoltInterval(cfg, (float)random.NextDouble());
            if (cellField.Count > 0) Bolt(random.Next(cellField.Count), false);
        }
        if (aircraft == null) return;
        strikeAge += dt;
        cooldown -= dt;
        ftEmpTimer = Mathf.Max(0, ftEmpTimer - dt);
        if (ftEmpTimer <= 0 || !cfg.StrikeFtEmp) emp.Stop();
        else emp.Update(simTime, cfg.StrikeFtNoise * 0.01f * Mathf.Clamp01(ftEmpTimer));
        if (strikeAge > 2.6f || !cfg.StrikeLabelDropout) RestoreLabels();
        if (strikeAge > 0.85f) ReleaseControls();
        if (!cfg.LightningEnabled || !cfg.PlayerStrikeEnabled || cfg.Intensity == 0) countdown = -1;
        if (Multiplayer)
        {
            if (countdown > 0 && (countdown -= dt) <= 0) countdown = -1;
            return;
        }
        if (manual) countdown = 0;
        else if (countdown > 0 || cooldown <= 0)
        {
            // Recheck during the warning as in SP1. A descent can cross the
            // ground exclusion height before a previously armed strike lands.
            float clearance = Mathf.Min(aircraft.Altitude, aircraft.AltitudeAgl);
            float rate = aircraft.CriticallyDamaged ? 0 :
                StormFieldSolver.ComputePlayerStrikeRatePerSecond(lastSample, clearance, cfg);
            if (rate <= 0) countdown = -1;
            else if (countdown > 0) countdown = Mathf.Max(0, countdown - dt);
            else if (random.NextDouble() < rate * dt) countdown = cfg.StrikeWarningSec;
        }
        if (countdown != 0) return;
        manual = false;
        int seed = random.Next();
        Bolt(lastSample.NearestCellIndex, true);
        ApplyPilotHit(seed);
    }

    void ApplyPilotHit(int seed)
    {
        var effectsRandom = new System.Random(seed);
        countdown = -1;
        cooldown = cfg.StrikeCooldownSec;
        strikeAge = 0;
        strikeSeed = seed;
        if (cfg.StrikeHudGlitch) hud.Strike(strikeSeed, cfg.ShowEmpBanner);
        ReleaseControls();
        RestoreLabels();
        ApplyStrikeJolt(aircraft, strikeSeed);
        BeginControls();
        if (cfg.StrikeFtEmp)
        {
            ftEmpTimer = Mathf.Lerp(cfg.StrikeEmpMinSec, cfg.StrikeEmpMaxSec, (float)effectsRandom.NextDouble());
            emp.Start(aircraft, strikeSeed);
            emp.Update(simTime, cfg.StrikeFtNoise * 0.01f);
        }
        if (cfg.StrikeLabelDropout && dynamicText != null)
        {
            int limit = 3 + (strikeSeed & 1);
            foreach (var item in aircraft.GetComponentsInChildren<LabelScript>())
            {
                if (item.Label == null || dynamicText.GetValue(item) == null) continue;
                var renderer = item.Label.GetComponent<Renderer>();
                if (renderer == null || renderer.forceRenderingOff) continue;
                renderer.forceRenderingOff = true;
                labels.Add(renderer);
                if (labels.Count >= limit) break;
            }
        }
        DamageStrikePart(aircraft, effectsRandom, Vector3.down, aircraft.Position);
    }

    void ApplyStrikeJolt(AircraftScript target, int seed)
    {
        var impulse = StormFieldSolver.ComputeStrikeImpulse(target.CurrentMass, cfg.StrikeJoltStrength, seed);
        ApplyMotion(target, impulse.LocalAngularVelocityKick,
            impulse.WorldLinearImpulse / Mathf.Clamp(target.CurrentMass, 250f, 250000f), ForceMode.VelocityChange);
    }

    Vector3 DamageStrikePart(AircraftScript target, System.Random rng, Vector3 direction, Vector3 fallback)
    {
        if (!cfg.StrikePartDamage || target.SyncParts == null) return fallback;
        PartScript hit = null;
        int count = 0;
        foreach (var p in target.SyncParts)
            if (p != null && p.Aircraft == target && p.Body != null && !p.Body.IsDebris &&
                p.Body.ConnectedToMainCockpit && p.MaxHealth > 0 && p.PartDamage < p.MaxHealth &&
                rng.Next(++count) == 0) hit = p;
        if (hit == null) return fallback;
        Vector3 point = hit.transform.position;
        hit.OnDamaged(null, hit.MaxHealth * cfg.StrikeDamagePct * 0.01f, point, direction);
        return point;
    }

    void RestoreLabels()
    {
        foreach (var r in labels) if (r != null) r.forceRenderingOff = false;
        labels.Clear();
    }

    void UpdateStrike()
    {
        RestoreWidgets();
        alertPhase = StormFieldSolver.AlertPhase(cfg, countdown > 0, 4.5f - strikeAge, 4.5f);
        if (controls != null)
        {
            float strength = Mathf.Clamp01(1 - strikeAge / 0.85f);
            roll.Value = Mathf.Sin(strikeSeed % 20 + strikeAge * 17) * strength * 0.45f;
            pitch.Value = Mathf.Cos(strikeAge * 14) * strength * 0.2f;
        }
        InterruptLock();
    }

    void InterruptLock()
    {
        if (strikeAge >= cfg.StrikeLockSeconds) return;
        var target = aircraft.TargetingSystem?.CurrentTrackedTarget;
        if (target == null) return;
        target.IsLocked = target.IsAcquiring = false;
        target.LockPercentage = 0;
    }

    void BeginControls()
    {
        controls = aircraft.Controls;
        if (controls == null) return;
        var inputs = GameInputs.Instance;
        if (cfg.StrikeControlUpset)
        {
            roll.Active = pitch.Active = true;
            controls.AddRawOverrideInput(inputs.Roll.Id, roll);
            controls.AddRawOverrideInput(inputs.Pitch.Id, pitch);
        }
        if (cfg.StrikeEngineSurge)
        {
            originalThrottle = controls.Throttle;
            throttle.Value = originalThrottle * 0.35f;
            throttle.Active = true;
            controls.AddRawOverrideInput(inputs.Throttle.Id, throttle);
        }
    }

    void ReleaseControls()
    {
        if (controls == null) return;
        var inputs = GameInputs.Instance;
        if (roll.Active)
        {
            controls.RemoveRawOverrideInput(inputs.Roll.Id, roll);
            controls.RemoveRawOverrideInput(inputs.Pitch.Id, pitch);
            roll.Active = pitch.Active = false;
        }
        if (throttle.Active)
        {
            controls.RemoveRawOverrideInput(inputs.Throttle.Id, throttle);
            if (Mathf.Abs(controls.Throttle - throttle.Value) < 0.01f) controls.Throttle = originalThrottle;
            throttle.Active = false;
        }
        controls = null;
    }
}
