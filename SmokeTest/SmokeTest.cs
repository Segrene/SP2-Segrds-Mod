using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts.Flight;
using Assets.Scripts.Flight.Cameras;
using Assets.Scripts.Flight.Proximity;
using Assets.Scripts.Flight.Proximity.Occlusion;
using Assets.Scripts.Input;
using BepInEx;
using Enviro;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;

[BepInPlugin("sg.sp2.smoke", "SP2Smoke", "0.2.0")]
[BepInDependency("sg.sp2.acecamera")]
[BepInDependency("sg.sp2.flighthud")]
[BepInDependency("sg.sp2.viewdistance")]
public sealed class SmokeTest : BaseUnityPlugin
{
    private float deadline;
    private string folder;
    private const BindingFlags Fields = BindingFlags.NonPublic | BindingFlags.Instance;
    private static T Read<T>(object target, string field) =>
        (T)target.GetType().GetField(field, Fields).GetValue(target);
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private void Awake()
    {
        folder = Environment.GetEnvironmentVariable("SG_SP2_TEST");
        if (string.IsNullOrEmpty(folder)) { enabled = false; return; }
        Application.runInBackground = true;
        deadline = Time.realtimeSinceStartup + 95;
        StartCoroutine(Guard());
    }

    private IEnumerator Guard()
    {
        var steps = Run();
        while (true)
        {
            try { if (!steps.MoveNext()) yield break; }
            catch (Exception e)
            {
                Logger.LogError(e);
                Application.Quit();
                yield break;
            }
            yield return steps.Current;
        }
    }

