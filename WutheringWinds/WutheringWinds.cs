using System;
using Assets.Scripts;
using Assets.Scripts.Craft;
using Assets.Scripts.Environment.Wind;
using Assets.Scripts.Flight;
using Assets.Scripts.Flight.Cameras;
using HarmonyLib;
using SgModUi;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

[DefaultExecutionOrder(-200)]
public partial class WutheringWinds : MonoBehaviour
{
    public const string Version = "0.5.0";
    static WutheringWinds instance;
    WutheringWindsConfig cfg = WutheringWindsConfig.CreateDefault();
    readonly StormCellField cellField = new StormCellField();
    readonly StormCellField distant = new StormCellField();
    readonly StockWeather stock = new StockWeather();
    readonly WeatherHud hud = new WeatherHud();
    Harmony harmony;
    FlightSceneScript scene;
    AircraftScript aircraft;
    bool weatherActive, ready;
    int sessionSeed;
    float simTime, surfaceMsl;
    Vector3 surfaceStockWind;
    AtmosphereSample lastSample;
    string status = "Waiting for local player";
    public bool Active => weatherActive;
    public int PointQueries { get; private set; }
    public int WingSamples { get; private set; }

    void Awake()
    {
        instance = this;
        InitMenu();
        hud.Bind();
        // Only synchronous queries have completed native buffers at return.
        harmony = new Harmony("sg.sp2.wutheringwinds");
        try
        {
            Patch(new[] { typeof(Vector3) }, nameof(PointWind));
            Patch(new[] { typeof(NativeArray<float3>), typeof(NativeArray<float3>), typeof(float4x4?) }, nameof(BatchWind));
            ready = true;
        }
        catch (Exception e)
        {
            harmony.UnpatchSelf();
            status = "Wind API unavailable";
            Debug.LogError("[WutheringWinds] " + e);
        }
        if (!ready) return;
        try
        {
            var update = AccessTools.DeclaredMethod(typeof(ParticleHandler), "Update", Type.EmptyTypes);
            if (update == null) throw new MissingMethodException("ParticleHandler.Update");
            harmony.Patch(update, prefix: new HarmonyMethod(typeof(WutheringWinds), nameof(AllowStockRain)));
        }
        catch (Exception e)
        {
            Debug.LogWarning("[WutheringWinds] Stock rain suppression unavailable: " + e);
        }
    }

    // ParticleHandler submits SP2 rain every Update. Leave its weather events,
    // fade state and resources intact so the game can resume on the next frame.
    int stockRainSkippedFrame = -100;
    static bool AllowStockRain()
    {
        var w = instance;
        if (!w || !w.weatherActive || !w.cfg.Enabled || !w.cfg.ControlWeather || !w.cfg.SuppressStockRain ||
            !w.rainRenderer || w.scene != FlightSceneScript.Instance) return true;
        w.stockRainSkippedFrame = Time.frameCount;
        return false;
    }

    void Patch(Type[] signature, string postfix)
    {
        var method = AccessTools.Method(typeof(WindQueryManager), "QueryWindVelocity", signature);
        if (method == null) throw new MissingMethodException(postfix);
        harmony.Patch(method, postfix: new HarmonyMethod(typeof(WutheringWinds), postfix));
    }

    static void PointWind(WindQueryManager __instance, Vector3 __0, ref Vector3 __result)
    {
        var w = instance;
        if (w == null || !w.Accepts(__instance)) return;
        __result = w.WindAt(__0 + WeatherOffset, __result);
        w.PointQueries++;
    }

    static void BatchWind(WindQueryManager __instance, NativeArray<float3> __0,
        NativeArray<float3> __1, float4x4? __2)
    {
        var w = instance;
        if (w == null || !w.Accepts(__instance)) return;
        int n = Math.Min(__0.Length, __1.Length);
        Vector3 offset = WeatherOffset;
        var matrix = __2 ?? float4x4.identity;
        for (int i = 0; i < n; i++)
        {
            Vector3 p = math.transform(matrix, __0[i]);
            __1[i] = w.WindAt(p + offset, __1[i]);
        }
        w.WingSamples += n;
    }

    bool Accepts(WindQueryManager manager) => weatherActive && cfg.Enabled && scene != null &&
        scene.WindQueryManager == manager;

    static Vector3 WeatherOffset => GameWorld.Instance.FloatingOriginOffset - Vector3.up * GameWorld.Instance.SeaLevel.GetValueOrDefault();

    StormCellField FieldAt(Vector3 p)
    {
        var delta = p - cellField.Origin;
        if (delta.x * delta.x + delta.z * delta.z < 900f * 900f) return cellField;
        distant.Sync(p, simTime, sessionSeed, cfg);
        return distant;
    }

