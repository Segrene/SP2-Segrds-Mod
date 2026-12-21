// ViewDistance.cs - Visibility, atmospheric fog, occlusion pop-in, and proximity tuner for SimplePlanes 2.
// 100% = game default. Restores every modified value cleanly when disabled, set to 100%, or unloaded.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using Assets.Scripts;
using Assets.Scripts.Environment;
using Assets.Scripts.Flight;
using Assets.Scripts.Flight.Cameras;
using Assets.Scripts.Flight.Proximity;
using Assets.Scripts.Flight.Proximity.Occlusion;
using Assets.Scripts.Flight.UI;
using Enviro;
using SgModUi;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using WaveHarmonic.Crest;
using WaveHarmonic.Crest.Internal;

public class ViewDistance : MonoBehaviour
{
    public const string Version = "0.1.2";

    private const BindingFlags AnyInst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

    // Cached reflection fields for SP2 internal proximity and occlusion managers.
    private static readonly FieldInfo fProxList = typeof(ProximityLoader).GetField("_proximityLoadedObjects", AnyInst);
    private static readonly FieldInfo fSyncSq = typeof(ProximityLoadedObject).GetField("_synchronousLoadDistanceSquared", AnyInst);
    private static readonly FieldInfo fAsyncSq = typeof(ProximityLoadedObject).GetField("_asynchronousLoadDistanceSquared", AnyInst);
    private static readonly FieldInfo fUnloadSq = typeof(ProximityLoadedObject).GetField("_unloadDistanceSquared", AnyInst);

    private static readonly FieldInfo fOcclMinPx = typeof(OcclusionManager).GetField("_minPixelSize", AnyInst);
    private static readonly FieldInfo fOcclLastFov = typeof(OcclusionManager).GetField("_lastCameraFov", AnyInst);
    private static readonly FieldInfo fOcclFeatures = typeof(OcclusionManager).GetField("_features", AnyInst);
    private static readonly FieldInfo fOcclCandidates = typeof(OcclusionManager).GetField("_currentOcclusionCandidates", AnyInst);
    private static readonly FieldInfo fOcclActiveIdx = typeof(OcclusionManager).GetField("_currentActiveIndex", AnyInst);

    private sealed class CamRec
    {
        public readonly VdTrack Far = new VdTrack();
        public bool World;
    }

    private sealed class ProxRec
    {
        public readonly VdTrack Sync = new VdTrack();
        public readonly VdTrack Async = new VdTrack();
        public readonly VdTrack Unload = new VdTrack();
    }

    // ---- Settings & persistence ----
    private readonly ViewDistanceConfig cfg = new ViewDistanceConfig();
    private string dir;
    private string cfgPath;
    private CfgWatcher watcher;
    private float saveAt = -1f;

    // ---- Baseline tracking ----
    private readonly Dictionary<Camera, CamRec> cams = new Dictionary<Camera, CamRec>();
    private readonly Dictionary<ProximityLoadedObject, ProxRec> prox = new Dictionary<ProximityLoadedObject, ProxRec>();
    private readonly List<Camera> deadCams = new List<Camera>();
    private readonly List<ProximityLoadedObject> deadProx = new List<ProximityLoadedObject>();
    private Camera[] camBuf = new Camera[8];

    private EnviroFogModule trackedFogMod;
    private readonly VdTrack fogModTrack = new VdTrack();

    private EnviroCloudGlobalSettings trackedCloudGlobal;
    private readonly VdTrack cloudSatTrack = new VdTrack();

    private readonly VdTrack unityFogStart = new VdTrack();
    private readonly VdTrack unityFogEnd = new VdTrack();
    private readonly VdTrack unityFogDensity = new VdTrack();

    private OcclusionManager trackedOccl;
    private readonly VdTrack occlMinPxTrack = new VdTrack();

    private WaterRenderer trackedWater;
    private readonly VdTrack waterMultTrack = new VdTrack();

    private readonly VdTrack lodBiasTrack = new VdTrack();

    // ---- Runtime state ----
    private static ViewDistance instance;
    private bool levelEventsSubbed;
    private bool wasInActiveFlight;
    private int globalsFrame = -1;
    private float nextProxPass;
    private float nextCleanup;
    private string percentText = "100";

    // ---- UI (SgModUi) ----
    private readonly ModWindow win = new ModWindow(0x56445354, "View Distance " + Version) { Width = 350f };
    private readonly ScreenButton btn = new ScreenButton(0);
    private readonly Toast toast = new Toast("ViewDistance", 0);
    private readonly PointerBlocker blocker = new PointerBlocker("ViewDistance", 2);
    private Rect drawnWin;
    private Rect drawnBtn;
    private float drawnScale = 1f;
    private int menuFoldSig = -1;
    private bool shrinkMenu;

    private static bool foldFog = true;
    private static bool foldParts = false;
    private static bool foldAdvanced = false;
    private static readonly float[] DistancePresets = { 50f, 100f, 150f, 200f, 300f, 500f };
    private static readonly string[] QuickPresetLabels = { "Vanilla", "Optimal (150%, Fog 1000%)" };
    private static readonly float[] FogQuickChoices = { -1f, 0f, 200f, 500f, 1000f };
    private static readonly string[] FogQuickLabels = { "Same", "Off", "200%", "500%", "1000%" };
    private const string PercentField = "VdSp2Percent";

    private string cachedBtnLabel;
    private bool cachedBtnOn;
    private bool cachedBtnDoFog;
    private float cachedBtnPct = float.NaN;
    private float cachedBtnFogPct = float.NaN;

    // ------------------------------------------------------------------ Lifecycle

    private void Awake()
    {
        if (instance != null && instance != this) { Destroy(this); return; }
        instance = this;
        if (transform.parent == null) DontDestroyOnLoad(gameObject);
    }

    private void Start()
    {
        dir = Path.Combine(Application.persistentDataPath, "ViewDistance");
        cfgPath = Path.Combine(dir, "viewdistance.cfg");
        bool fresh = false;
        try
        {
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            fresh = !File.Exists(cfgPath);
        }
        catch (Exception e) { Show("folder error: " + e.Message); }

        watcher = new CfgWatcher(cfgPath);
        if (!fresh) LoadConfig();
        if (fresh || Cfg.ReadVersion(cfgPath, "ViewDistance") != Version) SaveConfig();

        btn.Pos = cfg.ButtonPos;
        percentText = ViewDistanceMath.FormatPct(cfg.Percent);
        SubscribeEvents();
    }

