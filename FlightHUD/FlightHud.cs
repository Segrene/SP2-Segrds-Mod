// FlightHUD for SP2. All flight state is read from the local player's current seat.
// URP depth-tests distant glyphs. The screen overlay handles instruments and classic labels.
using Assets.Scripts;
using Assets.Scripts.Craft;
using Assets.Scripts.Flight;
using Assets.Scripts.Flight.Cameras;
using Assets.Scripts.Flight.UI;
using UnitType = Jundroo.Common.Math.UnitType;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using SgModUi;

public partial class FlightHud : MonoBehaviour
{
    public const string Version = "0.5.0";

    // Settings (flighthud.cfg)
    class Settings
    {
        public bool Visible = true;
        public Settings Copy() { return (Settings)MemberwiseClone(); }
        public bool HideWithUi = false;
        public bool HideFtLabels;
        public bool KeepMarkers = true;
        public bool Incoming = true;
        public int Units = 0;                 // 0 game, 1 metric, 2 aviation
        public bool Ladder = true, Compass = true, Boresight = true, Fpm = true;
        public bool SpeedColumn = true, AltColumn = true, HeadingTape = true;
        public bool Fuel = true, Throttle = true, ActivationGroups = true;
        public bool WeaponPanel = true, LockCircle = true;
        public bool Minimap = true, MapHeadingUp = true, MapAirports = true, MapTraffic = true, MapWxr = true;
        public float MapRange = 10f, MapSize = 1f;
        public bool HideWideCircles = false;
        public float CircleCutoff = 90f;
        public float LadderStep = 10f;
        public bool DrawBehind = true;        // Hide distant elements behind aircraft colliders. Disable to draw them in front.
        public bool Fade = false;
        public float FadeRadius = 0.16f;      // Fraction of screen height.
        public float FadeAlpha = 0.2f;
        public bool AvoidGameUi = true, FadeEdges = true;
        public float HudScale = 1f;
        public float ColSpread = 0.45f;       // Horizontal distance from center in screen heights.
        public float ColY = 0.45f;            // Distance from the top in screen heights.
        public float TapeY = 0.09f;
        public Color Color = new Color(0.35f, 1f, 0.45f, 0.9f);
        public Color PullColor = new Color(1f, 0.25f, 0.2f, 1f);
        public Color StallColor = new Color(1f, 0.75f, 0.15f, 1f);
        public bool Outline = true;
        public bool WarnStall = true;
        public float StallAoa = 20f;          // deg
        public float StallSpeed = 0f;         // m/s, 0 = off
        public bool WarnGround = true;
        public float GroundTime = 5f;         // s
    }

    class CommonSettings
    {
        public bool HudOn = true;
        public bool ClassicText;
        public float UiScale = 0f;            // Menu scale. Zero selects automatic scaling.
        public bool ShowButton = true;        // On-screen HUD button.
        public Vector2 ButtonPos = new Vector2(-1f, -1f);   // Normalized screen position. A negative X selects the default slot.
        public KeyCode KeyMenu = KeyCode.None;
        public KeyCode KeyButton = KeyCode.Insert;
        public KeyCode KeyHud = KeyCode.KeypadMultiply;
    }

    CommonSettings common = new CommonSettings();
    Settings external = new Settings();
    Settings cockpit = new Settings { DrawBehind = false };
    Settings cfg { get { return cockpitView ? cockpit : external; } }

    static FlightHud instance;
    static readonly CultureInfo IC = CultureInfo.InvariantCulture;
    string dir, cfgPath;
    float saveAt = -1f;
    readonly Toast toast = new Toast("FlightHUD", 1);   // Second notification row.
    CfgWatcher watcher;
    FlightHudGui hudGui;

    // Lifecycle

    void Awake()
    {
        if (instance != null && instance != this) { Destroy(this); return; }
        instance = this;
        if (transform.parent == null) DontDestroyOnLoad(gameObject);
        hudGui = gameObject.AddComponent<FlightHudGui>();
        hudGui.Owner = this;
    }

    void Start()
    {
        dir = Path.Combine(Application.persistentDataPath, "FlightHUD");
        cfgPath = Path.Combine(dir, "flighthud.cfg");
        bool fresh = false;
        try
        {
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            fresh = !File.Exists(cfgPath);
        }
        catch (Exception e) { Show("folder error " + e.Message); }
        watcher = new CfgWatcher(cfgPath);
        if (LoadConfig() && (fresh || cfgVersion != Version)) SaveConfig();   // Write any new keys to the config file.
    }

    void OnEnable()
    {
        if (instance != this) return;
        routePass = StartCoroutine(RenderRoute());
        RenderPipelineManager.beginCameraRendering += BeginLabelMask;
        RenderPipelineManager.beginCameraRendering += QueueFarText;
        RenderPipelineManager.endCameraRendering += EndLabelMask;
    }

