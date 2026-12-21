// SP2 0.7.10.102f. Native interactive view with the SP1 solver and profile UI.
using Assets.Scripts;
using Assets.Scripts.Craft;
using Assets.Scripts.Flight;
using Assets.Scripts.Flight.Cameras;
using Assets.Scripts.Flight.Events;
using Assets.Scripts.Input;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;
using SgModUi;

public partial class AceCamera : MonoBehaviour
{
    public const string Version = "0.5.0";
    public const string ViewModeName = "Ace Camera";
    const int TerrainLayerMask = 1048576; // 1 << 20 (same as InteractiveCameraController.ForceCameraAboveTerrain)
    const BindingFlags AnyInst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    static readonly CultureInfo IC = CultureInfo.InvariantCulture;
    static AceCamera instance;

    // ---------------- Settings & persistence ----------------
    AceCameraCommon common = new AceCameraCommon();
    List<AceCameraProfile> profiles = AceCameraConfigIO.CreateDefaultProfiles();
    string cfgVersion = "";
    string dir, cfgPath;
    float saveAt = -1f;
    CfgWatcher watcher;

    void EnsureProfilesNonEmpty()
    {
        if (profiles == null || profiles.Count == 0)
        {
            profiles = AceCameraConfigIO.CreateDefaultProfiles();
            common.ActiveProfile = 0;
        }
    }

    int ActiveSlot
    {
        get
        {
            EnsureProfilesNonEmpty();
            return Mathf.Clamp(common.ActiveProfile, 0, profiles.Count - 1);
        }
    }

    AceCameraProfile ActiveProfile
    {
        get
        {
            EnsureProfilesNonEmpty();
            return profiles[ActiveSlot];
        }
    }

    // ---------------- Solver & runtime state ----------------
    readonly AceCameraSolver solver = new AceCameraSolver();
    AceCameraOutput lastOutput;
    bool hasLastOutput;

    CameraManagerScript hookedCamMgr;
    ChaseCameraController stockChase;
    AceView aceController;
    static readonly FieldInfo fCamMgrControllers = typeof(CameraManagerScript).GetField("_cameraControllers", AnyInst);
    bool wasAceSelected;
    bool prevTargetHoldKeyDown;
    bool targetHoldToggledOn;
    readonly PadlockTarget padlockTarget = new PadlockTarget();
    readonly TargetKeyHoldState targetKeyHold = new TargetKeyHoldState();
    bool targetKeyHoldActive;
    bool nextTargetDisabledByUs;
    bool prevTargetDisabledByUs;
    bool pendingManualRecenter;
    Vector2 userDelta = new Vector2(7.5f, 0f);

    int fixedTickCounter;
    int lastSolvedFixedTick = -1;
    float lastWallRealtime = -1f;
    float lastAppliedFov = -1f;
    int fixedCallbacks, lateCallbacks;

    bool floatingOriginSubbed;
    bool levelEventsSubbed;
    string lastTargetName = "";
    string lastErrorNote = "";

    // ---------------- UI (SgModUi Kit 1.4) ----------------
    readonly ModWindow win = new ModWindow(0x4143414D, "AceCamera " + Version) { Width = 360f };
    readonly ScreenButton btn = new ScreenButton(6);            // Slot 6 on the shared mod bar
    readonly Toast toast = new Toast("AceCamera", 6);
    readonly PointerBlocker blocker = new PointerBlocker("AceCamera", 2);
    Rect menuOpenRect, buttonRect;
    float drawnScale = 1f;

    int menuFoldSig = -1;
    bool shrinkMenu;
    bool foldCamera = true;
    bool foldFollow = true;
    bool foldRecenter = true;
    bool foldFov = false;
    bool foldTarget = false;
    bool foldAdvanced = false;

    bool profileDropdownOpen;
    Vector2 profileScroll;
    bool renamingProfile;
    string renameDraft = "";
    bool focusRenamePending;
    bool confirmDeleteProfile;
    bool layoutDropdownOpen;
    bool layoutRenaming;
    bool layoutConfirmDelete;
    int layoutProfileCount;
    GUIStyle dropdownBtnStyle;
    GUIStyle dropdownArrowStyle;
    GUIStyle dropdownItemStyle;
    GUIStyle dropdownBoxStyle;

    static readonly string[] PresetLabels = { "Rigid", "Dynamic", "Velocity" };
    static readonly string[] TargetModeNames = { "Hold", "Toggle" };
    static readonly string[] TargetKeyLabels = { "N", "Mid", "M4", "M5", "None" };
    static readonly KeyCode[] TargetKeyChoices = { KeyCode.N, KeyCode.Mouse2, KeyCode.Mouse3, KeyCode.Mouse4, KeyCode.None };

    // ---------------- Lifecycle ----------------

    void Awake()
    {
        if (instance != null && instance != this) { Destroy(this); return; }
        instance = this;
        InstallCycleHook();
        if (transform.parent == null) DontDestroyOnLoad(gameObject);
    }

    void Start()
    {
        dir = Path.Combine(Application.persistentDataPath, "AceCamera");
        cfgPath = Path.Combine(dir, "acecamera.cfg");
        bool fresh = false;
        try
        {
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            fresh = !File.Exists(cfgPath);
        }
        catch (Exception e) { Show("folder error: " + e.Message); }

        watcher = new CfgWatcher(cfgPath);
        if (LoadConfig() && (fresh || cfgVersion != Version || common.LegacyPreferences)) SaveConfig();
        SubscribeEvents();
    }

    void OnEnable()
    {
        SubscribeViews(true);
        SubscribeEvents();
    }

    void OnDisable()
    {
        SubscribeViews(false);
        Detach();
        blocker.Destroy();
        UnsubscribeEvents();
        GameKeyboard.Release();
    }

