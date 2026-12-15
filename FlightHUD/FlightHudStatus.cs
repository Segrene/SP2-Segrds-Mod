using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts.Flight;
using Assets.Scripts.Flight.Combat;
using Assets.Scripts.Flight.UI;
using SgModUi;
using UnityEngine;

public partial class FlightHud
{
    struct WeaponEntry
    {
        public string Name, Value;
        public bool Selected, Gun;
    }
    readonly List<WeaponEntry> weaponEntries = new List<WeaponEntry>(12);
    Type gunScriptType;
    FieldInfo burstTimer;
    PropertyInfo gunDamaged;

    // Read the current selection without changing it. Keep the HUD drawing during aircraft changes.
    void BuildWeapons(Color color)
    {
        try
        {
            var system = ac.TargetingSystem;
            if (system == null) return;
            var selected = system.SelectedWeaponSystem;
            if (cfg.WeaponPanel) BuildWeaponPanel(system, selected, color);

            if (selected == null || !ShowLockCircle(selected.TargetingAngle) || GameUi.DialogOpen) return;
            if (cockpitView)
            {
                if (FlightUIScript.UIHidden) BuildStockCircle(selected.TargetingAngle, projCam.fieldOfView, color);
                return;
            }
            var frame = cockpitT;
            var marker = system.CurrentTarget;
            Vector3? position = marker != null && !marker.IsDead ? (Vector3?)marker.Position : null;
            BuildProjectedCircle(frame, position, selected.TargetingAngle, color);
        }
        catch (MissingReferenceException) { }
        catch (NullReferenceException) { }
        catch (InvalidOperationException) { }
    }

    // Ignore short gaps within a burst and display only the game's reload state.
    string GunStatus(IEnumerable<WeaponPart> parts)
    {
        if (parts == null) return "--";
        bool reloading = false, unknown = false;
        foreach (var part in parts)
        {
            if (part == null || !part.IsActive) continue;
            object script = part.Weapon;
            if (!Alive(script)) continue;
            if (gunScriptType != script.GetType())
            {
                gunScriptType = script.GetType();
                burstTimer = gunScriptType.GetField("_burstTimer", AnyInst);
                gunDamaged = gunScriptType.GetProperty("IsDamaged", AnyInst);
            }
            if (GetInst(gunDamaged, script) is bool damaged && damaged) continue;
            if (!(burstTimer?.GetValue(script) is float remaining))
            {
                unknown = true;
                continue;
            }
            if (remaining <= 0f) return "READY";
            reloading = true;
        }
        return unknown ? "--" : reloading ? "RELOAD" : "OFF";
    }


    void BuildWeaponPanel(TargetingSystem system, WeaponSystem selected, Color color)
    {
        weaponEntries.Clear();
        var guns = system.GunsWeaponSystem;
        string gun = guns == null ? null : GunStatus(guns.Weapons);
        foreach (var item in system.WeaponSystemsMode)
        {
            if (item == null || item == guns) continue;
            int ammo = item.Ammo;
            weaponEntries.Add(new WeaponEntry {
                Name = WeaponLabel(item.WeaponPartName),
                Value = ammo == int.MaxValue ? "INF" : ammo < 0 ? "--" : ammo.ToString(IC),
                Selected = item == selected
            });
        }
        if (gun != null) weaponEntries.Insert(0, new WeaponEntry { Name = "GUN", Value = gun, Gun = true });

        if (system.CountermeasureAmmo > 0)
            weaponEntries.Add(new WeaponEntry { Name = "CM", Value = system.CountermeasureAmmo.ToString(IC) });
        if (weaponEntries.Count == 0) return;

        // Always reserve the radio altitude row, regardless of list length or visible items.
        float top = ColumnY + 184f * S;
        float step = 31f * S;
        float limit = H - 40f * S;
        if (top + 2f * step > limit)
        {
            // Anchor above ALT when the column is low, keeping the GUN row first.
            limit = ColumnY - 50f * S;
            top = Mathf.Max(40f * S, limit - 5f * step);
        }
        int rows = Mathf.Max(1, 1 + Mathf.FloorToInt((limit - top) / step));
        for (int i = 0; i < weaponEntries.Count; i++)
        {
            float offset = (i / rows) * (AltBoxWidth + 28f * S);
            WeaponRow(offset, top + (i % rows) * step, weaponEntries[i], color);
        }
    }

    // Mirror only markers made available by SP2's local flight UI.
    void BuildGameMarkers(Color ink)
    {
        var system = ac.TargetingSystem;
        if (system == null) return;
        if (cfg.Incoming) MirrorWarning(system.CurrentWarningState);
        // F9 toggles the flight UI instance without setting the static UIHidden flag.
        var ui = FlightSceneScript.Instance?.FlightUI;
        if (!cfg.KeepMarkers || cfg.HideWithUi || ui == null || (ui.Visible && !FlightUIScript.UIHidden)) return;
        foreach (var entry in system.Targets)
        {
            var target = entry?.Target;
            if (target == null || !entry.IsTracking || !target.Visible || target.IsDead || entry.Occluded) continue;
            if (target.MaxVisibleRange > 0 && entry.Distance > target.MaxVisibleRange) continue;
            var p = projCam.WorldToScreenPoint(target.Position);
            if (p.z <= 0 || p.x < 0 || p.y < 0 || p.x > W || p.y > H) continue;
            float r = (entry.Selected ? 10 : 6) * S;
            Box(p.x - r, H - p.y - r, p.x + r, H - p.y + r, S, ink);
            if (entry.Selected) Label(new Vector2(p.x, p.y - r - S * 12), target.Name ?? "",
                Mathf.RoundToInt(14 * S), TextAnchor.MiddleCenter, ink, false);
        }
    }