    Vector3 WindAt(Vector3 pos, Vector3 original)
    {
        // One AGL reading for the whole airframe avoids raycasts per wing
        // sample. Fade this local runway elevation out for distant queries.
        Vector3 d = pos - cellField.Origin;
        float local = Mathf.InverseLerp(300f * 300f, 100f * 100f, d.x * d.x + d.z * d.z);
        var wind = StormFieldSolver.Evaluate(pos, Vector3.zero, simTime, cfg, FieldAt(pos), true,
            surfaceMsl * Mathf.SmoothStep(0f, 1f, local)).TotalWind;
        return cfg.ControlWeather ? wind : original + wind;
    }

    void OnEnable() => SubscribeCamera(true);

    void OnDisable()
    {
        SubscribeCamera(false);
        EndNetwork();
        StopFlight();
        blocker.Destroy();
        GameKeyboard.Release();
        if (saveAt >= 0) SaveConfig();
    }

    void OnDestroy()
    {
        harmony?.UnpatchSelf();
        if (instance == this) instance = null;
        DisposeEffects();
    }

    void StopFlight()
    {
        if (!weatherActive) return;
        weatherActive = false;
        ClearAiStrikes();
        // The host's environment also serves guests during a local respawn.
        if (!Hosting) stock.Restore();
        SetAircraft(null);
        StopEffects();
        scene = null;
        lastSample = default;
    }

    // Changing seats or walking away changes the recipient of flight effects,
    // not the storm, its audio sources or the saved environment.
    void SetAircraft(AircraftScript next)
    {
        if (ReferenceEquals(aircraft, next)) return;
        volume?.Glass.Clear();
        ResetAircraftStrike();
        hud.Clear();
        speedHistoryCount = 0;
        nextSpeedReport = 0;
        aircraft = next;
    }

    static float WalkingSurface(Vector3 framePosition, float altitude)
    {
        // Match SP2's AltitudeAgl mask. Cast from above the avatar's feet.
        const int groundMask = 9441296;
        return Physics.Raycast(framePosition + Vector3.up, Vector3.down, out var hit,
            401f, groundMask, QueryTriggerInteraction.Ignore)
            ? Mathf.Max(0f, altitude + 1f - hit.distance) : 0f;
    }

    bool RefreshFlight()
    {
        if (!ready) return false;
        status = "Waiting for local player";
        var flight = FlightSceneScript.Instance;
        var player = flight != null ? flight.LocalPlayer : null;
        var ac = player?.Aircraft;
        if (!cfg.Enabled || player == null || player.IsUnloaded ||
            (ac != null ? !ac.IsInitialized || ac.MainCockpit == null || ac.RemoteAircraft
                        : player.IsLoadingCraft || !player.AvatarActive) ||
            flight.FlightSceneNetwork == null || !flight.FlightSceneNetwork.IsClientStarted ||
            flight.WindQueryManager == null || flight.WindManager == null)
        {
            StopFlight();
            return false;
        }
        var net = Assets.Scripts.Game.Instance.NetworkGameManager;
        var role = Role(flight.FlightSceneNetwork, net);
        if (role == WeatherRole.Solo ? Multiplayer : !Multiplayer || flightLink != flight.FlightSceneNetwork ||
            (role == WeatherRole.Host) != Hosting || !Synchronized)
        {
            status = "Waiting for multiplayer weather";
            StopFlight();
            return false;
        }
        if (!weatherActive || scene != flight)
        {
            StopFlight();
            scene = flight;
            sessionSeed = net.RandomSeed;
            ambient = 4;
            boltFlash = skyFlash = screenFlash = 0;
            weatherActive = true;
            StartEffects();
        }
        SetAircraft(ac);
        status = aircraft == null ? "On foot" : Multiplayer ? "Shared weather" : "Fly Solo";
        simTime = flight.FlightSceneNetwork.PhysicsTime;
        surfaceStockWind = scene.WindManager.WindVelocity;
        Vector3 frame = aircraft != null ? aircraft.Position : player.FramePosition;
        Vector3 position = frame + WeatherOffset;
        cellField.Sync(position, simTime, sessionSeed, cfg);
        surfaceMsl = aircraft != null ? Mathf.Max(0f, aircraft.Altitude - aircraft.AltitudeAgl)
                                      : WalkingSurface(frame, position.y);
        lastSample = StormFieldSolver.Evaluate(position, player.Velocity, simTime, cfg, cellField, false, surfaceMsl);
        return true;
    }

    void FixedUpdate()
    {
        bool local = RefreshFlight();
        if (Hosting && flightLink && flightLink.IsServerStarted && flightLink.IsClientStarted)
            StepNetworkStorm(Time.fixedDeltaTime);
        if (!local) return;
        if (aircraft != null) CheckSpeedChange();
        StepStrike(Time.fixedDeltaTime);
        if (!Multiplayer || Hosting) StepAiStrikes(Time.fixedDeltaTime);
        if (aircraft == null) return;
        ApplyMotion(aircraft, lastSample.LocalAngularBuffet, Vector3.zero, ForceMode.Acceleration);
    }

