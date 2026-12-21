using System;
using System.Globalization;
using System.IO;
using System.Text;
using SgModUi;
using UnityEngine;

public partial class WutheringWinds
{
    static readonly CultureInfo IC = CultureInfo.InvariantCulture;
    string dir, cfgPath;
    CfgWatcher watcher;
    float saveAt = -1;
    Vector2 bodyScroll;
    readonly ModWindow win = new ModWindow(0x57574E44, "WutheringWinds " + Version) { Width = 360f };
    readonly ScreenButton btn = new ScreenButton(7);
    readonly Toast toast = new Toast("WutheringWinds", 7);
    readonly PointerBlocker blocker = new PointerBlocker("WutheringWinds", 2);
    Rect menuOpenRect, buttonRect;
    float drawnScale = 1f;
    int foldSig = -1;
    bool shrinkMenu;
    bool foldWind = true;
    bool foldClouds = false;
    bool foldLightning = false;
    bool foldAudio = false;
    bool foldAdvanced = false;
    string btnLabel = "WW Yinshi";
    int lastBtnPreset = -1;
    bool lastBtnEnabled;


    void InitMenu()
    {
        dir = Path.Combine(Application.persistentDataPath, "WutheringWinds");
        cfgPath = Path.Combine(dir, "wutheringwinds.cfg");
        watcher = new CfgWatcher(cfgPath);
        if (File.Exists(cfgPath)) LoadConfig(true);
        else SaveConfig();
    }

    void ToggleMenu() => win.Toggle();
    void Show(string msg) => toast.Show(msg, 4f);

    void UpdateMenu()
    {
        if (!Multiplayer && saveAt < 0 && watcher.Changed()) { saveAt = -1; LoadConfig(); }
        if (saveAt >= 0 && Time.realtimeSinceStartup >= saveAt) { saveAt = -1; SaveConfig(); }
        GameUi.ReadVisibilityKey(cfg.KeyButton, cfg.KeyMenu, ref cfg.ShowButton);
        GameKeyboard.Update();
        if (Keys.Blocked() || !GameUi.InLevel) return;
        if (Keys.Pressed(cfg.KeyMenu)) ToggleMenu();
        if (!CanEdit) return;
        if (Keys.Pressed(cfg.KeyToggle)) { cfg.Enabled = !cfg.Enabled; MarkDirty(); }
        if (!Multiplayer && Keys.Pressed(cfg.KeyStrikeNow)) TriggerManualStrikeNow();
    }

    void RefreshButtonLabel()
    {
        if (lastBtnPreset == cfg.Preset && lastBtnEnabled == cfg.Enabled) return;
        lastBtnPreset = cfg.Preset;
        lastBtnEnabled = cfg.Enabled;
        btnLabel = cfg.Enabled ? ("WW " + WutheringWindsConfig.ShortPresetLabels[cfg.Preset]) : "WW off";
    }