    static string WeaponLabel(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "WPN";
        name = name.Trim().Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ');
        if (name.Length <= 16) return name;
        int end = char.IsHighSurrogate(name[12]) ? 12 : 13;
        return name.Substring(0, end) + "...";
    }

    void WeaponRow(float offset, float y, WeaponEntry item, Color color)
    {
        float left = RightColumnX - offset, right = RightValueX - offset;
        if (item.Gun) right += 12f * S;
        if (item.Selected) Box(right - 46f * S, y - 13f * S, right + 8f * S, y + 13f * S, 1.6f * S, color);
        int size = Mathf.Max(8, Mathf.RoundToInt(17f * S));
        Label(G(left, y), item.Name, size, TextAnchor.MiddleLeft, color, false, (item.Gun ? 40f : 58f) * S);
        Label(G(right, y), item.Value, size, TextAnchor.MiddleRight, color, false, (item.Gun ? 64f : 40f) * S);
    }

    bool ShowLockCircle(float angle)
    {
        return cfg.LockCircle && angle > 0f && angle <= 180f &&
            (!cfg.HideWideCircles || angle < cfg.CircleCutoff);
    }

    // Keep the previous UI scale in first-person view when the game interface is hidden.
    void BuildStockCircle(float angle, float fov, Color color)
    {
        if (!(fov > 0f)) return;
        float radius = angle / fov * W * 0.5f;
        Vector2 center = new Vector2(W, H) * 0.5f;
        if (!(radius >= 1f && radius <= center.magnitude)) return;
        color.a *= 0.8f;
        Circle(center, radius, Mathf.Max(1f, 1.6f * S), color, false, false, large: true);
    }

    void BuildProjectedCircle(Transform frame, Vector3? marker, float angle, Color color)
    {
        if (frame == null || projCam == null || !(angle > 0f && angle < 180f)) return;

        // Match parallax at the selected marker distance or project at infinity if no marker is selected.
        Vector3 offset = Vector3.zero;
        if (marker.HasValue)
        {
            float distance = frame.InverseTransformPoint(marker.Value).magnitude;
            if (distance > 0.001f && !float.IsInfinity(distance))
                offset = (frame.position - projCam.transform.position) / distance;
        }

        // Use camera-relative vectors to avoid projection drift when the floating origin moves.
        Matrix4x4 vp = projCam.projectionMatrix * projCam.worldToCameraMatrix;
        Matrix4x4 basis = frame.localToWorldMatrix;
        float radians = angle * Mathf.Deg2Rad;
        float radius = Mathf.Sin(radians);
        Vector3 c = ClipXYW(vp, offset + basis.MultiplyVector(Vector3.forward) * Mathf.Cos(radians));
        Vector3 x = ClipXYW(vp, basis.MultiplyVector(Vector3.right) * radius);
        Vector3 y = ClipXYW(vp, basis.MultiplyVector(Vector3.up) * radius);
        // Skip curve subdivision when projections are invalid during scene transitions.
        if (!(c.sqrMagnitude + x.sqrMagnitude + y.sqrMagnitude < float.PositiveInfinity)) return;
        color.a *= 0.8f;
        var arc = new ScreenArc { Hud = this, View = projCam.pixelRect, Color = color, Width = Mathf.Max(1f, 1.6f * S) };
        arc.Quarter(c, x, y);
        arc.Quarter(c, y, -x);
        arc.Quarter(c, -x, -y);
        arc.Quarter(c, -y, x);
    }

    static Vector3 ClipXYW(Matrix4x4 vp, Vector3 v)
    {
        Vector4 p = vp * new Vector4(v.x, v.y, v.z, 0f);
        return new Vector3(p.x, p.y, p.w);
    }

    // Represent each quadrant as a rational quadratic Bezier curve in homogeneous coordinates.
    // Clip behind the camera before perspective division to avoid lines across the screen when the nose is out of view.
    struct ScreenArc
    {
        public FlightHud Hud;
        public Rect View;
        public Color Color;
        public float Width;

        public void Quarter(Vector3 center, Vector3 u, Vector3 v)
        {
            Draw(center + u, (center + u + v) * 0.70710678f, center + v, 0);
        }

        Vector2 Pixel(Vector3 p)
        {
            return new Vector2(View.x + View.width * 0.5f * (1f + p.x / p.z),
                View.y + View.height * 0.5f * (1f + p.y / p.z));
        }

        static int Outside(Vector3 p)
        {
            return (p.x < -p.z ? 1 : 0) | (p.x > p.z ? 2 : 0) |
                   (p.y < -p.z ? 4 : 0) | (p.y > p.z ? 8 : 0) | (p.z <= 0.000001f ? 16 : 0);
        }

        void Draw(Vector3 a, Vector3 b, Vector3 c, int depth)
        {
            int ma = Outside(a), mb = Outside(b), mc = Outside(c);
            if ((ma & mb & mc) != 0) return;
            if ((ma | mb | mc) == 0)
            {
                Vector2 start = Pixel(a), end = Pixel(c), chord = end - start, control = Pixel(b) - start;
                float t = Mathf.Clamp01(Vector2.Dot(control, chord) / Mathf.Max(1e-10f, chord.sqrMagnitude));
                if ((control - chord * t).sqrMagnitude <= 0.25f || depth >= 16)
                {
                    if (chord.sqrMagnitude > 0.0001f) Hud.Line(start, end, Width, Color, false);
                    return;
                }
            }
            if (depth >= 16) return;
            Vector3 ab = (a + b) * 0.5f, bc = (b + c) * 0.5f, mid = (ab + bc) * 0.5f;
            Draw(a, ab, mid, depth + 1);
            Draw(mid, bc, c, depth + 1);
        }
    }
}
