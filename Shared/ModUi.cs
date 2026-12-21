// SP2 IMGUI controls shared at compile time. Each plugin can run independently.
using Assets.Scripts;
using Assets.Scripts.Flight;
using Assets.Scripts.Flight.UI;
using Image = UnityEngine.UI.Image;
using GraphicRaycaster = UnityEngine.UI.GraphicRaycaster;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace SgModUi
{
    // Menu controls

    internal static class Ui
    {
        public const string KitVersion = "SP2 0.2";
        public const float WindowWidth = 340f;
        public const float ButtonHeight = 26f;
        public const float LabelWidth = 80f;
        public const float ValueWidth = 64f;
        public const float ChoiceLabelWidth = 60f;

        public static readonly Color OnText = new Color(0.55f, 1f, 0.6f);
        public static readonly Color OffText = new Color(0.75f, 0.75f, 0.75f);
        public static readonly Color OffButton = new Color(0.6f, 0.6f, 0.6f);
        public static readonly Color SelectedText = new Color(0.4f, 0.95f, 1f);
        // Add a dark backing panel to improve contrast through the translucent game skin.
        public static readonly Color WindowBack = new Color(0.08f, 0.09f, 0.11f, 0.82f);

        static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        static GUIStyle toggleStyle, foldStyle;

        // Auto scale rounds screen height divided by 1080 to quarters with a minimum of 1. Manual range is 0.5 to 4.
        public static float AutoScale() { return Mathf.Clamp(Mathf.Round(Screen.height / 1080f * 4f) / 4f, 1f, 4f); }
        public static float Scale(float setting) { return setting > 0f ? Mathf.Clamp(setting, 0.5f, 4f) : AutoScale(); }

        public static Matrix4x4 PushScale(float s)
        {
            Matrix4x4 old = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            return old;
        }

        // Use filled and empty squares for clearer toggle states. Return true on change.
        public static bool Toggle(ref bool v, string label)
        {
            if (toggleStyle == null) toggleStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft };
            Color prev = GUI.contentColor;
            GUI.contentColor = v ? OnText : OffText;
            bool pressed = GUILayout.Button((v ? "■  " : "□  ") + label, toggleStyle);
            GUI.contentColor = prev;
            if (!pressed) return false;
            v = !v;
            return true;
        }

        // Draw a label and a row of mutually exclusive buttons. Return true on change.
        public static bool Choice(string label, ref int index, string[] names)
        {
            bool changed = false;
            GUILayout.BeginHorizontal();
            if (!string.IsNullOrEmpty(label)) GUILayout.Label(label, GUILayout.Width(ChoiceLabelWidth));
            for (int i = 0; i < names.Length; i++)
            {
                bool cur = index == i;
                if (GUILayout.Toggle(cur, names[i], "Button") && !cur) { index = i; changed = true; }
            }
            GUILayout.EndHorizontal();
            return changed;
        }

        // Format discrete values with the supplied numeric format and unit suffix.
        public static bool Choice(string label, ref float value, float[] options, string format, string suffix)
        {
            bool changed = false;
            GUILayout.BeginHorizontal();
            if (!string.IsNullOrEmpty(label)) GUILayout.Label(label, GUILayout.Width(ChoiceLabelWidth));
            foreach (var o in options)
            {
                bool cur = Mathf.Approximately(value, o);
                if (GUILayout.Toggle(cur, o.ToString(format, IC) + suffix, "Button") && !cur) { value = o; changed = true; }
            }
            GUILayout.EndHorizontal();
            return changed;
        }

        // Return the raw slider value. The caller handles transformations such as logarithmic scaling.
        public static float SliderRow(string label, float value, float min, float max, string shown)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(LabelWidth));
            float v = GUILayout.HorizontalSlider(Mathf.Clamp(value, min, max), min, max, GUILayout.ExpandWidth(true));
            GUILayout.Label(shown, GUILayout.Width(ValueWidth));
            GUILayout.EndHorizontal();
            return v;
        }

        // Snap to the specified step and return true on change.
        public static bool Range(string label, ref float value, float min, float max, float step, string shown)
        {
            float cur = Mathf.Clamp(value, min, max);
            float v = SliderRow(label, cur, min, max, shown);
            if (Mathf.Approximately(v, cur)) return false;
            float n = Mathf.Clamp(step > 0f ? Mathf.Round(v / step) * step : v, min, max);
            if (Mathf.Approximately(n, value)) return false;
            value = n;
            return true;
        }

        // Return true while the section is expanded.
        public static bool Fold(ref bool open, string title)
        {
            if (foldStyle == null) foldStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold };
            GUILayout.Space(4);
            if (GUILayout.Button((open ? "[-] " : "[+] ") + title, foldStyle)) open = !open;
            return open;
        }

        // Submit with Enter or Set. Suspend game keyboard input while editing.
        public static bool TextEntry(string controlName, string label, ref string text, float labelWidth)
        {
            bool focused = GUI.GetNameOfFocusedControl() == controlName;
            if (focused) GameKeyboard.MarkTyping();
            Event e = Event.current;
            bool enter = focused && e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter);
            GUILayout.BeginHorizontal();
            if (!string.IsNullOrEmpty(label)) GUILayout.Label(label, GUILayout.Width(labelWidth));
            GUI.SetNextControlName(controlName);
            text = GUILayout.TextField(text ?? "", 32, GUILayout.ExpandWidth(true));
            bool set = GUILayout.Button("Set", GUILayout.Width(48));
            GUILayout.EndHorizontal();
            if (enter) e.Use();
            if (enter || set) { GUI.FocusControl(null); return true; }
            return false;
        }

        public static bool IsFocused(string controlName) { return GUI.GetNameOfFocusedControl() == controlName; }

        // Draw the size controls with automatic scaling and return true on change.
        public static bool ScaleRow(ref float uiScale)
        {
            bool ch = false;
            float cur = Scale(uiScale);
            GUILayout.BeginHorizontal();
            GUILayout.Label("UI size " + cur.ToString("0.##", IC) + "x" + (uiScale > 0f ? "" : " (auto)"));
            if (GUILayout.Button("-", GUILayout.Width(30))) { uiScale = Mathf.Max(0.5f, cur - 0.25f); ch = true; }
            if (GUILayout.Button("+", GUILayout.Width(30))) { uiScale = Mathf.Min(4f, cur + 0.25f); ch = true; }
            if (GUILayout.Button("Auto", GUILayout.Width(50))) { uiScale = 0f; ch = true; }
            GUILayout.EndHorizontal();
            return ch;
        }

        // Keep Close at the right edge of the bottom action row.
        public const int FooterNone = 0, FooterDefaults = 1, FooterReload = 2, FooterClose = 3;

        public static int Footer(bool defaults, bool reload)
        {
            int r = FooterNone;
            GUILayout.Space(6);
            GUILayout.BeginHorizontal();
            if (defaults && GUILayout.Button("Defaults")) r = FooterDefaults;
            if (reload && GUILayout.Button("Reload cfg")) r = FooterReload;
            if (GUILayout.Button("Close")) r = FooterClose;
            GUILayout.EndHorizontal();
            return r;
        }

        // Edit a color using swatches, RGB channels, opacity, or text input. Return true on change.
        static readonly Dictionary<string, string> rgbTexts = new Dictionary<string, string>();

        public static bool ColorEditor(string id, ref Color c, Color[] swatches, float minAlpha, Action<string> onError)
        {
            bool ch = false;
            GUILayout.BeginHorizontal();
            foreach (var sw in swatches)
            {
                Color prev = GUI.backgroundColor;
                GUI.backgroundColor = sw;
                if (GUILayout.Button("", GUILayout.Width(34), GUILayout.Height(20)))
                {
                    c = new Color(sw.r, sw.g, sw.b, c.a);
                    ch = true;
                    GUI.FocusControl(null);
                }
                GUI.backgroundColor = prev;
            }
            GUILayout.EndHorizontal();

            float r = Mathf.Round(c.r * 255f), g = Mathf.Round(c.g * 255f), b = Mathf.Round(c.b * 255f), a = c.a;
            bool cr = Range("Red", ref r, 0f, 255f, 1f, r.ToString("0", IC));
            bool cg = Range("Green", ref g, 0f, 255f, 1f, g.ToString("0", IC));
            bool cb = Range("Blue", ref b, 0f, 255f, 1f, b.ToString("0", IC));
            bool ca = Range("Opacity", ref a, minAlpha, 1f, 0.05f, (a * 100f).ToString("0", IC) + "%");
            if (cr || cg || cb || ca) { c = new Color(r / 255f, g / 255f, b / 255f, a); ch = true; }

            string field = "SgModUiRgb_" + id;
            string text;
            if (!IsFocused(field) || !rgbTexts.TryGetValue(id, out text)) text = FormatRgb(c);
            if (TextEntry(field, "RGB", ref text, 40f))
            {
                Color parsed;
                if (ParseRgb(text, out parsed)) { parsed.a = c.a; c = parsed; ch = true; }
                else if (onError != null) onError("RGB: use \"r, g, b\" (0-255) or #RRGGBB");
                text = FormatRgb(c);
            }
            rgbTexts[id] = text;
            return ch;
        }

        public static string FormatRgb(Color c)
        {
            return string.Format(IC, "{0}, {1}, {2}", Mathf.RoundToInt(c.r * 255f), Mathf.RoundToInt(c.g * 255f), Mathf.RoundToInt(c.b * 255f));
        }

        // Accept decimal RGB channels from 0 to 255 or six hex digits with an optional leading #.
        public static bool ParseRgb(string text, out Color c)
        {
            c = Color.white;
            if (string.IsNullOrEmpty(text)) return false;
            string t = text.Trim();
            if (t.IndexOf(',') < 0 && t.IndexOf(' ') < 0)
            {
                if (!t.StartsWith("#")) t = "#" + t;
                return t.Length == 7 && ColorUtility.TryParseHtmlString(t, out c);
            }
            var parts = t.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) return false;
            float[] v = new float[3];
            for (int i = 0; i < 3; i++)
            {
                float f;
                if (!float.TryParse(parts[i], NumberStyles.Float, IC, out f)) return false;
                v[i] = Mathf.Clamp(f, 0f, 255f) / 255f;
            }
            c = new Color(v[0], v[1], v[2], 1f);
            return true;
        }
    }

    // Settings window

    internal class ModWindow
    {
        public readonly int Id;
        public string Title;
        public float Width = Ui.WindowWidth;
        public Rect Rect;
        public bool Open;
        bool placed;
        GUI.WindowFunction content;
        readonly GUI.WindowFunction backed;

        public ModWindow(int id, string title)
        {
            Id = id;
            Title = title;
            Rect = new Rect(0f, 0f, Width, 10f);
            backed = DrawBacked;
        }

        // Paint behind the content using the previous frame's window size without affecting layout.
        void DrawBacked(int id)
        {
            if (Event.current.type == EventType.Repaint && Rect.width > 8f && Rect.height > 8f)
            {
                Color prev = GUI.color;
                GUI.color = Ui.WindowBack;
                GUI.DrawTexture(new Rect(3f, 3f, Rect.width - 6f, Rect.height - 6f), Texture2D.whiteTexture);
                GUI.color = prev;
            }
            if (content != null) content(id);
        }

        public void Toggle() { if (Open) Close(); else Open = true; }

        public void Close()
        {
            Open = false;
            GUIUtility.keyboardControl = 0;   // Clear text focus so shortcuts work again.
        }

        // Reattach to the button the next time the window opens.
        public void Unplace() { placed = false; }

        // Call with GUI.matrix scaled for the UI. Use fallback when the anchor has zero width.
        // Return the window bounds for blocking game UI input, or Rect.zero while closed.
        public Rect Draw(GUI.WindowFunction fn, Rect anchor, Vector2 fallback, float w, float h)
        {
            if (!Open) return new Rect();
            float winW = Width > 0f ? Width : Ui.WindowWidth;
            if (!placed)
            {
                Rect.width = winW;
                if (anchor.width > 0f)
                {
                    bool leftHalf = anchor.center.x < w * 0.5f;
                    Rect.x = leftHalf ? anchor.xMax + 6f : anchor.xMin - winW - 6f;
                    Rect.y = anchor.yMin;
                }
                else { Rect.x = fallback.x; Rect.y = fallback.y; }
                placed = true;
            }
            content = fn;
            Rect = GUILayout.Window(Id, Rect, backed, Title, GUILayout.Width(winW));
            Rect.x = Mathf.Clamp(Rect.x, 0f, Mathf.Max(0f, w - Rect.width));
            Rect.y = Mathf.Clamp(Rect.y, 0f, Mathf.Max(0f, h - Mathf.Min(Rect.height, 40f)));
            return Rect;
        }

        // Call last in the window function to enable title bar dragging.
        public static void DragBar() { GUI.DragWindow(new Rect(0, 0, 10000, 22)); }
    }

    // On-screen buttons

    internal class ScreenButton
    {
        public const int None = 0, Clicked = 1, Moved = 2;

        public int Slot;                              // Slots in the left column start with ViewDistance at 0 and FlightHUD at 1.
        public Vector2 Pos = new Vector2(-1f, -1f);   // Normalized position from the upper left. Negative X selects the default slot.
        public Rect Rect;                             // Last drawn bounds in scaled UI coordinates.
        bool pressed, dragging;
        Vector2 downMouse, lastMouse;

        public ScreenButton(int slot) { Slot = slot; }

        public static Vector2 SlotPosition(int slot, float w, float h)
        {
            return new Vector2(6f, Mathf.Round(h * 0.10f) + slot * (Ui.ButtonHeight + 4f));
        }

        public void ResetPosition() { Pos = new Vector2(-1f, -1f); }

        // Call with GUI.matrix scaled for the UI. Disabled mods appear grey and open menus appear pressed.
        public int Draw(string label, bool on, bool active, float w, float h)
        {
            var style = GUI.skin.button;
            var content = new GUIContent(label);
            float bw = Mathf.Max(56f, style.CalcSize(content).x + 12f), bh = Ui.ButtonHeight;
            Vector2 p = Pos.x >= 0f ? new Vector2(Pos.x * w, Pos.y * h) : SlotPosition(Slot, w, h);
            var r = new Rect(Mathf.Clamp(p.x, 0f, Mathf.Max(0f, w - bw)), Mathf.Clamp(p.y, 0f, Mathf.Max(0f, h - bh)), bw, bh);
            Rect = r;
            int result = None;

            int id = GUIUtility.GetControlID(FocusType.Passive);
            Event e = Event.current;
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if (e.button == 0 && r.Contains(e.mousePosition))
                    {
                        GUIUtility.hotControl = id;
                        pressed = true; dragging = false;
                        downMouse = lastMouse = e.mousePosition;
                        e.Use();
                    }
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == id)
                    {
                        if (!dragging && (e.mousePosition - downMouse).magnitude > 5f) dragging = true;
                        if (dragging)
                        {
                            Vector2 d = e.mousePosition - lastMouse;
                            Pos = new Vector2(Mathf.Clamp01((r.x + d.x) / w), Mathf.Clamp01((r.y + d.y) / h));
                        }
                        lastMouse = e.mousePosition;
                        e.Use();
                    }
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl == id)
                    {
                        GUIUtility.hotControl = 0;
                        result = dragging ? Moved : Clicked;
                        pressed = dragging = false;
                        e.Use();
                    }
                    break;
                case EventType.Repaint:
                    Color prev = GUI.backgroundColor;
                    if (!on) GUI.backgroundColor = Ui.OffButton;
                    style.Draw(r, content, r.Contains(e.mousePosition), pressed, active, false);
                    GUI.backgroundColor = prev;
                    break;
            }
            return result;
        }
    }

    // Status messages

    internal class Toast
    {
        public readonly string Prefix;
        public int Slot;          // ViewDistance uses row 0. FlightHUD and RefModel share row 1 in different scenes.
        string text = "";
        float until;
        static GUIStyle style, shadow;

        public Toast(string prefix, int slot) { Prefix = prefix; Slot = slot; }

        public void Show(string s, float seconds = 4f)
        {
            text = s;
            until = Time.realtimeSinceStartup + seconds;
            Debug.Log("[" + Prefix + "] " + s);
        }

        public bool Visible { get { return Time.realtimeSinceStartup < until && !string.IsNullOrEmpty(text); } }

        // Call from OnGUI. The toast uses its own matrix.
        public void Draw(float s)
        {
            if (!Visible) return;
            if (style == null)
            {
                style = new GUIStyle(GUI.skin.label) { fontSize = 16, wordWrap = false, clipping = TextClipping.Clip };
                style.normal.textColor = Color.white;
                shadow = new GUIStyle(style);
                shadow.normal.textColor = new Color(0f, 0f, 0f, 0.8f);
            }
            Matrix4x4 old = Ui.PushScale(s);
            float w = Mathf.Min(Screen.width / s - 40f, 1100f);
            var r = new Rect(20f, 60f + Slot * 24f, w, 24f);
            string t = Prefix + ": " + text;
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), t, shadow);
            GUI.Label(r, t, style);
            GUI.matrix = old;
        }

    }

    // The game uses UGUI. Keep raycast targets aligned with the IMGUI rectangles.
    internal sealed class PointerBlocker
    {
        readonly string name;
        readonly RectTransform[] rects;
        Canvas canvas;

        public PointerBlocker(string name, int count)
        {
            this.name = name;
            rects = new RectTransform[count];
        }

        public void Set(int index, bool visible, Rect rect, float scale)
        {
            if (!visible)
            {
                if (rects[index] != null) rects[index].gameObject.SetActive(false);
                return;
            }
            if (canvas == null)
            {
                var go = new GameObject(name + ".Pointer", typeof(Canvas), typeof(GraphicRaycaster));
                UnityEngine.Object.DontDestroyOnLoad(go);
                canvas = go.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 32000;
            }
            var t = rects[index];
            if (t == null)
            {
                var go = new GameObject(name + index, typeof(RectTransform), typeof(Image));
                go.GetComponent<Image>().color = Color.clear;
                t = rects[index] = go.GetComponent<RectTransform>();
                t.SetParent(canvas.transform, false);
                t.anchorMax = t.anchorMin = t.pivot = Vector2.up;
            }
            t.gameObject.SetActive(true);
            t.anchoredPosition = new Vector2(rect.x, -rect.y) * scale;
            t.sizeDelta = rect.size * scale;
            var mouse = Input.mousePosition;
            if (rect.Contains(new Vector2(mouse.x, Screen.height - mouse.y) / scale) &&
                Assets.Scripts.Game.TryGetInstance(out var game) && game.UIInfo != null)
                game.UIInfo.SetIsInteracting();
        }

        public string Describe() => "UGUI overlay: " + (canvas != null);
        public void Destroy()
        {
            if (canvas != null) UnityEngine.Object.Destroy(canvas.gameObject);
        }
    }

    internal static class GameUi
    {
        public static bool InLevel => FlightSceneScript.Instance != null;
        public static bool Typing => Assets.Scripts.Scenes.Startup.SimplePlanesDevConsoleScript.IsConsoleOpen ||
            (Assets.Scripts.Game.TryGetInstance(out var game) && game.UserInterface?.IsTextInputFocused == true);
        public static bool DialogOpen => Assets.Scripts.Game.TryGetInstance(out var game) && game.UserInterface?.AnyDialogsOpen == true;
        // F9 belongs to the game. Insert temporarily hides mod controls without
        // changing per-profile button preferences or losing an open window.
        public static bool HiddenByButton { get; private set; }
        public static void ToggleVisibility()
        {
            HiddenByButton = !HiddenByButton;
            if (HiddenByButton) GameKeyboard.Release();
        }

        public static void ReadVisibilityKey(KeyCode key, KeyCode menu, ref bool button)
        {
            if (!InLevel || !Keys.Pressed(key) || !Application.isFocused || Keys.ModifierHeld()
                || Typing || DialogOpen) return;
            ToggleVisibility();
            // Older versions persisted Insert as button=false. Restore access
            // for profiles with no other shortcut to open settings.
            if (!HiddenByButton && menu == KeyCode.None) button = true;
        }

        public static bool HideModUi => !InLevel || DialogOpen || HiddenByButton;
        public static bool MenuOpen => InLevel && FlightSceneScript.Instance.FlightUI?.Flyouts?.Selected?.IsOpen == true;
    }
    // Keyboard shortcuts

    // Use unmodified keys that the game leaves free. Accept KeyCode names or None in the config.
    // Ignore shortcuts while a mod or game text field has focus or a dialog is open.
    internal static class Keys
    {
        public static bool ModifierHeld()
        {
            return Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) ||
                   Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ||
                   Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt) ||
                   Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);
        }

        public static bool Blocked()
        {
            return !Application.isFocused || ModifierHeld() || GUIUtility.keyboardControl != 0 || GameUi.Typing || GameUi.DialogOpen;
        }

        public static bool Pressed(KeyCode k) { return k != KeyCode.None && Input.GetKeyDown(k); }

        public static KeyCode VisibilityKey(string value)
        {
            var key = Parse(value);
            return key == KeyCode.F9 ? KeyCode.Insert : key;
        }

        public static KeyCode Parse(string v)
        {
            v = (v ?? "").Trim();
            if (v.Length == 0 || v.Equals("none", StringComparison.OrdinalIgnoreCase)) return KeyCode.None;
            return (KeyCode)Enum.Parse(typeof(KeyCode), v, true);
        }

        // Short display name, for example Numpad * for KeypadMultiply.
        public static string Label(KeyCode k)
        {
            switch (k)
            {
                case KeyCode.None: return "none";
                case KeyCode.KeypadMultiply: return "Numpad *";
                case KeyCode.KeypadDivide: return "Numpad /";
                case KeyCode.KeypadPlus: return "Numpad +";
                case KeyCode.KeypadMinus: return "Numpad -";
                case KeyCode.KeypadPeriod: return "Numpad .";
                case KeyCode.KeypadEnter: return "Numpad Enter";
                case KeyCode.PageUp: return "PageUp";
                case KeyCode.PageDown: return "PageDown";
            }
            string n = k.ToString();
            if (n.StartsWith("Keypad")) return "Numpad " + n.Substring(6);
            if (n.StartsWith("Alpha")) return n.Substring(5);
            return n;
        }
    }

    // Disable Rewired keyboard input while editing text so digits do not trigger activation groups.
    // Ui.TextEntry calls MarkTyping. The mod calls Update to restore input after two unmarked frames.
    internal static class GameKeyboard
    {
        static int typingFrame = -100;

        static bool disabledByUs;
        public static void MarkTyping() { typingFrame = Time.frameCount; }
        public static void Update()
        {
            bool typing = Time.frameCount - typingFrame <= 2;
            if (!typing) { Release(); return; }
            if (!disabledByUs && Rewired.ReInput.isReady && Rewired.ReInput.controllers.Keyboard.enabled)
            {
                Rewired.ReInput.controllers.Keyboard.enabled = false;
                disabledByUs = true;
            }
        }
        public static void Release()
        {
            if (disabledByUs && Rewired.ReInput.isReady) Rewired.ReInput.controllers.Keyboard.enabled = true;
            disabledByUs = false;
            typingFrame = -100;
        }
    }
    // ------------------------------------------------------------------ cfg

    // Store a version header and lowercase key-value pairs with English comments in UTF-8 without a BOM.
    // Shared keys include enabled, uiscale, button, buttonpos, key_menu and key_button.
    internal static class Cfg
    {
        public static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        public static string Header(string modName, string version, string note)
        {
            return "# " + modName + " " + version + " settings. " + note;
        }

        // Extract the version from the header, or return an empty string when absent.
        public static string ReadVersion(string path, string modName)
        {
            try
            {
                if (!File.Exists(path)) return "";
                using (var r = new StreamReader(path))
                {
                    string first = r.ReadLine() ?? "";
                    string pre = "# " + modName + " ";
                    if (!first.StartsWith(pre)) return "";
                    string rest = first.Substring(pre.Length);
                    int sp = rest.IndexOf(' ');
                    return sp > 0 ? rest.Substring(0, sp) : rest;
                }
            }
            catch (Exception) { return ""; }
        }

        // Split a setting into key and value, ignoring trailing comments. Return false if there is no value.
        public static bool Split(string raw, out string key, out string value)
        {
            key = value = null;
            string line = raw;
            int hash = line.IndexOf('#');
            if (hash >= 0) line = line.Substring(0, hash);
            int eq = line.IndexOf('=');
            if (eq < 0) return false;
            key = line.Substring(0, eq).Trim().ToLowerInvariant();
            value = line.Substring(eq + 1).Trim();
            return key.Length > 0;
        }

        public static void Line(StringBuilder sb, string key, string value, string comment)
        {
            sb.Append(key).Append(" = ").Append(value);
            if (!string.IsNullOrEmpty(comment)) sb.Append("   # ").Append(comment);
            sb.AppendLine();
        }

        public static void Write(string path, StringBuilder sb) { File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false)); }

        public static float F(string s) { return float.Parse(s.Trim().TrimEnd('%'), NumberStyles.Float, IC); }
        public static string Fs(float f) { return f.ToString("0.####", IC); }
        public static bool B(string s) { s = s.Trim().ToLowerInvariant(); return s == "true" || s == "1" || s == "yes" || s == "on"; }
        public static string Bs(bool b) { return b ? "true" : "false"; }

        // Accept normalized RGBA channels or hex colors in #RRGGBB or #RRGGBBAA form.
        public static Color Col(string s)
        {
            s = s.Trim();
            Color c;
            if (s.StartsWith("#") && ColorUtility.TryParseHtmlString(s, out c)) return c;
            var p = s.Split(',');
            return new Color(F(p[0]), F(p[1]), F(p[2]), p.Length > 3 ? F(p[3]) : 1f);
        }

        public static string Cs(Color c) { return string.Format(IC, "{0:0.###}, {1:0.###}, {2:0.###}, {3:0.###}", c.r, c.g, c.b, c.a); }

        public static Vector2 V2(string s) { var p = s.Split(','); return new Vector2(F(p[0]), F(p[1])); }
        public static string V2s(Vector2 v) { return string.Format(IC, "{0:0.####}, {1:0.####}", v.x, v.y); }

        // The position (-1, -1) selects the default button slot.
        public static Vector2 ButtonPos(string s)
        {
            var v = V2(s);
            return v.x < 0f || v.y < 0f ? new Vector2(-1f, -1f) : new Vector2(Mathf.Clamp01(v.x), Mathf.Clamp01(v.y));
        }

        public static string KeyName(KeyCode k) { return k == KeyCode.None ? "None" : k.ToString(); }
    }

    // Poll the modification time once a second. Call Mark after local reads and writes to ignore our own changes.
    internal class CfgWatcher
    {
        readonly string path;
        DateTime stamp;
        float next;

        public CfgWatcher(string path) { this.path = path; }

        public void Mark()
        {
            try { stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue; } catch (Exception) { }
        }

        public bool Changed()
        {
            float now = Time.realtimeSinceStartup;
            if (now < next) return false;
            next = now + 1f;
            try
            {
                if (!File.Exists(path)) return false;
                var t = File.GetLastWriteTimeUtc(path);
                if (t == stamp) return false;
                stamp = t;
                return true;
            }
            catch (Exception) { return false; }
        }
    }
}
