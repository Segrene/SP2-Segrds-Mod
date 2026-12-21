using System.Collections.Generic;
using Assets.Scripts.Craft;
using Assets.Scripts.Flight.AI;
using Assets.Scripts.Input;
using UnityEngine;
using Sg.WutheringWindsMod.Net;

public partial class WutheringWinds
{
    const float AiStrikeRange = 12000f;
    const float AiScanInterval = 0.25f;
    readonly System.Random aiRandom = new System.Random();
    readonly List<AiHit> aiHits = new List<AiHit>();
    AiManagerScript aiManager;
    float aiScanTime, nextManagerSearch;
    bool manualAi;
    int aiStrikeCount;

    // Only remove our own raw override. The AI's control system continues to
    // own its regular throttle input, including any changes during recovery.
    sealed class AiHit
    {
        public AircraftScript Target;
        public float Cooldown, Surge;
        AircraftControls controls;
        AircraftControls.InputOverride throttle;
        string input;
        float before;

        public void DipThrottle(float seconds)
        {
            controls = Target.Controls;
            if (controls == null) return;
            input = GameInputs.Instance.Throttle.Id;
            before = controls.Throttle;
            throttle = new AircraftControls.InputOverride { Active = true, Value = before * 0.12f };
            controls.AddRawOverrideInput(input, throttle);
            Surge = seconds;
        }

        public void Release()
        {
            if (controls == null) return;
            controls.RemoveRawOverrideInput(input, throttle);
            throttle.Active = false;
            if (Target && Target.Controls == controls && Mathf.Abs(controls.Throttle - throttle.Value) < 0.001f)
                controls.Throttle = before;
            controls = null;
            Surge = 0;
        }
    }

    void ClearAiStrikes()
    {
        foreach (var hit in aiHits) hit.Release();
        aiHits.Clear();
        aiManager = null;
        nextManagerSearch = 0;
        manualAi = false;
        aiScanTime = 0;
    }

    bool AiStrikesEnabled => cfg.LightningEnabled && cfg.PlayerStrikeEnabled && cfg.AiStrikeEnabled &&
        cfg.Intensity > 0.01f && cfg.PlayerStrikeRisk > 0.01f;

    void TriggerAiStrike()
    {
        if (!CanEdit) return;
        if (!weatherActive || !AiStrikesEnabled) Show("Enable aircraft and AI strikes with nonzero risk first");
        else manualAi = true;
    }

    bool LocalAi(AircraftScript ac)
    {
        // SP2 gives sandbox traffic its own FlightScenePlayer. Only a local
        // NPC with a matching active AI controller can receive an AI hit.
        if (!ac || ac == aircraft || ac.RemoteAircraft || ac.IsPrimaryLocalPlayer ||
            !ac.IsInitialized || ac.CriticallyDamaged || !ac.MainCockpit || !ac.isActiveAndEnabled) return false;
        var player = ac.Player;
        if (player == null || player.IsUnloaded || player.NetworkPlayer == null ||
            player.IsPrimaryLocal || !player.IsLocal || !player.NetworkPlayer.IsNPC) return false;
        var ai = ac.AIScript;
        return ai && ai.isActiveAndEnabled && !ai.PreparingForDespawn && ai.AiAircraftScript == ac;
    }

    bool CoolingDown(AircraftScript ac)
    {
        foreach (var hit in aiHits) if (hit.Target == ac) return true;
        return false;
    }

    void StepAiStrikes(float dt)
    {
        if (!AiStrikesEnabled)
        {
            ClearAiStrikes();
            return;
        }
        for (int i = aiHits.Count - 1; i >= 0; --i)
        {
            var hit = aiHits[i];
            hit.Cooldown -= dt;
            hit.Surge -= dt;
            bool remove = hit.Cooldown <= 0 || !LocalAi(hit.Target);
            if (remove || hit.Surge <= 0 || !cfg.StrikeEngineSurge) hit.Release();
            if (remove) aiHits.RemoveAt(i);
        }

        // AiAircraft combines both traffic lists into a new snapshot. Avoid
        // allocating one per physics tick. A player bolt owns the same lines.
        aiScanTime += dt;
        if ((!manualAi && aiScanTime < AiScanInterval) || strokeDuration > 0) return;
        float interval = Mathf.Min(aiScanTime, 0.5f);
        aiScanTime = 0;
        bool nearest = manualAi;
        manualAi = false;
        var cam = Assets.Scripts.Flight.Cameras.CameraManagerScript.Instance?.MainCamera;
        Vector3 eye = cam ? cam.transform.position : cellField.Origin - WeatherOffset;
        // Instance can add a new manager to scenes without traffic. Observe
        // the existing manager instead, wherever the flight scene placed it.
        if (!aiManager && (nearest || Time.time >= nextManagerSearch))
        {
            aiManager = FindFirstObjectByType<AiManagerScript>();
            nextManagerSearch = Time.time + 2;
        }
        bool struck = aiManager && aiManager.CurrentAiCount > 0 && TryStrikeAi(aiManager, eye, interval, nearest);
        if (nearest && !struck) Show("No eligible airborne AI within 12 km");
    }

