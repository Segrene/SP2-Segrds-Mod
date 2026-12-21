using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts.Flight.Cameras;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using SgModUi;

public partial class AceCamera
{
    sealed class View
    {
        public CameraController Controller;
        public string Key, Title;
        public bool Cockpit, Custom;
    }

    readonly List<View> views = new List<View>();
    readonly MethodInfo cockpitLookup = typeof(CameraManagerScript).GetMethod("GetCurrentCockpitCamera", AnyInst);
    readonly MethodInfo selectView = typeof(CameraManagerScript).GetMethod("SelectCamera", AnyInst);
    Harmony cycleHook;
    bool foldViews;
    float nextViewRefresh;
    Vector2 bodyScroll;

    // Store an opaque ID, not the aircraft name, in the shared preferences.
    static string CustomKey(string craft, string label, int index)
    {
        uint h = 2166136261;
        foreach (char ch in craft + "|" + label + "|" + index.ToString(IC))
            h = unchecked((h ^ ch) * 16777619);
        return "cam" + h.ToString("x8", IC);
    }

    void RefreshViews()
    {
        nextViewRefresh = Time.unscaledTime + 1f;
        views.Clear();
        if (hookedCamMgr == null || !(fCamMgrControllers?.GetValue(hookedCamMgr) is List<CameraController> list)) return;
        var seat = cockpitLookup?.Invoke(hookedCamMgr, null) as CameraController;
        string craft = GetPlayerAircraft()?.Aircraft?.Name ?? "";
        int index = 0;
        foreach (var ctrl in list)
        {
            if (ctrl == null || ctrl is KillCameraController) continue;
            bool custom = ctrl.CameraVantage != null;
            string name = ctrl.Name ?? ctrl.GetType().Name;
            if (custom) index++;
            views.Add(new View {
                Controller = ctrl, Custom = custom, Cockpit = ctrl == seat || ctrl is CockpitCameraController || (!custom && ctrl.IsFirstPerson),
                Title = custom ? "#" + index + " " + name : name,
                Key = custom ? CustomKey(craft, name, index) : ctrl == aceController ? "ace" : ctrl.GetType().Name
            });
        }
    }

    void InstallCycleHook()
    {
        try
        {
            var method = typeof(CameraManagerScript).GetMethod("AdvanceToNextCamera", AnyInst, null,
                new[] { typeof(bool), typeof(bool), typeof(int) }, null);
            if (method == null || selectView == null) throw new MissingMethodException("SP2 camera cycle");
            cycleHook = new Harmony("sg.sp2.acecamera.cycle");
            cycleHook.Patch(method, prefix: new HarmonyMethod(typeof(AceCamera), nameof(ManualCycle)));
        }
        catch (Exception e) { Debug.LogWarning("[AceCamera] Skip unavailable: " + e.Message); }
    }

    // SP2 keyboard and UI next/previous pass both flags. Automatic fallback
    // passes saveAsDefault=false. Direct selections never enter this method.
    static bool ManualCycle(CameraManagerScript __instance, bool __0, bool __1, int __2)
    {
        var owner = instance;
        if (!__0 || !__1 || (__2 != 1 && __2 != -1) || owner == null || !owner.isActiveAndEnabled ||
            !owner.common.Enabled || owner.common.SkipViews.Count == 0 || owner.hookedCamMgr != __instance ||
            __instance.IsKillCam || GetPlayerAircraft() == null || Assets.Scripts.Game.Instance.XRDeviceManager.HmdActive)
            return true;
        try { return owner.UseNativeCycle(__2); }
        catch (Exception e) { owner.lastErrorNote = e.Message; return true; }
    }

    bool UseNativeCycle(int direction)
    {
        RefreshViews();
        int start = views.FindIndex(v => v.Controller == hookedCamMgr.Controller);
        if (start < 0) return true;
        bool skipped = false;
        for (int n = 1; n < views.Count; n++)
        {
            var view = views[(start + views.Count + direction * n) % views.Count];
            if (!view.Controller.IsActive) continue;
            if (common.SkipViews.Contains(view.Key)) { skipped = true; continue; }
            if (!skipped) return true;
            selectView.Invoke(hookedCamMgr, new object[] { view.Controller, true, true });
            return false;
        }
        // A single allowed view stays selected. If all are skipped, keep native cycling usable.
        return common.SkipViews.Contains(views[start].Key);
    }

