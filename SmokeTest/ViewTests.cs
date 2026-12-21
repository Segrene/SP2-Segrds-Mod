using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts.Flight.Cameras;
using Assets.Scripts.Input;
using UnityEngine;
using UnityEngine.Rendering;

public sealed partial class SmokeTest
{
    IEnumerator CheckCameraCycle(AceCamera ace, CameraManagerScript manager)
    {
        var common = Read<AceCameraCommon>(ace, "common");
        var skipped = new List<string>(common.SkipViews);
        string pref = GameInputs.Instance.NextView.Id;
        bool hadPref = PlayerPrefs.HasKey(pref);
        string before = PlayerPrefs.GetString(pref);
        try
        {
            common.SkipViews.Clear();
            common.SkipViews.Add("ace");
            common.SkipViews.Add("OrbitCameraController");
            var list = Read<List<CameraController>>(manager, "_cameraControllers");
            foreach (var v in list) Logger.LogInfo($"Cycle candidate {v.Name} {v.GetType().Name} active={v.IsActive} custom={v.CameraVantage != null}");
            manager.SwitchToViewMode("Chase View", false, false);
            manager.SwitchToNextViewMode(true, true);
            Require(manager.Controller.Name == "Fly-By View", "Manual next skip: " + manager.Controller.Name);
            manager.SwitchToPreviousViewMode();
            Require(manager.Controller == manager.ChaseCamera, "Manual previous skip");
            manager.SwitchToNextViewMode(true, false);
            Require(manager.Controller.Name == AceCamera.ViewModeName, "Automatic fallback filtered");
            manager.SwitchToViewMode("Orbit View", false, false);
            Require(manager.Controller.Name == "Orbit View", "Direct selection filtered");
            var test = new AceCameraCommon { StartInAce = true, CockpitMotion = true, HeadMotion = 1.4f, HeadFov = 7f };
            test.SkipViews.UnionWith(common.SkipViews);
            test.HeadViews.Add("cam12345678");
            string source = AceCameraConfigIO.Serialize("test", test, AceCameraConfigIO.CreateDefaultProfiles());
            AceCameraConfigIO.Parse(source.Split('\n'), out var copy, out _, out _, null);
            Require(copy.StartInAce && copy.CockpitMotion && copy.HeadMotion == test.HeadMotion &&
                copy.HeadFov == test.HeadFov && copy.HeadViews.SetEquals(test.HeadViews) &&
                copy.SkipViews.SetEquals(test.SkipViews), "Camera settings round trip");
            Logger.LogInfo("Manual next/previous skip, direct and automatic selection passed");
        }
        finally
        {
            common.SkipViews.Clear();
            common.SkipViews.UnionWith(skipped);
            if (hadPref) PlayerPrefs.SetString(pref, before); else PlayerPrefs.DeleteKey(pref);
        }
        yield return null;
    }

    IEnumerator CheckCockpit(AceCamera ace, FlightHud hud, CameraManagerScript manager)
    {
        var common = Read<AceCameraCommon>(ace, "common");
        bool priorMotion = common.CockpitMotion;
        var cockpit = Read<object>(hud, "cockpit");
        var hide = cockpit.GetType().GetField("HideFtLabels");
        bool priorHide = (bool)hide.GetValue(cockpit);
        var visible = cockpit.GetType().GetField("Visible");
        bool priorVisible = (bool)visible.GetValue(cockpit);
        bool sawHead = false;
        int count = 0;
        void Observe(ScriptableRenderContext context, Camera cam)
        {
            if (cam != manager.MainCamera) return;
            sawHead |= Read<Camera>(ace, "headCamera") == cam;
            count = Mathf.Max(count, Read<ICollection>(hud, "maskedRenderers").Count);
        }
        RenderPipelineManager.beginCameraRendering += Observe;
        try
        {
            visible.SetValue(cockpit, true);
            hide.SetValue(cockpit, false);
            yield return new WaitForSecondsRealtime(0.2f);
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, "cockpit-original.png"));
            yield return new WaitForSecondsRealtime(0.3f);
            Require(count == 0, "Labels masked while disabled");
            common.CockpitMotion = true;
            hide.SetValue(cockpit, true);
            yield return new WaitForSecondsRealtime(0.5f);
            int candidates = Read<ICollection>(hud, "ftRenderers").Count;
            Logger.LogInfo($"Cockpit motion={sawHead} dynamic renderers={candidates} masked={count}");
            Require(sawHead && !Read<Camera>(ace, "headCamera"), "Cockpit render scope");
            Require(Read<ICollection>(hud, "maskedRenderers").Count == 0 && (candidates == 0 || count > 0),
                "Label render scope");
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, "cockpit-mask.png"));
            yield return new WaitForSecondsRealtime(0.3f);
            if (candidates > 0)
            {
                var item = Read<List<MeshRenderer>>(hud, "ftRenderers").Find(r => r && !r.forceRenderingOff);
                if (item)
                {
                    item.forceRenderingOff = true;
                    try
                    {
                        yield return new WaitForSecondsRealtime(0.15f);
                        Require(item.forceRenderingOff, "Restored an externally hidden label");
                    }
                    finally { if (item) item.forceRenderingOff = false; }
                }
            }
            visible.SetValue(cockpit, false);
            yield return new WaitForSecondsRealtime(0.25f);
            Require(Read<ICollection>(hud, "ftRenderers").Count == 0, "Hidden HUD retained label mask");
        }
        finally
        {
            RenderPipelineManager.beginCameraRendering -= Observe;
            hide.SetValue(cockpit, priorHide);
            visible.SetValue(cockpit, priorVisible);
            common.CockpitMotion = priorMotion;
        }
    }
}