    void OnGUI()
    {
        DrawOverlays();
        GUI.depth = -10;

        float s = Ui.Scale(cfg.UiScale);
        drawnScale = s;

        if (GameUi.HideModUi)
        {
            buttonRect = new Rect();
            menuOpenRect = new Rect();
            return;
        }

        toast.Draw(s);
        float w = Screen.width / s;
        float h = Screen.height / s;
        Matrix4x4 oldMat = Ui.PushScale(s);

        RefreshButtonLabel();

        buttonRect = new Rect();
        if (cfg.ShowButton)
        {
            // Write the position back after every event so a drag survives the per-event reset (same as FlightHUD).
            btn.Pos = cfg.ButtonPos;
            bool voteOpen = Multiplayer && !Hosting && forecast.Voting && forecast.Choice < 0 && Synchronized;
            int r = btn.Draw(voteOpen ? "WW Vote" : btnLabel, cfg.Enabled, win.Open, w, h);
            cfg.ButtonPos = btn.Pos;
            buttonRect = btn.Rect;
            if (r == ScreenButton.Clicked) win.Toggle();
            else if (r == ScreenButton.Moved)
            {
                if (!win.Open) win.Unplace();   // reopen beside the moved button
                MarkDirty();
            }
        }

        // Keep the same layout tree for all events until the next Layout pass.
        if (!win.Open) presetOpen = false;
        if (presetOpen && Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape)
        {
            TogglePresets();
            Event.current.Use();
        }
        if (presetOpen && Event.current.type == EventType.MouseDown && !menuOpenRect.Contains(Event.current.mousePosition))
            TogglePresets();
        if (Event.current.type == EventType.Layout)
        {
            if (!CanEdit) presetOpen = false;
            layoutPresetOpen = presetOpen;
            presetHeight = Mathf.Clamp(h - 150f, 80f, 336f);
            if (layoutPresetOpen)
                win.Rect.y = Mathf.Clamp(win.Rect.y, 0f, Mathf.Max(0f, h - presetHeight - 145f));
        }
        if (shrinkMenu && Event.current.type == EventType.Layout)
        {
            win.Rect.height = 10f;
            shrinkMenu = false;
        }

        menuOpenRect = win.Draw(DrawMenuWindow, buttonRect, new Vector2(80f, 100f), w, h);

        win.Rect.y = Mathf.Min(win.Rect.y, Mathf.Max(0, h - win.Rect.height));
        GUI.matrix = oldMat;
    }

    bool presetOpen, layoutPresetOpen;
    float presetHeight;
    Vector2 presetScroll;
    GUIStyle presetRow;

    void TogglePresets()
    {
        presetOpen = !presetOpen;
        shrinkMenu = true;
        if (presetOpen)
            presetScroll = new Vector2(0f, Mathf.Max(0f, cfg.Preset * 28f - presetHeight * 0.4f));
    }

    int DrawPresetDropdown(int preset)
    {
        var names = WutheringWindsConfig.PresetNames;
        if (GUILayout.Button("Weather    " + names[preset] + (layoutPresetOpen ? "    [-]" : "    [v]"),
            GUILayout.Height(26f))) TogglePresets();
        if (!layoutPresetOpen) return preset;

        if (presetRow == null)
            presetRow = new GUIStyle(GUI.skin.button) { alignment = TextAnchor.MiddleLeft, fontSize = 12 };
        presetScroll = GUILayout.BeginScrollView(presetScroll, false, true, GUILayout.Height(presetHeight));
        for (int i = 0; i < names.Length; i++)
        {
            Color saved = GUI.contentColor;
            if (i == preset) GUI.contentColor = Ui.SelectedText;
            string label = (i == preset ? " > " : "    ") + names[i] + "   /   " + WutheringWindsConfig.PresetDescriptions[i];
            if (GUILayout.Button(label, presetRow, GUILayout.Height(24f)))
            {
                preset = i;
                TogglePresets();
            }
            GUI.contentColor = saved;
        }
        GUILayout.EndScrollView();
        return preset;
    }