    private IEnumerator Run()
    {
        while (SceneManager.GetActiveScene().name != "MainMenu") yield return null;
        yield return new WaitForSecondsRealtime(3f);
        AceCameraTests.RunAll();
        FlightRouteTests.Run();
        ViewDistanceTests.RunAll();
        Logger.LogInfo("Starting Fly Solo");
        Assets.Scripts.Game.Instance.SceneManager.LoadFlight();
        while (FlightSceneScript.Instance == null || FlightSceneScript.Instance.LocalPlayer == null)
            yield return null;
        var player = FlightSceneScript.Instance.LocalPlayer;
        yield return new WaitForSecondsRealtime(4);
        Logger.LogInfo("Flight loaded. In craft=" + (player.Aircraft != null) + " loading=" + player.IsLoadingCraft);
        if (player.Aircraft == null && !player.IsLoadingCraft && player.StartLocation != null)
            player.SpawnAircraft(true);
        while (player.Aircraft == null || !player.Aircraft.IsInitialized) yield return null;
        yield return new WaitForSecondsRealtime(2);
        var camera = CameraManagerScript.Instance;
        var hud = FindFirstObjectByType<FlightHud>();
        var ace = FindFirstObjectByType<AceCamera>();
        var vd = FindFirstObjectByType<ViewDistance>();
        Require(vd != null, "ViewDistance missing");
        var views = Read<List<CameraController>>(camera, "_cameraControllers");
        Logger.LogInfo("Views=" + string.Join(", ", views.ConvertAll(v => v.Name)));
        Require(views.FindAll(v => v.Name == AceCamera.ViewModeName).Count == 1, "Ace registration");
        var original = camera.Controller;
        Logger.LogInfo("Initial view " + original.Name + " preferred " + PlayerPrefs.GetString(GameInputs.Instance.NextView.Id));
        if (PlayerPrefs.GetString(GameInputs.Instance.NextView.Id) == AceCamera.ViewModeName)
            Require(original.Name == AceCamera.ViewModeName, "Preferred view not restored");
        camera.SwitchToViewMode("Chase View", false, false);
        yield return new WaitForSecondsRealtime(1);
        var next = GameInputs.Instance.NextTarget;
        bool wasEnabled = next.Enabled;
        Require(views[views.IndexOf(camera.ChaseCamera) + 1].Name == AceCamera.ViewModeName, "View order");
        camera.SwitchToViewMode(AceCamera.ViewModeName, false, false);
        yield return new WaitForSecondsRealtime(2);
        Logger.LogInfo("Selected " + camera.Controller.Name + " pos=" + camera.CameraTransform.position +
            " fov=" + camera.MainCamera.fieldOfView + " solver=" + Read<bool>(ace,"hasLastOutput"));
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, "flight.png"));
        yield return new WaitForSecondsRealtime(2);
        int labels = Read<ICollection>(hud, "lbls").Count;
        int lines = Read<ICollection>(hud, "farSegs").Count + Read<ICollection>(hud, "topSegs").Count;
        Logger.LogInfo("HUD labels=" + labels + " lines=" + lines + " alt=" + Read<float>(hud, "alt") +
            " map=" + Read<bool>(hud, "mapVisible") + " airports=" + Read<ICollection>(hud, "airports").Count +
            " frameDelta=" + (Time.frameCount - Read<int>(hud, "builtFrame")) + " fps=" + (1f / Time.unscaledDeltaTime));
        Require(camera.Controller.Name == AceCamera.ViewModeName && Read<bool>(ace,"hasLastOutput"), "Solver");
        Require(labels > 0 && lines > 0 && Read<bool>(hud, "haveData") &&
            Time.frameCount - Read<int>(hud, "builtFrame") <= 2 &&
            Read<Material>(hud, "matTop") != null && Read<bool>(hud, "mapVisible"), "HUD not drawn");
        Require(!float.IsNaN(camera.CameraTransform.position.x) && camera.MainCamera.fieldOfView > 0, "Camera pose");
        var padlock = CheckPadlock(ace, player);
        while (padlock.MoveNext()) yield return padlock.Current;
        camera.SwitchToViewMode("Orbit View", false, false);
        yield return new WaitForSecondsRealtime(1);
        Require(next.Enabled == wasEnabled && camera.Controller.Name != AceCamera.ViewModeName, "Input not restored");
        var routeMask = hud.GetType().GetProperty("AircraftMasksRoute", Fields);
        Require((bool)routeMask.GetValue(hud), "Missing external route mask");
        var cockpit = views.Find(v => v is CockpitCameraController || v.IsFirstPerson);
        if (cockpit != null)
        {
            camera.SwitchToCamera(cockpit);
            yield return new WaitForSecondsRealtime(1);
            Require(Read<bool>(hud, "cockpitView"), "Cockpit profile");
            Require(!(bool)routeMask.GetValue(hud), "Cockpit masks route guidance");
            Logger.LogInfo("Cockpit profile passed");
        }
        camera.SwitchToCamera(original);
        yield return new WaitForSecondsRealtime(1);
        foreach (var mod in new MonoBehaviour[] { hud, ace, vd })
        {
            var method = mod.GetType().GetMethod("ToggleMenu", Fields);
            method.Invoke(mod, null);
            yield return new WaitForSecondsRealtime(0.7f);
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, mod.GetType().Name + ".png"));
            yield return new WaitForSecondsRealtime(0.8f);
            method.Invoke(mod, null);
        }
        yield return new WaitForSecondsRealtime(1);
        var initialLocation = player.StartLocation;
        var groundCraft = player.Aircraft;
        var pos = groundCraft.GlobalPosition + Vector3.up * 1200;
        var rotation = new Vector3(0, 45, 0);
        var velocity = Quaternion.Euler(rotation) * Vector3.forward * 125;
        var scene = FlightSceneScript.Instance;
        var temporary = scene.StartLocationManager.CreateTempStartingLocation("SP2Smoke", pos, rotation, velocity, false);
        player.StartLocation = temporary;
        try { player.SpawnAircraft(); }
        finally { player.StartLocation = initialLocation; }
        while (player.IsLoadingCraft || player.Aircraft == null || player.Aircraft == groundCraft || !player.Aircraft.IsInitialized)
            yield return null;
        yield return new WaitForSecondsRealtime(2f);
        camera = CameraManagerScript.Instance;
        views = Read<List<CameraController>>(camera, "_cameraControllers");
        Require(views.FindAll(v => v.Name == AceCamera.ViewModeName).Count == 1, "Duplicate after respawn");
        camera.SwitchToViewMode(AceCamera.ViewModeName, false, false);
        yield return new WaitForSecondsRealtime(1f);
        Logger.LogInfo("Air spawn alt=" + Read<float>(hud, "alt") + " tas=" + Read<float>(hud, "tas") +
            " view=" + camera.Controller.Name + " clipRects=" + Read<ICollection>(hud,"panelRects").Count +
            " airports=" + Read<ICollection>(hud, "airports").Count + " paused=" + PauseManager.Paused);
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, "air.png"));
        yield return new WaitForSecondsRealtime(1f);
        // Compare the same rendered frame, even on craft that quickly lose the initial speed.
        yield return new WaitForEndOfFrame();
        CheckTelemetry(hud, player);
        if (Read<float>(hud, "tas") <= 40)
        {
            Logger.LogInfo("Reapplying test velocity for the high-speed sample");
            player.Aircraft.SetVelocity(velocity);
            yield return new WaitForFixedUpdate();
            yield return new WaitForEndOfFrame();
            CheckTelemetry(hud, player);
        }
        Require(Read<float>(hud, "tas") > 40, "High-speed sample missing");
        var common = Read<AceCameraCommon>(ace, "common");
        int savedProfile = common.ActiveProfile;
        try
        {
            var profiles = Read<List<AceCameraProfile>>(ace, "profiles");
            for (int i = 0; i < profiles.Count; ++i)
            {
                common.ActiveProfile = i;
                camera.Controller.RecenterView();
                yield return new WaitForSecondsRealtime(0.35f);
                Require(camera.Controller.Name == AceCamera.ViewModeName && !float.IsNaN(camera.MainCamera.fieldOfView),
                    "Profile failed " + i);
                Logger.LogInfo("Profile " + profiles[i].Name + " FOV " + camera.MainCamera.fieldOfView);
            }
        }
        finally { common.ActiveProfile = savedProfile; }
        Require(Read<ICollection>(hud, "airports").Count > 0 && Read<bool>(ace,"hasLastOutput"), "Airports or Ace missing");

        // ViewDistance runtime check: 100% baseline -> 200% + clear fog -> restore to baseline.
        var vdCfg = Read<ViewDistanceConfig>(vd, "cfg");
        bool origVdEnabled = vdCfg.Enabled;
        float origVdPct = vdCfg.Percent;
        float origVdFogPct = vdCfg.FogPercent;
        var mSetPct = vd.GetType().GetMethod("SetPercent", Fields);
        var mSetFog = vd.GetType().GetMethod("SetFogPercent", Fields);
        var mOptimal = vd.GetType().GetMethod("ApplyOptimalPreset", Fields);
        var mVanilla = vd.GetType().GetMethod("ApplyVanillaPreset", Fields);
        var fOcclMinPx = typeof(OcclusionManager).GetField("_minPixelSize", Fields);
        var fOcclVis = typeof(OcclusionManager).GetField("_currentActiveIndex", Fields);
        var fProxList = typeof(ProximityLoader).GetField("_proximityLoadedObjects", Fields);
        try
        {
            vdCfg.Enabled = true;
            mSetPct.Invoke(vd, new object[] { 100f, false });
            mSetFog.Invoke(vd, new object[] { -1f, false });
            yield return new WaitForSecondsRealtime(0.5f);

            float baseFar = camera.MainCamera.farClipPlane;
            var em = EnviroManager.instance;
            float baseFogMod = em != null && em.Fog != null ? em.Fog.customFogDensityModifer : 1f;
            float baseCloudSat = em != null && em.VolumetricClouds != null && em.VolumetricClouds.settingsGlobal != null
                ? em.VolumetricClouds.settingsGlobal.atmosphereColorSaturateDistance : 0f;
            var om = OcclusionManager.Instance;
            float baseMinPx = om != null && fOcclMinPx != null ? (float)fOcclMinPx.GetValue(om) : 0f;
            int baseOcclVis = om != null && fOcclVis != null ? (int)fOcclVis.GetValue(om) : -1;
            int baseProxLoaded = CountLoadedProximity(fProxList);
            double baseAllocMb = Profiler.GetTotalAllocatedMemoryLong() / 1048576.0;
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, "air_vd100.png"));
            yield return new WaitForSecondsRealtime(0.4f);

            // Optimal preset check: 150% visibility + 1000% fog (0.1x density)
            mOptimal.Invoke(vd, new object[] { false });
            yield return new WaitForSecondsRealtime(0.9f);
            float optFar = camera.MainCamera.farClipPlane;
            float optFogMod = em != null && em.Fog != null ? em.Fog.customFogDensityModifer : -1f;
            float optCloudSat = em != null && em.VolumetricClouds != null && em.VolumetricClouds.settingsGlobal != null
                ? em.VolumetricClouds.settingsGlobal.atmosphereColorSaturateDistance : 0f;
            float optMinPx = om != null && fOcclMinPx != null ? (float)fOcclMinPx.GetValue(om) : 0f;
            int optProxLoaded = CountLoadedProximity(fProxList);
            Logger.LogInfo(string.Format(
                "ViewDistance Optimal: far={0:0}m fogMod={1:0.###} cloudSat={2:0}m minPx={3:0.#} proxLoaded={4}",
                optFar, optFogMod, optCloudSat, optMinPx, optProxLoaded));
            Require(Mathf.Abs(optFar - Mathf.Min(baseFar * 1.5f, vdCfg.MaxFar)) < 50f, "VD Optimal far clip mismatch");
            if (em != null && em.Fog != null) Require(Mathf.Abs(optFogMod - 0.1f) < 0.01f, "VD Optimal fogMod mismatch");
            if (baseCloudSat > 0f) Require(optCloudSat >= 49000f, "VD Optimal cloudSat mismatch");
            if (om != null && om.isActiveAndEnabled && baseMinPx > 0f)
                Require(Mathf.Abs(optMinPx - Mathf.Max(vdCfg.MinOcclusionPx, baseMinPx / 1.5f)) < 0.1f, "VD Optimal minPx mismatch");

            // Exercise the restart callback while the scene objects survive.
            vd.GetType().GetMethod("OnLevelRestarted", Fields).Invoke(vd, new object[] { null, EventArgs.Empty });
            Require(Mathf.Abs(camera.MainCamera.farClipPlane - baseFar) < 50f, "VD restart did not restore camera");
            yield return new WaitForSecondsRealtime(0.5f);
            Require(Mathf.Abs(camera.MainCamera.farClipPlane - optFar) < 50f, "VD restart applied camera scale twice");
            if (om != null && om.isActiveAndEnabled && baseMinPx > 0f)
                Require(Mathf.Abs((float)fOcclMinPx.GetValue(om) - optMinPx) < 0.1f, "VD restart scaled occlusion twice");
            Logger.LogInfo("ViewDistance restart callback passed");
            vdCfg.Enabled = false;
            yield return new WaitForSecondsRealtime(0.25f);
            Require(Mathf.Abs(camera.MainCamera.farClipPlane - baseFar) < 50f, "VD disable left camera scaled");
            if (em != null && em.Fog != null)
                Require(Mathf.Abs(em.Fog.customFogDensityModifer - baseFogMod) < 0.01f, "VD disable left fog scaled");
            vdCfg.Enabled = true;
            Logger.LogInfo("ViewDistance disable check passed");

            mSetPct.Invoke(vd, new object[] { 200f, false });
            mSetFog.Invoke(vd, new object[] { 0f, false });
            yield return new WaitForSecondsRealtime(1.5f);

            float boostFar = camera.MainCamera.farClipPlane;
            float boostFogMod = em != null && em.Fog != null ? em.Fog.customFogDensityModifer : -1f;
            float boostCloudSat = em != null && em.VolumetricClouds != null && em.VolumetricClouds.settingsGlobal != null
                ? em.VolumetricClouds.settingsGlobal.atmosphereColorSaturateDistance : 0f;
            float boostMinPx = om != null && fOcclMinPx != null ? (float)fOcclMinPx.GetValue(om) : 0f;
            int boostOcclVis = om != null && fOcclVis != null ? (int)fOcclVis.GetValue(om) : -1;
            int boostProxLoaded = CountLoadedProximity(fProxList);
            double boostAllocMb = Profiler.GetTotalAllocatedMemoryLong() / 1048576.0;

            Logger.LogInfo(string.Format(
                "ViewDistance 100%->200%+Clear: far {0:0}->{1:0}m | fogMod {2:0.##}->{3:0.##} | cloudSat {4:0}->{5:0}m | minPx {6:0.#}->{7:0.#} (vis {8}->{9}) | proxLoaded {10}->{11} | alloc {12:0.0}->{13:0.0} MB",
                baseFar, boostFar, baseFogMod, boostFogMod, baseCloudSat, boostCloudSat,
                baseMinPx, boostMinPx, baseOcclVis, boostOcclVis, baseProxLoaded, boostProxLoaded, baseAllocMb, boostAllocMb));

            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, "air_vd200_clear.png"));
            yield return new WaitForSecondsRealtime(0.5f);

            Require(Mathf.Abs(boostFar - Mathf.Min(baseFar * 2f, vdCfg.MaxFar)) < 50f, "VD camera far clip not scaled");
            if (em != null && em.Fog != null) Require(boostFogMod <= 0.001f, "VD Enviro fog not cleared");
            if (baseCloudSat > 0f) Require(boostCloudSat > baseCloudSat * 1.5f, "VD cloud sat distance not raised");
            if (om != null && om.isActiveAndEnabled && baseMinPx > 0f)
                Require(Mathf.Abs(boostMinPx - Mathf.Max(vdCfg.MinOcclusionPx, baseMinPx * 0.5f)) < 0.1f, "VD occlusion minPx not scaled");

            mVanilla.Invoke(vd, new object[] { false });
            yield return new WaitForSecondsRealtime(0.6f);

            Require(Mathf.Abs(camera.MainCamera.farClipPlane - baseFar) < 50f, "VD camera far clip not restored");
            if (em != null && em.Fog != null) Require(Mathf.Abs(em.Fog.customFogDensityModifer - baseFogMod) < 0.01f, "VD Enviro fog not restored");
            if (baseCloudSat > 0f) Require(Mathf.Abs(em.VolumetricClouds.settingsGlobal.atmosphereColorSaturateDistance - baseCloudSat) < 10f, "VD cloud sat not restored");
            if (om != null && om.isActiveAndEnabled && baseMinPx > 0f)
                Require(Mathf.Abs((float)fOcclMinPx.GetValue(om) - baseMinPx) < 0.1f, "VD occlusion minPx not restored");
            Logger.LogInfo("ViewDistance runtime apply & restore passed");
        }
        finally
        {
            vdCfg.Enabled = origVdEnabled;
            mSetPct.Invoke(vd, new object[] { origVdPct, false });
            mSetFog.Invoke(vd, new object[] { origVdFogPct, false });
        }

        FlightSceneScript.Instance.ExitLevel();
        while (SceneManager.GetActiveScene().name != "MainMenu") yield return null;
        yield return new WaitForSecondsRealtime(2);
        Logger.LogInfo("PASS: solo flight, views, HUD, ViewDistance, input restoration, exit");
        Application.Quit();
    }

    private IEnumerator CheckPadlock(AceCamera ace, FlightScenePlayer player)
    {
        var system = player.Aircraft.TargetingSystem;
        var original = system.CurrentTarget;
        var profile = (AceCameraProfile)typeof(AceCamera).GetProperty("ActiveProfile", Fields).GetValue(ace);
        var saved = profile.Copy();
        var toggle = typeof(AceCamera).GetField("targetHoldToggledOn", Fields);
        var tracker = Read<PadlockTarget>(ace, "padlockTarget");
        var marker = new GameObject("Padlock test");
        marker.transform.position = player.Aircraft.MainCockpit.transform.position + Vector3.right * 500f;
        var target = new Assets.Scripts.Flight.Combat.GroundTarget("Padlock test", marker.transform, system.TeamId);
        var entry = system.AddTarget(target);
        try
        {
            profile.TargetHoldEnabled = profile.TargetHoldToggle = true;
            profile.TargetAfterDeath = 3f;
            profile.TargetHoldSpeed = 10f;
            system.CurrentTarget = target;
            toggle.SetValue(ace, true);
            yield return new WaitForSecondsRealtime(0.8f);
            Require(Read<AceCameraOutput>(ace, "lastOutput").PadlockActive, "Padlock acquisition");

            target.MarkAsDead();
            system.RemoveTarget(entry);
            entry = null;
            marker.transform.position += Vector3.up * 80f;
            yield return new WaitForSecondsRealtime(0.6f);
            Require(tracker.AfterDeath && Read<bool>(ace, "targetHoldToggledOn"), "Lost destroyed target");
            var before = Read<AceCameraOutput>(ace, "lastOutput");
            Require(before.PadlockActive && (before.CameraRotation * Vector3.forward).x > 0.95f,
                "Camera turned away from wreck");
            Destroy(marker);
            yield return new WaitForSecondsRealtime(0.8f);
            var after = Read<AceCameraOutput>(ace, "lastOutput");
            Require(tracker.AfterDeath && after.PadlockActive &&
                Vector3.Angle(before.CameraRotation * Vector3.forward, after.CameraRotation * Vector3.forward) < 3f,
                "Camera lost direction after transform removal");
            yield return new WaitForSecondsRealtime(2.2f);
            Require(!tracker.AfterDeath, "Padlock delay did not expire");
            if (system.CurrentTarget == null)
                Require(!Read<bool>(ace, "targetHoldToggledOn"), "Toggle stayed latched without a target");
            Logger.LogInfo("Padlock destruction, direction fallback and expiry passed");

            marker = new GameObject("Air padlock test");
            marker.transform.position = player.Aircraft.MainCockpit.transform.position + Vector3.right * 300f;
            var body = marker.AddComponent<Rigidbody>();
            body.isKinematic = true;
            var air = new Assets.Scripts.Flight.Combat.BodyTarget("Air padlock test", body, system.TeamId);
            entry = system.AddTarget(air);
            system.CurrentTarget = air;
            toggle.SetValue(ace, true);
            yield return new WaitForSecondsRealtime(0.8f);
            before = Read<AceCameraOutput>(ace, "lastOutput");
            Require(before.PadlockActive && !tracker.AfterDeath, "Air padlock acquisition");
            marker.SetActive(false);
            system.RemoveTarget(entry);
            entry = null;
            marker.transform.position += Vector3.up * 80f;
            yield return new WaitForSecondsRealtime(0.6f);
            after = Read<AceCameraOutput>(ace, "lastOutput");
            Require(tracker.AfterDeath && after.PadlockActive &&
                Vector3.Angle(before.CameraRotation * Vector3.forward, after.CameraRotation * Vector3.forward) < 3f,
                "Camera followed an ejected air target anchor");
            Logger.LogInfo("Air padlock rejected an 80 m upward jump");
        }
        finally
        {
            toggle.SetValue(ace, false);
            profile.CopySettingsFrom(saved);
            if (entry != null) system.RemoveTarget(entry);
            if (marker != null) Destroy(marker);
            if (original != null && !original.IsDead) system.CurrentTarget = original;
        }
    }

    private static int CountLoadedProximity(FieldInfo fProxList)
    {
        var loader = ProximityLoader.Instance;
        if (loader == null || fProxList == null) return -1;
        var list = fProxList.GetValue(loader) as IList;
        if (list == null) return -1;
        int n = 0;
        for (int i = 0; i < list.Count; i++)
        {
            var it = list[i] as ProximityLoader.ProximityLoaderItem;
            if (it != null && it.State == ProximityLoader.ProximityLoaderItemState.Loaded) n++;
        }
        return n;
    }
    private void CheckTelemetry(FlightHud hud, FlightScenePlayer player)
    {
        float expected = (player.Aircraft.Velocity - player.Aircraft.WindVelocity).magnitude;
        float speed = Read<float>(hud, "tas");
        float altitude = Read<float>(hud, "alt");
        Logger.LogInfo($"HUD/game TAS={speed}/{expected} altitude={altitude}/{player.Aircraft.Altitude}");
        Require(altitude > 500 && Mathf.Abs(altitude - player.Aircraft.Altitude) < 3f &&
            Mathf.Abs(speed - expected) < 3f, "Air spawn telemetry");
    }

    private void Update()
    {
        if (Time.realtimeSinceStartup < deadline) return;
        Logger.LogError("Timeout in " + SceneManager.GetActiveScene().name);
        enabled = false;
        Application.Quit();
    }
}
