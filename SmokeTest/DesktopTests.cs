using System.Collections;
using System.Reflection;
using Assets.Scripts.Flight;
using Assets.Scripts.Flight.StartLocations;
using UnityEngine;
using UnityEngine.Rendering;

public sealed partial class SmokeTest
{
    void CheckIdleCameras(ViewDistance vd, float normal, float extended)
    {
        var idle = new GameObject("Idle distance test").AddComponent<Camera>();
        idle.enabled = false;
        var apply = typeof(ViewDistance).GetMethod("ApplyCamera", Fields);
        var restore = typeof(ViewDistance).GetMethod("RestoreCameras", Fields);
        try
        {
            idle.farClipPlane = normal;
            apply.Invoke(vd, new object[] { idle });
            Require(Mathf.Abs(idle.farClipPlane - extended) < 50, "Idle camera scale");
            restore.Invoke(vd, null);
            Require(Mathf.Abs(idle.farClipPlane - normal) < 50, "Idle camera restore");
            apply.Invoke(vd, new object[] { idle });
            idle.farClipPlane = 321f;
            restore.Invoke(vd, null);
            Require(Mathf.Abs(idle.farClipPlane - 321f) < 1, "External camera edit lost");
        }
        finally
        {
            Destroy(idle.gameObject);
            typeof(ViewDistance).GetMethod("ApplyNow", Fields).Invoke(vd, null);
        }
    }

    void CheckDeck(FlightHud hud)
    {
        var locations = FlightSceneScript.Instance.StartLocationManager;
        int tracked = 0;
        foreach (var airport in Read<IList>(hud, "airports"))
        {
            var type = airport.GetType();
            var deck = (StartLocationData)type.GetField("Deck").GetValue(airport);
            if (deck == null || (bool)type.GetField("Hidden").GetValue(airport)) continue;
            var anchor = locations.GetDynamicLocation(deck.DynamicLocationId);
            Require(anchor != null, "Visible marker without its platform");
            var expected = anchor.transform.TransformPoint(deck.Position) + Assets.Scripts.GameWorld.Instance.FloatingOriginOffset;
            var actual = (Vector2)type.GetField("Position").GetValue(airport);
            Require(Vector2.Distance(actual, new Vector2(expected.x, expected.z)) < 3, "Stale moving runway");
            tracked++;
        }
        Logger.LogInfo($"Live moving runway starts={tracked}");
        var t = typeof(FlightHud).GetNestedType("Airport", BindingFlags.NonPublic);
        object entry = System.Activator.CreateInstance(t);
        var platform = new GameObject("Moving runway test");
        var siteData = new StartLocationData { Position = new Vector3(12, 0, -16), Rotation = new Vector3(0, 10, 0) };
        t.GetField("Deck").SetValue(entry, siteData);
        var follow = t.GetMethod("FollowDeck");
        try
        {
            platform.transform.position = new Vector3(500, 0, 170);
            follow.Invoke(entry, new object[] { platform.transform });
            var start = (Vector2)t.GetField("Position").GetValue(entry);
            platform.transform.position += new Vector3(40, 0, -20);
            platform.transform.rotation = Quaternion.Euler(0, 45, 0);
            follow.Invoke(entry, new object[] { platform.transform });
            var end = (Vector2)t.GetField("Position").GetValue(entry);
            var delta = platform.transform.rotation * siteData.Position - siteData.Position;
            Require(Vector2.Distance(end - start, new Vector2(40 + delta.x, -20 + delta.z)) < 0.1f &&
                Mathf.Abs((float)t.GetField("Heading").GetValue(entry) - 55f) < 0.1f, "Moving deck coordinates");
            platform.SetActive(false);
            follow.Invoke(entry, new object[] { platform.transform });
            Require((bool)t.GetField("Hidden").GetValue(entry), "Inactive deck still visible");
        }
        finally { Destroy(platform); }
    }