    void DrawViewSettings()
    {
        if (!Ui.Fold(ref foldViews, "View cycle & first person")) return;
        common.StartInAce = MenuToggle(common.StartInAce, "Start flights in Ace Camera");
        common.CockpitMotion = MenuToggle(common.CockpitMotion, "Ace first person on cockpit");
        common.HeadMotion = MenuRange("Head motion", common.HeadMotion, 0f, 2f, 0.05f,
            (common.HeadMotion * 100f).ToString("0", IC) + "%");
        common.HeadFov = MenuRange("Speed FOV", common.HeadFov, 0f, 12f, 0.5f, "+" + common.HeadFov.ToString("0.0", IC) + " deg");
        if (views.Count == 0) { GUILayout.Label("Camera list available in flight"); return; }
        GUILayout.Label("Skip affects manual next / previous only.");
        foreach (var v in views)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(v.Title, GUILayout.Width(165f));
            ViewToggle(v.Key, "Skip", common.SkipViews);
            if (v.Custom && !v.Cockpit) ViewToggle(v.Key, "Ace FP", common.HeadViews);
            else GUILayout.Label(v.Cockpit ? "Cockpit" : "", GUILayout.Width(68f));
            GUILayout.EndHorizontal();
        }
    }

    void ViewToggle(string key, string label, HashSet<string> set)
    {
        bool before = set.Contains(key);
        if (GUILayout.Toggle(before, label, GUILayout.Width(68f)) == before) return;
        if (before) set.Remove(key); else set.Add(key);
        MarkDirty();
    }

    CameraController headOwner;
    Camera headCamera;
    Quaternion savedHead, renderedHead;
    float savedFov, writtenFov, fovBoost;
    Vector3 previousSpeed, headAngles;
    bool hasVelocity;

    void SubscribeViews(bool enable)
    {
        if (enable)
        {
            RenderPipelineManager.beginContextRendering += ApplyHead;
            RenderPipelineManager.endContextRendering += EndHead;
        }
        else
        {
            RenderPipelineManager.beginContextRendering -= ApplyHead;
            RenderPipelineManager.endContextRendering -= EndHead;
            ResetHead();
        }
    }

    // Apply after the native view controller, before weather and URP culling.
    // Leave the aircraft camera output, manual zoom and saved pose alone.
    void ApplyHead(ScriptableRenderContext context, List<Camera> cameras)
    {
        if (hookedCamMgr == null || !common.Enabled) { ResetHead(); return; }
        var main = hookedCamMgr.MainCamera;
        if (!main || !cameras.Contains(main)) return;
        var ctrl = hookedCamMgr.Controller;
        View current = null;
        foreach (var view in views) if (view.Controller == ctrl) { current = view; break; }
        var ac = GetPlayerAircraft();
        if (!ac || main.stereoEnabled || Assets.Scripts.Game.Instance.XRDeviceManager.HmdActive ||
            current == null || !(current.Cockpit ? common.CockpitMotion : current.Custom && common.HeadViews.Contains(current.Key)))
        { ResetHead(); return; }
        if (headOwner != ctrl) { ResetHead(); headOwner = ctrl; }
        var pose = main.transform;
        float dt = Mathf.Min(Time.deltaTime, 0.1f);
        Vector3 speed = ac.Velocity;
        if (dt > 0f)
        {
            Vector3 accel = hasVelocity ? (speed - previousSpeed) / dt : Vector3.zero;
            Vector3 rate = pose.InverseTransformDirection(ac.AngularVelocity);
            Vector3 g = pose.InverseTransformDirection(accel) / 9.81f;
            Vector3 inertia = new Vector3(0.32f * g.y - 0.14f * g.z, -0.38f * g.x, 0.22f * g.x) - rate * 1.45f;
            headAngles = Vector3.Lerp(headAngles, Vector3.ClampMagnitude(inertia, 3.2f), 1f - Mathf.Exp(-dt * 8f));
            float boost = Mathf.InverseLerp(60f, 280f, (speed - ac.WindVelocity).magnitude);
            fovBoost = Mathf.Lerp(fovBoost, boost * common.HeadFov, 1f - Mathf.Exp(-dt * 5f));
            previousSpeed = speed;
            hasVelocity = true;
        }
        headCamera = main;
        savedHead = pose.rotation;
        savedFov = writtenFov = main.fieldOfView;
        Vector3 angles = (headAngles + WeatherMotion(savedHead)) * common.HeadMotion;
        pose.rotation = renderedHead = AceCameraSolver.ApplyExternalMotion(savedHead, angles, 0f, false, false);
        if (fovBoost > 0.001f && Mathf.Abs(savedFov - GetGameBaseFov()) <= 0.1f)
            main.fieldOfView = writtenFov = Mathf.Min(150f, savedFov + fovBoost);
    }

    void EndHead(ScriptableRenderContext context, List<Camera> cameras)
    {
        if (headCamera && cameras.Contains(headCamera)) RestoreHead();
    }

    void RestoreHead()
    {
        if (headCamera)
        {
            if (headCamera.transform.rotation == renderedHead) headCamera.transform.rotation = savedHead;
            if (writtenFov != savedFov && Mathf.Approximately(headCamera.fieldOfView, writtenFov))
                headCamera.fieldOfView = savedFov;
        }
        headCamera = null;
    }

    void ResetHead()
    {
        RestoreHead();
        headOwner = null;
        headAngles = Vector3.zero;
        hasVelocity = false;
        fovBoost = 0f;
    }
}