    bool TryStrikeAi(AiManagerScript manager, Vector3 eye, float interval, bool nearest)
    {
        AircraftScript target = null;
        float limit = AiStrikeRange * AiStrikeRange;
        int cellSeed = 0;
        Vector3 offset = WeatherOffset;
        var traffic = manager.AiAircraft;
        for (int i = 0; i < traffic.Count; ++i)
        {
            var ai = traffic[i];
            if (!ai || ai == manager.PlayerAiScript) continue;
            var ac = ai.AiAircraftScript;
            if (!LocalAi(ac) || CoolingDown(ac)) continue;
            float distanceSq = (ac.Position - eye).sqrMagnitude;
            if (Hosting && !nearest)
                foreach (var peer in peers)
                {
                    var player = peer ? peer.FlightScenePlayer : null;
                    if (player != null && !player.IsUnloaded)
                        distanceSq = Mathf.Min(distanceSq, (ac.Position - player.FramePosition).sqrMagnitude);
                }
            if (distanceSq > limit) continue;
            float speed = ac.Velocity.magnitude;
            if (speed < 18f) continue;
            float clearance = Mathf.Min(ac.Altitude, ac.AltitudeAgl);
            if (clearance < 55f) continue;
            Vector3 pos = ac.Position + offset;
            var field = FieldAt(pos);
            var sample = StormFieldSolver.Evaluate(pos, ac.Velocity, simTime, cfg, field, false,
                Mathf.Max(0, ac.Altitude - clearance));
            float rate = StormFieldSolver.ComputeAiStrikeRatePerSecond(sample, clearance, speed, cfg);
            if (!(rate > 0) || (!nearest && aiRandom.NextDouble() >= 1f - Mathf.Exp(-rate * interval))) continue;
            target = ac;
            limit = distanceSq;
            // FieldAt reuses its distant grid. Keep the seed, never a foreign index.
            cellSeed = sample.NearestCellIndex < 0 ? 0 : field.Cells[sample.NearestCellIndex].Seed;
            if (!nearest) break;
        }
        if (!target) return false;
        StrikeAi(target, eye, offset, cellSeed);
        return true;
    }

    void StrikeAi(AircraftScript target, Vector3 eye, Vector3 offset, int cellSeed)
    {
        int seed = aiRandom.Next();
        float Range(float a, float b) => Mathf.Lerp(a, b, (float)aiRandom.NextDouble());
        Vector3 impact = target.MainCockpit.transform.position;
        Vector3 start = impact + new Vector3(Range(-240, 240), Range(750, 1350), Range(-240, 240));
        ApplyStrikeJolt(target, seed);
        impact = DamageStrikePart(target, aiRandom, (impact - start).normalized, impact);
        float distance = Vector3.Distance(eye, impact);
        float proximity = StormFieldSolver.ComputeThunderVolume(distance);
        float brightness = 0.32f + proximity * 0.68f;
        if (Hosting)
            PublishFlash(new FlashV1
            {
                Kind = FlashKind.Ai, Seed = seed, Cell = cellSeed,
                Start = start + offset, End = impact + offset
            });
        else RenderBolt(start + offset, impact + offset, cellSeed, distance, brightness, seed, true, proximity * 0.35f / brightness);
        hud.RefreshRadar();
        if (LocalAi(target))
        {
            var hit = new AiHit { Target = target, Cooldown = Mathf.Max(6f, cfg.StrikeCooldownSec * 1.25f) };
            aiHits.Add(hit);
            if (cfg.StrikeEngineSurge) hit.DipThrottle(Range(cfg.StrikeEmpMinSec, cfg.StrikeEmpMaxSec));
        }
        Debug.Log($"[WutheringWinds] Direct AI lightning strike #{++aiStrikeCount} at {distance:F0} m");
    }
}