    // As in SP1, atmospheric buffet is angular acceleration. Let the joint
    // solver distribute the torque. A detached store or a change of origin
    // must never turn a lever arm into a direct linear velocity change.
    static void ApplyMotion(AircraftScript target, Vector3 localRotation, Vector3 strikeDeltaV, ForceMode mode)
    {
        if (target.CriticallyDamaged || (localRotation == Vector3.zero && strikeDeltaV == Vector3.zero)) return;
        Vector3 rotation = target.MainCockpit.transform.rotation * localRotation;
        foreach (var body in target.Bodies)
        {
            if (body == null || body.IsDebris || !body.ConnectedToMainCockpit) continue;
            var rb = body.RigidBody?.PhysxRigidBody;
            if (rb == null || rb.isKinematic) continue;
            rb.AddTorque(rotation, mode);
            if (strikeDeltaV != Vector3.zero) rb.AddForce(strikeDeltaV, ForceMode.VelocityChange);
        }
    }

    // Compare physics values, never the intentionally corrupted EMP display.
    // Keep only a short in-memory history. Emit at most one event per 5 s.
    struct SpeedFrame
    {
        public Vector3 velocity, wind;
        public float time;
        public float Speed => velocity.magnitude;
        public float Tas => (velocity - wind).magnitude;
    }

    readonly SpeedFrame[] speedHistory = new SpeedFrame[20];
    int speedHistoryCount;
    float nextSpeedReport;

    void CheckSpeedChange()
    {
        var now = new SpeedFrame { velocity = aircraft.Velocity, wind = aircraft.WindVelocity, time = simTime };
        int index = speedHistoryCount % speedHistory.Length;
        var before = speedHistory[index];
        speedHistory[index] = now;
        if (++speedHistoryCount <= speedHistory.Length || simTime < nextSpeedReport) return;

        bool surge = now.Speed - before.Speed > 25f || now.Tas - before.Tas > 35f;
        bool fast = (now.Speed >= 320f && before.Speed < 320f) || (now.Tas >= 320f && before.Tas < 320f);
        if (!surge && !fast) return;
        float agl = aircraft.AltitudeAgl;
        if (!surge && agl > 500f) return;
        nextSpeedReport = simTime + 5f;
        Debug.Log($"[WutheringWinds] Speed trace (m/s) preset={cfg.Preset} seed={sessionSeed} " +
            $"time={simTime:F2} interval={simTime-before.time:F2} AGL={agl:F1} " +
            $"speed={before.Speed:F1}->{now.Speed:F1} TAS={before.Tas:F1}->{now.Tas:F1} " +
            $"velocity={before.velocity}->{now.velocity} wind={before.wind}->{now.wind} " +
            $"buffet={lastSample.LocalAngularBuffet} strikeAge={strikeAge:F2} throttle={aircraft.Controls?.Throttle} " +
            $"damage={aircraft.Damage:F1} spin={aircraft.AngularVelocity}");
    }

    void Update()
    {
        UpdateNetwork();
        UpdateMenu();
        if (!RefreshFlight())
        {
            if (Hosting && cfg.Enabled && Synchronized && flightLink && FlightSceneScript.Instance)
                stock.Apply(FlightSceneScript.Instance, cfg, flightLink.PhysicsTime);
            else stock.Restore();
            return;
        }
        stock.Apply(scene, cfg, simTime);
        if (aircraft != null)
        {
            UpdateStrike();
            hud.Update(aircraft, cellField, cfg, lastSample, flashSeed, skyFlash, alertPhase, strikeSeed, strikeAge);
        }
        UpdateEffects();
    }

    void LateUpdate()
    {
        bool visible = !GameUi.HideModUi;
        blocker.Set(0, visible && cfg.ShowButton, buttonRect, drawnScale);
        blocker.Set(1, visible && win.Open, menuOpenRect, drawnScale);
        if (weatherActive && aircraft != null && !aircraft.RemoteAircraft)
        {
            InterruptLock();
            FlickerWidgets();
        }
    }

    public static bool TrySampleSeaWeather(Vector3 absWorldPos, out Vector2 windXZ, out float intensity,
        out float rainRate, out float lightningFlash, out float cloudDarkness, out float simTime)
    {
        var w = instance;
        if (w == null || !w.weatherActive || !w.cfg.Enabled)
        {
            windXZ = Vector2.zero;
            intensity = rainRate = lightningFlash = cloudDarkness = simTime = 0f;
            return false;
        }
        absWorldPos.y -= GameWorld.Instance.SeaLevel.GetValueOrDefault();
        simTime = w.simTime;
        lightningFlash = w.skyFlash;
        StormFieldSolver.SampleSurface(absWorldPos, w.surfaceStockWind, simTime, w.cfg, w.FieldAt(absWorldPos),
            out windXZ, out intensity, out rainRate, out cloudDarkness);
        return true;
    }
}
