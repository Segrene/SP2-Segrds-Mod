using System.Collections;
using System.IO;
using Assets.Scripts;
using Assets.Scripts.Flight;
using Assets.Scripts.Environment;
using UnityEngine;

public sealed partial class SmokeTest
{
    IEnumerator CheckApproach(WutheringWinds winds, WutheringWindsConfig cfg, FlightScenePlayer player)
    {
        var scene = FlightSceneScript.Instance;
        var env = (VolumetricEnvironment)scene.Environment;
        var saved = player.StartLocation;
        Vector3 runway = player.Aircraft.GlobalPosition;
        float heading = player.Aircraft.MainCockpit.transform.eulerAngles.y;
        float savedTime = env.TimeOfDay;
        bool paused = env.PauseTimeProgression;
        Logger.LogInfo($"Runway {runway} heading={heading} clock={savedTime}");
        env.TimeOfDay = 12;
        env.PauseTimeProgression = true;
        var origin = FloatingOriginScript.Instance;
        float threshold = origin.TargetThreshold;
        var wait = new WaitForFixedUpdate();
        try
        {
            for (int k = 0; k < 8; k++)
            {
                origin.TargetThreshold = k == 3 ? 250 : threshold;
                var old = player.Aircraft;
                cfg.ApplyPreset(k == 0 ? WutheringWindsConfig.PresetClear : WutheringWindsConfig.PresetTempest);
                cfg.PlayerStrikeEnabled = false;
                cfg.StrikePartDamage = false;
                cfg.CloudQuality = 2;
                Vector3 angles = new Vector3(0, heading + (k == 4 || k == 7 ? 180 : 0), 0);
                Vector3 fwd = Quaternion.Euler(angles) * Vector3.forward;
                float speed = k == 2 ? 85 : k == 3 ? 240 : k == 7 ? 315 : 150;
                var start = runway + Vector3.up * (k == 2 ? 60 : k == 5 ? 220 : k == 6 ? 155 : 95);
                player.StartLocation = scene.StartLocationManager.CreateTempStartingLocation("Approach", start, angles, fwd * speed, false);
                try { player.SpawnAircraft(); }
                finally { player.StartLocation = saved; }
                while (player.IsLoadingCraft || player.Aircraft == null || player.Aircraft == old || !player.Aircraft.IsInitialized)
                    yield return null;
                var ac = player.Aircraft;
                if (k == 6)
                {
                    // Find a low, dense tower on the test runway and exercise
                    // the strongest nearby updraft with the gear retracted.
                    var field = new StormCellField();
                    float best = -1;
                    int key = 0;
                    var point = (Vector3)ac.GlobalPosition + fwd * speed;
                    point.y = ac.Altitude;
                    for (int seed = 0; seed < 2048; seed++)
                    {
                        float at = scene.FlightSceneNetwork.PhysicsTime + 1;
                        field.Sync(point, at, seed, cfg);
                        var sample = StormFieldSolver.Evaluate(point, fwd * speed, at, cfg, field);
                        float score = sample.ConvectiveDraft.y + sample.CloudImmersion * 25;
                        if (score > best) { best = score; key = seed; }
                    }
                    typeof(WutheringWinds).GetField("sessionSeed", Fields).SetValue(winds, key);
                    ac.Controls.SetLandingGearDown(false);
                    Logger.LogInfo($"Tower test seed {key} score={best}.");
                }
                Vector3 offset = GameWorld.Instance.FloatingOriginOffset;
                int shifts = 0;
                float updraft = 0, climb = 0;
                float time = Time.fixedTime, maxTas = 0, wind = 0, peak = 0, step = 0, minAlt = 9999, span = 0, spin = 0;
                Vector3 prev = fwd * speed;
                bool shot = false;
                using (var csv = new StreamWriter(Path.Combine(folder, "approach-" + k + ".csv")))
                {
                    csv.WriteLine("seconds,agl,gs,tas,wind,verticalWind,climb,deltaV,spin,reach,detached,damage");
                    while (Time.fixedTime - time < 6f)
                    {
                        yield return wait;
                        if (!ac || ac.MainCockpit == null) break;
                        float t = Time.fixedTime - time;
                        float agl = ac.AltitudeAgl;
                        var v = ac.Velocity;
                        var w = ac.WindVelocity;
                        // The nose or wingtip can already be on the runway while
                        // the aircraft reference point is still several metres up.
                        if (agl < 4 || ac.Damage > 0 || ac.CriticallyDamaged) break;
                        Vector3 nextOffset = GameWorld.Instance.FloatingOriginOffset;
                        if (offset != nextOffset) { shifts++; offset = nextOffset; }
                        int detached = 0;
                        float reach = 0;
                        foreach (var b in ac.Bodies)
                        {
                            if (b == null || b.IsDebris || b.RigidBody == null || b.RigidBody.isKinematic) continue;
                            if (!b.ConnectedToMainCockpit) detached++;
                            reach = Mathf.Max(reach, Vector3.Distance(b.RigidBody.worldCenterOfMass, ac.Position));
                        }
                        float dv = (v - prev).magnitude;
                        float omega = ac.AngularVelocity.magnitude;
                        csv.WriteLine(System.FormattableString.Invariant($"{t:F3},{agl:F2},{v.magnitude:F2},{(v - w).magnitude:F2},{w.magnitude:F2},{w.y:F2},{v.y:F2},{dv:F3},{omega:F3},{reach:F2},{detached},{ac.Damage}"));
                        if (t > 0.1f)
                        {
                            climb = Mathf.Max(climb, v.y);
                            updraft = Mathf.Max(updraft, w.y);
                            wind = Mathf.Max(wind, w.magnitude);
                            peak = Mathf.Max(peak, v.magnitude);
                            maxTas = Mathf.Max(maxTas, (v - w).magnitude);
                            step = Mathf.Max(step, dv);
                            minAlt = Mathf.Min(minAlt, agl);
                            span = Mathf.Max(span, reach);
                            spin = Mathf.Max(spin, omega);
                        }
                        prev = v;
                        if (!shot && t >= 1.8f)
                        {
                            shot = true;
                            Logger.LogInfo($"Approach {k} clock={env.TimeOfDay} sun={RenderSettings.sun?.intensity} immersion={Read<AtmosphereSample>(winds, "lastSample").CloudImmersion}");
                            ScreenCapture.CaptureScreenshot(Path.Combine(folder, $"low-{k}.png"));
                            if (k == 5) typeof(WutheringWinds).GetMethod("TriggerManualStrikeNow", Fields).Invoke(winds, null);
                        }
                    }
                }
                Logger.LogInfo($"Approach {k}: start={speed} duration={Time.fixedTime-time:F2} minAGL={minAlt:F1} wind={wind:F2} updraft={updraft:F2} climb={climb:F2} peak={peak:F2} TAS={maxTas:F2} dv={step:F2} span={span:F2} spin={spin:F2} shifts={shifts} damage={ac?.Damage}");
                Require(peak > 0 && peak < 333.33f, "Unexpected pre-contact speed in approach " + k);
                Require(step < (k == 5 ? 35 : 10), "Unexpected velocity step in approach " + k);
            }
        }
        finally
        {
            origin.TargetThreshold = threshold;
            env.TimeOfDay = savedTime;
            env.PauseTimeProgression = paused;
        }
    }
}