    void DrawMenuWindow(int id)
    {
        if (Multiplayer && DrawNetworkPanel()) return;
        bool ch = false;

        // Top master bar
        if (Ui.Toggle(ref cfg.Enabled, "Weather active")) { ch = true; RefreshButtonLabel(); }
        ch |= Ui.Toggle(ref cfg.ControlWeather, "Override stock weather & wind");

        int preset = DrawPresetDropdown(cfg.Preset);
        if (preset != cfg.Preset)
        {
            cfg.ApplyPreset(preset);
            RefreshButtonLabel();
            ch = true;
            Show("preset: " + WutheringWindsConfig.PresetNames[cfg.Preset]);
        }

        if (layoutPresetOpen)
        {
            if (ch) { cfg.Clamp(); MarkDirty(); }
            ModWindow.DragBar();
            return;
        }

        ch |= Ui.Range("Intensity", ref cfg.Intensity, 0f, 200f, 5f, cfg.Intensity.ToString("0", IC) + "%");

        // Live flight telemetry readout
        if (weatherActive)
        {
            Vector3 wind = lastSample.BaseWind;
            int from = Mathf.RoundToInt(Mathf.Atan2(-wind.x, -wind.z) * Mathf.Rad2Deg + 360f) % 360;
            string direction = wind.sqrMagnitude > 0.25f ? from.ToString("000", IC) + "°" : "---";
            string state = ftEmpTimer > 0f ? "EMP " + ftEmpTimer.ToString("0.0", IC) + "s"
                : viewAbove > 0.7f ? "CLEAR ABOVE"
                : cfg.LightningEnabled ? "CHARGE " + Mathf.RoundToInt(lastSample.ElectricHazard * 100f) + "%"
                : cfg.RainEnabled && rainCoverage > 0.05f ? "RAIN" : "DRY";
            Color saved = GUI.contentColor;
            GUI.contentColor = Ui.SelectedText;
            GUILayout.Label(string.Format(IC, "WIND  {0} / {1:0} KT     VERT  {2:+0.0;-0.0;0.0} m/s",
                direction, wind.magnitude * StormFieldSolver.MpsToKnots, lastSample.TotalWind.y));
            GUI.contentColor = saved;
            GUILayout.Label(string.Format(IC, "CLOUD  {0:0}%     {1}", lastSample.CloudImmersion * 100f, state));
        }

        if (cfg.Enabled && !weatherActive) GUILayout.Label(status);

        // Sections scroll when the window would be taller than the screen; the footer stays visible.
        float available = Screen.height / drawnScale - (Hosting ? 310f : 235f);
        bodyScroll = GUILayout.BeginScrollView(bodyScroll, GUILayout.Height(Mathf.Clamp(available, 90f, 365f)));

        // Section 1: Wind & Turbulence
        if (Ui.Fold(ref foldWind, "Wind & Turbulence"))
        {
            ch |= Ui.Range("Wind spd", ref cfg.WindSpeedKts, 0f, 100f, 1f, cfg.WindSpeedKts.ToString("0", IC) + " kt");
            ch |= Ui.Range("Heading", ref cfg.WindHeadingDeg, 0f, 355f, 5f, cfg.WindHeadingDeg.ToString("000", IC) + " deg");
            ch |= Ui.Toggle(ref cfg.AutoShiftWind, "Slowly shift wind heading");
            ch |= Ui.Range("Turbulence", ref cfg.TurbulenceStrength, 0f, 200f, 5f, cfg.TurbulenceStrength.ToString("0", IC) + "%");
            ch |= Ui.Range("Drafts", ref cfg.VerticalDrafts, 0f, 200f, 5f, cfg.VerticalDrafts.ToString("0", IC) + "%");
            ch |= Ui.Range("Buffet", ref cfg.BuffetTorque, 0f, 200f, 5f, cfg.BuffetTorque.ToString("0", IC) + "%");
            ch |= Ui.Range("Cloud mult", ref cfg.CloudTurbulenceMult, 1f, 4f, 0.1f, cfg.CloudTurbulenceMult.ToString("0.0", IC) + "x");
        }

        // Section 2: 3D Storm Clouds & Rain
        if (Ui.Fold(ref foldClouds, "3D Clouds & Rain"))
        {
            ch |= Ui.Choice("Clouds", ref cfg.CloudQuality, WutheringWindsConfig.CloudModes);
            if (weatherActive && cfg.CloudQuality > 0 && cfg.Intensity > 0 && !VolumeActive)
                GUILayout.Label("Using particle fallback");
            ch |= Ui.Toggle(ref cfg.Clouds3DEnabled, "3D fly-through storm clouds");
            ch |= Ui.Toggle(ref cfg.StormTower, "Giant thunderstorms");
            if (cfg.StormTower)
            {
                float groups = cfg.TowerCount;
                if (Ui.Range("Storms", ref groups, 1f, StormCellField.MaxTowers, 1f, cfg.TowerCount.ToString(IC)))
                {
                    cfg.TowerCount = Mathf.RoundToInt(groups);
                    ch = true;
                }
            }
            float cellsF = cfg.CloudCellCount;
            if (Ui.Range("Cells", ref cellsF, 4f, 24f, 1f, Mathf.RoundToInt(cellsF).ToString(IC)))
            {
                cfg.CloudCellCount = Mathf.RoundToInt(cellsF);
                ch = true;
            }
            ch |= Ui.Range("Base alt", ref cfg.CloudBaseAltM, 150f, 4000f, 50f, cfg.CloudBaseAltM.ToString("0", IC) + " m");
            ch |= Ui.Range("Top alt", ref cfg.CloudTopAltM, Mathf.Max(600f, cfg.CloudBaseAltM + 400f), 10000f, 100f, cfg.CloudTopAltM.ToString("0", IC) + " m");
            ch |= Ui.Range("Cell rad", ref cfg.CloudRadiusM, 350f, 2200f, 50f, cfg.CloudRadiusM.ToString("0", IC) + " m");
            ch |= Ui.Toggle(ref cfg.CloudDeckEnabled, "High-altitude cloud deck");
            if (cfg.CloudDeckEnabled)
            {
                ch |= Ui.Range("Deck base", ref cfg.CloudDeckBaseAltM, 2000f, 18000f, 200f, (cfg.CloudDeckBaseAltM * 0.001f).ToString("0.0", IC) + " km");
                ch |= Ui.Range("Deck top", ref cfg.CloudDeckTopAltM, Mathf.Max(2600f, cfg.CloudDeckBaseAltM + 600f), 20000f, 200f, (cfg.CloudDeckTopAltM * 0.001f).ToString("0.0", IC) + " km");
                ch |= Ui.Range("Deck dens", ref cfg.CloudDeckDensity, 0f, 150f, 5f, cfg.CloudDeckDensity.ToString("0", IC) + "%");
            }
            ch |= Ui.Toggle(ref cfg.DarkCloudInteriors, "Dark storm interiors");
            ch |= Ui.Range("Cloud mist", ref cfg.CloudWhiteout, 0f, 100f, 5f, cfg.CloudWhiteout.ToString("0", IC) + "%");
            ch |= Ui.Toggle(ref cfg.SkyStormOverride, "Overcast storm sky & fog");
            ch |= Ui.Range("Sea fog", ref cfg.SeaFog, 0f, 100f, 5f, cfg.SeaFog.ToString("0", IC) + "%");
            ch |= Ui.Range("Storm fog", ref cfg.StormFogBoost, 0f, 250f, 5f, cfg.StormFogBoost.ToString("0", IC) + "%");
            ch |= Ui.Toggle(ref cfg.RainEnabled, "3D rain streaks");
            ch |= Ui.Toggle(ref cfg.LocalShowers, "Limit rain to 3D cloud cells");
            ch |= Ui.Range("Rain dens", ref cfg.RainIntensity, 0f, 200f, 5f, cfg.RainIntensity.ToString("0", IC) + "%");
            ch |= Ui.Range("Rain opacity", ref cfg.RainOpacity, 0f, 100f, 5f, cfg.RainOpacity.ToString("0", IC) + "%");
            ch |= Ui.Toggle(ref cfg.SuppressStockRain, "Hide stock rain during weather override");
            ch |= Ui.Toggle(ref cfg.CanopyRain, "Cockpit canopy rain");
            if (cfg.CanopyRain) ch |= Ui.Toggle(ref cfg.RefractDrops, "Refractive droplets");
        }

        // Section 3: Lightning (Skies Unknown)
        if (Ui.Fold(ref foldLightning, "Lightning Strikes"))
        {
            ch |= Ui.Toggle(ref cfg.LightningEnabled, "Lightning bolts & thunder");
            ch |= Ui.Range("Sky rate", ref cfg.AmbientStrikeRate, 0f, 300f, 10f, cfg.AmbientStrikeRate.ToString("0", IC) + "%");
            ch |= Ui.Toggle(ref cfg.PlayerStrikeEnabled, "Direct aircraft strikes");
            ch |= Ui.Toggle(ref cfg.AiStrikeEnabled, "Include airborne AI within 12 km");
            ch |= Ui.Range("Hit risk", ref cfg.PlayerStrikeRisk, 0f, 300f, 10f, cfg.PlayerStrikeRisk.ToString("0", IC) + "%");
            ch |= Ui.Toggle(ref cfg.ShowChargeWarning, "Before hit: STATIC CHARGE");
            ch |= Ui.Toggle(ref cfg.ShowStrikeWarning, "After hit: LIGHTNING STRIKE");
            ch |= Ui.Range("Lead time", ref cfg.StrikeWarningSec, 0f, 3f, 0.1f, cfg.StrikeWarningSec.ToString("0.0", IC) + " s");
            ch |= Ui.Range("Jolt", ref cfg.StrikeJoltStrength, 0f, 200f, 5f, cfg.StrikeJoltStrength.ToString("0", IC) + "%");
            ch |= Ui.Toggle(ref cfg.StrikeHudGlitch, "HUD & screen static glitch");
            ch |= Ui.Toggle(ref cfg.ShowEmpBanner, "HUD banner: EMP / AVIONICS");
            ch |= Ui.Toggle(ref cfg.StrikeTargetGlitch, "Flicker stock targets and reticle");
            ch |= Ui.Toggle(ref cfg.StrikeGaugeGlitch, "Flicker stock flight readouts");
            ch |= Ui.Range("Lock loss", ref cfg.StrikeLockSeconds, 0f, 3f, 0.25f,
                cfg.StrikeLockSeconds > 0f ? cfg.StrikeLockSeconds.ToString("0.##", IC) + " s" : "Off");
            ch |= Ui.Toggle(ref cfg.InstrumentOutage, "Lose 1-2 HUD instruments on hit");
            ch |= Ui.Toggle(ref cfg.StrikeLabelDropout, "Lose 3-4 FT labels on hit");
            ch |= Ui.Toggle(ref cfg.StrikeFtEmp, "Funky Trees readonly EMP noise");
            if (cfg.StrikeFtEmp)
            {
                ch |= Ui.Range("EMP min", ref cfg.StrikeEmpMinSec, 1f, 10f, 0.5f, cfg.StrikeEmpMinSec.ToString("0.0", IC) + " s");
                ch |= Ui.Range("EMP max", ref cfg.StrikeEmpMaxSec, cfg.StrikeEmpMinSec, 12f, 0.5f, cfg.StrikeEmpMaxSec.ToString("0.0", IC) + " s");
                ch |= Ui.Range("FT noise", ref cfg.StrikeFtNoise, 0f, 200f, 5f, cfg.StrikeFtNoise.ToString("0", IC) + "%");
            }
            ch |= Ui.Toggle(ref cfg.StrikeControlUpset, "Brief flight control upset");
            ch |= Ui.Toggle(ref cfg.StrikeEngineSurge, "Brief throttle dip");
            ch |= Ui.Toggle(ref cfg.StrikePartDamage, "Airframe electrical damage");
            if (cfg.StrikePartDamage)
                ch |= Ui.Range("Hit dmg", ref cfg.StrikeDamagePct, 5f, 80f, 1f, cfg.StrikeDamagePct.ToString("0", IC) + "%");
            ch |= Ui.Range("Cooldown", ref cfg.StrikeCooldownSec, 5f, 60f, 1f, cfg.StrikeCooldownSec.ToString("0", IC) + " s");

            GUILayout.Space(2);
            if (!Multiplayer && GUILayout.Button("Trigger Lightning Strike Now"))
                TriggerManualStrikeNow();
            if (GUILayout.Button("Strike Nearest Airborne AI"))
                TriggerAiStrike();
        }

        // Section 4: Audio & Camera Shake
        if (Ui.Fold(ref foldAudio, "Audio & Camera Shake"))
        {
            ch |= Ui.Toggle(ref cfg.AudioEnabled, "Procedural storm audio");
            ch |= Ui.Range("Master", ref cfg.MasterVolume, 0f, 100f, 5f, cfg.MasterVolume.ToString("0", IC) + "%");
            ch |= Ui.Range("Thunder", ref cfg.ThunderVolume, 0f, 100f, 5f, cfg.ThunderVolume.ToString("0", IC) + "%");
            ch |= Ui.Range("Rain/Wind", ref cfg.RainWindVolume, 0f, 100f, 5f, cfg.RainWindVolume.ToString("0", IC) + "%");
            ch |= Ui.Range("Cam shake", ref cfg.CameraShake, 0f, 200f, 5f, cfg.CameraShake.ToString("0", IC) + "%");
        }

        // Section 5: Advanced
        if (Ui.Fold(ref foldAdvanced, "Advanced"))
        {
            ch |= Ui.ScaleRow(ref cfg.UiScale);
            ch |= Ui.Toggle(ref cfg.ShowButton, "Show screen button (" + Keys.Label(cfg.KeyButton) + ")");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Reset button pos"))
            {
                btn.ResetPosition();
                cfg.ButtonPos = btn.Pos;
                win.Unplace();
                ch = true;
            }
            GUILayout.EndHorizontal();
            GUILayout.Label("UI key: " + Keys.Label(cfg.KeyButton) + " | Menu: " + Keys.Label(cfg.KeyMenu));
            GUILayout.Label("Toggle: " + Keys.Label(cfg.KeyToggle) + " | Strike: " + Keys.Label(cfg.KeyStrikeNow));
        }

        GUILayout.EndScrollView();

        // Footer
        int foot = Ui.Footer(true, true);
        if (foot == Ui.FooterDefaults)
        {
            // Restore weather settings only; keep the screen button, UI size and hotkeys (same rule as FlightHUD).
            WutheringWindsConfig prev = cfg;
            cfg = WutheringWindsConfig.CreateDefault();
            CopyInterface(prev, cfg);
            RefreshButtonLabel();
            SaveConfig();
            Show("reset to defaults (Yinshi)");
        }
        else if (foot == Ui.FooterReload)
        {
            LoadConfig();
            RefreshButtonLabel();
            Show("config reloaded");
        }
        else if (foot == Ui.FooterClose)
        {
            win.Close();
        }

        if (ch)
        {
            cfg.Clamp();
            MarkDirty();
        }

        int sig = (foldWind ? 1 : 0) | (foldClouds ? 2 : 0) | (foldLightning ? 4 : 0)
                | (foldAudio ? 8 : 0) | (foldAdvanced ? 16 : 0) | (cfg.StrikePartDamage ? 32 : 0)
                | (cfg.StrikeFtEmp ? 64 : 0) | (cfg.CloudDeckEnabled ? 128 : 0);
        if (sig != foldSig)
        {
            foldSig = sig;
            shrinkMenu = true;
        }

        ModWindow.DragBar();
    }

