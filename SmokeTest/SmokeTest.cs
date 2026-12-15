using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts.Flight;
using Assets.Scripts.Flight.Cameras;
using Assets.Scripts.Input;
using BepInEx;
using UnityEngine;
using UnityEngine.SceneManagement;

[BepInPlugin("sg.sp2.smoke", "SP2Smoke", "0.1.1")]
[BepInDependency("sg.sp2.acecamera")]
[BepInDependency("sg.sp2.flighthud")]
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
        camera.SwitchToViewMode("Orbit View", false, false);
        yield return new WaitForSecondsRealtime(1);
        Require(next.Enabled == wasEnabled && camera.Controller.Name != AceCamera.ViewModeName, "Input not restored");
        var cockpit = views.Find(v => v is CockpitCameraController || v.IsFirstPerson);
        if (cockpit != null)
        {
            camera.SwitchToCamera(cockpit);
            yield return new WaitForSecondsRealtime(1);
            Require(Read<bool>(hud, "cockpitView"), "Cockpit profile");
            Logger.LogInfo("Cockpit profile passed");
        }
        camera.SwitchToCamera(original);
        yield return new WaitForSecondsRealtime(1);
        foreach (var mod in new MonoBehaviour[] { hud, ace })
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
        FlightSceneScript.Instance.ExitLevel();
        while (SceneManager.GetActiveScene().name != "MainMenu") yield return null;
        yield return new WaitForSecondsRealtime(2);
        Logger.LogInfo("PASS: solo flight, views, HUD, input restoration, exit");
        Application.Quit();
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