    void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= BeginLabelMask;
        RenderPipelineManager.beginCameraRendering -= QueueFarText;
        DisposeText();
        RenderPipelineManager.endCameraRendering -= EndLabelMask;
        ClearLabelMask();
        DisposeWeatherResources();
        DisposeGlitchResources();
        ClearExternalGlitch();
        ClearExternalWeatherRadar();
        if (routePass != null) StopCoroutine(routePass);
        routePass = null;
        ResetPlanner();
        ReleaseTargetBoxes();
        ClearIncoming();
        blocker.Destroy();
        GameKeyboard.Release();
        ClearMap();
    }

    void OnDestroy()
    {
        if (instance != this) return;
        if (saveAt >= 0f) { saveAt = -1f; SaveConfig(); }
        blocker.Destroy();
        GameKeyboard.Release();
        if (matTop != null) Destroy(matTop);

        if (hudGui != null) Destroy(hudGui);
        instance = null;
    }

    void Show(string s) { toast.Show(s, 4f); }

    void MarkDirty() { saveAt = Time.realtimeSinceStartup + 0.5f; }

    void FlushSave() { if (saveAt >= 0f) { saveAt = -1f; SaveConfig(); } }

    // Configuration

    string cfgVersion = "";

    bool LoadConfig()
    {
        var shared = new CommonSettings();
        var outside = new Settings();
        var inside = new Settings { DrawBehind = false };
        Settings section = null;
        bool hasSections = false, legacyCockpit = false;
        cfgVersion = "";
        bool fadeSeen = false;
        bool? outsideEdges = null, insideEdges = null;
        try
        {
            if (watcher != null) watcher.Mark();
            if (File.Exists(cfgPath))
            {
                foreach (var raw in File.ReadAllLines(cfgPath))
                {
                    string line = raw;
                    if (line.StartsWith("# FlightHUD "))
                    {
                        var parts = line.Split(' ');
                        if (parts.Length > 2) cfgVersion = parts[2];
                    }
                    int hash = line.IndexOf('#');
                    if (hash >= 0) line = line.Substring(0, hash);
                    line = line.Trim();
                    if (line.StartsWith("[") && line.EndsWith("]"))
                    {
                        hasSections = true;
                        section = line.Equals("[external]", StringComparison.OrdinalIgnoreCase) ? outside :
                                  line.Equals("[cockpit]", StringComparison.OrdinalIgnoreCase) ? inside : null;
                        continue;
                    }
                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = line.Substring(eq + 1).Trim();
                    if (k == "fade") fadeSeen = true;
                    if (k == "fadeedges")
                    {
                        if (section == inside) insideEdges = B(v);
                        else if (section == outside || !hasSections) outsideEdges = B(v);
                        continue;
                    }
                    try
                    {
                        if (section != null) SetKey(section, k, v);
                        else if (!hasSections)
                        {
                            if (k == "showincockpit") legacyCockpit = B(v);
                            else if (!SetCommonKey(shared, k, v)) SetKey(outside, k, v);
                        }
                    }
                    catch (Exception) { Show("bad cfg line: " + raw); }
                }
            }
        }
        catch (Exception e)
        {
            Show("cfg read failed " + e.Message);
            return false;
        }
        // Version 1.1 replaced the default fade in 1.0 with aircraft occlusion.
        if (fadeSeen && cfgVersion == "1.0") outside.Fade = false;
        outside.FadeEdges = outsideEdges ?? outside.AvoidGameUi;
        inside.FadeEdges = insideEdges ?? inside.AvoidGameUi;
        if (!hasSections && File.Exists(cfgPath))
        {
            inside = outside.Copy();
            inside.Visible = legacyCockpit;
        }
        common = shared;
        external = outside;
        cockpit = inside;
        nextUnitCheck = 0f;
        return true;
    }

    static bool SetCommonKey(CommonSettings s, string k, string v)
    {
        switch (k)
        {
            case "enabled":
            case "hud": s.HudOn = B(v); break;   // Legacy key from before 1.3.
            case "uiscale": s.UiScale = F(v); break;
            case "button": s.ShowButton = B(v); break;
            case "buttonpos": s.ButtonPos = Cfg.ButtonPos(v); break;
            case "key_menu": s.KeyMenu = Keys.Parse(v); break;
            case "key_button": s.KeyButton = Keys.VisibilityKey(v); break;
            case "classictext": s.ClassicText = B(v); break;
            case "key_hud": s.KeyHud = Keys.Parse(v); break;
            case "togglekey": if (v.Length > 0) s.KeyHud = Keys.Parse(v); break;   // Legacy key. An empty 1.3 binding now falls back to Numpad *.

            case "buttonx": { float x = F(v); if (x >= 0f) s.ButtonPos = new Vector2(Mathf.Clamp01(x), Mathf.Max(0f, s.ButtonPos.y)); } break;   // Legacy position key.
            case "buttony": { float y = F(v); if (y >= 0f) s.ButtonPos = new Vector2(Mathf.Max(0f, s.ButtonPos.x), Mathf.Clamp01(y)); } break;
            default: return false;
        }
        return true;
    }

    static void SetKey(Settings s, string k, string v)
    {
        switch (k)
        {
            case "visible": s.Visible = B(v); break;
            case "hideftlabels": s.HideFtLabels = B(v); break;
            case "hidewithui": s.HideWithUi = B(v); break;
            case "keepmarkers": s.KeepMarkers = B(v); break;
            case "incoming": s.Incoming = B(v); break;
            case "units":
                v = v.ToLowerInvariant();
                s.Units = v == "metric" ? 1 : v == "aviation" ? 2 : 0;
                break;
            case "ladder": s.Ladder = B(v); break;
            case "compass": s.Compass = B(v); break;
            case "boresight": s.Boresight = B(v); break;
            case "fpm": s.Fpm = B(v); break;
            case "speedcolumn": s.SpeedColumn = B(v); break;
            case "fuel": s.Fuel = B(v); break;
            case "throttle": s.Throttle = B(v); break;
            case "activationgroups": s.ActivationGroups = B(v); break;
            case "altcolumn": s.AltColumn = B(v); break;
            case "headingtape": s.HeadingTape = B(v); break;
            case "weaponpanel": s.WeaponPanel = B(v); break;
            case "minimap": s.Minimap = B(v); break;
            case "mapheadingup": s.MapHeadingUp = B(v); break;
            case "mapairports": s.MapAirports = B(v); break;
            case "mapwxr": s.MapWxr = B(v); break;
            case "maptraffic": s.MapTraffic = B(v); break;
            case "maprange": s.MapRange = MapRanges[RangeIndex(F(v))]; break;
            case "mapsize": s.MapSize = Mathf.Clamp(F(v), 0.6f, 1.5f); break;
            case "lockcircle": s.LockCircle = B(v); break;
            case "hidewidecircles": s.HideWideCircles = B(v); break;
            case "circlecutoff": s.CircleCutoff = Mathf.Clamp(F(v), 1f, 180f); break;
            case "ladderstep": s.LadderStep = Mathf.Clamp(F(v), 5f, 30f); break;
            case "drawbehind": s.DrawBehind = B(v); break;
            case "fade": s.Fade = B(v); break;
            case "faderadius": s.FadeRadius = Mathf.Clamp(F(v), 0.05f, 0.45f); break;
            case "fadealpha": s.FadeAlpha = Mathf.Clamp01(F(v)); break;
            case "avoidgameui": s.AvoidGameUi = B(v); break;
            case "hudscale": s.HudScale = Mathf.Clamp(F(v), 0.5f, 2f); break;
            case "colspread": s.ColSpread = Mathf.Clamp(F(v), 0.2f, 0.8f); break;
            case "coly": s.ColY = Mathf.Clamp(F(v), 0.2f, 0.75f); break;
            case "tapey": s.TapeY = Mathf.Clamp(F(v), 0.03f, 0.3f); break;
            case "color": s.Color = Col(v); break;
            case "pullupcolor": s.PullColor = Col(v); break;
            case "stallcolor": s.StallColor = Col(v); break;
            case "outline": s.Outline = B(v); break;
            case "warnstall": s.WarnStall = B(v); break;
            case "stallaoa": s.StallAoa = Mathf.Clamp(F(v), 5f, 60f); break;
            case "stallspeed": s.StallSpeed = Mathf.Max(0f, F(v)); break;
            case "warnground": s.WarnGround = B(v); break;
            case "groundtime": s.GroundTime = Mathf.Clamp(F(v), 1f, 20f); break;

        }
    }

    void SaveConfig()
    {
        try
        {
            var s = common;
            var sb = new StringBuilder();
            sb.AppendLine(Cfg.Header("FlightHUD", Version, "Changed by the in-game menu (HUD button); you can also edit and save, changes apply within 1 second."));
            sb.AppendLine("# ---- common settings (same names in ViewDistance, FlightHUD and RefModel) ----");
            Cfg.Line(sb, "enabled", Bs(s.HudOn), "show the HUD");
            Cfg.Line(sb, "uiscale", s.UiScale.ToString("0.##", IC), "menu size, 0 = auto (by screen height, 2 on 4K), or 0.5 - 4");
            Cfg.Line(sb, "button", Bs(s.ShowButton), "on-screen HUD button that opens the menu (drag it to move)");
            Cfg.Line(sb, "buttonpos", Cfg.V2s(s.ButtonPos), "button position as a fraction of the screen from the top-left, -1, -1 = default slot");
            Cfg.Line(sb, "key_menu", Cfg.KeyName(s.KeyMenu), "hotkeys: Unity KeyCode names or None. They only work when no Ctrl/Shift/Alt is held and nothing is being typed");
            Cfg.Line(sb, "key_button", Cfg.KeyName(s.KeyButton), "hide/restore mod buttons and open windows");
            sb.AppendLine("# ---- FlightHUD ----");
            Cfg.Line(sb, "key_hud", Cfg.KeyName(s.KeyHud), "show/hide the HUD (KeypadMultiply = numpad *)");
            Cfg.Line(sb, "classictext", Bs(s.ClassicText), "use the original IMGUI labels instead of glyph quads");
            WriteProfile(sb, "external", external);
            WriteProfile(sb, "cockpit", cockpit);
            File.WriteAllText(cfgPath, sb.ToString(), new UTF8Encoding(false));
            cfgVersion = Version;
            if (watcher != null) watcher.Mark();
        }
        catch (Exception e) { Show("cfg save failed " + e.Message); }
    }

    static void WriteProfile(StringBuilder sb, string name, Settings s)
    {
        sb.AppendLine();
        sb.AppendLine("[" + name + "]");
        sb.AppendLine("visible = " + Bs(s.Visible));
        sb.AppendLine("hideftlabels = " + Bs(s.HideFtLabels) + "   # hide dynamic player aircraft labels while this HUD is visible");
        sb.AppendLine("hidewithui = " + Bs(s.HideWithUi) + "   # hide in screenshot mode, while a game dialog is open, or while the game menu / settings panel is open");
        sb.AppendLine("keepmarkers = " + Bs(s.KeepMarkers) + "   # show visible game markers when the flight UI is hidden");
        sb.AppendLine("incoming = " + Bs(s.Incoming) + "   # show incoming MSL markers and mirror warnings with the game UI hidden");
        sb.AppendLine("units = " + (s.Units == 1 ? "metric" : s.Units == 2 ? "aviation" : "game") + "   # game | metric (km/h, m, m/s) | aviation (kt, ft, ft/min)");
        sb.AppendLine("ladder = " + Bs(s.Ladder) + "   # horizon ring and pitch ladder (+-90 degrees shown as dots)");
        sb.AppendLine("compass = " + Bs(s.Compass) + "   # heading marks on the horizon ring");
        sb.AppendLine("boresight = " + Bs(s.Boresight) + "   # nose direction cross");
        sb.AppendLine("fpm = " + Bs(s.Fpm) + "   # flight path marker (always drawn on top)");
        sb.AppendLine("speedcolumn = " + Bs(s.SpeedColumn));
        sb.AppendLine("fuel = " + Bs(s.Fuel));
        sb.AppendLine("throttle = " + Bs(s.Throttle));
        sb.AppendLine("activationgroups = " + Bs(s.ActivationGroups) + "   # box active groups 1-8");
        sb.AppendLine("altcolumn = " + Bs(s.AltColumn));
        sb.AppendLine("headingtape = " + Bs(s.HeadingTape));
        sb.AppendLine("weaponpanel = " + Bs(s.WeaponPanel) + "   # current mode weapon list and gun status");
        sb.AppendLine("minimap = " + Bs(s.Minimap));
        sb.AppendLine("mapheadingup = " + Bs(s.MapHeadingUp) + "   # false keeps north at the top");
        sb.AppendLine("maprange = " + s.MapRange.ToString(IC) + "   # 0 = AUTO, or 2/5/10/20/40/80 km from center to edge");
        sb.AppendLine("mapsize = " + s.MapSize.ToString(IC) + "   # 0.6 to 1.5");
        sb.AppendLine("mapairports = " + Bs(s.MapAirports));
        sb.AppendLine("mapwxr = " + Bs(s.MapWxr));
        sb.AppendLine("maptraffic = " + Bs(s.MapTraffic));
        sb.AppendLine("lockcircle = " + Bs(s.LockCircle) + "   # add a circle when the game is not drawing one");
        sb.AppendLine("hidewidecircles = " + Bs(s.HideWideCircles) + "   # hide FlightHUD circles at or above circlecutoff");
        sb.AppendLine("circlecutoff = " + s.CircleCutoff.ToString(IC) + "   # degrees, 1 to 180 inclusive");
        sb.AppendLine("ladderstep = " + s.LadderStep.ToString(IC) + "   # degrees between pitch ladder bars");
        sb.AppendLine("drawbehind = " + Bs(s.DrawBehind) + "   # true: horizon, ladder and boresight are hidden behind the aircraft; false: drawn on top");
        sb.AppendLine("fade = " + Bs(s.Fade) + "   # fade far-field lines around the aircraft (flight path marker excluded)");
        sb.AppendLine("faderadius = " + s.FadeRadius.ToString(IC) + "   # fraction of screen height");
        sb.AppendLine("fadealpha = " + s.FadeAlpha.ToString(IC) + "   # opacity inside the faded area");
        sb.AppendLine("avoidgameui = " + Bs(s.AvoidGameUi) + "   # clip HUD lines at the visible instrument panel");
        sb.AppendLine("fadeedges = " + Bs(s.FadeEdges) + "   # fade near left and right screen edges");
        sb.AppendLine("hudscale = " + s.HudScale.ToString(IC) + "   # size of text and symbols");
        sb.AppendLine("colspread = " + s.ColSpread.ToString(IC) + "   # side column distance from screen center, fraction of screen height");
        sb.AppendLine("coly = " + s.ColY.ToString(IC) + "   # side column height, fraction of screen height from the top");
        sb.AppendLine("tapey = " + s.TapeY.ToString(IC) + "   # heading tape height, fraction of screen height from the top");
        sb.AppendLine("color = " + Cs(s.Color) + "   # HUD color: r, g, b, opacity (0-1)");
        sb.AppendLine("pullupcolor = " + Cs(s.PullColor) + "   # PULL UP warning color");
        sb.AppendLine("stallcolor = " + Cs(s.StallColor) + "   # STALL warning color");
        sb.AppendLine("outline = " + Bs(s.Outline) + "   # dark outline behind lines and text");
        sb.AppendLine("warnstall = " + Bs(s.WarnStall));
        sb.AppendLine("stallaoa = " + s.StallAoa.ToString(IC) + "   # degrees");
        sb.AppendLine("stallspeed = " + s.StallSpeed.ToString(IC) + "   # true airspeed in m/s, 0 = off");
        sb.AppendLine("warnground = " + Bs(s.WarnGround));
        sb.AppendLine("groundtime = " + s.GroundTime.ToString(IC) + "   # PULL UP when terrain or sea is closer than this many seconds along the flight path");
    }

    static float F(string s)
    {
        float value = float.Parse(s.Trim(), IC);
        if (float.IsNaN(value) || float.IsInfinity(value)) throw new FormatException("Invalid number");
        return value;
    }
    static bool B(string s) { s = s.Trim().ToLowerInvariant(); return s == "true" || s == "1" || s == "yes" || s == "on"; }
    static string Bs(bool b) { return b ? "true" : "false"; }
    static Color Col(string s) { return Cfg.Col(s); }
    static string Cs(Color c) { return string.Format(IC, "{0:0.###}, {1:0.###}, {2:0.###}, {3:0.###}", c.r, c.g, c.b, c.a); }

    const BindingFlags AnyInst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static object GetInst(PropertyInfo p, object o)
    {
        if (p == null || o == null) return null;
        try { return p.GetValue(o, null); } catch (Exception) { return null; }
    }

    static bool Alive(object o)
    {
        if (o == null) return false;
        var u = o as UnityEngine.Object;
        return !ReferenceEquals(u, null) ? u != null : true;
    }

    // SP2's F9 toggles Visible on the instance without setting UIHidden.
    static bool FlightUiHidden => FlightUIScript.UIHidden || FlightSceneScript.Instance?.FlightUI?.Visible == false;
    static bool GameMenuOpen() => GameUi.MenuOpen;

    // Units

    float spdF = 3.6f, altF = 1f, vsF = 1f;       // Display units for the active view profile.
    string spdU = "km/h", altU = "m", vsU = "m/s";
    bool vsWhole;
    float gameSpdF = 3.6f, gameAltF = 1f;         // Game settings used when units = game.
    string gameSpdU = "km/h", gameAltU = "m";
    float nextUnitCheck;

    void UpdateUnits()
    {
        if (Time.realtimeSinceStartup < nextUnitCheck) return;
        nextUnitCheck = Time.realtimeSinceStartup + 2f;
        ReadGameUnits();
        float sf, af;
        string su, au;
        UnitsFor(cfg.Units, out sf, out su, out af, out au);
        SetUnits(sf, su, af, au);
    }

    // Unit modes are game (0), metric (1), and aviation (2). The menu uses the profile being edited.
    void UnitsFor(int units, out float sf, out string su, out float af, out string au)
    {
        if (units == 1) { sf = 3.6f; su = "km/h"; af = 1f; au = "m"; }
        else if (units == 2) { sf = 1.943844f; su = "kt"; af = 3.28084f; au = "ft"; }
        else { sf = gameSpdF; su = gameSpdU; af = gameAltF; au = gameAltU; }
    }

    void ReadGameUnits()
    {

        var units = Assets.Scripts.Game.Instance.Settings.Gameplay.General.UnitSystem.Units;
        var speed = units[UnitType.Speed];
        var altitude = units[UnitType.ShortDistance];
        gameSpdF = (float)speed.Factor;
        gameSpdU = speed.Abbreviation.Trim();
        gameAltF = (float)altitude.Factor;
        gameAltU = altitude.Abbreviation.Trim();
    }

    void SetUnits(float sf, string su, float af, string au)
    {
        spdF = sf; spdU = su; altF = af; altU = au;
        VsUnits(af, au, out vsF, out vsU, out vsWhole);
    }

    // Use ft/min for altitude in feet. Otherwise use altitude units per second.
    static void VsUnits(float af, string au, out float vf, out string vu, out bool whole)
    {
        if (au.IndexOf("ft", StringComparison.OrdinalIgnoreCase) >= 0) { vf = af * 60f; vu = "fpm"; whole = true; }
        else { vf = af; vu = au + "/s"; whole = false; }
    }

    // Flight data

    const int GroundMask = 9441296;   // Match the terrain and water layers used by the game's AltitudeAgl raycast.
    const float FarDist = 5000f;

    AircraftScript ac;
    Transform cockpitT;
    bool cockpitView;
    bool haveData;
    Vector3 vel, cockpitPos;
    float tas, gsH, accel, alt, agl, aoa, aos, vs, heading;
    float gLoad = 1f;
    Vector3 lastVel;
    bool stall, pullUp;
    float lastTas = -1f;

    void Update()
    {
        UpdateExternalWeather();
        UpdateExternalGlitch();
        if (saveAt >= 0f && Time.realtimeSinceStartup >= saveAt) { saveAt = -1f; SaveConfig(); }

        if (saveAt < 0f && watcher != null && watcher.Changed()) { if (LoadConfig()) Show("cfg reloaded"); }
        GameUi.ReadVisibilityKey(common.KeyButton, common.KeyMenu, ref common.ShowButton);
        GameKeyboard.Update();

        if (!InLevel())
        {
            if (plannerScene != null || worldOpen || route.Points.Count > 0) ResetPlanner();
            if (ac != null || mapLevel != null) ClearMap();
            ClearIncoming();
            haveData = mapVisible = false;
            ac = null;
            mainCam = null;
            lastTas = -1f;
            return;
        }
        // Ignore shortcuts while typing or holding a modifier.
        if (!worldOpen && !Keys.Blocked())
        {
            if (Keys.Pressed(common.KeyHud)) { common.HudOn = !common.HudOn; Show(common.HudOn ? "HUD on" : "HUD off"); MarkDirty(); }
            if (Keys.Pressed(common.KeyMenu)) ToggleMenu();
        }
        if (worldOpen && GameUi.HiddenByButton) ClosePlanner();
        ReadFlightData();
        FindCameras();
        // Follow view changes, but keep the selected tab until the view changes again.
        int view = cockpitView ? 1 : 0;
        if (view != tabView) { tabView = view; menuTab = view; }
        UpdateUnits();
        if (haveData) UpdateWarnings();
        UpdateMap();
        UpdatePlanner();
    }

    static bool InLevel() => GameUi.InLevel;

    void ReadFlightData()
    {
        haveData = false;
        var current = FlightSceneScript.Instance.LocalPlayer?.Aircraft;
        if (!ReferenceEquals(current, ac))
        {
            route.Restart();
            ClearIncoming();
            ac = current;
            lastTas = -1f;
            accel = vs = 0f;
            gLoad = 1f;
            nextBounds = 0f;
        }
        if (ac == null || !ac.IsInitialized) return;
        try
        {
            var mc = ac.MainCockpit as Component;
            cockpitT = mc != null ? mc.transform : null;
            if (cockpitT == null) return;

            vel = ac.Velocity;
            Vector3 air = vel - ac.WindVelocity;
            tas = air.magnitude;
            gsH = new Vector2(vel.x, vel.z).magnitude;
            alt = ac.Altitude;
            agl = ac.AltitudeAgl;
            cockpitPos = cockpitT.position;
            Vector3 la = cockpitT.InverseTransformDirection(air);
            aoa = tas > 0.5f ? Mathf.Atan2(-la.y, la.z) * Mathf.Rad2Deg : 0f;
            aos = tas > 0.5f ? Mathf.Atan2(la.x, la.z) * Mathf.Rad2Deg : 0f;
            Vector3 f = cockpitT.forward;
            heading = Mathf.Repeat(Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg, 360f);
            haveData = true;
        }
        catch (Exception e)
        {
            Show("flight data error " + e.GetType().Name + ": " + e.Message);
            ac = null;
            return;
        }
    }

    // Sample speed changes, G and vertical speed on physics ticks to avoid zeros between updates.
    void FixedUpdate()
    {
        if (!haveData || !Alive(ac) || cockpitT == null) return;
        float dt = Time.fixedDeltaTime;
        if (dt <= 0f) return;
        Vector3 v;
        float t;
        try { v = ac.Velocity; t = (v - ac.WindVelocity).magnitude; }
        catch (Exception) { return; }
        if (lastTas >= 0f)   // The previous sample and lastVel are valid.
        {
            float raw = (t - lastTas) / dt;
            accel = Mathf.Lerp(accel, raw, 1f - Mathf.Exp(-dt / 0.35f));
            Vector3 a = (v - lastVel) / dt;
            float nz = Vector3.Dot(cockpitT.up, a - Physics.gravity) / 9.81f;
            gLoad = Mathf.Lerp(gLoad, nz, 1f - Mathf.Exp(-dt / 0.15f));
        }
        lastTas = t;
        lastVel = v;
        vs = Mathf.Lerp(vs, v.y, 1f - Mathf.Exp(-dt / 0.15f));
    }

    void UpdateWarnings()
    {
        bool airborne = agl > 3f;
        stall = cfg.WarnStall && airborne && tas > 5f &&
                (aoa > cfg.StallAoa || (cfg.StallSpeed > 0f && tas < cfg.StallSpeed));

        pullUp = false;
        float spd = vel.magnitude;
        if (!cfg.WarnGround || spd < 15f || agl < 1.5f) return;
        Vector3 dirV = vel / spd;
        float range = spd * cfg.GroundTime;
        float fpa = Mathf.Asin(Mathf.Clamp(dirV.y, -1f, 1f)) * Mathf.Rad2Deg;
        float tImpact = float.PositiveInfinity;
        bool steep = false;
        RaycastHit hit;
        if (Physics.Raycast(cockpitPos, dirV, out hit, range, GroundMask, QueryTriggerInteraction.Ignore))
        {
            tImpact = hit.distance / spd;
            steep = hit.normal.y < 0.75f;
        }
        // Water may have no collider. Compute sea level relative to the floating origin.
        float? sea = null;
        try { sea = GameWorld.Instance.FloatingOriginSeaLevel; } catch (Exception) { }
        if (sea.HasValue && vel.y < -0.1f)
        {
            float h = cockpitPos.y - sea.Value;
            if (h > 0f)
            {
                float t = h / -vel.y;
                if (t < tImpact) { tImpact = t; steep = false; }
            }
        }
        // Ignore shallow approaches such as a three-degree descent. Check steep terrain even in level flight.
        pullUp = tImpact < cfg.GroundTime && (fpa < -6f || steep);
    }

    Camera mainCam;
    void FindCameras()
    {
        var manager = CameraManagerScript.Instance;
        mainCam = haveData && manager != null ? manager.MainCamera : null;
        var view = manager != null ? manager.Controller : null;
        bool first = view != null && (view.IsFirstPerson || view is CockpitCameraController);
        if (first != cockpitView) nextUnitCheck = 0f;
        cockpitView = first;
    }

    // Use the aircraft center relative to the cockpit and its radius to set the depth behind the aircraft.
    Transform acRoot;
    Vector3 acCenterLocal;
    float acRadius = 20f;
    float nextBounds;

    void UpdateAircraftBounds()
    {
        if (cockpitT == null) return;
        if (Time.realtimeSinceStartup < nextBounds && acRoot == ac.transform) return;
        nextBounds = Time.realtimeSinceStartup + 1f;
        acRoot = ac.transform;
        bool any = false;
        Bounds b = new Bounds();
        foreach (var col in acRoot.GetComponentsInChildren<Collider>(false))
        {
            if (col == null || col.isTrigger || !col.enabled) continue;
            if (!any) { b = col.bounds; any = true; }
            else b.Encapsulate(col.bounds);
        }
        if (!any) { acCenterLocal = Vector3.zero; acRadius = 20f; return; }
        acCenterLocal = cockpitT.InverseTransformPoint(b.center);
        acRadius = Mathf.Min(b.extents.magnitude, 500f);
    }

    // Rendering

    struct Seg { public Vector2 A, B; public float W; public Color CA, CB; }
    struct Lbl { public Vector2 P; public string S; public int Size; public TextAnchor Anchor; public Color C; public float MaxWidth; public bool Far, Depth; }

    readonly List<Seg> farSegs = new List<Seg>(2048);   // Distant elements can be occluded by aircraft colliders.
    readonly List<Seg> topSegs = new List<Seg>(256);    // Always draw the flight path marker, columns and tapes in front.
    readonly List<Lbl> lbls = new List<Lbl>(160);
    Material matTop;
    GUIStyle textStyle;
    readonly GUIContent tmpContent = new GUIContent();
    float S, W, H;
    Vector2 fadeC;
    float fadeR;
    bool fadeActive;
    Camera projCam;
    Vector3 camPos, camFwd;

    int builtFrame = -1;
    bool occludeLabels;
    float depthD;

    bool HudVisible()
    {
        if (!common.HudOn || !haveData || cockpitT == null) return false;
        if (!cfg.Visible) return false;
        if (cfg.HideWithUi && (FlightUiHidden || GameUi.DialogOpen || GameMenuOpen())) return false;
        return true;
    }

    static Material MakeMat(CompareFunction zt)
    {
        Shader sh = Shader.Find("Hidden/Internal-Colored");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        if (sh == null) return null;
        var m = new Material(sh);
        m.hideFlags = HideFlags.HideAndDontSave;
        if (m.HasProperty("_SrcBlend")) m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
        if (m.HasProperty("_DstBlend")) m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
        if (m.HasProperty("_Cull")) m.SetInt("_Cull", (int)CullMode.Off);
        if (m.HasProperty("_ZWrite")) m.SetInt("_ZWrite", 0);
        if (m.HasProperty("_ZTest")) m.SetInt("_ZTest", (int)zt);
        return m;
    }

    bool EnsureMats()
    {
        if (matTop == null) matTop = MakeMat(CompareFunction.Always);
        return matTop != null;
    }

    internal void HudGUI()
    {
        if (worldOpen) return;
        if (InLevel() && mapVisible && MapButtonsActive()) MapInput();
        if (Event.current.type != EventType.Repaint) return;
        if (!InLevel()) return;
        if (builtFrame != Time.frameCount) BuildFrame();
        DrawSegsPixel(farSegs);
        if (mapVisible) DrawMapBackground();
        DrawSegsPixel(topSegs);
        DrawLabelsFlat();
    }

    void ClearFrame()
    {
        mapVisible = false;
        farSegs.Clear();
        topSegs.Clear();
        lbls.Clear();
        routeSegs.Clear();
        worldStrokeCount = 0;
        routeLabels.Clear();
    }

    void BuildFrame()
    {
        builtFrame = Time.frameCount;
        ClearFrame();
        if (mainCam == null || !HudVisible()) return;
        try { BuildHud(); }
        catch (Exception e) { Debug.LogException(e); Show("draw error " + e.GetType().Name + ": " + e.Message); ClearFrame(); }
    }

    void BuildHud()
    {
        projCam = mainCam;
        W = Screen.width;
        H = Screen.height;
        S = Mathf.Max(0.5f, H / 1080f) * cfg.HudScale;
        camPos = projCam.transform.position;
        camFwd = projCam.transform.forward;

        UpdateAircraftBounds();
        Vector3 center = cockpitT.TransformPoint(acCenterLocal);
        float z = Vector3.Dot(center - camPos, camFwd);
        depthD = Mathf.Max(z + acRadius + 0.5f, 0.5f);
        occludeLabels = cfg.DrawBehind && acRoot != null;

        // Center the fade on the projected cockpit position.
        fadeActive = false;
        if (cfg.Fade)
        {
            Vector3 sp = projCam.WorldToScreenPoint(cockpitPos);
            if (sp.z > 0f)
            {
                fadeC = new Vector2(sp.x, sp.y);
                fadeR = cfg.FadeRadius * H;
                fadeActive = true;
            }
        }

        Color c = cfg.Color;
        int available = (cfg.Ladder ? 1 : 0) | (cfg.Boresight ? 2 : 0) | (cfg.Fpm ? 4 : 0)
            | (cfg.SpeedColumn ? 8 : 0) | (cfg.AltColumn ? 16 : 0) | (cfg.HeadingTape ? 32 : 0);
        int live = available & ~(outageFrame == Time.frameCount ? InstrumentOutage(available, outageSeed, outageAge) : 0);
        if ((live & 1) != 0) BuildHorizonAndLadder(c);
        if ((live & 2) != 0) BuildBoresight(c);
        if ((live & 4) != 0) BuildFpm(c);
        if ((live & 8) != 0) BuildSpeedColumn(c);
        if (cfg.Fuel || cfg.Throttle || cfg.ActivationGroups) BuildAircraftStatus(c);
        if ((live & 16) != 0) BuildAltColumn(c);
        if ((live & 32) != 0) BuildHeadingTape(c);
        if (cfg.WeaponPanel || cfg.LockCircle) BuildWeapons(c);
        ClipInstruments();
        ClipFixedReadouts();
        if (cfg.Minimap) BuildMap(c);

        if (cfg.Incoming)
        {
            BuildIncoming();
            if (ac.TargetingSystem != null) MirrorWarning(ac.TargetingSystem.CurrentWarningState);
        }
        if (occludeLabels) ClipAircraft(farSegs);
        BuildRoute();
        ApplyExternalGlitch();
        BuildWarnings();
    }

    // Sample only the distant lines at HUD pixel resolution near the player.
    readonly List<Seg> clipped = new List<Seg>(2048);
    void ClipAircraft(List<Seg> lines)
    {
        clipped.Clear();
        foreach (var line in lines)
        {
            if (Mathf.Max(line.A.x, line.B.x) < 0f || Mathf.Min(line.A.x, line.B.x) > W ||
                Mathf.Max(line.A.y, line.B.y) < 0f || Mathf.Min(line.A.y, line.B.y) > H) continue;
            var delta = line.B - line.A;
            int steps = Mathf.Clamp(Mathf.CeilToInt(delta.magnitude / (8f * S)), 1, 96);
            int start = -1;
            for (int n = 0; n <= steps; ++n)
            {
                bool visible = n < steps && !LabelBehindAircraft(line.A + delta * ((n + 0.5f) / steps));
                if (visible && start < 0) start = n;
                if (visible || start < 0) continue;
                var part = line;
                float a = (float)start / steps, b = (float)n / steps;
                part.A = line.A + delta * a;
                part.B = line.A + delta * b;
                part.CA = Color.Lerp(line.CA, line.CB, a);
                part.CB = Color.Lerp(line.CA, line.CB, b);
                clipped.Add(part);
                start = -1;
            }
        }
        lines.Clear();
        lines.AddRange(clipped);
    }

    // Projection

    bool Proj(Vector3 dir, float minZ, out Vector2 p)
    {
        p = Vector2.zero;
        if (Vector3.Dot(dir, camFwd) < minZ) return false;
        Vector3 sp = projCam.WorldToScreenPoint(camPos + dir * FarDist);
        if (sp.z <= 0f) return false;
        p = new Vector2(sp.x, sp.y);
        return true;
    }

    static Vector3 DirAE(float azDeg, float elDeg)
    {
        float az = azDeg * Mathf.Deg2Rad, el = elDeg * Mathf.Deg2Rad;
        float ce = Mathf.Cos(el);
        return new Vector3(Mathf.Sin(az) * ce, Mathf.Sin(el), Mathf.Cos(az) * ce);
    }

    // Combine the aircraft fade with exclusion zones around game UI.
    float FarAlpha(Vector2 p)
    {
        float a = 1f;
        if (fadeActive)
        {
            float d = Vector2.Distance(p, fadeC);
            float t = Mathf.InverseLerp(fadeR * 0.55f, fadeR, d);
            t = t * t * (3f - 2f * t);
            a *= Mathf.Lerp(cfg.FadeAlpha, 1f, t);
        }
        if (cfg.FadeEdges) a *= EdgeAlpha(p);
        return a;
    }

    float EdgeAlpha(Vector2 p)
    {
        float edge = Mathf.Min(p.x, W - p.x);
        return Mathf.Clamp01((edge - W * 0.035f) / (W * 0.04f));
    }

    // Line batching

    void Line(Vector2 a, Vector2 b, float w, Color c, bool far)
    {
        Color ca = c, cb = c;
        if (far) { ca.a *= FarAlpha(a); cb.a *= FarAlpha(b); }
        if (ca.a <= 0.003f && cb.a <= 0.003f) return;
        (far ? farSegs : topSegs).Add(new Seg { A = a, B = b, W = w, CA = ca, CB = cb });
    }

    // Join two distant directions only when both project onto the screen.
    void FarLine(Vector3 d0, Vector3 d1, float w, Color c, float minZ)
    {
        Vector2 a, b;
        if (Proj(d0, minZ, out a) && Proj(d1, minZ, out b)) Line(a, b, w, c, true);
    }

    // Draw a filled octagon from two squares, one rotated 45 degrees. Quad extends each end by half the line width.
    void Dot(Vector2 p, float size, Color c, bool far)
    {
        const float e = 0.005f;
        Line(p - new Vector2(e, 0f), p + new Vector2(e, 0f), size, c, far);
        Line(p - new Vector2(e, e), p + new Vector2(e, e), size, c, far);
    }

    static readonly Vector2[] smallCircle = UnitCircle(16);
    static readonly Vector2[] largeCircle = UnitCircle(96);

    static Vector2[] UnitCircle(int count)
    {
        var points = new Vector2[count + 1];
        for (int i = 0; i < count; i++)
        {
            float angle = i * Mathf.PI * 2f / count;
            points[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        }
        points[count] = points[0];
        return points;
    }

    void Circle(Vector2 p, float r, float w, Color c, bool far, bool dashed, bool large = false)
    {
        var points = large ? largeCircle : smallCircle;
        for (int i = 0; i < points.Length - 1; i += dashed ? 2 : 1)
            Line(p + points[i] * r, p + points[i + 1] * r, w, c, far);
    }

    void Label(Vector2 p, string s, int size, TextAnchor anchor, Color c, bool far, float maxWidth = 0f)
    {
        if (far)
        {
            c.a *= FarAlpha(p);
            if (common.ClassicText && c.a > 0.01f && occludeLabels && LabelBehindAircraft(p)) return;
        }
        if (c.a <= 0.01f) return;
        lbls.Add(new Lbl { P = p, S = s, Size = size, Anchor = anchor, C = c, MaxWidth = maxWidth, Far = far });
    }

    // Hide a distant element when the camera ray at that pixel first intersects an aircraft collider.
    bool LabelBehindAircraft(Vector2 p)
    {
        Vector3 dir = projCam.ScreenPointToRay(new Vector3(p.x, p.y, 0f)).direction;
        RaycastHit hit;
        if (!Physics.Raycast(camPos, dir, out hit, depthD / Mathf.Max(0.05f, Vector3.Dot(dir, camFwd)) + 1f, ~0, QueryTriggerInteraction.Ignore)) return false;
        return hit.transform != null && hit.transform.IsChildOf(acRoot);
    }

    // Convert top-origin GUI coordinates to bottom-origin GL coordinates.
    Vector2 G(float x, float yTop) { return new Vector2(x, H - yTop); }

    void Box(float x0, float yTop0, float x1, float yTop1, float w, Color c)
    {
        Vector2 a = G(x0, yTop0), b = G(x1, yTop0), d = G(x1, yTop1), e = G(x0, yTop1);
        Line(a, b, w, c, false); Line(b, d, w, c, false); Line(d, e, w, c, false); Line(e, a, w, c, false);
    }

    void DrawSegsPixel(List<Seg> list)
    {
        if (list.Count == 0 || !EnsureMats()) return;

        matTop.SetPass(0);
        GL.PushMatrix();
        GL.LoadPixelMatrix(0f, W, 0f, H);
        EmitSegs(list);
        GL.PopMatrix();
    }

    void EmitSegs(List<Seg> list)
    {
        GL.Begin(GL.QUADS);
        if (cfg.Outline)
        {
            float o = Mathf.Max(1f, 1.2f * S);
            for (int i = 0; i < list.Count; i++)
            {
                var s = list[i];
                Quad(s.A, s.B, s.W + 2f * o, new Color(0f, 0f, 0f, s.CA.a * 0.55f), new Color(0f, 0f, 0f, s.CB.a * 0.55f));
            }
        }
        for (int i = 0; i < list.Count; i++)
        {
            var s = list[i];
            Quad(s.A, s.B, s.W, s.CA, s.CB);
        }
        GL.End();
    }

    static void V(float x, float y) => GL.Vertex3(x, y, 0f);

    void Quad(Vector2 a, Vector2 b, float w, Color ca, Color cb)
    {
        Vector2 d = b - a;
        float len = d.magnitude;
        if (len < 0.001f) return;
        d /= len;
        float h = w * 0.5f;
        Vector2 n = new Vector2(-d.y, d.x) * h;
        Vector2 a2 = a - d * h, b2 = b + d * h;
        GL.Color(ca);
        V(a2.x - n.x, a2.y - n.y);
        V(a2.x + n.x, a2.y + n.y);
        GL.Color(cb);
        V(b2.x + n.x, b2.y + n.y);
        V(b2.x - n.x, b2.y - n.y);
    }

    // Truncate names in fixed-width cells, but keep all digits visible.
    void FitCell(Lbl label)
    {
        float width = textStyle.CalcSize(tmpContent).x;
        if (width <= label.MaxWidth) return;
        int minSize = label.Anchor == TextAnchor.MiddleLeft ? Mathf.CeilToInt(label.Size * 0.8f) : 1;
        textStyle.fontSize = Mathf.Max(minSize, Mathf.FloorToInt(label.Size * label.MaxWidth / width));
        while (textStyle.fontSize > minSize && textStyle.CalcSize(tmpContent).x > label.MaxWidth)
            textStyle.fontSize--;
        int end = label.S.Length;
        while (end > 0 && textStyle.CalcSize(tmpContent).x > label.MaxWidth)
        {
            end--;
            if (end > 0 && char.IsHighSurrogate(label.S[end - 1])) end--;
            tmpContent.text = label.S.Substring(0, end) + "...";
        }
    }

    void FlushLabels()
    {
        if (lbls.Count == 0) return;
        if (textStyle == null)
        {
            textStyle = new GUIStyle(GUI.skin.label);
            textStyle.wordWrap = false;
            textStyle.clipping = TextClipping.Overflow;
            textStyle.padding = new RectOffset(0, 0, 0, 0);
            textStyle.margin = new RectOffset(0, 0, 0, 0);
            textStyle.fontStyle = FontStyle.Bold;
        }
        Matrix4x4 old = GUI.matrix;
        GUI.matrix = Matrix4x4.identity;
        Color oldColor = GUI.color;
        GUI.color = Color.white;
        float o = Mathf.Max(1f, Mathf.Round(1.2f * S));
        for (int i = 0; i < lbls.Count; i++)
        {
            var l = lbls[i];
            if (l.Far && mapVisible && map.Contains(l.P, -l.Size)) continue;
            textStyle.fontSize = l.Size;
            textStyle.alignment = l.Anchor;
            tmpContent.text = l.S;
            if (l.MaxWidth > 0f) FitCell(l);
            float h = l.Size * 1.7f, w = 600f;
            float x = l.P.x, y = H - l.P.y;
            Rect r;
            switch (l.Anchor)
            {
                case TextAnchor.MiddleLeft: r = new Rect(x, y - h * 0.5f, w, h); break;
                case TextAnchor.MiddleRight: r = new Rect(x - w, y - h * 0.5f, w, h); break;
                default: r = new Rect(x - w * 0.5f, y - h * 0.5f, w, h); break;
            }
            if (cfg.Outline)
            {
                textStyle.normal.textColor = new Color(0f, 0f, 0f, l.C.a * 0.7f);
                GUI.Label(new Rect(r.x - o, r.y, r.width, r.height), tmpContent, textStyle);
                GUI.Label(new Rect(r.x + o, r.y, r.width, r.height), tmpContent, textStyle);
                GUI.Label(new Rect(r.x, r.y - o, r.width, r.height), tmpContent, textStyle);
                GUI.Label(new Rect(r.x, r.y + o, r.width, r.height), tmpContent, textStyle);
            }
            textStyle.normal.textColor = l.C;
            GUI.Label(r, tmpContent, textStyle);
        }
        GUI.color = oldColor;
        GUI.matrix = old;
    }

    // Horizon ring, compass and pitch ladder

    void BuildHorizonAndLadder(Color c)
    {
        float wRing = 2.2f * S, wBar = 1.8f * S;
        // Apply the same UI exclusion zones to the horizon and its ticks.
        Vector3 prev = DirAE(0f, 0f);
        for (int az = 1; az <= 360; az++)
        {
            Vector3 d = DirAE(az, 0f);
            FarLine(prev, d, wRing, c, 0.02f);
            prev = d;
        }

        int small = Mathf.RoundToInt(13f * S);
        if (cfg.Compass)
        {
            for (int az = 0; az < 360; az += 10)
            {
                bool major = az % 30 == 0;
                FarLine(DirAE(az, 0f), DirAE(az, major ? 1.1f : 0.6f), wBar, c, 0.05f);
                if (!major) continue;
                Vector2 p;
                if (Proj(DirAE(az, 2.0f), 0.15f, out p)) Label(p, CompassName(az), small, TextAnchor.MiddleCenter, c, true);
            }
        }

        // Center constant-width great-circle arcs on the heading, perpendicular to the meridian.
        float step = Mathf.Max(5f, cfg.LadderStep);
        float hdg = heading;
        Vector3 right = new Vector3(Mathf.Cos(hdg * Mathf.Deg2Rad), 0f, -Mathf.Sin(hdg * Mathf.Deg2Rad));
        const float half = 5f, gap = 1.5f, tick = 0.8f, labelOff = 1.9f;
        for (float p = step; p < 90f - 0.01f; p += step)
        {
            for (int sgn = -1; sgn <= 1; sgn += 2)
            {
                float pitch = p * sgn;
                Vector3 center = DirAE(hdg, pitch);
                if (Vector3.Dot(center, camFwd) < 0.1f) continue;
                bool dashed = sgn < 0;
                for (int side = -1; side <= 1; side += 2)
                {
                    const int pieces = 6;
                    for (int i = 0; i < pieces; i++)
                    {
                        if (dashed && (i % 2 == 1)) continue;
                        float t0 = gap + (half - gap) * i / pieces;
                        float t1 = gap + (half - gap) * (i + 1) / pieces;
                        FarLine(Arc(center, right, side * t0), Arc(center, right, side * t1), wBar, c, 0.05f);
                    }
                    // Point the end ticks toward the horizon.
                    Vector3 end = Arc(center, right, side * half);
                    FarLine(end, TowardHorizon(end, sgn, tick), wBar, c, 0.05f);
                    Vector2 lp;
                    if (Proj(Arc(center, right, side * (half + labelOff)), 0.1f, out lp))
                        Label(lp, pitch.ToString("0", IC), small, TextAnchor.MiddleCenter, c, true);
                }
            }
        }

        // Mark the zenith and nadir with a dot and a circle. Dash the nadir circle.
        for (int sgn = -1; sgn <= 1; sgn += 2)
        {
            Vector2 zp;
            if (!Proj(new Vector3(0f, sgn, 0f), 0.1f, out zp)) continue;
            Dot(zp, 6f * S, c, true);
            Circle(zp, 11f * S, wBar, c, true, sgn < 0);
        }
    }

    static Vector3 Arc(Vector3 center, Vector3 right, float deg)
    {
        float r = deg * Mathf.Deg2Rad;
        return center * Mathf.Cos(r) + right * Mathf.Sin(r);
    }

    // Tilt d toward the horizon by deg degrees. Positive sgn tilts an upper bar down.
    static Vector3 TowardHorizon(Vector3 d, int sgn, float deg)
    {
        Vector3 up = Vector3.up - d * Vector3.Dot(Vector3.up, d);
        if (up.sqrMagnitude < 1e-6f) return d;
        up.Normalize();
        float r = deg * Mathf.Deg2Rad;
        return d * Mathf.Cos(r) - up * (sgn * Mathf.Sin(r));
    }

    static string CompassName(int az)
    {
        switch (az)
        {
            case 0: return "N";
            case 90: return "E";
            case 180: return "S";
            case 270: return "W";
        }
        return (az / 10).ToString("00", IC);
    }

    // Boresight and flight path marker

    // In external view, follow the local constant-pitch tangent through the projected point p.
    // Use screen horizontal in cockpit view and fall back to aircraft heading for a vertical direction.
    Vector2 LevelRight(Vector3 dir, Vector2 p)
    {
        if (cockpitView) return Vector2.right;
        Vector3 tangent = Vector3.Cross(Vector3.up, dir);
        if (tangent.sqrMagnitude < 1e-6f) tangent = DirAE(heading + 90f, 0f);
        Vector2 tip;
        if (Proj(dir + tangent.normalized * 0.01f, 0.001f, out tip) && (tip - p).sqrMagnitude > 1e-6f)
            return (tip - p).normalized;
        return Vector2.right;
    }

    void BuildBoresight(Color c)
    {
        Vector3 dir = cockpitT.forward;
        Vector2 p;
        if (!Proj(dir, 0.05f, out p)) return;
        Vector2 right = LevelRight(dir, p), up = new Vector2(-right.y, right.x);
        float w = 2f * S, g = 4f * S, l = 13f * S;
        Line(p + right * g, p + right * l, w, c, true);
        Line(p - right * g, p - right * l, w, c, true);
        Line(p + up * g, p + up * l, w, c, true);
        Line(p - up * g, p - up * l, w, c, true);
    }

    void BuildFpm(Color c)
    {
        float spd = vel.magnitude;
        if (spd < 2f) return;
        Vector3 dir = vel / spd;
        Vector2 p;
        if (!Proj(dir, 0.05f, out p)) return;
        if (cfg.FadeEdges)
        {
            c.a *= EdgeAlpha(p);
            if (c.a <= 0.003f) return;
        }
        float w = 2f * S, r = 7f * S;
        Circle(p, r, w, c, false, false);
        Vector2 right = LevelRight(dir, p), up = new Vector2(-right.y, right.x);
        Line(p + right * r, p + right * (r + 11f * S), w, c, false);
        Line(p - right * r, p - right * (r + 11f * S), w, c, false);
        Line(p + up * r, p + up * (r + 7f * S), w, c, false);
    }

    // Fixed columns

    float LeftColumnX => W * 0.5f - H * cfg.ColSpread;
    static readonly string[] GroupDigits = { "1", "2", "3", "4", "5", "6", "7", "8" };
    static readonly string[] PercentText = MakePercentText();

    static string[] MakePercentText()
    {
        var values = new string[101];
        for (int i = 0; i < values.Length; i++) values[i] = i.ToString(CultureInfo.InvariantCulture) + "%";
        return values;
    }

    void BuildAircraftStatus(Color c)
    {
        if (!Alive(ac)) return;
        var controls = ac.Controls;
        int groups = controls == null ? -1 : 0;
        if (cfg.ActivationGroups && controls != null)
            for (int i = 0; i < GroupDigits.Length; i++)
                if (controls.GetActivationState(i + 1)) groups |= 1 << i;

        // Match InstrumentData by keeping initial tank capacity as the denominator.
        float capacity = cfg.Fuel && ac.FuelCapacity > 0f ? ac.InitialFuelCapacity : 0f;
        float fuel = capacity > 0f ? ac.Fuel / capacity : 0f;
        DrawAircraftStatus(c, fuel, controls != null ? controls.Throttle : -1f, groups);
    }

    void DrawAircraftStatus(Color c, float fuel, float throttle, int groups)
    {
        // Reserve space for three rows above TAS even with a high column position and large scale.
        float s = Mathf.Min(S, ColumnY / 116f);
        float x = Mathf.Max(LeftColumnX, 155f * s);
        int small = Mathf.RoundToInt(13f * s), med = Mathf.RoundToInt(17f * s);
        Color dim = c;
        dim.a *= 0.38f;
        void Gauge(string name, float rowY, float fraction, int percent)
        {
            Label(G(x - 112f * s, rowY), name, small, TextAnchor.MiddleRight, c, false);
            Label(G(x - 8f * s, rowY), percent < 0 ? "--" : PercentText[percent], med, TextAnchor.MiddleRight, c, false);
            Vector2 start = G(x - 103f * s, rowY);
            Vector2 span = Vector2.right * (42f * s);
            Line(start, start + span, 2f * s, dim, false);
            if (fraction > 0f) Line(start, start + span * fraction, 3f * s, c, false);
        }
        float y = ColumnY - 45f * s;
        if (cfg.Throttle)
        {
            float t = Mathf.Clamp01(throttle);
            Gauge("THR", y, t, throttle >= 0f ? (int)(t * 100f) : -1);
            y -= 27f * s;
        }
        if (cfg.Fuel)
        {
            // The stock gauge rounds fuel up by one except when the tank is nearly empty.
            float f = Mathf.Clamp01(fuel);
            float value = f * 100f + 1f;
            Gauge("FUEL", y, f, value > 1.005f ? Mathf.Min(100, (int)value) : 0);
            y -= 29f * s;
        }
        if (!cfg.ActivationGroups) return;
        Label(G(x - 112f * s, y), "AG", small, TextAnchor.MiddleRight, c, false);
        if (groups < 0)
        {
            Label(G(x - 8f * s, y), "--", med, TextAnchor.MiddleRight, c, false);
            return;
        }
        for (int i = 0; i < GroupDigits.Length; i++)
        {
            float cx = x - (97.5f - i * 13f) * s;
            bool active = (groups & (1 << i)) != 0;
            if (active) Box(cx - 5.5f * s, y - 8f * s, cx + 5.5f * s, y + 8f * s, 1.1f * s, c);
            Label(G(cx, y), GroupDigits[i], small, TextAnchor.MiddleCenter, active ? c : dim, false);
        }
    }

    void BuildSpeedColumn(Color c)
    {
        float xl = LeftColumnX, y0 = ColumnY;
        int big = Mathf.RoundToInt(22f * S), med = Mathf.RoundToInt(17f * S), small = Mathf.RoundToInt(13f * S);
        float bw = 104f * S, bh = 17f * S, w = 1.6f * S;
        Box(xl - bw, y0 - bh, xl, y0 + bh, w, c);
        Label(G(xl - 8f * S, y0), (tas * spdF).ToString("0", IC), big, TextAnchor.MiddleRight, c, false);
        Label(G(xl - bw - 8f * S, y0), "TAS", small, TextAnchor.MiddleRight, c, false);
        Label(G(xl - 8f * S, y0 + 28f * S), spdU, small, TextAnchor.MiddleRight, c, false);
        float y1 = y0 + 56f * S, row = 27f * S;
        Label(G(xl - 8f * S, y1), (gsH * spdF).ToString("0", IC), med, TextAnchor.MiddleRight, c, false);
        Label(G(xl - bw - 8f * S, y1), "GS", small, TextAnchor.MiddleRight, c, false);
        float acc = accel * spdF;
        Label(G(xl - 8f * S, y1 + row), acc.ToString("+0.0;-0.0;0.0", IC) + "/s", med, TextAnchor.MiddleRight, c, false);
        Label(G(xl - bw - 8f * S, y1 + row), "ACC", small, TextAnchor.MiddleRight, c, false);
        Label(G(xl - 8f * S, y1 + 2f * row), gLoad.ToString("0.0", IC), med, TextAnchor.MiddleRight, c, false);
        Label(G(xl - bw - 8f * S, y1 + 2f * row), "G", small, TextAnchor.MiddleRight, c, false);
    }

    float RightColumnX => W * 0.5f + H * cfg.ColSpread;
    float ColumnY => H * cfg.ColY;
    float AltBoxWidth => 118f * S;
    float RightValueX => RightColumnX + AltBoxWidth - 8f * S;

    void BuildAltColumn(Color c)
    {
        float xr = RightColumnX, y0 = ColumnY;
        int big = Mathf.RoundToInt(22f * S), med = Mathf.RoundToInt(17f * S), small = Mathf.RoundToInt(13f * S);
        float bw = AltBoxWidth, bh = 17f * S, w = 1.6f * S;
        Box(xr, y0 - bh, xr + bw, y0 + bh, w, c);
        Label(G(RightValueX, y0), (alt * altF).ToString("#,##0", IC), big, TextAnchor.MiddleRight, c, false);
        Label(G(xr + bw + 8f * S, y0), "ALT", small, TextAnchor.MiddleLeft, c, false);
        Label(G(xr + bw - 8f * S, y0 + 28f * S), altU, small, TextAnchor.MiddleRight, c, false);
        // Align GS/AOA, ACC/AOS and G/V-S. Keep intermittent radio altitude last so the other rows stay fixed.
        float y = y0 + 56f * S, row = 27f * S;
        string aoaText = tas > 5f ? aoa.ToString("0.0", IC) + "°" : "--";
        Label(G(xr + bw - 8f * S, y), aoaText, med, TextAnchor.MiddleRight, c, false);
        Label(G(xr + bw + 8f * S, y), "AOA", small, TextAnchor.MiddleLeft, c, false);
        y += row;
        string aosText = tas > 5f ? aos.ToString("0.0", IC) + "°" : "--";
        Label(G(xr + bw - 8f * S, y), aosText, med, TextAnchor.MiddleRight, c, false);
        Label(G(xr + bw + 8f * S, y), "AOS", small, TextAnchor.MiddleLeft, c, false);
        y += row;
        float v = vs * vsF;
        string vsText = vsWhole ? v.ToString("+#,##0;-#,##0;0", IC) : v.ToString("+0.0;-0.0;0.0", IC);
        Label(G(xr + bw - 8f * S, y), vsText, med, TextAnchor.MiddleRight, c, false);
        Label(G(xr + bw + 8f * S, y), "V/S " + vsU, small, TextAnchor.MiddleLeft, c, false);
        y += row;
        // Show radio altitude only below about 750 m or 2,500 ft.
        if (agl < 750f && agl < alt - 1f)
        {
            Label(G(xr + bw - 8f * S, y), (agl * altF).ToString("#,##0", IC), med, TextAnchor.MiddleRight, c, false);
            Label(G(xr + bw + 8f * S, y), "R", small, TextAnchor.MiddleLeft, c, false);
        }
    }

    void BuildHeadingTape(Color c)
    {
        float cx = W * 0.5f, yb = H * cfg.TapeY;
        float halfW = 0.22f * H * Mathf.Clamp(cfg.HudScale, 0.7f, 1.5f), span = 30f, ppd = halfW / span;
        float w = 1.6f * S;
        int small = Mathf.RoundToInt(13f * S), med = Mathf.RoundToInt(17f * S);
        Line(G(cx - halfW, yb), G(cx + halfW, yb), w, c, false);
        int first = Mathf.CeilToInt((heading - span) / 5f) * 5;
        for (int d = first; d <= heading + span; d += 5)
        {
            float dx = (d - heading) * ppd;
            float edge = Mathf.Abs(dx) / halfW;
            Color cc = c;
            cc.a *= 1f - Mathf.Clamp01((edge - 0.75f) / 0.25f);
            if (cc.a <= 0.01f) continue;
            int az = (int)Mathf.Repeat(d, 360f);
            bool major = az % 10 == 0;
            Line(G(cx + dx, yb), G(cx + dx, yb - (major ? 11f : 6f) * S), w, cc, false);
            if (major)
            {
                string t = az % 90 == 0 ? CompassName(az) : az.ToString("000", IC);
                Label(G(cx + dx, yb - 22f * S), t, small, TextAnchor.MiddleCenter, cc, false);
            }
        }
        // Mark current heading with an upward chevron and a numeric box.
        Line(G(cx - 6f * S, yb + 10f * S), G(cx, yb + 3f * S), w, c, false);
        Line(G(cx, yb + 3f * S), G(cx + 6f * S, yb + 10f * S), w, c, false);
        Box(cx - 30f * S, yb + 12f * S, cx + 30f * S, yb + 38f * S, w, c);
        int hd = Mathf.RoundToInt(heading) % 360;
        Label(G(cx, yb + 25f * S), hd.ToString("000", IC), med, TextAnchor.MiddleCenter, c, false);
    }

    // Warnings

    // Weather advisories are refreshed each frame, independently of CRT interference.
    static int outageFrame = -1, outageSeed;
    static float outageAge;

    public static void SetInstrumentOutage(int seed, float seconds)
    {
        outageFrame = Time.frameCount;
        outageSeed = seed;
        outageAge = seconds;
    }

    // A single selection per strike. The second channel recovers first.
    public static int InstrumentOutage(int available, int seed, float age)
    {
        if (!(age >= 0f && age < 3.2f)) return 0;
        int start = (int)((uint)seed % 6u);
        int selected = 0;
        for (int i = 0; i < 6; i++)
        {
            int channel = 1 << ((i + start) % 6);
            if ((available & channel) == 0) continue;
            if (selected != 0) return selected | channel;
            selected = channel;
            if ((seed & 8) == 0 || age >= 1.8f) break;
        }
        return selected;
    }

    static int lightningPhase, lightningFrame = -1, lightningDrawnFrame = -1;
    public static void SetLightningAlert(int phase)
    {
        lightningPhase = phase;
        lightningFrame = Time.frameCount;
    }

    public static bool IsLightningAlertHandled
    {
        get { return lightningDrawnFrame == Time.frameCount; }
    }

    void BuildWarnings()
    {
        int phase = lightningFrame == Time.frameCount ? lightningPhase : 0;
        if (phase != 0) lightningDrawnFrame = Time.frameCount;
        bool fault = StrikeActive;
        bool showPull = fault ? (faultMask & 1) != 0 : pullUp;
        bool showStall = fault ? (faultMask & 2) != 0 : stall;
        if (!showPull && !showStall && phase == 0) return;
        // Keep short weather warnings visible on the first frame.
        bool on = Mathf.Repeat(Time.realtimeSinceStartup, 0.5f) < 0.35f;
        float cx = W * 0.5f, y = H * cfg.TapeY + 80f * S;
        int big = Mathf.RoundToInt(30f * S);
        if (fault)
        {
            DrawWarningFault(G(cx, y), big, showPull, showStall);
            y += 70f * S; // Keep the lightning annunciator steady.
        }
        else
        {
            if (showPull)
            {
                if (on) Label(G(cx, y), "PULL UP", big, TextAnchor.MiddleCenter, cfg.PullColor, false);
                y += 40f * S;
            }
            if (showStall)
            {
                if (on) Label(G(cx, y), "STALL", big, TextAnchor.MiddleCenter, cfg.StallColor, false);
                y += 40f * S;
            }
        }
        if (phase != 0)
        {
            Color ink = phase == 1 ? cfg.StallColor : cfg.PullColor;
            if (!on) ink.a *= 0.65f;
            Label(G(cx, y), phase == 1 ? "STATIC CHARGE" : "LIGHTNING STRIKE", big, TextAnchor.MiddleCenter, ink, false);
        }
    }

    // HUD button and menu

    readonly ModWindow win = new ModWindow(0x464855, "Flight HUD " + Version);
    readonly ScreenButton btn = new ScreenButton(1);   // Use button slot 1. ViewDistance occupies slot 0.
    readonly PointerBlocker blocker = new PointerBlocker("FlightHud", 4);
    Rect menuOpenRect, buttonRect;
    float drawnScale = 1f;
    static bool foldElements = false, foldFade = false, foldLayout = false, foldColor = true, foldWarn = false, foldAdvanced = false;
    static readonly float[] LadderSteps = { 5f, 10f, 15f, 20f };
    static readonly Color[] Swatches =
    {
        new Color(0.35f, 1f, 0.45f), new Color(0.22f, 0.91f, 1f), Color.white, new Color(1f, 0.92f, 0.2f),
        new Color(1f, 0.75f, 0.15f), new Color(1f, 0.25f, 0.2f), new Color(1f, 0.3f, 1f)
    };
    static int colorTarget;   // 0 HUD, 1 PULL UP, 2 STALL

    // Tab 0 is external and tab 1 is cockpit. Mark the active view with "(now)".
    int menuTab, tabView = -1;
    static readonly string[] TabNames = { "Third person", "First person" };
    static readonly string[] TabNamesExternal = { "Third person (now)", "First person" };
    static readonly string[] TabNamesCockpit = { "Third person", "First person (now)" };
    Settings MenuProfile { get { return menuTab == 1 ? cockpit : external; } }

    // GUILayout.Window treats the supplied height as a minimum. Reset it on the next layout after folding a section.
    int menuFoldSig = -1;
    bool shrinkMenu;

    float UiScale { get { return Ui.Scale(common.UiScale); } }

    void ToggleMenu()
    {
        win.Toggle();
        if (!win.Open) FlushSave();
    }

    void OnGUI()
    {
        GUI.depth = -10;
        float s = UiScale;
        drawnScale = s;
        menuOpenRect = buttonRect = new Rect();
        if (worldOpen)
        {
            // The aircraft can unload between Update and the last GUI repaint.
            if (!InLevel() || ac == null || !haveData)
            {
                ClosePlanner();
                return;
            }
            GUI.depth = -200;
            DrawPlanner();
            return;
        }
        if (GameUi.HideModUi) return;
        DrawMenuGUI();
        toast.Draw(s);
    }

    void DrawMenuGUI()
    {
        float s = UiScale;
        Matrix4x4 oldMatrix = Ui.PushScale(s);
        float w = Screen.width / s, h = Screen.height / s;
        if (common.ShowButton)
        {
            btn.Pos = common.ButtonPos;
            int r = btn.Draw("HUD", common.HudOn, win.Open, w, h);
            common.ButtonPos = btn.Pos;   // The position changes while dragging.
            if (r == ScreenButton.Clicked) ToggleMenu();
            else if (r == ScreenButton.Moved) MarkDirty();
            buttonRect = btn.Rect;
        }
        if (shrinkMenu && Event.current.type == EventType.Layout) { shrinkMenu = false; win.Rect.height = 10f; }
        menuOpenRect = win.Draw(DrawMenuWindow, common.ShowButton ? btn.Rect : new Rect(), new Vector2(Mathf.Round(w * 0.5f - Ui.WindowWidth * 0.5f), 60f), w, h);
        GUI.matrix = oldMatrix;
    }

    // Queue a save when the shared toggle changes.
    bool Toggle(bool v, string label)
    {
        if (Ui.Toggle(ref v, label)) MarkDirty();
        return v;
    }

    void DrawMenuWindow(int id)
    {
        common.HudOn = Toggle(common.HudOn, "HUD on (" + Keys.Label(common.KeyHud) + ")");
        int tab = menuTab;
        if (Ui.Choice(null, ref tab, !haveData ? TabNames : cockpitView ? TabNamesCockpit : TabNamesExternal))
        {
            menuTab = tab;
            GUI.FocusControl(null);
        }
        var s = MenuProfile;
        s.Visible = Toggle(s.Visible, menuTab == 1 ? "Show HUD in first-person view" : "Show HUD in third-person view");
        s.HideFtLabels = Toggle(s.HideFtLabels, "Hide aircraft FT labels with HUD");
        s.HideWithUi = Toggle(s.HideWithUi, "Hide in screenshot mode / game menu");
        s.DrawBehind = Toggle(s.DrawBehind, "Lines behind the aircraft (off = on top)");
        int units = s.Units;
        if (Ui.Choice("Units", ref units, new[] { "Game", "Metric", "Aviation" })) { s.Units = units; nextUnitCheck = 0f; MarkDirty(); }
        float mSpdF, mAltF, mVsF;
        string mSpdU, mAltU, mVsU;
        bool mVsWhole;
        UnitsFor(s.Units, out mSpdF, out mSpdU, out mAltF, out mAltU);
        VsUnits(mAltF, mAltU, out mVsF, out mVsU, out mVsWhole);
        GUILayout.Label("  " + mSpdU + ", " + mAltU + ", " + mVsU);

        if (Ui.Fold(ref foldElements, "Elements"))
        {
            s.Ladder = Toggle(s.Ladder, "Horizon and pitch ladder");
            s.Compass = Toggle(s.Compass, "Compass marks on horizon");
            s.Boresight = Toggle(s.Boresight, "Boresight (nose)");
            s.Fpm = Toggle(s.Fpm, "Flight path marker");
            s.SpeedColumn = Toggle(s.SpeedColumn, "Speed column (left)");
            s.Throttle = Toggle(s.Throttle, "Throttle (THR)");
            s.Fuel = Toggle(s.Fuel, "Fuel remaining (FUEL)");
            s.ActivationGroups = Toggle(s.ActivationGroups, "Activation groups (AG 1-8)");
            s.AltColumn = Toggle(s.AltColumn, "Altitude column (right)");
            s.HeadingTape = Toggle(s.HeadingTape, "Heading tape (top)");
            s.WeaponPanel = Toggle(s.WeaponPanel, "Weapon list and gun status (right column)");
            s.KeepMarkers = Toggle(s.KeepMarkers, "Show game markers with UI hidden");
            s.Incoming = Toggle(s.Incoming, "Incoming MSL markers and warnings");
            s.LockCircle = Toggle(s.LockCircle, "Show lock-on circle");
            if (s.LockCircle)
            {
                s.HideWideCircles = Toggle(s.HideWideCircles, "Hide circles at or above angle");
                if (s.HideWideCircles)
                    s.CircleCutoff = MenuRange("Hide at", s.CircleCutoff, 1f, 180f, 1f, s.CircleCutoff.ToString("0", IC) + "°");
            }
            if (Ui.Choice("Ladder", ref s.LadderStep, LadderSteps, "0", "°")) MarkDirty();
        }

        if (Ui.Fold(ref foldMap, "Minimap"))
        {
            s.Minimap = Toggle(s.Minimap, "Show minimap");
            s.MapHeadingUp = Toggle(s.MapHeadingUp, "Heading up (off = north up)");
            int rangeIndex = RangeIndex(s.MapRange);
            if (Ui.Choice("Range (km)", ref rangeIndex, RangeNames)) { s.MapRange = MapRanges[rangeIndex]; MarkDirty(); }
            s.MapSize = MenuRange("Map size", s.MapSize, 0.6f, 1.5f, 0.05f, (s.MapSize * 100f).ToString("0", IC) + "%");
            s.MapAirports = Toggle(s.MapAirports, "Runway locations");
            s.MapWxr = Toggle(s.MapWxr, "Weather radar (WXR)");
            s.MapTraffic = Toggle(s.MapTraffic, "Game markers");
        }

        if (Ui.Fold(ref foldFade, "Center fade / game UI"))
        {
            s.Fade = Toggle(s.Fade, "Fade lines around the aircraft");
            s.FadeRadius = MenuRange("Radius", s.FadeRadius, 0.05f, 0.45f, 0.01f, (s.FadeRadius * 100f).ToString("0", IC) + "%");
            s.FadeAlpha = MenuRange("Opacity", s.FadeAlpha, 0f, 1f, 0.05f, (s.FadeAlpha * 100f).ToString("0", IC) + "%");
            s.AvoidGameUi = Toggle(s.AvoidGameUi, "Clip lines at navball and instruments");
            s.FadeEdges = Toggle(s.FadeEdges, "Fade lines near screen edges");
        }

        if (Ui.Fold(ref foldLayout, "Layout"))
        {
            s.HudScale = MenuRange("Size", s.HudScale, 0.5f, 2f, 0.05f, (s.HudScale * 100f).ToString("0", IC) + "%");
            s.ColSpread = MenuRange("Columns", s.ColSpread, 0.2f, 0.8f, 0.01f, s.ColSpread.ToString("0.00", IC));
            s.ColY = MenuRange("Col height", s.ColY, 0.2f, 0.75f, 0.01f, s.ColY.ToString("0.00", IC));
            s.TapeY = MenuRange("Tape height", s.TapeY, 0.03f, 0.3f, 0.005f, s.TapeY.ToString("0.000", IC));
        }

        if (Ui.Fold(ref foldColor, "Colors"))
            DrawColorEditor(s);

        if (Ui.Fold(ref foldWarn, "Warnings"))
        {
            s.WarnStall = Toggle(s.WarnStall, "STALL");
            s.StallAoa = MenuRange("AoA limit", s.StallAoa, 5f, 45f, 1f, s.StallAoa.ToString("0", IC) + "°");
            float minSpd = s.StallSpeed * mSpdF;
            float maxSpd = 120f * mSpdF;
            float stepSpd = mSpdF >= 3f ? 5f : 1f;
            float ns = MenuRange("Min speed", minSpd, 0f, maxSpd, stepSpd, minSpd <= 0f ? "off" : minSpd.ToString("0", IC) + " " + mSpdU);
            if (ns != minSpd) s.StallSpeed = ns / mSpdF;
            s.WarnGround = Toggle(s.WarnGround, "PULL UP (terrain / sea ahead)");
            s.GroundTime = MenuRange("Warn time", s.GroundTime, 2f, 15f, 0.5f, s.GroundTime.ToString("0.0", IC) + " s");
        }

        if (Ui.Fold(ref foldAdvanced, "Advanced (all views)"))
        {
            if (Ui.ScaleRow(ref common.UiScale)) MarkDirty();
            common.ClassicText = Toggle(common.ClassicText, "Classic text (IMGUI)");
            common.ShowButton = Toggle(common.ShowButton, "Screen button (drag to move)");
            if (GUILayout.Button("Reset button position")) { common.ButtonPos = new Vector2(-1f, -1f); MarkDirty(); }
            GUILayout.Label("Keys: " + Keys.Label(common.KeyHud) + " HUD on/off, " + Keys.Label(common.KeyButton) + " hide/show mod controls"
                + (common.KeyMenu != KeyCode.None ? ", " + Keys.Label(common.KeyMenu) + " menu" : ""));
        }

        switch (Ui.Footer(true, true))
        {
            case Ui.FooterDefaults:
            {
                // Reset only the selected profile. Preserve the button, key bindings and UI scale.
                if (menuTab == 1) cockpit = new Settings { DrawBehind = false };
                else external = new Settings();
                nextUnitCheck = 0f;
                MarkDirty();
                break;
            }
            case Ui.FooterReload: FlushSave(); if (LoadConfig()) Show("cfg reloaded"); break;
            case Ui.FooterClose: win.Close(); FlushSave(); break;
        }
        int foldSig = (foldElements ? 1 : 0) | (foldFade ? 2 : 0) | (foldLayout ? 4 : 0) |
                      (foldColor ? 8 : 0) | (foldWarn ? 16 : 0) | (foldAdvanced ? 32 : 0) | (foldMap ? 64 : 0);
        if (foldSig != menuFoldSig)
        {
            if (menuFoldSig >= 0) shrinkMenu = true;
            menuFoldSig = foldSig;
        }
        ModWindow.DragBar();
    }

    Color GetTargetColor(Settings s) { return colorTarget == 1 ? s.PullColor : colorTarget == 2 ? s.StallColor : s.Color; }

    void SetTargetColor(Settings s, Color c)
    {
        if (colorTarget == 1) s.PullColor = c;
        else if (colorTarget == 2) s.StallColor = c;
        else s.Color = c;
        MarkDirty();
    }

    void DrawColorEditor(Settings s)
    {
        string[] targets = { "HUD", "PULL UP", "STALL" };
        int t = colorTarget;
        if (Ui.Choice("Edit", ref t, targets)) { colorTarget = t; GUI.FocusControl(null); }
        Color c = GetTargetColor(s);
        if (Ui.ColorEditor((menuTab == 1 ? "cockpit" : "external") + colorTarget, ref c, Swatches, 0.2f, Show)) SetTargetColor(s, c);
        s.Outline = Toggle(s.Outline, "Dark outline");
    }

    // Queue a save when the stepped range slider changes.
    float MenuRange(string label, float value, float min, float max, float step, string shown)
    {
        float v = value;
        if (Ui.Range(label, ref v, min, max, step, shown)) MarkDirty();
        return v;
    }

    void LateUpdate()
    {
        PrepareLabelMask();
        UpdateTargetBoxes();
        blocker.Set(0, !GameUi.HideModUi && menuOpenRect.width > 0f, menuOpenRect, drawnScale);
        blocker.Set(1, !GameUi.HideModUi && buttonRect.width > 0f, buttonRect, drawnScale);
        blocker.Set(2, mapVisible && MapButtonsActive(), RangeBar(), 1f);
        blocker.Set(3, worldOpen, new Rect(0, 0, Screen.width, Screen.height), 1f);
    }
}

// FlightHud.Awake adds this component to draw the flight instruments.
public class FlightHudGui : MonoBehaviour
{
    internal FlightHud Owner;

    void OnGUI()
    {
        GUI.depth = 10;
        if (Owner != null && Owner.isActiveAndEnabled) Owner.HudGUI();
    }
}