    // ------------------------------------------------------------------ Config & Diagnostics

    static void CopyInterface(WutheringWindsConfig from, WutheringWindsConfig to)
    {
        to.ShowButton = from.ShowButton;
        to.ButtonPos = from.ButtonPos;
        to.UiScale = from.UiScale;
        to.KeyButton = from.KeyButton;
        to.KeyMenu = from.KeyMenu;
        to.KeyToggle = from.KeyToggle;
        to.KeyStrikeNow = from.KeyStrikeNow;
    }

    void ResetNetworkMenu()
    {
        shrinkMenu = true;
        presetOpen = false;
        bodyScroll = voteScroll = Vector2.zero;
    }

    Vector2 voteScroll;
    bool DrawNetworkPanel()
    {
        float remaining = Mathf.Max(0, forecast.Seconds - (Time.realtimeSinceStartup - receivedAt));
        string role = Hosting ? "Host  /  " + poll.Count + (poll.Count == 1 ? " guest" : " guests") : "Guest  /  Weather vote";
        GUILayout.Label(role + "    •    " + (Synchronized ? "Synced" : "Stock weather"));
        if (forecast.Config == null)
            GUILayout.Label("Waiting for a compatible WW host.");
        else if (!Synchronized)
            GUILayout.Label("All players need compatible WW versions.");
        if (Hosting && CanEdit)
        {
            GUILayout.Label(remaining <= 0 ? "Session settings only. Guests can vote." :
                forecast.Winner < 0 ? "Vote ended without a majority." :
                "Vote passed: " + WutheringWindsConfig.PresetNames[forecast.Winner]);
            return false;
        }
        if (forecast.Config != null)
        {
            var names = WutheringWindsConfig.PresetNames;
            GUILayout.Label(cfg.Enabled ? "Current weather: " + names[cfg.Preset] : "Weather disabled by host");
            if (forecast.Voting || (Hosting && poll.Voting))
                GUILayout.Label("Voting: " + Mathf.CeilToInt(remaining) + " s   /   Majority: " + (forecast.Guests / 2 + 1));
            else if (remaining > 0)
                GUILayout.Label((forecast.Winner < 0 ? "No majority" : "Passed: " + names[forecast.Winner]) +
                    "   /   Next vote in " + Mathf.CeilToInt(remaining) + " s");
            else if (cfg.Enabled && Synchronized) GUILayout.Label("Choose a preset to start a 30 s vote.");
            GUILayout.Label(Hosting ? "Host controls locked during voting." :
                "One vote per guest. The host cannot vote.");
            bool allow = !Hosting && Synchronized && cfg.Enabled && forecast.Choice < 0 &&
                (forecast.Voting ? remaining > 0 : remaining <= 0);
            voteScroll = GUILayout.BeginScrollView(voteScroll, GUILayout.Height(
                Mathf.Clamp(Screen.height / drawnScale - 290, 90, 365)));
            for (int i = 0; i < names.Length; i++)
            {
                GUILayout.BeginHorizontal();
                Color saved = GUI.contentColor;
                if (i == forecast.Choice) GUI.contentColor = Ui.SelectedText;
                if (allow)
                {
                    if (GUILayout.Button(names[i], GUILayout.Height(24), GUILayout.Width(102))) SendChoice(i);
                }
                else GUILayout.Label((i == forecast.Choice ? "> " : "") + names[i], GUILayout.Width(102));
                if (forecast.Voting)
                {
                    int n = forecast.Votes[i];
                    GUILayout.Label(n + (n == 1 ? " vote" : " votes"), GUILayout.Height(24));
                }
                else GUILayout.Label(WutheringWindsConfig.PresetDescriptions[i], GUILayout.MinHeight(24));
                GUI.contentColor = saved;
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
        }
        if (GUILayout.Button("Close")) win.Close();
        ModWindow.DragBar();
        return true;
    }

    void MarkDirty()
    {
        if (Multiplayer)
        {
            if (Hosting) poll.Changed = true;
            return;
        }
        saveAt = Time.realtimeSinceStartup + 0.5f;
    }

    void LoadConfig(bool migrate = false)
    {
        if (!CanEdit) return;
        if (Multiplayer) { cfg = personal.Clone(); MarkDirty(); return; }
        try
        {
            if (!File.Exists(cfgPath)) return;
            string text = File.ReadAllText(cfgPath, Encoding.UTF8);
            cfg = WutheringWindsConfig.Parse(text);
            if (watcher != null) watcher.Mark();
            if (migrate && Cfg.ReadVersion(cfgPath, "WutheringWinds") == "0.1.0")
            {
                string backup = cfgPath + ".0.1.0.bak";
                if (!File.Exists(backup)) File.Copy(cfgPath, backup);
                SaveConfig();
            }
        }
        catch (Exception e) { Show("load cfg error: " + e.Message); }
    }

    void SaveConfig()
    {
        try
        {
            if (Multiplayer) { MarkDirty(); return; }
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(cfgPath, cfg.Serialize(Version), new UTF8Encoding(false));
            if (watcher != null) watcher.Mark();
        }
        catch (Exception e) { Show("save cfg error: " + e.Message); }
    }

}
