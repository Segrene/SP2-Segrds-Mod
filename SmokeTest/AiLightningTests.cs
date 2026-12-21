using System.Collections;
using Assets.Scripts.Flight;
using Assets.Scripts.Flight.AI;
using Assets.Scripts.Flight.Cameras;
using Assets.Scripts.Input;
using UnityEngine;

public sealed partial class SmokeTest
{
    IEnumerator CheckAiLightning(WutheringWinds winds, WutheringWindsConfig cfg, FlightScenePlayer player)
    {
        var manager = AiManagerScript.Instance;
        var scene = FlightSceneScript.Instance;
        var cam = CameraManagerScript.Instance.MainCamera;
        var craft = Assets.Scripts.Game.Instance.CraftDatabase.GetCrafts(null, null, null, null)
            .Find(c => c.SubdirectoryPath == "Stock Craft" && c.FileNameWithoutExtension == "Super Wasp");
        Require(craft != null, "Missing stock AI fixture");
        var start = scene.StartLocationManager.CreateTempStartingLocation("SP2SmokeAI",
            player.GlobalPosition + new Vector3(-200, 350, 600), new Vector3(0, 90, 0), Vector3.right * 130, false);
        AiControlledAircraftScript ai = null;
        float limit = Time.realtimeSinceStartup + 12;
        manager.SpawnSandboxAi(craft.Id, false, true, new Assets.Scripts.Flight.StartLocations.StartLocation(start), null, false, 0, result => ai = result);
        while (!ai && Time.realtimeSinceStartup < limit) yield return null;
        Require(ai, "AI spawn timeout");
        var ac = ai.AiAircraftScript;
        var prior = cam.transform.rotation;
        void Aim(UnityEngine.Rendering.ScriptableRenderContext context, System.Collections.Generic.List<Camera> cameras)
        {
            if (ac) cam.transform.rotation = Quaternion.LookRotation(ac.Position - cam.transform.position + Vector3.up * 135);
        }
        UnityEngine.Rendering.RenderPipelineManager.beginContextRendering += Aim;
        try
        {
            cfg.PlayerStrikeEnabled = false;
            cfg.AmbientStrikeRate = 0;
            cfg.StrikeJoltStrength = 50;
            cfg.StrikeEmpMinSec = cfg.StrikeEmpMaxSec = 1.5f;
            cfg.StrikeEngineSurge = true;
            cfg.StrikePartDamage = false;
            yield return new WaitForSecondsRealtime(1.2f);
            Logger.LogInfo($"AI traffic={manager.AiAircraft.Count}, manager={FindFirstObjectByType<AiManagerScript>() == manager}, local={ac.Player?.IsLocal}, npc={ac.Player?.NetworkPlayer?.IsNPC}, remote={ac.RemoteAircraft}, bound={ac.AIScript == ai}, enabled={ai.isActiveAndEnabled}, AGL={ac.AltitudeAgl:F0}, speed={ac.Velocity.magnitude:F1}, range={Vector3.Distance(ac.Position,cam.transform.position):F0}");
            int Count() => Read<int>(winds, "aiStrikeCount");
            int before = Count();
            var trigger = typeof(WutheringWinds).GetMethod("TriggerAiStrike", Fields);
            cfg.PlayerStrikeEnabled = true;
            cfg.AiStrikeEnabled = true;
            float throttle = ac.Controls.Throttle, vertical = ac.Velocity.y;
            trigger.Invoke(winds, null);
            for (int tick = 0; tick < 50 && Count() == before; ++tick)
                yield return new WaitForFixedUpdate();
            Require(Count() == before + 1, "Manual AI selection");
            var line = Read<LineRenderer[]>(winds, "bolts")[0];
            Require(Read<LineRenderer[]>(winds, "bolts")[4].enabled && Read<Light>(winds, "impactLight").enabled,
                "Missing AI impact light or glow");
            Vector3 hit = line.transform.TransformPoint(line.GetPosition(line.positionCount - 1));
            Require(line.enabled && Vector3.Distance(hit, ac.MainCockpit.transform.position) < 15, "AI bolt missed");
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, "ai-lightning.png"));
            yield return new WaitForSecondsRealtime(0.12f);
            float? Override() => ac.Controls.GetRawOverrideInput(GameInputs.Instance.Throttle.Id);
            Logger.LogInfo($"AI throttle {throttle:F3} -> {ac.Controls.Throttle:F3}, override={Override()}, vertical {vertical:F2} -> {ac.Velocity.y:F2}");
            Require(Override().HasValue && Mathf.Abs(ac.Controls.Throttle - throttle * 0.12f) < 0.02f, "AI throttle dip");
            Require(FlightHud.ExternalGlitchLevel == 0 && Read<object>(winds, "controls") == null &&
                Read<float>(winds, "strikeAge") > 5 && !player.Aircraft.CriticallyDamaged, "AI strike leaked to pilot");
            yield return new WaitForSecondsRealtime(0.4f);
            Require(Read<float>(winds, "screenFlash") == 0, "AI strike started pilot afterglow");
            Require((bool)typeof(WutheringWinds).GetMethod("CoolingDown", Fields).Invoke(winds, new object[] { ac }),
                "AI cooldown");
            yield return new WaitForSecondsRealtime(1.5f);
            Require(!line.enabled && !Read<Light>(winds, "impactLight").enabled, "AI flash still active");
            Require(!Override().HasValue, "AI throttle override still active");
            Logger.LogInfo("AI strike, cooldown, pilot isolation and throttle recovery passed");

            // Exercise the probability path with a compressed exposure interval.
            // Never wait for a random event or change the player's storm timer.
            var roll = typeof(WutheringWinds).GetMethod("TryStrikeAi", Fields);
            bool Roll() => (bool)roll.Invoke(winds, new object[] { manager, cam.transform.position, 20000f, false });
            if (manager.CurrentAiCount == 1)
            {
                Require(!Roll(), "AI cooldown bypassed");
                cfg.AiStrikeEnabled = false;
                yield return new WaitForFixedUpdate();
                cfg.AiStrikeEnabled = true;
                cfg.StrikePartDamage = true;
                cfg.StrikeDamagePct = 10;
                cfg.StrikeJoltStrength = 0;
                float damage = ac.Damage;
                Require(Roll() && Count() == before + 2, "Automatic AI strike path");
                yield return new WaitForSecondsRealtime(0.15f);
                Logger.LogInfo($"AI accelerated strike damage={damage} -> {ac.Damage}");
                Require(ac.Damage > damage, "AI part damage");
                cfg.AiStrikeEnabled = false;
                yield return new WaitForFixedUpdate();
                Require(!Override().HasValue && FlightHud.ExternalGlitchLevel == 0, "AI surge cleanup");
            }
        }
        finally
        {
            UnityEngine.Rendering.RenderPipelineManager.beginContextRendering -= Aim;
            cam.transform.rotation = prior;
            cfg.AiStrikeEnabled = true;
            cfg.StrikePartDamage = false;
            cfg.ApplyPreset(WutheringWindsConfig.PresetYinshi);
            cfg.PlayerStrikeEnabled = false;
            if (ai) manager.DespawnAircraft(ai, 0);
        }
        yield return new WaitForSecondsRealtime(0.3f);
    }
}