    IEnumerator CheckDesktop(FlightHud hud, Camera camera)
    {
        CheckDeck(hud);
        var common = Read<object>(hud, "common");
        var classic = common.GetType().GetField("ClassicText");
        bool old = (bool)classic.GetValue(common);
        var route = Read<FlightRoute>(hud, "route");
        var labels = Read<IList>(hud, "lbls");
        const BindingFlags stat = BindingFlags.NonPublic | BindingFlags.Static;
        var mask = typeof(FlightHud).GetField("faultMask", stat);
        var roll = typeof(FlightHud).GetMethod("RollWarningFault", stat);
        var hold = typeof(FlightHud).GetField("faultHold", stat);
        var field = typeof(FlightHud).GetField("pullUp", Fields);
        var stall = typeof(FlightHud).GetField("stall", Fields);
        bool beforePull = (bool)field.GetValue(hud), beforeStall = (bool)stall.GetValue(hud);
        var warnings = typeof(FlightHud).GetMethod("BuildWarnings", Fields);
        int ReadWarnings()
        {
            labels.Clear();
            warnings.Invoke(hud, null);
            int bits = 0;
            Vector2? first = null;
            foreach (var l in labels)
            {
                string name = (string)l.GetType().GetField("S").GetValue(l);
                if (name != "STALL" && name != "PULL UP") continue;
                var point = (Vector2)l.GetType().GetField("P").GetValue(l);
                Require(!first.HasValue || first.Value == point, "Fault centres diverged");
                first = point;
                bits |= name == "STALL" ? 2 : 1;
            }
            return bits;
        }
        try
        {
            classic.SetValue(common, true);
            yield return new WaitForSecondsRealtime(0.2f);
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, "classic.png"));
            yield return new WaitForSecondsRealtime(0.25f);
            Require(Time.frameCount - Read<int>(hud, "farLabelsDrawnFrame") > 1, "Double classic text");
            classic.SetValue(common, false);
            yield return new WaitForSecondsRealtime(0.35f);
            Require(Read<Material>(hud, "textTop") != null, "Missing glyph material");
            var overlay = Read<object>(hud, "external");
            var behind = overlay.GetType().GetField("DrawBehind");
            bool oldDepth = (bool)behind.GetValue(overlay);
            var fade = overlay.GetType().GetField("Fade");
            bool oldFade = (bool)fade.GetValue(overlay);
            bool touchedAircraft = false;
            void InjectLabel(ScriptableRenderContext context, Camera c)
            {
                if (c != camera) return;
                typeof(FlightHud).GetMethod("BuildFrame", Fields).Invoke(hud, null);
                Vector2 at = c.WorldToScreenPoint(Read<Vector3>(hud, "cockpitPos"));
                touchedAircraft = (bool)typeof(FlightHud).GetMethod("LabelBehindAircraft", Fields)
                    .Invoke(hud, new object[] { at });
                typeof(FlightHud).GetMethod("Label", Fields).Invoke(hud,
                    new object[] { at, "MMMMMMMMMMMMMMMMMMMMMMMM", Screen.height / 25,
                        TextAnchor.MiddleCenter, Color.green, true, 0f });
            }
            behind.SetValue(overlay, true);
            fade.SetValue(overlay, false);
            RenderPipelineManager.beginCameraRendering += InjectLabel;
            try
            {
                yield return new WaitForSecondsRealtime(0.25f);
                Require(Time.frameCount - Read<int>(hud, "depthCheckedFrame") <= 2, "Missing URP label pass");
                int age = Time.frameCount - Read<int>(hud, "farLabelsDrawnFrame");
                Logger.LogInfo($"HUD depth frame age={age} probe over aircraft={touchedAircraft}");
                Require(!touchedAircraft || age <= 2, "Missing depth-tested glyphs");
                ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, "text-depth.png"));
                yield return new WaitForSecondsRealtime(0.2f);
            }
            finally
            {
                RenderPipelineManager.beginCameraRendering -= InjectLabel;
                behind.SetValue(overlay, oldDepth);
                fade.SetValue(overlay, oldFade);
            }
            field.SetValue(hud, false);
            stall.SetValue(hud, false);
            FlightHud.SetExternalStatic(1, "", 1);
            Require(ReadWarnings() == 0, "False warnings before strike");
            FlightHud.TriggerExternalGlitch(1, 3, "LIGHTNING STRIKE", "", 1337);
            int seen = 0;
            for (int i = 0; i < 64; i++)
            {
                int value = (int)mask.GetValue(null);
                float duration = (float)hold.GetValue(null);
                Require(ReadWarnings() == value && duration >= 0.16f && duration <= 0.30f, "Strike warning state");
                seen |= 1 << value;
                roll.Invoke(null, null);
            }
            Require(seen == 15, "Warning combinations");
            FlightHud.ClearExternalGlitch();
            Require(ReadWarnings() == 0, "Warnings after strike");
            var origin = Assets.Scripts.GameWorld.Instance.FloatingOriginOffset;
            origin.y -= Assets.Scripts.GameWorld.Instance.SeaLevel.GetValueOrDefault();
            Vector3 a = camera.ViewportToWorldPoint(new Vector3(0.34f, 0.63f, 1400)) + origin;
            Vector3 b = camera.ViewportToWorldPoint(new Vector3(0.64f, 0.68f, 3400)) + origin;
            route.Add(a);
            route.Add(b);
            yield return new WaitForSecondsRealtime(0.25f);
            var strokes = Read<IList>(hud, "routeSegs");
            int count = Read<int>(hud, "worldStrokeCount");
            Require(count > 0 && strokes.Count >= count, "No world route");
            var shape = strokes[0].GetType().GetField("A");
            Vector2 initial = (Vector2)shape.GetValue(strokes[0]);
            FlightHud.TriggerExternalGlitch(1.2f, 0.85f, "LIGHTNING STRIKE", "", 1337);
            typeof(FlightHud).GetMethod("ApplyExternalGlitch", Fields).Invoke(hud, null);
            Require((Vector2)shape.GetValue(strokes[0]) != initial && route.Points.Count == 2 &&
                route.Points[0] == a && route.Points[1] == b, "Route interference");
            yield return new WaitForSecondsRealtime(0.36f);
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, "route-strike.png"));
            yield return new WaitForSecondsRealtime(0.7f);
            Require(FlightHud.ExternalGlitchLevel == 0 && route.Points[0] == a && route.Points[1] == b, "Route recovery");
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, "route-restored.png"));
            yield return new WaitForSecondsRealtime(0.3f);
            Logger.LogInfo("Desktop glyphs, deck transform, warning and route checks passed");
        }
        finally
        {
            FlightHud.ClearExternalGlitch();
            route.Clear();
            field.SetValue(hud, beforePull);
            stall.SetValue(hud, beforeStall);
            classic.SetValue(common, old);
        }
    }
}