    void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus)
        {
            RestoreGameTargetInputs();
            prevTargetHoldKeyDown = false;
        }
    }

    void OnDestroy()
    {
        if (instance != this) return;
        cycleHook?.UnpatchSelf();
        if (saveAt >= 0f) { saveAt = -1f; SaveConfig(); }
        blocker.Destroy();
        GameKeyboard.Release();
        instance = null;
    }

    void Show(string msg) { toast.Show(msg, 4f); }
    void MarkDirty() { saveAt = Time.realtimeSinceStartup + 0.5f; }
    void FlushSave() { if (saveAt >= 0f) { saveAt = -1f; SaveConfig(); } }

    void SubscribeEvents()
    {
        try
        {
            var gw = GameWorld.Instance;
            if (!floatingOriginSubbed && gw != null)
            {
                gw.FloatingOriginChanged += OnFloatingOriginChanged;
                floatingOriginSubbed = true;
            }
        }
        catch (Exception) { }

        try
        {
            var gs = GameState.Instance;
            if (!levelEventsSubbed && gs != null)
            {
                gs.LevelExited += OnLevelReset;
                gs.LevelRestarted += OnLevelReset;
                levelEventsSubbed = true;
            }
        }
        catch (Exception) { }
    }

    void UnsubscribeEvents()
    {
        if (floatingOriginSubbed)
        {
            try
            {
                var gw = GameWorld.Instance;
                if (gw != null) gw.FloatingOriginChanged -= OnFloatingOriginChanged;
            }
            catch (Exception) { }
            floatingOriginSubbed = false;
        }

        if (levelEventsSubbed)
        {
            try
            {
                var gs = GameState.Instance;
                if (gs != null)
                {
                    gs.LevelExited -= OnLevelReset;
                    gs.LevelRestarted -= OnLevelReset;
                }
            }
            catch (Exception) { }
            levelEventsSubbed = false;
        }
    }

    void OnFloatingOriginChanged(object sender, FloatingOriginChangedEventArgs e)
    {
        if (e == null) return;
        Vector3 delta = e.OldFloatingOriginOffset - e.NewFloatingOriginOffset;
        solver.ApplyFloatingOriginShift(delta);
        padlockTarget.ApplyFloatingOriginShift(delta);
    }

    void OnLevelReset(object sender, EventArgs e)
    {
        // LevelRestarted can arrive after the new manager's first Update.
        // Keep its registration until EnsureInjected sees a different manager.
        ResetFlightState();
    }

    void ResetSessionState()
    {
        views.Clear();
        nextViewRefresh = 0;
        hookedCamMgr = null;
        aceController = null;
        stockChase = null;
        ResetFlightState();
    }

    void ResetFlightState()
    {
        ResetHead();
        RestoreGameTargetInputs();
        wasAceSelected = false;
        targetHoldToggledOn = false;
        prevTargetHoldKeyDown = false;
        targetKeyHoldActive = false;
        pendingManualRecenter = false;
        lastSolvedFixedTick = fixedTickCounter;
        lastWallRealtime = -1f;
        lastAppliedFov = -1f;
        fixedCallbacks = lateCallbacks = 0;
        hasLastOutput = false;
        solver.Reset();
        padlockTarget.Reset();
    }

    void RestoreGameTargetInputs()
    {
        targetKeyHold.Reset();
        targetKeyHoldActive = false;
        if (!nextTargetDisabledByUs && !prevTargetDisabledByUs) return;
        try
        {
            GameInputs gi = GameInputs.Instance;
            if (gi != null)
            {
                if (nextTargetDisabledByUs && gi.NextTarget != null) gi.NextTarget.Enabled = true;
                if (prevTargetDisabledByUs && gi.PreviousTarget != null) gi.PreviousTarget.Enabled = true;
            }
        }
        catch (Exception) { }
        nextTargetDisabledByUs = false;
        prevTargetDisabledByUs = false;
    }

    // ---------------- Config I/O ----------------

    bool LoadConfig()
    {
        try
        {
            if (watcher != null) watcher.Mark();
            if (!File.Exists(cfgPath))
            {
                common = new AceCameraCommon();
                profiles = AceCameraConfigIO.CreateDefaultProfiles();
                cfgVersion = "";
                return true;
            }

            string[] lines = File.ReadAllLines(cfgPath);
            AceCameraCommon c;
            List<AceCameraProfile> loaded;
            string ver;
            AceCameraConfigIO.Parse(lines, out c, out loaded, out ver, Show);
            common = c;
            profiles = loaded;
            cfgVersion = ver;
            profileDropdownOpen = false;
            renamingProfile = false;
            confirmDeleteProfile = false;
            SyncControllerEnabledState();
            return true;
        }
        catch (Exception e)
        {
            Show("cfg read failed: " + e.Message);
            return false;
        }
    }

    void SaveConfig()
    {
        try
        {
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            EnsureProfilesNonEmpty();
            common.ActiveProfile = Mathf.Clamp(common.ActiveProfile, 0, profiles.Count - 1);
            for (int i = 0; i < profiles.Count; i++) profiles[i].Clamp("Profile " + (i + 1));
            string text = AceCameraConfigIO.Serialize(Version, common, profiles);
            File.WriteAllText(cfgPath, text, new UTF8Encoding(false));
            cfgVersion = Version;
            common.LegacyPreferences = false;
            if (watcher != null) watcher.Mark();
        }
        catch (Exception e)
        {
            Show("cfg save failed: " + e.Message);
        }
    }

    static AircraftScript GetPlayerAircraft() => GameUi.InLevel ? FlightSceneScript.Instance.LocalPlayer?.Aircraft : null;
    static CameraManagerScript GetCameraManager() => CameraManagerScript.Instance;
    static bool IsGamePaused() => PauseManager.Paused;
    static float GetGameBaseFov() => Assets.Scripts.Game.Instance.Settings.Gameplay.Camera.FieldOfView;

    // SP2 rebuilds the controller list on seat changes even when the manager survives.
    void EnsureInjected(CameraManagerScript manager)
    {
        if (manager == null || manager.ChaseCamera == null || GetPlayerAircraft() == null || Assets.Scripts.Game.Instance.XRDeviceManager.HmdActive)
        {
            if (aceController != null) Detach();
            return;
        }
        if (manager == hookedCamMgr && manager.ChaseCamera == stockChase && aceController != null)
        {
            SyncControllerEnabledState();
            return;
        }
        Detach();
        var list = fCamMgrControllers?.GetValue(manager) as List<CameraController>;
        if (list == null)
        {
            if (lastErrorNote != "Camera list unavailable")
            {
                lastErrorNote = "Camera list unavailable";
                Debug.LogError("[AceCamera] SP2 camera list unavailable. Check game version.");
            }
            return;
        }
        if (!list.Contains(manager.ChaseCamera)) return;
        stockChase = manager.ChaseCamera;
        hookedCamMgr = manager;
        aceController = new AceView(manager, this, GetPlayerAircraft());
        list.Insert(list.IndexOf(stockChase) + 1, aceController);
        SyncControllerEnabledState();
        Debug.Log("[AceCamera] Added SP2 view after Chase View");
        RefreshViews();
        if (aceController.IsActive && manager.Controller != null && !manager.IsKillCam &&
            (common.StartInAce || PlayerPrefs.GetString(GameInputs.Instance.NextView.Id) == ViewModeName))
            SelectAceCamera(manager, false, false);
    }

    void Detach()
    {
        if (hookedCamMgr != null && aceController != null)
        {
            if (hookedCamMgr.Controller == aceController) hookedCamMgr.SwitchToDefaultCamera();
            (fCamMgrControllers?.GetValue(hookedCamMgr) as List<CameraController>)?.Remove(aceController);
        }
        ResetSessionState();
    }

    void SyncControllerEnabledState()
    {
        if (aceController == null || hookedCamMgr == null) return;
        aceController.IsActive = common.Enabled && !Assets.Scripts.Game.Instance.XRDeviceManager.HmdActive;
        if (!aceController.IsActive && IsAceCameraSelected(hookedCamMgr))
            hookedCamMgr.SwitchToDefaultCamera();
    }

    void SelectAceCamera(CameraManagerScript manager, bool saveAsDefault, bool displayMessage)
    {
        if (manager != null && manager.Controller != null && aceController?.IsActive == true && manager == hookedCamMgr)
            manager.SwitchToViewMode(ViewModeName, displayMessage, saveAsDefault);
    }

    bool IsAceCameraSelected(CameraManagerScript manager) =>
        manager != null && aceController != null && manager.Controller == aceController;

    // ---------------- Physics tick counter & Frame Update ----------------

    void FixedUpdate()
    {
        // Always runs before PhysX and WaitForFixedUpdate in Unity's PlayerLoop, letting
        // AceView.Update distinguish PostFixedUpdate calls from 0-FixedUpdate / Paused LateUpdate calls.
        fixedTickCounter++;
    }

    void Update()
    {
        RestoreHead();
        GameUi.ReadVisibilityKey(ActiveProfile.KeyButton, ActiveProfile.KeyMenu, ref ActiveProfile.ShowButton);
        GameKeyboard.Update();

        if (saveAt >= 0f && Time.realtimeSinceStartup >= saveAt)
        {
            saveAt = -1f;
            SaveConfig();
        }
        if (watcher != null && watcher.Changed() && saveAt < 0f)
        {
            if (LoadConfig()) Show("cfg reloaded");
        }

        if (!GameUi.InLevel) { if (aceController != null) Detach(); return; }
        HandleHotkeys();

        CameraManagerScript camMgr = GetCameraManager();
        EnsureInjected(camMgr);
        if (aceController != null && Time.unscaledTime >= nextViewRefresh) RefreshViews();

        if (wasAceSelected && (camMgr == null || !IsAceCameraSelected(camMgr)))
        {
            wasAceSelected = false;
            targetHoldToggledOn = false;
            lastAppliedFov = -1f;
            lastWallRealtime = -1f;
            solver.Reset();
            padlockTarget.Reset();
        }

        UpdateTargetHoldInput(camMgr);
    }

    static System.Func<Quaternion, Vector3> weatherMotion;
    static bool weatherChecked;

    static Vector3 WeatherMotion(Quaternion view)
    {
        if (!weatherChecked)
        {
            weatherChecked = true;
            var type = Type.GetType("WutheringWinds, WutheringWinds", false);
            var method = type?.GetMethod("SampleCameraMotion", new[] { typeof(Quaternion) });
            if (method != null && method.IsStatic)
                weatherMotion = Delegate.CreateDelegate(typeof(Func<Quaternion, Vector3>), method, false)
                    as Func<Quaternion, Vector3>;
        }
        return weatherMotion?.Invoke(view) ?? Vector3.zero;
    }

    void LateUpdate()
    {
        // Only maintains UGUI click/wheel blockers for the mod menu and button.
        // Camera pose is driven natively inside CameraManagerScript.UpdateCamera() via AceView.Update.
        blocker.Set(0, !GameUi.HideModUi && menuOpenRect.width > 0f, menuOpenRect, drawnScale);
        blocker.Set(1, !GameUi.HideModUi && buttonRect.width > 0f, buttonRect, drawnScale);
    }

    void HandleHotkeys()
    {
        if (Keys.Blocked()) return;

        var bindings = ActiveProfile;
        if (Keys.Pressed(bindings.KeyMenu))
        {
            ToggleMenu();
        }
        if (Keys.Pressed(bindings.KeyProfile) && profiles.Count > 1)
        {
            SetActiveProfileSlot((ActiveSlot + 1) % profiles.Count, true);
        }
        if (GameUi.InLevel && common.Enabled && Keys.Pressed(bindings.KeyView))
        {
            CameraManagerScript camMgr = GetCameraManager();
            EnsureInjected(camMgr);
            SelectAceCamera(camMgr, true, true);
        }
        if (GameUi.InLevel && common.Enabled && Keys.Pressed(bindings.KeyRecenter))
        {
            pendingManualRecenter = true;
        }
    }

    bool HasAliveTarget()
    {
        AircraftScript aircraft = GetPlayerAircraft();
        if (aircraft == null) return false;
        var ts = aircraft.TargetingSystem;
        var t = ts != null ? ts.CurrentTarget : null;
        return PadlockTarget.TryLivePosition(t, out _);
    }

    void UpdateTargetHoldInput(CameraManagerScript camMgr)
    {
        bool uiBlocked = GUIUtility.keyboardControl != 0 || GameUi.Typing || GameUi.DialogOpen || GameUi.MenuOpen;
        bool inAce = common.Enabled && IsAceCameraSelected(camMgr);
        bool toggleMode = ActiveProfile.TargetHoldToggle;
        // Resolve clears the toggle only after any post-destruction tracking ends.
        if (!inAce || !ActiveProfile.TargetHoldEnabled || !toggleMode)
        {
            targetHoldToggledOn = false;
        }

        // 1. Dedicated padlock key (N / Mid / M4 / M5 / custom KeyCode)
        if (!inAce || !ActiveProfile.TargetHoldEnabled || uiBlocked || ActiveProfile.KeyTargetHold == KeyCode.None)
        {
            prevTargetHoldKeyDown = false;
        }
        else
        {
            bool down = Input.GetKey(ActiveProfile.KeyTargetHold);
            if (toggleMode && down && !prevTargetHoldKeyDown)
            {
                if (targetHoldToggledOn) targetHoldToggledOn = false;
                else if (HasAliveTarget()) targetHoldToggledOn = true;
            }
            prevTargetHoldKeyDown = down;
        }

        // 2. Game Next-Target key tap/hold intercept (short tap = NextTarget, long hold = Target Hold / toggle)
        if (!Application.isFocused || !inAce || !ActiveProfile.TargetHoldEnabled)
        {
            RestoreGameTargetInputs();
            return;
        }

        GameInputs gi = null;
        try { gi = GameInputs.Instance; } catch (Exception) { }
        IGameInput nextIn = gi != null ? gi.NextTarget : null;
        IGameInput prevIn = gi != null ? gi.PreviousTarget : null;
        if (!ActiveProfile.TargetKeyHoldEnabled)
        {
            RestoreGameTargetInputs();
            if (!uiBlocked && ((nextIn != null && nextIn.GetButtonDownIfEnabled()) ||
                               (prevIn != null && prevIn.GetButtonDownIfEnabled())))
                padlockTarget.Reset();
            return;
        }
        if (nextIn == null)
        {
            RestoreGameTargetInputs();
            return;
        }

        // Guard against 1-frame latch: only disable NextTarget on a frame where it isn't currently held down.
        if (!nextTargetDisabledByUs)
        {
            if (!nextIn.Enabled || nextIn.GetButton()) return;
            nextIn.Enabled = false;
            nextTargetDisabledByUs = true;
        }
        else if (nextIn.Enabled)
        {
            nextIn.Enabled = false;
        }

        bool paused = IsGamePaused();
        bool prevTargetDown = prevIn != null && prevIn.GetButton();
        TargetKeyHoldOutput keyOut = targetKeyHold.Update(
            true,
            uiBlocked || paused,
            nextIn.GetButton(),
            prevTargetDown,
            ActiveProfile.TargetKeyHoldTime,
            Time.unscaledDeltaTime);

        if (toggleMode)
        {
            targetKeyHoldActive = false;
            if (keyOut.ToggleTargetHold)
            {
                if (targetHoldToggledOn) targetHoldToggledOn = false;
                else if (HasAliveTarget()) targetHoldToggledOn = true;
            }
        }
        else
        {
            targetKeyHoldActive = keyOut.TargetHoldActive;
        }

        // Tab + Left Shift hold preservation: suppress Rewired's Shift+Tab -> PreviousTarget while Tab hold is active.
        if (prevIn != null)
        {
            if (keyOut.SuppressPreviousTarget)
            {
                if (prevIn.Enabled)
                {
                    prevIn.Enabled = false;
                    prevTargetDisabledByUs = true;
                }
            }
            else if (prevTargetDisabledByUs)
            {
                prevIn.Enabled = true;
                prevTargetDisabledByUs = false;
            }
        }

        if (keyOut.FireNextTarget || (!uiBlocked && !paused && !keyOut.SuppressPreviousTarget &&
                                      prevIn != null && prevIn.GetButtonDownIfEnabled()))
            padlockTarget.Reset();

        if (keyOut.FireNextTarget)
        {
            AircraftScript aircraft = GetPlayerAircraft();
            if (aircraft != null && aircraft.TargetingSystem != null)
            {
                try { aircraft.TargetingSystem.NextTarget(); } catch (Exception) { }
            }
        }
    }

    void SetActiveProfileSlot(int nextSlot, bool announce)
    {
        EnsureProfilesNonEmpty();
        nextSlot = Mathf.Clamp(nextSlot, 0, profiles.Count - 1);
        confirmDeleteProfile = false;
        if (common.ActiveProfile == nextSlot) return;
        common.ActiveProfile = nextSlot;
        renamingProfile = false;
        if (!ActiveProfile.TargetHoldToggle) targetHoldToggledOn = false;
        if (!ActiveProfile.AutoRecenter) userDelta.x = ActiveProfile.BasePitch;
        MarkDirty();
        if (announce) Show("Profile: " + ActiveProfile.Name);
    }

    void AddNewProfile()
    {
        EnsureProfilesNonEmpty();
        int newIdx;
        if (!AceCameraConfigIO.AddProfile(profiles, ActiveSlot, out newIdx))
        {
            Show("max " + AceCameraCommon.MaxProfiles + " profiles reached");
            return;
        }
        common.ActiveProfile = newIdx;
        profileDropdownOpen = false;
        confirmDeleteProfile = false;
        renamingProfile = false;
        if (!ActiveProfile.TargetHoldToggle) targetHoldToggledOn = false;
        if (!ActiveProfile.AutoRecenter) userDelta.x = ActiveProfile.BasePitch;
        MarkDirty();
        Show("Added: " + ActiveProfile.Name);
    }

    void RemoveActiveProfile()
    {
        EnsureProfilesNonEmpty();
        if (profiles.Count <= 1) return;
        string removedName = ActiveProfile.Name;
        int active = ActiveSlot;
        if (!AceCameraConfigIO.RemoveProfile(profiles, active, ref active)) return;
        common.ActiveProfile = active;
        profileDropdownOpen = false;
        confirmDeleteProfile = false;
        renamingProfile = false;
        if (!ActiveProfile.TargetHoldToggle) targetHoldToggledOn = false;
        if (!ActiveProfile.AutoRecenter) userDelta.x = ActiveProfile.BasePitch;
        MarkDirty();
        Show("Removed: " + removedName);
    }

    void ApplyPresetToActiveSlot(AceCameraPreset preset)
    {
        EnsureProfilesNonEmpty();
        AceCameraProfile target = ActiveProfile;
        target.CopyMotionFrom(AceCameraProfile.CreatePreset(preset));
        profileDropdownOpen = false;
        confirmDeleteProfile = false;
        if (!target.TargetHoldToggle) targetHoldToggledOn = false;
        if (!target.AutoRecenter) userDelta.x = target.BasePitch;
        MarkDirty();
        Show(target.Name + " <- " + PresetLabels[(int)preset]);
    }

    sealed class AceView : InteractiveCameraController
    {
        readonly AceCamera owner;
        readonly AircraftScript aircraft;

        public AceView(CameraManagerScript manager, AceCamera owner, AircraftScript craft) : base(manager)
        {
            this.owner = owner;
            aircraft = craft;
            Name = ViewModeName;
            _targetDistance = Mathf.Clamp(craft.Aircraft.Size.z * 1.2f, MinZoomDistance, MaxZoomDistance);
        }

        public override bool IsRecenterAvailable => true;
        public override void RecenterView()
        {
            base.RecenterView();
            owner.pendingManualRecenter = true;
        }

        public override void OnDeselected()
        {
            owner.ResetFlightState();
            base.OnDeselected();
        }

        public override void Update(int frameCount)
        {
            if (owner == null || aircraft == null || aircraft.MainCockpit == null || !IsActive) return;
            base.Update(frameCount);
            var delta = _deltaRotation;
            _deltaRotation = Vector2.zero;
            try
            {
                owner.Solve(aircraft, delta, _targetDistance, _targetPositionOffset * 0.5f,
                    _touching || Mathf.Abs(CameraLookLeftRightAxis) > 0.001f || Mathf.Abs(CameraLookUpDownAxis) > 0.001f);
            }
            catch (Exception e)
            {
                owner.lastErrorNote = e.Message;
                Debug.LogException(e);
                CameraManager.SwitchToDefaultCamera();
            }
        }
    }

    void Solve(AircraftScript aircraft, Vector2 inputDelta, float targetDist, Vector3 panOffset, bool looking)
    {
        var realTf = aircraft.MainCockpit.transform;
        var craftPos = aircraft.MainCockpit.Body?.RigidBody?.position ?? realTf.position;
        var craftRot = realTf.rotation;
        var worldVel = aircraft.Velocity;
        var airVel = worldVel - aircraft.WindVelocity;
        // Detect fresh entry into Ace Camera
        if (!wasAceSelected)
        {
            wasAceSelected = true;
            solver.Reset();
            padlockTarget.Reset();
            lastAppliedFov = -1f;
            lastSolvedFixedTick = fixedTickCounter;
            lastWallRealtime = Time.realtimeSinceStartup;
            targetHoldToggledOn = false;
            userDelta = new Vector2(ActiveProfile.BasePitch, 0f);
        }

        bool deltaMoved = inputDelta.sqrMagnitude > 1e-6f;
        if (deltaMoved)
        {
            userDelta.x = Mathf.Clamp(userDelta.x + inputDelta.x, -89f, 89f);
            userDelta.y = AceCameraSolver.NormalizeAngle180(userDelta.y + inputDelta.y);
        }

        bool userLooking = looking || deltaMoved;
        var selected = aircraft?.TargetingSystem?.CurrentTarget;

        bool uiBlocked = GUIUtility.keyboardControl != 0 || GameUi.Typing || GameUi.DialogOpen || GameUi.MenuOpen;
        bool keyDown = !uiBlocked && ActiveProfile.KeyTargetHold != KeyCode.None && Input.GetKey(ActiveProfile.KeyTargetHold);
        bool targetHoldReq = ActiveProfile.TargetHoldToggle
            ? targetHoldToggledOn
            : (keyDown || targetKeyHoldActive);

        bool paused = IsGamePaused();
        int pendingTicks = fixedTickCounter - lastSolvedFixedTick;
        float simDt = 0f;
        if (pendingTicks > 0)
        {
            lastSolvedFixedTick = fixedTickCounter;
            if (!paused) simDt = Mathf.Clamp(pendingTicks * Time.fixedDeltaTime, 0f, 0.1f);
            fixedCallbacks++;
        }
        else
        {
            lateCallbacks++;
        }

        float nowRt = Time.realtimeSinceStartup;
        float wallDt = lastWallRealtime >= 0f ? Mathf.Clamp(nowRt - lastWallRealtime, 0f, 0.1f) : Time.unscaledDeltaTime;
        lastWallRealtime = nowRt;

        bool hasTarget = padlockTarget.Resolve(selected, craftPos + panOffset,
            ActiveProfile.TargetHoldEnabled && targetHoldReq, ActiveProfile.TargetAfterDeath,
            paused ? 0f : wallDt, simDt, out var targetPos);
        if (!hasTarget) targetHoldToggledOn = false;
        lastTargetName = padlockTarget.AfterDeath ? "Destroyed" : hasTarget ? selected.TargetType.ToString() : "";

        var input = new AceCameraInput
        {
            CraftPosition = craftPos,
            FocalPosition = realTf.position,
            CraftRotation = craftRot,
            AirVelocity = airVel,
            WorldVelocity = worldVel,
            Gravity = Physics.gravity,
            ManualPanOffset = panOffset,
            DeltaRotation = userDelta,
            TargetDistance = targetDist,
            BaseFov = GetGameBaseFov(),
            UserLooking = userLooking,
            ForceRecenter = pendingManualRecenter,
            TargetHoldRequested = targetHoldReq,
            HasTarget = hasTarget,
            TargetPosition = targetPos,
            Paused = paused,
            SimDt = simDt,
            WallDt = wallDt,
            Profile = ActiveProfile
        };
        pendingManualRecenter = false;

        AceCameraOutput output = solver.Step(input);
        lastOutput = output;
        hasLastOutput = true;
        userDelta = output.UpdatedDeltaRotation;

        Vector3 finalPos = output.CameraPosition;
        Quaternion finalRot = output.CameraRotation;
        ApplyTerrainAndSeaClearance(craftPos, output.LookAtReference, ref finalPos, ref finalRot);
        if (ActiveProfile.LevelHorizon)
            finalRot = AceCameraSolver.LevelRoll(finalRot, hookedCamMgr.CameraTransform.right);

        float dist = Mathf.Max(output.CameraDistance, 1.5f);

        hookedCamMgr.SharedCameraDistance = dist;
        hookedCamMgr.SharedCameraRotation = finalRot;
        if (!paused)
            finalRot = AceCameraSolver.ApplyExternalMotion(finalRot, WeatherMotion(finalRot),
                output.PadlockBlend, userLooking, ActiveProfile.LevelHorizon);
        hookedCamMgr.CameraTransform.SetPositionAndRotation(finalPos, finalRot);
        hookedCamMgr.CameraFocalPosition.position = output.FocalPosition;
        if (Mathf.Abs(output.FieldOfView - lastAppliedFov) > 0.01f ||
            Mathf.Abs(hookedCamMgr.MainCamera.fieldOfView - output.FieldOfView) > 0.01f)
        {
            hookedCamMgr.SetCameraFov(output.FieldOfView);
            lastAppliedFov = output.FieldOfView;
        }
    }

    void ApplyTerrainAndSeaClearance(Vector3 craftPos, Vector3 lookRef, ref Vector3 camPos, ref Quaternion camRot)
    {
        bool pushed = false;

        // Sea level floor (+0.55 m margin > CameraManagerScript's +0.50 m)
        try
        {
            float? seaLevel = GameWorld.Instance.FloatingOriginSeaLevel;
            if (seaLevel.HasValue)
            {
                float minY = seaLevel.Value + 0.55f;
                if (camPos.y < minY)
                {
                    camPos.y = minY;
                    pushed = true;
                }
            }
        }
        catch (Exception) { }

        // Terrain raycast from aircraft anchor toward camera (+0.65 m margin > vanilla +0.50 m)
        Vector3 offset = (camPos - new Vector3(0f, 0.55f, 0f)) - craftPos;
        float dist = offset.magnitude;
        if (dist > 0.5f)
        {
            RaycastHit hit;
            if (Physics.Raycast(craftPos, offset / dist, out hit, dist, TerrainLayerMask, QueryTriggerInteraction.Ignore))
            {
                camPos = hit.point + Vector3.up * 0.65f;
                pushed = true;
            }
        }

        if (pushed)
        {
            Vector3 toLook = lookRef - camPos;
            if (toLook.sqrMagnitude > 0.01f)
            {
                Vector3 up = camRot * Vector3.up;
                Vector3 projUp = up - toLook.normalized * Vector3.Dot(up, toLook.normalized);
                if (projUp.sqrMagnitude < 1e-4f) projUp = Vector3.up;
                camRot = Quaternion.LookRotation(toLook.normalized, projUp.normalized);
            }
        }
    }

    // ---------------- UI ----------------

    float UiScale { get { return Ui.Scale(ActiveProfile.UiScale); } }

    void ToggleMenu()
    {
        win.Toggle();
        if (!win.Open)
        {
            profileDropdownOpen = false;
            renamingProfile = false;
            confirmDeleteProfile = false;
            FlushSave();
        }
    }

    void EnsureDropdownStyles()
    {
        if (dropdownBtnStyle == null)
        {
            dropdownBtnStyle = new GUIStyle(GUI.skin.button)
            {
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip
            };
            dropdownBtnStyle.padding = new RectOffset(8, 22, dropdownBtnStyle.padding.top, dropdownBtnStyle.padding.bottom);
        }
        if (dropdownArrowStyle == null)
        {
            dropdownArrowStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter
            };
        }
        if (dropdownItemStyle == null)
        {
            dropdownItemStyle = new GUIStyle(GUI.skin.button)
            {
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip
            };
            dropdownItemStyle.padding = new RectOffset(8, 8, 3, 3);
            dropdownItemStyle.margin = new RectOffset(2, 2, 1, 1);
        }
        if (dropdownBoxStyle == null)
        {
            dropdownBoxStyle = new GUIStyle(GUI.skin.box);
            dropdownBoxStyle.padding = new RectOffset(4, 4, 4, 4);
            dropdownBoxStyle.margin = new RectOffset((int)Ui.ChoiceLabelWidth + 4, 4, 2, 4);
        }
    }

    void OnGUI()
    {
        GUI.depth = -10;
        float s = UiScale;
        drawnScale = s;
        menuOpenRect = buttonRect = new Rect();
        if (GameUi.HideModUi) return;

        Matrix4x4 oldMatrix = Ui.PushScale(s);
        float w = Screen.width / s, h = Screen.height / s;

        if (ActiveProfile.ShowButton)
        {
            btn.Pos = ActiveProfile.ButtonPos;
            string label = common.Enabled
                ? ("CAM " + (ActiveSlot + 1))
                : "CAM";
            int r = btn.Draw(label, common.Enabled, win.Open, w, h);
            ActiveProfile.ButtonPos = btn.Pos;
            if (r == ScreenButton.Clicked) ToggleMenu();
            else if (r == ScreenButton.Moved) MarkDirty();
            buttonRect = btn.Rect;
        }

        if (shrinkMenu && Event.current.type == EventType.Layout)
        {
            shrinkMenu = false;
            win.Rect.height = 10f;
        }

        menuOpenRect = win.Draw(
            DrawMenuWindow,
            ActiveProfile.ShowButton ? btn.Rect : new Rect(),
            new Vector2(Mathf.Round(w * 0.5f - win.Width * 0.5f), 60f),
            w, h);

        GUI.matrix = oldMatrix;
        toast.Draw(s);
    }

    bool MenuToggle(bool v, string label)
    {
        if (Ui.Toggle(ref v, label)) MarkDirty();
        return v;
    }

    float MenuRange(string label, float value, float min, float max, float step, string shown)
    {
        float v = value;
        if (Ui.Range(label, ref v, min, max, step, shown)) MarkDirty();
        return v;
    }

    void DrawMenuWindow(int id)
    {
        EnsureDropdownStyles();
        EnsureProfilesNonEmpty();

        if (Event.current.type == EventType.Layout)
        {
            layoutDropdownOpen = profileDropdownOpen;
            layoutRenaming = renamingProfile;
            layoutConfirmDelete = confirmDeleteProfile && profiles.Count > 1;
            layoutProfileCount = profiles.Count;
        }

        bool prevEnabled = common.Enabled;
        common.Enabled = MenuToggle(common.Enabled, "Ace Camera view mode enabled");
        if (common.Enabled != prevEnabled) SyncControllerEnabledState();

        // Profile dropdown + Add (+), Rename (Ren), Remove (-)
        AceCameraProfile headerProfile = ActiveProfile;
        GUILayout.BeginHorizontal();
        GUILayout.Label("Profile", GUILayout.Width(Ui.ChoiceLabelWidth));
        if (GUILayout.Button(headerProfile.Name, dropdownBtnStyle, GUILayout.ExpandWidth(true)))
        {
            profileDropdownOpen = !profileDropdownOpen;
            if (profileDropdownOpen)
            {
                renamingProfile = false;
                confirmDeleteProfile = false;
            }
            GUI.FocusControl(null);
        }
        Rect dropBtnRect = GUILayoutUtility.GetLastRect();
        if (Event.current.type == EventType.Repaint && dropBtnRect.width > 18f)
        {
            Rect arrowRect = new Rect(dropBtnRect.xMax - 20f, dropBtnRect.y, 18f, dropBtnRect.height);
            GUI.Label(arrowRect, profileDropdownOpen ? "^" : "v", dropdownArrowStyle);
        }

        bool prevGuiEnabled = GUI.enabled;
        GUI.enabled = prevGuiEnabled && profiles.Count < AceCameraCommon.MaxProfiles;
        if (GUILayout.Button("+", GUILayout.Width(26f)))
        {
            AddNewProfile();
            GUI.FocusControl(null);
        }
        GUI.enabled = prevGuiEnabled;

        if (GUILayout.Toggle(renamingProfile, "Ren", "Button", GUILayout.Width(36f)) != renamingProfile)
        {
            renamingProfile = !renamingProfile;
            if (renamingProfile)
            {
                renameDraft = ActiveProfile.Name;
                focusRenamePending = true;
                profileDropdownOpen = false;
                confirmDeleteProfile = false;
            }
            else
            {
                GUI.FocusControl(null);
            }
        }

        GUI.enabled = prevGuiEnabled && profiles.Count > 1;
        if (GUILayout.Toggle(confirmDeleteProfile, "-", "Button", GUILayout.Width(26f)) != confirmDeleteProfile)
        {
            confirmDeleteProfile = !confirmDeleteProfile;
            if (confirmDeleteProfile)
            {
                profileDropdownOpen = false;
                renamingProfile = false;
            }
            GUI.FocusControl(null);
        }
        GUI.enabled = prevGuiEnabled;
        GUILayout.EndHorizontal();

        // Expanded dropdown list (uses Layout-snapshotted flags/count to keep IMGUI control trees matched)
        if (layoutDropdownOpen)
        {
            GUILayout.BeginVertical(dropdownBoxStyle);
            bool useScroll = layoutProfileCount > 6;
            if (useScroll)
            {
                profileScroll = GUILayout.BeginScrollView(profileScroll, false, false, GUILayout.Height(148f));
            }
            int curSlot = ActiveSlot;
            int drawCount = Mathf.Min(layoutProfileCount, profiles.Count);
            for (int i = 0; i < drawCount; i++)
            {
                bool isCur = i == curSlot;
                Color prevCol = GUI.contentColor;
                if (isCur) GUI.contentColor = Ui.SelectedText;
                string itemLabel = (isCur ? "> " : "  ") + profiles[i].Name;
                if (GUILayout.Button(itemLabel, dropdownItemStyle, GUILayout.ExpandWidth(true)))
                {
                    SetActiveProfileSlot(i, false);
                    profileDropdownOpen = false;
                    GUI.FocusControl(null);
                }
                GUI.contentColor = prevCol;
            }
            if (useScroll)
            {
                GUILayout.EndScrollView();
            }
            GUILayout.EndVertical();
        }

        // Inline rename bar
        if (layoutRenaming)
        {
            Event ev = Event.current;
            bool esc = ev.type == EventType.KeyDown && ev.keyCode == KeyCode.Escape;
            bool committed = Ui.TextEntry("AceCameraProfileName", "Name", ref renameDraft, Ui.ChoiceLabelWidth);
            if (esc)
            {
                renamingProfile = false;
                GUI.FocusControl(null);
                ev.Use();
            }
            else if (committed)
            {
                string nextName = AceCameraProfile.SanitizeName(renameDraft, "Profile " + (ActiveSlot + 1));
                ActiveProfile.Name = nextName;
                renamingProfile = false;
                MarkDirty();
                Show("Renamed: " + nextName);
            }
            if (renamingProfile && focusRenamePending && ev.type == EventType.Repaint)
            {
                focusRenamePending = false;
                GUI.FocusControl("AceCameraProfileName");
            }
        }

        // Inline remove confirmation bar
        if (layoutConfirmDelete)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Remove \"" + ActiveProfile.Name + "\"?", GUILayout.ExpandWidth(true));
            if (GUILayout.Button("Remove", GUILayout.Width(64f)))
            {
                RemoveActiveProfile();
                GUI.FocusControl(null);
            }
            if (GUILayout.Button("Cancel", GUILayout.Width(58f)))
            {
                confirmDeleteProfile = false;
                GUI.FocusControl(null);
            }
            GUILayout.EndHorizontal();
        }

        // Quick switch button in flight
        if (GameUi.InLevel && common.Enabled && hookedCamMgr != null && aceController != null)
        {
            bool selected = IsAceCameraSelected(hookedCamMgr);
            GUILayout.BeginHorizontal();
            if (selected)
            {
                string status = "In Ace Camera (" + ActiveProfile.Name + ")";
                if (hasLastOutput)
                    status += string.Format(IC, "  FOV {0:0.0} | {1:0.0} G", lastOutput.FieldOfView, lastOutput.VerticalG);
                GUILayout.Label(status);
            }
            else
            {
                if (GUILayout.Button("Switch to Ace Camera"))
                {
                    SelectAceCamera(hookedCamMgr, true, true);
                }
            }
            GUILayout.EndHorizontal();
        }

        // Unity's automatic scroll view can collapse to one line in a GUILayout.Window.
        bodyScroll = GUILayout.BeginScrollView(bodyScroll, false, true, GUIStyle.none, GUI.skin.verticalScrollbar,
            GUILayout.Height(Mathf.Clamp(Screen.height / drawnScale - 265f, 140f, 585f)));
        DrawViewSettings();

        // One-click preset loader into current profile (keeps profile name)
        GUILayout.BeginHorizontal();
        GUILayout.Label("Preset", GUILayout.Width(Ui.ChoiceLabelWidth));
        if (GUILayout.Button("Rigid")) ApplyPresetToActiveSlot(AceCameraPreset.Rigid);
        if (GUILayout.Button("Dynamic")) ApplyPresetToActiveSlot(AceCameraPreset.Dynamic);
        if (GUILayout.Button("Velocity")) ApplyPresetToActiveSlot(AceCameraPreset.Velocity);
        GUILayout.EndHorizontal();

        AceCameraProfile p = ActiveProfile;
        if (Ui.Fold(ref foldCamera, "Camera"))
        {
            p.LevelHorizon = MenuToggle(p.LevelHorizon, "Keep Horizon Level");
        }

        if (Ui.Fold(ref foldFollow, "Follow & Inertia"))
        {
            p.Inertia = MenuRange("Inertia", p.Inertia * 100f, 0f, 100f, 1f, Mathf.RoundToInt(p.Inertia * 100f) + "%") * 0.01f;
            p.RollInertia = MenuRange("Roll lag", p.RollInertia * 100f, 0f, 100f, 1f, Mathf.RoundToInt(p.RollInertia * 100f) + "%") * 0.01f;
            p.Sway = MenuRange("G sway", p.Sway * 100f, 0f, 100f, 5f, Mathf.RoundToInt(p.Sway * 100f) + "%") * 0.01f;
            p.AoaBlend = MenuRange("AoA blend", p.AoaBlend * 100f, 0f, 100f, 5f, Mathf.RoundToInt(p.AoaBlend * 100f) + "%") * 0.01f;
            p.AoaLimit = MenuRange("AoA limit", p.AoaLimit, 0f, 180f, 5f, p.AoaLimit.ToString("0", IC) + " deg");
            float prevPitch = p.BasePitch;
            p.BasePitch = MenuRange("Base pitch", p.BasePitch, -15f, 30f, 0.5f, p.BasePitch.ToString("0.0", IC) + " deg");
            if (!Mathf.Approximately(prevPitch, p.BasePitch) && !p.AutoRecenter)
            {
                userDelta.x = p.BasePitch;
            }
            p.AimHeight = MenuRange("Aim height", p.AimHeight, -3f, 5f, 0.25f, p.AimHeight.ToString("0.00", IC) + " m");
        }

        if (Ui.Fold(ref foldRecenter, "Auto-Recenter"))
        {
            p.AutoRecenter = MenuToggle(p.AutoRecenter, "Auto-recenter behind aircraft");
            p.RecenterDelay = MenuRange("Delay", p.RecenterDelay, 0f, 3f, 0.1f, p.RecenterDelay.ToString("0.0", IC) + " s");
            p.RecenterSpeed = MenuRange("Speed", p.RecenterSpeed, 1f, 20f, 0.5f, p.RecenterSpeed.ToString("0.0", IC));
        }

        if (Ui.Fold(ref foldFov, "Dynamic FOV"))
        {
            p.SpeedFovMax = MenuRange("Speed FOV", p.SpeedFovMax, 0f, 30f, 0.5f, "+" + p.SpeedFovMax.ToString("0.0", IC) + " deg");
            p.GFovMax = MenuRange("High-G FOV", p.GFovMax, 0f, 25f, 0.5f, "+" + p.GFovMax.ToString("0.0", IC) + " deg");
            p.FovSmooth = MenuRange("FOV smooth", p.FovSmooth, 1f, 15f, 0.5f, p.FovSmooth.ToString("0.0", IC));
            p.SpeedFovStart = MenuRange("Speed min", p.SpeedFovStart, 30f, 350f, 10f, p.SpeedFovStart.ToString("0", IC) + " m/s");
            float minFull = Mathf.Max(100f, p.SpeedFovStart + 20f);
            if (p.SpeedFovFull < minFull) p.SpeedFovFull = minFull;
            p.SpeedFovFull = MenuRange("Speed max", p.SpeedFovFull, minFull, 800f, 10f, p.SpeedFovFull.ToString("0", IC) + " m/s");
        }

        if (Ui.Fold(ref foldTarget, "Target Hold (Padlock)"))
        {
            p.TargetHoldEnabled = MenuToggle(p.TargetHoldEnabled, "Track selected target");
            string nextHoldLabel = p.TargetHoldToggle
                ? "Next-target key hold (tap=switch, hold=toggle)"
                : "Next-target key hold (tap=switch, hold=track)";
            p.TargetKeyHoldEnabled = MenuToggle(p.TargetKeyHoldEnabled, nextHoldLabel);
            if (p.TargetKeyHoldEnabled)
            {
                p.TargetKeyHoldTime = MenuRange("Hold time", p.TargetKeyHoldTime, 0.10f, 0.50f, 0.02f, p.TargetKeyHoldTime.ToString("0.00", IC) + " s");
            }

            int keyIdx = Array.IndexOf(TargetKeyChoices, p.KeyTargetHold);
            if (Ui.Choice("Key", ref keyIdx, TargetKeyLabels) && keyIdx >= 0 && keyIdx < TargetKeyChoices.Length)
            {
                p.KeyTargetHold = TargetKeyChoices[keyIdx];
                MarkDirty();
            }
            if (keyIdx < 0)
            {
                GUILayout.Label("  Custom key (cfg): " + Keys.Label(p.KeyTargetHold));
            }

            int modeIdx = p.TargetHoldToggle ? 1 : 0;
            if (Ui.Choice("Mode", ref modeIdx, TargetModeNames))
            {
                p.TargetHoldToggle = modeIdx == 1;
                targetHoldToggledOn = false;
                MarkDirty();
            }

            p.TargetHoldSpeed = MenuRange("Track spd", p.TargetHoldSpeed, 2f, 20f, 0.5f, p.TargetHoldSpeed.ToString("0.0", IC));
            p.TargetHoldElevation = MenuRange("Elevation", p.TargetHoldElevation, 0f, 25f, 1f, p.TargetHoldElevation.ToString("0", IC) + " deg");
            p.TargetAfterDeath = MenuRange("After kill", p.TargetAfterDeath, 0f, 10f, 0.5f, p.TargetAfterDeath.ToString("0.0", IC) + " s");
        }

        if (Ui.Fold(ref foldAdvanced, "Advanced"))
        {
            if (Ui.ScaleRow(ref p.UiScale)) MarkDirty();
            p.ShowButton = MenuToggle(p.ShowButton, "Screen button (drag to move)");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Reset button pos")) { p.ButtonPos = new Vector2(-1f, -1f); MarkDirty(); }
            if (GUILayout.Button("Dump info")) WriteDiagnosticDump();
            GUILayout.EndHorizontal();

            GUILayout.Label("Keys: Target Hold " + KeyDisplay(p.KeyTargetHold)
                + (p.TargetKeyHoldEnabled ? " + NextTarget hold" : "")
                + ", UI " + KeyDisplay(p.KeyButton)
                + (p.KeyProfile != KeyCode.None ? ", Profile " + KeyDisplay(p.KeyProfile) : "")
                + (p.KeyView != KeyCode.None ? ", View " + KeyDisplay(p.KeyView) : "")
                + (p.KeyRecenter != KeyCode.None ? ", Recenter " + KeyDisplay(p.KeyRecenter) : ""));
        }

        GUILayout.EndScrollView();
        switch (Ui.Footer(true, true))
        {
            case Ui.FooterDefaults:
            {
                AceCameraProfile cur = ActiveProfile;
                cur.CopySettingsFrom(AceCameraProfile.CreateDefaultByName(cur.Name));
                if (!cur.TargetHoldToggle) targetHoldToggledOn = false;
                if (!cur.AutoRecenter) userDelta.x = cur.BasePitch;
                MarkDirty();
                Show(cur.Name + " defaults restored");
                break;
            }
            case Ui.FooterReload:
                FlushSave();
                if (LoadConfig()) Show("cfg reloaded");
                break;
            case Ui.FooterClose:
                profileDropdownOpen = false;
                renamingProfile = false;
                confirmDeleteProfile = false;
                win.Close();
                FlushSave();
                break;
        }

        int foldSig = (foldFollow ? 1 : 0) | (foldRecenter ? 2 : 0) | (foldFov ? 4 : 0) |
                      (foldTarget ? 8 : 0) | (foldAdvanced ? 16 : 0) |
                      (foldCamera ? 32 : 0) | (ActiveProfile.TargetKeyHoldEnabled ? 64 : 0) |
                      (profileDropdownOpen ? 128 : 0) |
                      (renamingProfile ? 256 : 0) |
                      (confirmDeleteProfile ? 512 : 0) |
                      (Mathf.Min(profiles.Count, 7) << 10) | (foldViews ? 8192 : 0);
        if (foldSig != menuFoldSig)
        {
            if (menuFoldSig >= 0) shrinkMenu = true;
            menuFoldSig = foldSig;
        }
        ModWindow.DragBar();
    }

    static string KeyDisplay(KeyCode k)
    {
        switch (k)
        {
            case KeyCode.Mouse2: return "MidClick";
            case KeyCode.Mouse3: return "Mouse4";
            case KeyCode.Mouse4: return "Mouse5";
            default: return Keys.Label(k);
        }
    }

    // ---------------- Diagnostics dump ----------------

    void WriteDiagnosticDump()
    {
        try
        {
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string dumpPath = Path.Combine(dir, "acecamera_dump.txt");
            var sb = new StringBuilder();
            sb.AppendLine("AceCamera " + Version + " diagnostic dump (SP2 interactive controller)");
            sb.AppendLine("InLevel: " + GameUi.InLevel + ", Paused: " + IsGamePaused());
            sb.AppendLine("Enabled: " + common.Enabled + ", Profile: " + ActiveProfile.Name + " (" + (ActiveSlot + 1) + "/" + profiles.Count + ")");
            sb.AppendLine("Camera list available: " + (fCamMgrControllers != null));
            sb.AppendLine("Last error: " + (lastErrorNote.Length > 0 ? lastErrorNote : "(none)"));
            sb.AppendLine("Hooked CameraManager: " + (hookedCamMgr != null) + ", AceController: " + (aceController != null));
            sb.AppendLine("Selected: " + IsAceCameraSelected(hookedCamMgr) + ", BaseFov: " + GetGameBaseFov().ToString("0.0", IC));
            sb.AppendLine(string.Format(IC, "Callbacks: fixed={0}, late={1}, nextIntercept={2}, prevSuppressed={3}",
                fixedCallbacks, lateCallbacks, nextTargetDisabledByUs, prevTargetDisabledByUs));

            if (hookedCamMgr != null && fCamMgrControllers != null)
            {
                var list = fCamMgrControllers.GetValue(hookedCamMgr) as IList;
                object cur = hookedCamMgr.Controller;
                sb.AppendLine("Controllers (" + (list != null ? list.Count : 0) + "):");
                if (list != null)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        object c = list[i];
                        string n = ((CameraController)c).Name;
                        bool act = ((CameraController)c).IsActive;
                        sb.AppendLine(string.Format(IC, "  [{0}] {1} ({2}) active={3}{4}",
                            i, n, c.GetType().Name, act, ReferenceEquals(c, cur) ? "  <-- CURRENT" : ""));
                    }
                }
            }

            if (hasLastOutput)
            {
                sb.AppendLine(string.Format(IC, "Last solver: pos={0} dist={1:0.00} fov={2:0.00} g={3:0.00} tas={4:0.0} aoa={5:0.0} padlock={6:0.00} active={7} target={8}",
                    lastOutput.CameraPosition, lastOutput.CameraDistance, lastOutput.FieldOfView,
                    lastOutput.VerticalG, lastOutput.Airspeed, lastOutput.AoaDegrees,
                    lastOutput.PadlockBlend, lastOutput.PadlockActive, lastTargetName));
                sb.AppendLine("User deltaRotation: " + userDelta);
            }

            sb.AppendLine("Blocker:");
            sb.Append(blocker.Describe());
            File.WriteAllText(dumpPath, sb.ToString(), new UTF8Encoding(false));
            Show("dump saved: acecamera_dump.txt");
        }
        catch (Exception e)
        {
            Show("dump failed: " + e.Message);
        }
    }
}