    private void OnEnable()
    {
        RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
        SubscribeEvents();
    }

    private void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
        UnsubscribeEvents();
        RestoreAll(true);
        blocker.Destroy();
        GameKeyboard.Release();
    }

    private void OnDestroy()
    {
        if (instance != this) return;
        if (saveAt >= 0f) { saveAt = -1f; SaveConfig(); }
        RestoreAll(true);
        blocker.Destroy();
        GameKeyboard.Release();
        instance = null;
    }

    private void SubscribeEvents()
    {
        if (levelEventsSubbed) return;
        try
        {
            var gs = GameState.Instance;
            if (gs != null)
            {
                gs.LevelExited += OnLevelExited;
                gs.LevelRestarted += OnLevelRestarted;
                levelEventsSubbed = true;
            }
        }
        catch (Exception) { }
    }

    private void UnsubscribeEvents()
    {
        if (!levelEventsSubbed) return;
        try
        {
            var gs = GameState.Instance;
            if (gs != null)
            {
                gs.LevelExited -= OnLevelExited;
                gs.LevelRestarted -= OnLevelRestarted;
            }
        }
        catch (Exception) { }
        levelEventsSubbed = false;
    }

    private void OnLevelExited(object sender, EventArgs e)
    {
        RestoreAll(false);
        ResetSceneTracks();
        win.Close();
    }

    private void OnLevelRestarted(object sender, EventArgs e)
    {
        // Restart can reuse cameras and scenery with the previous multipliers still applied.
        RestoreAll(false);
        ResetSceneTracks();
        nextProxPass = 0f;
    }

    private void ResetSceneTracks()
    {
        cams.Clear();
        prox.Clear();
        trackedFogMod = null;
        fogModTrack.Reset();
        trackedCloudGlobal = null;
        cloudSatTrack.Reset();
        unityFogStart.Reset();
        unityFogEnd.Reset();
        unityFogDensity.Reset();
        trackedOccl = null;
        occlMinPxTrack.Reset();
        trackedWater = null;
        waterMultTrack.Reset();
    }

    // ------------------------------------------------------------------ Scene guards

    private static bool InFlightDesigner
    {
        get
        {
            var fs = FlightSceneScript.Instance;
            return fs != null && fs.Designer != null && fs.Designer.Active;
        }
    }

    private static bool InActiveFlight
    {
        get { return GameUi.InLevel && !InFlightDesigner; }
    }

    private float Factor
    {
        get { return ViewDistanceMath.EffectiveFactor(cfg.Enabled, cfg.Percent); }
    }

    // ------------------------------------------------------------------ Application

    private void OnBeginCameraRendering(ScriptableRenderContext ctx, Camera cam)
    {
        if (!InActiveFlight) return;
        ApplyCamera(cam);
        ApplyEnviroAndGlobals();
    }

    private void LateUpdate()
    {
        bool activeFlight = InActiveFlight;
        if (activeFlight)
        {
            if (!wasInActiveFlight)
            {
                wasInActiveFlight = true;
                ApplyNow();
            }
            else
            {
                ApplyCameras();
                ApplyEnviroAndGlobals();
                ApplyOcclusion();
                ApplyWater();
            }
        }
        else if (wasInActiveFlight)
        {
            wasInActiveFlight = false;
            RestoreCameras();
            RestoreAssetTracks();
            RestoreLodBias();
        }

        blocker.Set(0, !GameUi.HideModUi && drawnWin.width > 0f, drawnWin, drawnScale);
        blocker.Set(1, !GameUi.HideModUi && drawnBtn.width > 0f, drawnBtn, drawnScale);
    }

    private void RestoreAll(bool allowProximityUpdate)
    {
        bool prevEnabled = cfg.Enabled;
        cfg.Enabled = false;
        try
        {
            RestoreCameras();
            RestoreAssetTracks();
            RestoreUnityFog();
            RestoreOcclusion();
            RestoreWater();
            RestoreLodBias();

            if (allowProximityUpdate && InActiveFlight)
                ApplyProximity();
            else
                RestoreProximityRanges();
        }
        catch (Exception) { }
        finally
        {
            cfg.Enabled = prevEnabled;
        }
    }

    // During a scene transition, restore surviving placeholders without loading scenery.
    private void RestoreProximityRanges()
    {
        foreach (var pair in prox)
        {
            var item = pair.Key;
            if (item == null) continue;
            var values = pair.Value;
            RestoreRange(item, fSyncSq, values.Sync);
            RestoreRange(item, fAsyncSq, values.Async);
            RestoreRange(item, fUnloadSq, values.Unload);
        }
    }

    private static void RestoreRange(ProximityLoadedObject item, FieldInfo field, VdTrack range)
    {
        if (range.Has && !ViewDistanceMath.Same(range.SetValue, range.BaseValue) &&
            ViewDistanceMath.Same((float)field.GetValue(item), range.SetValue))
            field.SetValue(item, range.BaseValue);
    }

    private void RestoreAssetTracks()
    {
        try
        {
            if (trackedFogMod != null && fogModTrack.Has)
            {
                if (!ViewDistanceMath.Same(trackedFogMod.customFogDensityModifer, fogModTrack.BaseValue))
                    trackedFogMod.customFogDensityModifer = fogModTrack.BaseValue;
                fogModTrack.SetValue = trackedFogMod.customFogDensityModifer;
            }
        }
        catch (Exception) { }

        try
        {
            if (trackedCloudGlobal != null && cloudSatTrack.Has)
            {
                if (!ViewDistanceMath.Same(trackedCloudGlobal.atmosphereColorSaturateDistance, cloudSatTrack.BaseValue))
                    trackedCloudGlobal.atmosphereColorSaturateDistance = cloudSatTrack.BaseValue;
                cloudSatTrack.SetValue = trackedCloudGlobal.atmosphereColorSaturateDistance;
            }
        }
        catch (Exception) { }
    }

    private void RestoreUnityFog()
    {
        try
        {
            if (unityFogStart.Has && !ViewDistanceMath.Same(RenderSettings.fogStartDistance, unityFogStart.BaseValue))
                RenderSettings.fogStartDistance = unityFogStart.BaseValue;
            if (unityFogEnd.Has && !ViewDistanceMath.Same(RenderSettings.fogEndDistance, unityFogEnd.BaseValue))
                RenderSettings.fogEndDistance = unityFogEnd.BaseValue;
            if (unityFogDensity.Has && !ViewDistanceMath.Same(RenderSettings.fogDensity, unityFogDensity.BaseValue))
                RenderSettings.fogDensity = unityFogDensity.BaseValue;
            unityFogStart.Reset();
            unityFogEnd.Reset();
            unityFogDensity.Reset();
        }
        catch (Exception) { }
    }

    private void RestoreOcclusion()
    {
        try
        {
            if (trackedOccl != null && occlMinPxTrack.Has && fOcclMinPx != null)
            {
                float cur = (float)fOcclMinPx.GetValue(trackedOccl);
                if (!ViewDistanceMath.Same(cur, occlMinPxTrack.BaseValue))
                {
                    fOcclMinPx.SetValue(trackedOccl, occlMinPxTrack.BaseValue);
                    if (fOcclLastFov != null) fOcclLastFov.SetValue(trackedOccl, -1f);
                }
                occlMinPxTrack.SetValue = occlMinPxTrack.BaseValue;
            }
        }
        catch (Exception) { }
    }

    private void RestoreWater()
    {
        try
        {
            if (trackedWater != null && waterMultTrack.Has)
            {
                if (!ViewDistanceMath.Same(trackedWater.ExtentsSizeMultiplier, waterMultTrack.BaseValue))
                    trackedWater.ExtentsSizeMultiplier = waterMultTrack.BaseValue;
                waterMultTrack.SetValue = trackedWater.ExtentsSizeMultiplier;
            }
        }
        catch (Exception) { }
    }

    private void RestoreLodBias()
    {
        try
        {
            if (lodBiasTrack.Has)
            {
                if (!ViewDistanceMath.Same(QualitySettings.lodBias, lodBiasTrack.BaseValue))
                    QualitySettings.lodBias = lodBiasTrack.BaseValue;
                lodBiasTrack.SetValue = QualitySettings.lodBias;
            }
        }
        catch (Exception) { }
    }

    private void RestoreCameras()
    {
        // Disabled cameras can be reused on the next view change. Respect a
        // replacement distance supplied by the game while a camera was idle.
        foreach (var pair in cams)
        {
            Camera cam = pair.Key;
            VdTrack far = pair.Value.Far;
            if (!cam || !far.Has) continue;
            far.Rebase(cam.farClipPlane);
            if (!ViewDistanceMath.Same(far.SetValue, far.BaseValue))
                cam.farClipPlane = far.BaseValue;
            far.SetValue = cam.farClipPlane;
        }
    }

    private void ApplyCamera(Camera cam)
    {
        if (cam == null || cam.orthographic || cam.cameraType != CameraType.Game || cam.targetTexture != null)
            return;

        CamRec rec;
        if (!cams.TryGetValue(cam, out rec))
        {
            rec = new CamRec();
            cams[cam] = rec;
        }

        float cur = cam.farClipPlane;
        rec.Far.Rebase(cur);
        rec.World = rec.Far.BaseValue >= cfg.MinCamFar;
        if (!rec.World)
        {
            if (!ViewDistanceMath.Same(cur, rec.Far.BaseValue)) cam.farClipPlane = rec.Far.BaseValue;
            rec.Far.SetValue = cam.farClipPlane;
            return;
        }

        float want = ViewDistanceMath.ComputeCameraFarClip(
            rec.Far.BaseValue, cam.nearClipPlane, Factor, cfg.Enabled, cfg.DoCamera, cfg.MaxFar, cfg.MinFarFloor);
        if (want <= cam.nearClipPlane) want = cur;
        if (!ViewDistanceMath.Same(cur, want)) cam.farClipPlane = want;
        rec.Far.SetValue = cam.farClipPlane;
    }

    private void ApplyEnviroAndGlobals()
    {
        if (globalsFrame == Time.frameCount) return;
        globalsFrame = Time.frameCount;

        ApplyEnviroFogAndClouds();
        ApplyLodBias();
    }

    private void ApplyEnviroFogAndClouds()
    {
        try
        {
            var em = EnviroManager.instance;
            if (em == null) return;

            var fogMod = em.Fog;
            if (fogMod != null && fogMod.Settings != null)
            {
                if (!ReferenceEquals(trackedFogMod, fogMod))
                {
                    trackedFogMod = fogMod;
                    fogModTrack.Reset();
                }

                bool activeEnviroFog = fogMod.active && fogMod.Settings.fog;
                if (activeEnviroFog || fogModTrack.Has)
                {
                    float cur = fogMod.customFogDensityModifer;
                    fogModTrack.Rebase(cur);
                    float mult = ViewDistanceMath.EffectiveFogDensityMultiplier(cfg.Enabled, cfg.DoFog, cfg.Percent, cfg.FogPercent);
                    float want = fogModTrack.BaseValue * mult;
                    if (!ViewDistanceMath.Same(cur, want)) fogMod.customFogDensityModifer = want;
                    fogModTrack.SetValue = fogMod.customFogDensityModifer;
                }

                // Fallback for low-quality presets that route fog through Unity's built-in RenderSettings.
                if (fogMod.Settings.unityFog)
                {
                    float mult = ViewDistanceMath.EffectiveFogDensityMultiplier(cfg.Enabled, cfg.DoFog, cfg.Percent, cfg.FogPercent);
                    float distScale = mult <= 0f ? 100f : 1f / mult;

                    float s = unityFogStart.WantScaled(RenderSettings.fogStartDistance, distScale, 0f);
                    float e = unityFogEnd.WantScaled(RenderSettings.fogEndDistance, distScale, 0f);
                    unityFogDensity.Rebase(RenderSettings.fogDensity);
                    float d = unityFogDensity.BaseValue * mult;

                    if (!ViewDistanceMath.Same(RenderSettings.fogStartDistance, s)) RenderSettings.fogStartDistance = s;
                    if (!ViewDistanceMath.Same(RenderSettings.fogEndDistance, e)) RenderSettings.fogEndDistance = e;
                    if (!ViewDistanceMath.Same(RenderSettings.fogDensity, d)) RenderSettings.fogDensity = d;
                    unityFogStart.SetValue = RenderSettings.fogStartDistance;
                    unityFogEnd.SetValue = RenderSettings.fogEndDistance;
                    unityFogDensity.SetValue = RenderSettings.fogDensity;
                }
                else if (unityFogStart.Has || unityFogEnd.Has || unityFogDensity.Has)
                {
                    RestoreUnityFog();
                }
            }

            var clouds = em.VolumetricClouds;
            if (clouds != null && clouds.settingsGlobal != null)
            {
                var cg = clouds.settingsGlobal;
                if (!ReferenceEquals(trackedCloudGlobal, cg))
                {
                    trackedCloudGlobal = cg;
                    cloudSatTrack.Reset();
                }

                if (clouds.active || cloudSatTrack.Has)
                {
                    float cur = cg.atmosphereColorSaturateDistance;
                    cloudSatTrack.Rebase(cur);
                    float want = ViewDistanceMath.EffectiveCloudSaturateDistance(
                        cloudSatTrack.BaseValue, cg.maxRenderDistance,
                        cfg.Enabled, cfg.DoFog, cfg.DoCloudHaze, cfg.Percent, cfg.FogPercent);
                    if (!ViewDistanceMath.Same(cur, want)) cg.atmosphereColorSaturateDistance = want;
                    cloudSatTrack.SetValue = cg.atmosphereColorSaturateDistance;
                }
            }
        }
        catch (Exception) { }
    }

    private void ApplyLodBias()
    {
        if (!cfg.DoLod && !lodBiasTrack.Has) return;
        float k = (cfg.Enabled && cfg.DoLod) ? Factor : 1f;
        float cur = QualitySettings.lodBias;
        float want = lodBiasTrack.WantScaled(cur, k, 0f);
        if (k != 1f) want = Mathf.Clamp(want, 0.25f, 10f);
        if (!ViewDistanceMath.Same(cur, want)) QualitySettings.lodBias = want;
        lodBiasTrack.SetValue = QualitySettings.lodBias;
    }

    private void ApplyOcclusion()
    {
        if (fOcclMinPx == null) return;
        try
        {
            var om = OcclusionManager.Instance;
            if (om == null || !om.isActiveAndEnabled) return;

            if (trackedOccl != om)
            {
                trackedOccl = om;
                occlMinPxTrack.Reset();
            }

            if (!cfg.DoOcclusion && !occlMinPxTrack.Has) return;

            float cur = (float)fOcclMinPx.GetValue(om);
            occlMinPxTrack.Rebase(cur);
            float want = ViewDistanceMath.EffectiveOcclusionMinPixelSize(
                occlMinPxTrack.BaseValue, Factor, cfg.Enabled, cfg.DoOcclusion, cfg.MinOcclusionPx);
            if (!ViewDistanceMath.Same(cur, want))
            {
                fOcclMinPx.SetValue(om, want);
                // Force a single FullCullingUpdate on the next OcclusionManager.Update().
                if (fOcclLastFov != null) fOcclLastFov.SetValue(om, -1f);
            }
            occlMinPxTrack.SetValue = (float)fOcclMinPx.GetValue(om);
        }
        catch (Exception) { }
    }

    private void ApplyProximity()
    {
        if (!InActiveFlight) return;
        if (fProxList == null || fSyncSq == null || fAsyncSq == null || fUnloadSq == null) return;
        if (!cfg.DoProximity && prox.Count == 0) return;

        var loader = ProximityLoader.Instance;
        if (loader == null) return;

        var list = fProxList.GetValue(loader) as IList;
        if (list == null || list.Count == 0) return;

        float factor = Factor;
        bool changed = false;

        for (int i = 0; i < list.Count; i++)
        {
            var item = list[i] as ProximityLoader.ProximityLoaderItem;
            if (item == null || item.Placeholder == null) continue;
            var p = item.Placeholder;

            try
            {
                float cs = (float)fSyncSq.GetValue(p);
                float ca = (float)fAsyncSq.GetValue(p);
                float cu = (float)fUnloadSq.GetValue(p);
                if (cs <= 0f && ca <= 0f && cu <= 0f) continue;

                ProxRec rec;
                if (!prox.TryGetValue(p, out rec))
                {
                    rec = new ProxRec();
                    prox[p] = rec;
                }
                rec.Sync.Rebase(cs);
                rec.Async.Rebase(ca);
                rec.Unload.Rebase(cu);

                bool isTerrain = p is ProximityLoadedTerrain;
                bool isHostOnly = p.HostOnly;
                bool isExcluded = cfg.IsExcluded(p.Name);

                float ws, wa, wu;
                ViewDistanceMath.ComputeProximitySquared(
                    rec.Sync.BaseValue, rec.Async.BaseValue, rec.Unload.BaseValue,
                    factor, cfg.Enabled, cfg.DoProximity,
                    isTerrain, isHostOnly, isExcluded,
                    cfg.MaxLoad, cfg.MinUnloadFloor,
                    out ws, out wa, out wu);

                if (!ViewDistanceMath.Same(cs, ws)) { fSyncSq.SetValue(p, ws); changed = true; }
                if (!ViewDistanceMath.Same(ca, wa)) { fAsyncSq.SetValue(p, wa); changed = true; }
                if (!ViewDistanceMath.Same(cu, wu)) { fUnloadSq.SetValue(p, wu); changed = true; }

                rec.Sync.SetValue = (float)fSyncSq.GetValue(p);
                rec.Async.SetValue = (float)fAsyncSq.GetValue(p);
                rec.Unload.SetValue = (float)fUnloadSq.GetValue(p);
            }
            catch (Exception) { }
        }

        if (changed)
        {
            var fs = FlightSceneScript.Instance;
            if (fs != null && fs.LocalPlayer != null && fs.LocalPlayer.Aircraft != null)
            {
                try { loader.UpdateAll(); } catch (Exception) { }
            }
        }
    }

    private void ApplyWater()
    {
        try
        {
            var wr = ManagerBehaviour<WaterRenderer>.Instance;
            if (wr == null || !wr.isActiveAndEnabled) return;

            if (trackedWater != wr)
            {
                trackedWater = wr;
                waterMultTrack.Reset();
            }

            if (!cfg.DoWater && !waterMultTrack.Has) return;

            float cur = wr.ExtentsSizeMultiplier;
            waterMultTrack.Rebase(cur);

            float targetFar = CurrentWorldCameraFar();
            float minScale = wr.ScaleRange.x > 0f ? wr.ScaleRange.x : wr.Scale;
            float want = ViewDistanceMath.ComputeCrestExtentsMultiplier(
                waterMultTrack.BaseValue, minScale, wr.LodLevels, targetFar,
                cfg.Enabled && Factor > 1f, cfg.DoWater, cfg.DoCamera);

            // Setting ExtentsSizeMultiplier flags a surface rebuild; only write when the target changed.
            if (!ViewDistanceMath.Same(cur, want))
                wr.ExtentsSizeMultiplier = want;
            waterMultTrack.SetValue = wr.ExtentsSizeMultiplier;
        }
        catch (Exception) { }
    }

    private float CurrentWorldCameraFar()
    {
        var cm = CameraManagerScript.Instance;
        Camera main = cm != null ? cm.MainCamera : null;
        if (main && main.isActiveAndEnabled && !main.targetTexture &&
            cams.TryGetValue(main, out var record) && record.World) return main.farClipPlane;

        float best = 0f;
        foreach (var kv in cams)
        {
            var c = kv.Key;
            if (c && c.isActiveAndEnabled && !c.targetTexture && kv.Value.World && c.farClipPlane > best)
                best = c.farClipPlane;
        }
        return best;
    }

    private void ApplyCameras()
    {
        int count = Camera.allCamerasCount;
        if (camBuf.Length < count) camBuf = new Camera[Mathf.Max(count, camBuf.Length * 2)];
        count = Camera.GetAllCameras(camBuf);
        for (int i = 0; i < count; i++) ApplyCamera(camBuf[i]);
        Array.Clear(camBuf, 0, count);
    }

    private void ApplyNow()
    {
        globalsFrame = -1;
        nextProxPass = 0f;
        if (!InActiveFlight) return;
        if (!cfg.Enabled || !cfg.DoCamera || Factor == 1f) RestoreCameras();
        ApplyCameras();
        ApplyEnviroAndGlobals();
        ApplyOcclusion();
        ApplyProximity();
        ApplyWater();
    }

    // ------------------------------------------------------------------ Actions & input

    private void SetPercent(float p, bool save)
    {
        p = Mathf.Clamp(p, ViewDistanceConfig.MinPercent, ViewDistanceConfig.MaxPercent);
        cfg.Percent = p;
        percentText = ViewDistanceMath.FormatPct(p);
        ApplyNow();
        Show(Summary());
        if (save) SaveSoon();
    }

    private void SetFogPercent(float fp, bool save)
    {
        if (fp < 0f) cfg.FogPercent = -1f;
        else if (fp == 0f) cfg.FogPercent = 0f;
        else cfg.FogPercent = Mathf.Clamp(fp, ViewDistanceConfig.MinPercent, ViewDistanceConfig.MaxPercent);
        ApplyNow();
        Show(FogSummary());
        if (save) SaveSoon();
    }

    private void ApplyVanillaPreset(bool save)
    {
        cfg.ApplyVanillaPreset();
        percentText = ViewDistanceMath.FormatPct(cfg.Percent);
        ApplyNow();
        Show("Vanilla preset (100%, fog same)");
        if (save) SaveSoon();
    }

    private void ApplyOptimalPreset(bool save)
    {
        cfg.ApplyOptimalPreset();
        percentText = ViewDistanceMath.FormatPct(cfg.Percent);
        ApplyNow();
        Show("Optimal preset (150%, fog 1000%)");
        if (save) SaveSoon();
    }

    private string Summary()
    {
        if (!cfg.Enabled) return "off (game default)";
        string s = "visibility " + ViewDistanceMath.FormatPct(cfg.Percent) + "%";
        if (cfg.DoFog && cfg.FogPercent == 0f) s += ", fog off";
        else if (cfg.DoFog && cfg.FogPercent > 0f) s += ", fog " + ViewDistanceMath.FormatPct(cfg.FogPercent) + "%";
        return s;
    }

    private string FogSummary()
    {
        if (!cfg.DoFog) return "fog control off (game default)";
        if (cfg.FogPercent < 0f) return "fog follows visibility (" + ViewDistanceMath.FormatPct(cfg.Percent) + "%)";
        if (cfg.FogPercent == 0f) return "fog off (clear)";
        return "fog visibility " + ViewDistanceMath.FormatPct(cfg.FogPercent) + "%";
    }

    private void Update()
    {
        SubscribeEvents();
        float now = Time.realtimeSinceStartup;

        if (watcher != null && watcher.Changed())
        {
            LoadConfig();
            ApplyNow();
            Show("cfg reloaded, " + Summary());
        }
        if (saveAt > 0f && now >= saveAt)
        {
            saveAt = -1f;
            SaveConfig();
        }
        if (now >= nextProxPass)
        {
            nextProxPass = now + 1f;
            if (InActiveFlight)
            {
                try { ApplyProximity(); } catch (Exception) { }
            }
        }
        if (now >= nextCleanup)
        {
            nextCleanup = now + 5f;
            Cleanup();
        }

        GameUi.ReadVisibilityKey(cfg.KeyButton, cfg.KeyMenu, ref cfg.ShowButton);
        GameKeyboard.Update();

        if (Keys.Blocked()) return;
        if (Keys.Pressed(cfg.KeyMenu)) ToggleMenu();
    }

    private void Cleanup()
    {
        deadCams.Clear();
        foreach (var kv in cams) if (kv.Key == null) deadCams.Add(kv.Key);
        for (int i = 0; i < deadCams.Count; i++) cams.Remove(deadCams[i]);
        deadCams.Clear();

        deadProx.Clear();
        foreach (var kv in prox) if (kv.Key == null) deadProx.Add(kv.Key);
        for (int i = 0; i < deadProx.Count; i++) prox.Remove(deadProx[i]);
        deadProx.Clear();
    }

    // ------------------------------------------------------------------ UI

    private float UiScale { get { return Ui.Scale(cfg.UiScale); } }

    // Kept as ToggleMenu to match FlightHUD / AceCamera smoke test reflection contract.
    private void ToggleMenu()
    {
        win.Toggle();
        if (!win.Open) SaveSoon();
    }

    private void OnGUI()
    {
        GUI.depth = -10;
        float s = UiScale;
        drawnScale = s;
        drawnWin = drawnBtn = new Rect();
        if (GameUi.HideModUi) return;

        if (cfg.ShowHud) toast.Draw(s);

        Matrix4x4 old = Ui.PushScale(s);
        float w = Screen.width / s;
        float h = Screen.height / s;

        if (cfg.ShowButton)
        {
            btn.Pos = cfg.ButtonPos;
            if (cachedBtnLabel == null ||
                cachedBtnOn != cfg.Enabled ||
                cachedBtnDoFog != cfg.DoFog ||
                !Mathf.Approximately(cachedBtnPct, cfg.Percent) ||
                !Mathf.Approximately(cachedBtnFogPct, cfg.FogPercent))
            {
                cachedBtnOn = cfg.Enabled;
                cachedBtnDoFog = cfg.DoFog;
                cachedBtnPct = cfg.Percent;
                cachedBtnFogPct = cfg.FogPercent;
                cachedBtnLabel = ViewDistanceMath.ButtonLabel(cfg.Enabled, cfg.Percent, cfg.FogPercent, cfg.DoFog);
            }

            int r = btn.Draw(cachedBtnLabel, cfg.Enabled, win.Open, w, h);
            cfg.ButtonPos = btn.Pos;
            if (r == ScreenButton.Clicked) ToggleMenu();
            else if (r == ScreenButton.Moved) SaveSoon();
            drawnBtn = btn.Rect;
        }

        if (shrinkMenu && Event.current.type == EventType.Layout)
        {
            shrinkMenu = false;
            win.Rect.height = 10f;
        }

        Vector2 fallback = new Vector2(40f, Mathf.Round(h * 0.10f));
        drawnWin = win.Draw(DrawWindow, cfg.ShowButton ? btn.Rect : new Rect(), fallback, w, h);
        GUI.matrix = old;
    }

    private void DrawWindow(int id)
    {
        int sig = (foldFog ? 1 : 0) | (foldParts ? 2 : 0) | (foldAdvanced ? 4 : 0);
        if (menuFoldSig >= 0 && sig != menuFoldSig) shrinkMenu = true;
        menuFoldSig = sig;

        bool ch = false;
        ch |= Ui.Toggle(ref cfg.Enabled, "Mod enabled (off = game default)");

        int quickPreset = cfg.IsVanillaPreset() ? 0 : (cfg.IsOptimalPreset() ? 1 : -1);
        if (Ui.Choice("Preset", ref quickPreset, QuickPresetLabels))
        {
            if (quickPreset == 0) ApplyVanillaPreset(true);
            else if (quickPreset == 1) ApplyOptimalPreset(true);
        }

        // Logarithmic distance slider: 25% .. 1000%
        float lp = Mathf.Log10(cfg.Percent);
        float nlp = Ui.SliderRow(
            "Visibility", lp,
            Mathf.Log10(ViewDistanceConfig.MinPercent),
            Mathf.Log10(ViewDistanceConfig.MaxPercent),
            ViewDistanceMath.FormatPct(cfg.Percent) + " %");
        if (!Mathf.Approximately(nlp, lp))
            SetPercent(ViewDistanceMath.RoundSliderPercent(Mathf.Pow(10f, nlp)), true);

        float preset = cfg.Percent;
        if (Ui.Choice("", ref preset, DistancePresets, "0.#", "%"))
            SetPercent(preset, true);

        if (!Ui.IsFocused(PercentField)) percentText = ViewDistanceMath.FormatPct(cfg.Percent);
        if (Ui.TextEntry(PercentField, "Exact %", ref percentText, 60f))
        {
            try
            {
                float p = ViewDistanceMath.ParsePercent(percentText);
                SetPercent(p, true);
            }
            catch (Exception)
            {
                Show("not a number: " + percentText);
            }
        }

        // Fog visibility can be set independently of draw distance.
        string fogHeader = "Fog  " + (cfg.FogPercent < 0f
            ? "(same as visibility)"
            : cfg.FogPercent == 0f ? "(off / clear)" : ViewDistanceMath.FormatPct(cfg.FogPercent) + " %");
        if (Ui.Fold(ref foldFog, fogHeader))
        {
            int quickIdx = -1;
            for (int i = 0; i < FogQuickChoices.Length; i++)
            {
                if (Mathf.Approximately(cfg.FogPercent, FogQuickChoices[i])) { quickIdx = i; break; }
            }
            if (Ui.Choice("", ref quickIdx, FogQuickLabels))
                SetFogPercent(FogQuickChoices[quickIdx], true);

            float lo = Mathf.Log10(ViewDistanceConfig.MinPercent) - 0.18f;
            float fl = cfg.FogPercent > 0f ? Mathf.Log10(cfg.FogPercent) : lo;
            string shown = cfg.FogPercent < 0f ? "same" : (cfg.FogPercent == 0f ? "off" : ViewDistanceMath.FormatPct(cfg.FogPercent) + " %");
            float nfl = Ui.SliderRow("Fog vis", fl, lo, Mathf.Log10(ViewDistanceConfig.MaxPercent), shown);
            if (!Mathf.Approximately(nfl, fl))
            {
                float nextFp = nfl < Mathf.Log10(ViewDistanceConfig.MinPercent)
                    ? -1f
                    : ViewDistanceMath.RoundSliderPercent(Mathf.Pow(10f, nfl));
                SetFogPercent(nextFp, true);
            }
            ch |= Ui.Toggle(ref cfg.DoCloudHaze, "Extend distant cloud haze with fog");
        }

        if (Ui.Fold(ref foldParts, "What it changes"))
        {
            ch |= Ui.Toggle(ref cfg.DoFog, "Atmospheric fog (Enviro)");
            ch |= Ui.Toggle(ref cfg.DoOcclusion, "Building pop-in (occlusion threshold)");
            ch |= Ui.Toggle(ref cfg.DoProximity, "City / POI load distance");
            ch |= Ui.Toggle(ref cfg.DoCamera, "Camera far clip");
            ch |= Ui.Toggle(ref cfg.DoWater, "Ocean horizon skirt (low water fix)");
            ch |= Ui.Toggle(ref cfg.DoLod, "LOD bias (GPU heavy)");
        }

        if (ch)
        {
            ApplyNow();
            Show(Summary());
            SaveSoon();
        }

        if (Ui.Fold(ref foldAdvanced, "Advanced"))
        {
            if (Ui.ScaleRow(ref cfg.UiScale)) SaveSoon();
            if (Ui.Toggle(ref cfg.ShowButton, "Screen button (drag to move)")) SaveSoon();
            if (Ui.Toggle(ref cfg.ShowHud, "Status messages")) SaveSoon();
            if (GUILayout.Button("Reset button position"))
            {
                btn.ResetPosition();
                cfg.ButtonPos = btn.Pos;
                SaveSoon();
            }
            GUILayout.Label("Keys: " + Keys.Label(cfg.KeyButton) + " hide/show mod controls"
                + (cfg.KeyMenu != KeyCode.None ? ", " + Keys.Label(cfg.KeyMenu) + " menu" : ""));
            GUILayout.Label(InfoText());
            if (GUILayout.Button("Dump info")) DumpInfo();
        }

        switch (Ui.Footer(true, true))
        {
            case Ui.FooterDefaults:
                ResetDefaults();
                break;
            case Ui.FooterReload:
                LoadConfig();
                ApplyNow();
                Show("cfg reloaded, " + Summary());
                break;
            case Ui.FooterClose:
                win.Close();
                SaveSoon();
                break;
        }

        ModWindow.DragBar();
    }

    private void ResetDefaults()
    {
        cfg.ResetDistanceDefaults();
        percentText = ViewDistanceMath.FormatPct(cfg.Percent);
        ApplyNow();
        SaveSoon();
        Show("defaults, " + Summary());
    }

    private string InfoText()
    {
        var sb = new StringBuilder();

        Camera main = null;
        CamRec mainRec = null;
        foreach (var kv in cams)
        {
            var c = kv.Key;
            if (c == null || !c.isActiveAndEnabled || !kv.Value.Far.Has) continue;
            if (mainRec == null || kv.Value.Far.BaseValue > mainRec.Far.BaseValue) { main = c; mainRec = kv.Value; }
        }
        if (main != null)
            sb.AppendLine(string.Format(IC, "Camera far: {0:0.#} -> {1:0.#} km ({2})", mainRec.Far.BaseValue / 1000f, main.farClipPlane / 1000f, main.name));
        else
            sb.AppendLine("Camera: none tracked yet");

        var em = EnviroManager.instance;
        if (em != null && em.Fog != null)
        {
            sb.Append(string.Format(IC, "Enviro fog mult: {0:0.##}x (density {1:0.####})",
                em.Fog.customFogDensityModifer,
                em.Fog.Settings != null ? em.Fog.Settings.fogDensity : 0f));
            if (em.VolumetricClouds != null && em.VolumetricClouds.settingsGlobal != null)
                sb.Append(string.Format(IC, " | cloud sat {0:0.#} km", em.VolumetricClouds.settingsGlobal.atmosphereColorSaturateDistance / 1000f));
            sb.AppendLine();
        }

        var om = OcclusionManager.Instance;
        if (om != null && fOcclMinPx != null)
        {
            float curPx = (float)fOcclMinPx.GetValue(om);
            int total = fOcclFeatures != null && fOcclFeatures.GetValue(om) is ICollection fc ? fc.Count : -1;
            int cand = fOcclCandidates != null && fOcclCandidates.GetValue(om) is ICollection cc ? cc.Count : -1;
            int vis = fOcclActiveIdx != null ? (int)fOcclActiveIdx.GetValue(om) : -1;
            sb.AppendLine(string.Format(IC, "Occlusion minPx: {0:0.#} -> {1:0.#} ({2}/{3} vis, {4} reg)",
                occlMinPxTrack.Has ? occlMinPxTrack.BaseValue : curPx, curPx, vis, cand, total));
        }

        var loader = ProximityLoader.Instance;
        if (loader != null && fProxList != null)
        {
            var list = fProxList.GetValue(loader) as IList;
            if (list != null)
            {
                int loaded = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    var it = list[i] as ProximityLoader.ProximityLoaderItem;
                    if (it != null && it.State == ProximityLoader.ProximityLoaderItemState.Loaded) loaded++;
                }
                sb.AppendLine(string.Format(IC, "Proximity: {0}/{1} loaded ({2} tracked)", loaded, list.Count, prox.Count));
            }
        }

        if (lodBiasTrack.Has)
            sb.AppendLine(string.Format(IC, "LOD bias: {0:0.##} -> {1:0.##}", lodBiasTrack.BaseValue, QualitySettings.lodBias));

        return sb.ToString().TrimEnd();
    }

    private void Show(string message)
    {
        toast.Show(message, 3f);
    }

    // ------------------------------------------------------------------ Config I/O

    private void SaveSoon()
    {
        saveAt = Time.realtimeSinceStartup + 0.5f;
    }

    private void LoadConfig()
    {
        try
        {
            if (!File.Exists(cfgPath)) return;
            if (watcher != null) watcher.Mark();
            cfg.LoadLines(File.ReadAllLines(cfgPath), raw => Show("bad cfg line: " + raw));
            btn.Pos = cfg.ButtonPos;
            percentText = ViewDistanceMath.FormatPct(cfg.Percent);
        }
        catch (Exception e)
        {
            Show("cfg read failed: " + e.Message);
        }
    }

    private void SaveConfig()
    {
        try
        {
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            cfg.ButtonPos = btn.Pos;
            File.WriteAllText(cfgPath, cfg.Format(Version), new UTF8Encoding(false));
            if (watcher != null) watcher.Mark();
        }
        catch (Exception e)
        {
            Show("cfg save failed: " + e.Message);
        }
    }

    // ------------------------------------------------------------------ Diagnostics

    private void DumpInfo()
    {
        var sb = new StringBuilder(8192);
        sb.AppendLine("=== ViewDistance SP2 Dump ===");
        sb.AppendLine("Time: " + DateTime.Now.ToString("s", IC));
        sb.AppendLine("Mod: ViewDistance " + Version + " | SP2: " + Assets.Scripts.Game.Version + " | Unity: " + Application.unityVersion);
        sb.AppendLine("State: " + Summary() + " | InFlightDesigner=" + InFlightDesigner);
        sb.AppendLine(string.Format(IC, "Memory: GC={0:0.0} MB | UnityAlloc={1:0.0} MB | UnityReserved={2:0.0} MB",
            GC.GetTotalMemory(false) / 1048576.0,
            Profiler.GetTotalAllocatedMemoryLong() / 1048576.0,
            Profiler.GetTotalReservedMemoryLong() / 1048576.0));
        sb.AppendLine(string.Format(IC, "Screen: {0}x{1} | ReversedZ={2} | lodBias={3:0.##}",
            Screen.width, Screen.height, SystemInfo.usesReversedZBuffer, QualitySettings.lodBias));

        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            var sc = SceneManager.GetSceneAt(i);
            sb.AppendLine(string.Format(IC, "Scene[{0}]: {1} loaded={2}", i, sc.name, sc.isLoaded));
        }

        sb.AppendLine();
        sb.AppendLine("== Tracked Cameras ==");
        foreach (var kv in cams)
        {
            var c = kv.Key;
            if (c == null) continue;
            sb.AppendLine(string.Format(IC, "  {0} active={1} en={2} near={3:0.###} far={4:0.#}m (base={5:0.#}m)",
                ObjPath(c.transform), c.gameObject.activeInHierarchy, c.enabled,
                c.nearClipPlane, c.farClipPlane, kv.Value.Far.BaseValue));
        }

        sb.AppendLine();
        sb.AppendLine("== Enviro 3 ==");
        var em = EnviroManager.instance;
        if (em != null && em.Fog != null && em.Fog.Settings != null)
        {
            var f = em.Fog.Settings;
            sb.AppendLine(string.Format(IC, "  Fog: active={0} fog={1} unityFog={2} customMod={3:0.###} (base={4:0.###}) density={5:0.#####} start={6:0.#}",
                em.Fog.active, f.fog, f.unityFog, em.Fog.customFogDensityModifer,
                fogModTrack.Has ? fogModTrack.BaseValue : em.Fog.customFogDensityModifer,
                f.fogDensity, f.startDistance));
        }
        if (em != null && em.VolumetricClouds != null && em.VolumetricClouds.settingsGlobal != null)
        {
            var cg = em.VolumetricClouds.settingsGlobal;
            sb.AppendLine(string.Format(IC, "  Clouds: active={0} maxRender={1:0}m satDist={2:0}m (base={3:0}m)",
                em.VolumetricClouds.active, cg.maxRenderDistance, cg.atmosphereColorSaturateDistance,
                cloudSatTrack.Has ? cloudSatTrack.BaseValue : cg.atmosphereColorSaturateDistance));
        }

        sb.AppendLine();
        sb.AppendLine("== OcclusionManager ==");
        var om = OcclusionManager.Instance;
        if (om != null && fOcclMinPx != null)
        {
            float curPx = (float)fOcclMinPx.GetValue(om);
            int total = fOcclFeatures != null && fOcclFeatures.GetValue(om) is ICollection fc ? fc.Count : -1;
            int cand = fOcclCandidates != null && fOcclCandidates.GetValue(om) is ICollection cc ? cc.Count : -1;
            int vis = fOcclActiveIdx != null ? (int)fOcclActiveIdx.GetValue(om) : -1;
            sb.AppendLine(string.Format(IC, "  active={0} en={1} minPx={2:0.##} (base={3:0.##}) reg={4} cand={5} vis={6}",
                om.gameObject.activeInHierarchy, om.enabled, curPx,
                occlMinPxTrack.Has ? occlMinPxTrack.BaseValue : curPx, total, cand, vis));
        }

        sb.AppendLine();
        sb.AppendLine("== Crest Ocean ==");
        var wr = ManagerBehaviour<WaterRenderer>.Instance;
        if (wr != null)
        {
            float minScale = wr.ScaleRange.x > 0f ? wr.ScaleRange.x : wr.Scale;
            float rMinKm = ViewDistanceMath.EstimateCrestSkirtRadiusMeters(minScale, wr.LodLevels, wr.ExtentsSizeMultiplier) / 1000f;
            sb.AppendLine(string.Format(IC, "  Scale={0:0.##} LodLevels={1} ExtentsMult={2:0.##} (base={3:0.##}) EstMinRadius={4:0.0}km",
                wr.Scale, wr.LodLevels, wr.ExtentsSizeMultiplier,
                waterMultTrack.Has ? waterMultTrack.BaseValue : wr.ExtentsSizeMultiplier, rMinKm));
        }

        sb.AppendLine();
        sb.AppendLine("== ProximityLoader ==");
        var loader = ProximityLoader.Instance;
        if (loader != null && fProxList != null)
        {
            var list = fProxList.GetValue(loader) as IList;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    var it = list[i] as ProximityLoader.ProximityLoaderItem;
                    if (it == null || it.Placeholder == null) continue;
                    var p = it.Placeholder;
                    ProxRec r;
                    prox.TryGetValue(p, out r);
                    float bSync = r != null ? Mathf.Sqrt(r.Sync.BaseValue) / 1000f : Mathf.Sqrt(Mathf.Max(0f, p.SynchronousLoadDistanceSquared)) / 1000f;
                    float bUnload = r != null ? Mathf.Sqrt(r.Unload.BaseValue) / 1000f : Mathf.Sqrt(Mathf.Max(0f, p.UnloadDistanceSquared)) / 1000f;
                    float cSync = Mathf.Sqrt(Mathf.Max(0f, p.SynchronousLoadDistanceSquared)) / 1000f;
                    float cUnload = Mathf.Sqrt(Mathf.Max(0f, p.UnloadDistanceSquared)) / 1000f;
                    sb.AppendLine(string.Format(IC, "  {0} [{1}] state={2} sync/unload {3:0.0}/{4:0.0} -> {5:0.0}/{6:0.0} km hostOnly={7}{8}",
                        p.Name, p.GetType().Name, it.State, bSync, bUnload, cSync, cUnload, p.HostOnly,
                        cfg.IsExcluded(p.Name) ? " (excluded)" : ""));
                }
            }
        }

        string outPath = Path.Combine(dir, "vd_dump.txt");
        try
        {
            File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false));
            Show("dump saved: " + outPath);
        }
        catch (Exception e)
        {
            Show("dump failed: " + e.Message);
        }
    }

    private static string ObjPath(Transform t)
    {
        if (t == null) return "(null)";
        string s = t.name;
        int guard = 0;
        while (t.parent != null && guard++ < 8) { t = t.parent; s = t.name + "/" + s; }
        return s;
    }
}
