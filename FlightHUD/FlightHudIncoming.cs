using System.Collections.Generic;
using Assets.Scripts.Craft.Parts.Modifiers.Weapons;
using Assets.Scripts.Flight;
using Assets.Scripts.Flight.Combat;
using Assets.Scripts.Flight.UI;
using Assets.Scripts.Flight.WorldObjects.Combat;
using UnityEngine;

public partial class FlightHud
{
    RectTransform warningRect;
    Canvas warningCanvas;
    MissileScript[] craftMarkers;
    AntiAircraftMissileScript[] sceneMarkers;
    float nextMarkerRefresh;

    void ClearIncoming()
    {
        craftMarkers = null;
        sceneMarkers = null;
        warningRect = null;
        warningCanvas = null;
        nextMarkerRefresh = 0f;
        markerLabels.Clear();
    }

    void MirrorWarning(TargetingSystem.WarningState state)
    {
        if (state == TargetingSystem.WarningState.None) return;
        var ui = FlightSceneScript.Instance.FlightUI;
        // Screenshot mode toggles the instance's Visible property in SP2.
        // Never paint over the game's own text, even when UI scale differs.
        if (ui == null || (ui.Visible && !FlightUIScript.UIHidden) || cfg.HideWithUi) return;
        if (warningRect == null)
        {
            var widget = ui.RootWidget?.FindWidget("lock-warning-text");
            warningRect = widget != null ? widget.transform as RectTransform : null;
            warningCanvas = warningRect != null ? warningRect.GetComponentInParent<Canvas>(true) : null;
        }
        Vector2 point = G(W * 0.5f, H * 0.2f);
        if (warningRect != null && warningCanvas != null)
        {
            var camera = warningCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : warningCanvas.worldCamera;
            point = RectTransformUtility.WorldToScreenPoint(camera, warningRect.TransformPoint(warningRect.rect.center));
        }
        Label(point, state == TargetingSystem.WarningState.Locked ? "LOCKED" : "WARNING",
            Mathf.RoundToInt(20 * S), TextAnchor.MiddleCenter, cfg.PullColor, false);
    }

    // The SP2 scene and craft components wrap the displayed target in TrackedTarget.
    // A warning string alone does not supply a marker position.
    bool IsLocalMarker(TrackedTarget tracked)
    {
        var target = tracked?.Target;
        return target != null && !target.IsDead &&
            (ReferenceEquals(target, ac.Target) || ReferenceEquals(target.Player?.Aircraft, ac));
    }

    void BuildIncoming()
    {
        float now = Time.unscaledTime;
        if (craftMarkers == null || now >= nextMarkerRefresh)
        {
            craftMarkers = FindObjectsByType<MissileScript>(FindObjectsSortMode.None);
            sceneMarkers = FindObjectsByType<AntiAircraftMissileScript>(FindObjectsSortMode.None);
            nextMarkerRefresh = now + 0.25f;
        }
        markerLabels.Clear();
        foreach (var marker in craftMarkers)
        {
            if (marker == null || !marker.isActiveAndEnabled || !marker.Fired || marker.Detonated ||
                marker.OutOfFuel || !marker.IsLocked || !IsLocalMarker(marker.CurrentTarget)) continue;
            AddIncoming(marker.transform.position, cockpitPos);
        }
        foreach (var marker in sceneMarkers)
        {
            if (marker == null || !marker.isActiveAndEnabled || !IsLocalMarker(marker.Target)) continue;
            AddIncoming(marker.transform.position, cockpitPos);
        }
        FlushIncoming();
    }

    struct MarkerLabel { public Vector2 Point; public int Count; }
    readonly List<MarkerLabel> markerLabels = new List<MarkerLabel>();
    Color WarningInk => new Color(1f, 0.24f, 0.14f, cfg.Color.a);

    void FlushIncoming()
    {
        foreach (var item in markerLabels)
            Label(item.Point, item.Count == 1 ? "MSL" : "MSL x" + item.Count, Mathf.RoundToInt(15f * S),
                TextAnchor.MiddleCenter, WarningInk, false);
    }

    void AddIncoming(Vector3 world, Vector3 origin)
    {
        Vector3 delta = world - origin;
        if (!(delta.sqrMagnitude > 0.001f)) return;
        Color red = WarningInk;
        if (mapVisible && cfg.MapTraffic)
        {
            Vector2 p = map.Offset(XZ(delta));
            float size = map.Scale * 5f;
            if (map.Contains(p, size))
                for (int i = 0; i < 4; i++)
                    Line(p + smallCircle[i * 4] * size, p + smallCircle[(i + 1) * 4] * size, 1.8f * map.Scale, red, false);
        }

        Vector3 projected = projCam.WorldToScreenPoint(world);
        Rect viewport = projCam.pixelRect;
        bool inside = projected.z > 0f && viewport.Contains((Vector2)projected);
        Vector2 dir, tip;
        if (inside)
        {
            dir = projected.y > viewport.yMax - 46f * S ? Vector2.up : Vector2.down;
            tip = (Vector2)projected - dir * (6f * S);
            if (projected.x < viewport.xMin + 12f * S || projected.x > viewport.xMax - 12f * S)
            {
                dir = projected.x < viewport.center.x ? Vector2.left : Vector2.right;
                if (projected.y < viewport.yMin + 12f * S || projected.y > viewport.yMax - 12f * S)
                    dir = (dir + (projected.y < viewport.center.y ? Vector2.down : Vector2.up)).normalized;
                tip = (Vector2)projected - dir * (6f * S);
            }
        }
        else
        {
            Vector3 local = projCam.transform.InverseTransformPoint(world).normalized;
            dir = new Vector2(local.x, local.y);
            dir = dir.sqrMagnitude < 0.0001f ? Vector2.down : dir.normalized;
            tip = viewport.center + dir * (Mathf.Min(viewport.width, viewport.height) * 0.29f);
        }
        Vector2 side = new Vector2(-dir.y, dir.x);
        for (int i = 0; i < (projected.z <= 0f ? 2 : 1); i++)
        {
            Line(tip, tip + (side * 9f - dir * 11f) * S, 3f * S, red, false);
            Line(tip, tip - (side * 9f + dir * 11f) * S, 3f * S, red, false);
            tip -= dir * (9f * S);
        }
        Vector2 text = tip - dir * (24f * S);
        text.x = Mathf.Clamp(text.x, viewport.xMin + 39f * S, viewport.xMax - 39f * S);
        text.y = Mathf.Clamp(text.y, viewport.yMin + 12f * S, viewport.yMax - 12f * S);
        for (int i = 0; i < markerLabels.Count; i++)
        {
            var group = markerLabels[i];
            if (Mathf.Abs(text.x - group.Point.x) > 75f * S || Mathf.Abs(text.y - group.Point.y) > 22f * S) continue;
            group.Count++;
            group.Point += (text - group.Point) / group.Count;
            markerLabels[i] = group;
            return;
        }
        markerLabels.Add(new MarkerLabel { Point = text, Count = 1 });
    }
}
