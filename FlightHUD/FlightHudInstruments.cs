using System.Collections.Generic;
using Assets.Scripts.Flight;
using Assets.Scripts.Flight.UI;
using UnityEngine;

public partial class FlightHud
{
    readonly Vector3[] corners = new Vector3[4];
    readonly List<Rect> panelRects = new List<Rect>();
    float panelTop;
    RectTransform panelRoot;
    Canvas panelCanvas;
    UnityEngine.UI.Graphic[] panelGraphics;

    void ClipInstruments()
    {
        panelRects.Clear();
        panelTop = 0;
        if (!cfg.AvoidGameUi || FlightUIScript.UIHidden) return;
        var panel = FlightSceneScript.Instance.FlightUI?.InstrumentPanel;
        if (panel == null || !panel.gameObject.activeInHierarchy) return;
        if (panelRoot == null || panelRoot != panel.transform)
        {
            panelRoot = panel.transform as RectTransform;
            panelCanvas = panel.GetComponentInParent<Canvas>();
            panelGraphics = panel.GetComponentsInChildren<UnityEngine.UI.Graphic>(true);
        }
        if (panelCanvas == null || panelRoot == null || !panelCanvas.isActiveAndEnabled) return;
        var camera = panelCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : panelCanvas.worldCamera;
        // The SP2 panel root may occupy the whole screen. Bound its visible children instead.
        foreach (var graphic in panelGraphics)
        {
            if (graphic == null || !graphic.isActiveAndEnabled || graphic.color.a < 0.01f || graphic.canvasRenderer.cull) continue;
            graphic.rectTransform.GetWorldCorners(corners);
            Vector2 lo = new Vector2(W, H), hi = Vector2.zero;
            foreach (var corner in corners)
            {
                Vector2 point = RectTransformUtility.WorldToScreenPoint(camera, corner);
                lo = Vector2.Min(lo, point);
                hi = Vector2.Max(hi, point);
            }
            if (hi.y <= 0 || lo.y >= H * 0.45f || hi.y - lo.y > H * 0.45f || hi.x - lo.x > W * 0.8f) continue;
            var r = Rect.MinMaxRect(lo.x - S, lo.y - S, hi.x + S, hi.y + S);
            bool contained = false;
            foreach (var outer in panelRects)
                if (outer.Contains(lo) && outer.Contains(hi)) { contained = true; break; }
            if (contained) continue;
            panelRects.Add(r);
            panelTop = Mathf.Max(panelTop, r.yMax);
        }
        if (panelRects.Count == 0) return;
        CutLines(topSegs);
    }

    // Keep pitch bars and the horizon clear of the HUD's own text, also with stock UI hidden.
    void ClipFixedReadouts()
    {
        float y = H - ColumnY;
        if (cfg.SpeedColumn || cfg.Fuel || cfg.Throttle || cfg.ActivationGroups)
            panelRects.Add(new Rect(LeftColumnX - 164 * S, y - 130 * S, 175 * S, 246 * S));
        if (cfg.AltColumn)
            panelRects.Add(new Rect(RightColumnX - 8 * S, y - 156 * S, AltBoxWidth + 92 * S, 180 * S));
        if (cfg.HeadingTape)
        {
            float half = 0.22f * H * Mathf.Clamp(cfg.HudScale, 0.7f, 1.5f);
            panelRects.Add(new Rect(W * 0.5f - half, H * (1 - cfg.TapeY) - 42 * S, 2 * half, 76 * S));
        }
        foreach (var rect in panelRects) panelTop = Mathf.Max(panelTop, rect.yMax);
        CutLines(farSegs);
        for (int n = lbls.Count - 1; n >= 0; --n)
            if (lbls[n].Far && IntersectsPanel(lbls[n].P, lbls[n].Size)) lbls.RemoveAt(n);
    }

    bool IntersectsPanel(Vector2 p, float pad)
    {
        foreach (var r in panelRects)
            if (p.x >= r.xMin - pad && p.x <= r.xMax + pad && p.y >= r.yMin - pad && p.y <= r.yMax + pad)
                return true;
        return false;
    }

    static bool ClipAxis(float a, float d, float min, float max, ref float enter, ref float exit)
    {
        if (Mathf.Abs(d) < 0.0001f) return a >= min && a <= max;
        float u = (min - a) / d, v = (max - a) / d;
        enter = Mathf.Max(enter, Mathf.Min(u, v));
        exit = Mathf.Min(exit, Mathf.Max(u, v));
        return enter < exit;
    }

    // Clip intersections even when both endpoints lie outside. Preserve alpha at each cut.
    void CutLines(List<Seg> lines)
    {
        float outline = cfg.Outline ? Mathf.Max(1f, 1.2f * S) : 0f;
        for (int i = 0; i < lines.Count; i++)
        {
            Seg line = lines[i];
            float pad = line.W * 0.5f + outline;
            if (Mathf.Min(line.A.y, line.B.y) > panelTop + pad) continue;
            for (int j = 0; j < panelRects.Count; j++)
            {
                Vector2 delta = line.B - line.A;
                float enter = 0f, exit = 1f;
                Rect r = panelRects[j];
                if (!ClipAxis(line.A.x, delta.x, r.xMin - pad, r.xMax + pad, ref enter, ref exit) ||
                    !ClipAxis(line.A.y, delta.y, r.yMin - pad, r.yMax + pad, ref enter, ref exit)) continue;
                if (exit < 0.99999f)
                {
                    Seg tail = line;
                    tail.A += delta * exit;
                    tail.CA = Color.Lerp(line.CA, line.CB, exit);
                    if (enter <= 0.00001f) { lines[i] = line = tail; continue; }
                    lines.Add(tail);
                }
                if (enter <= 0.00001f)
                {
                    lines[i] = lines[lines.Count - 1];
                    lines.RemoveAt(lines.Count - 1);
                    i--;
                    break;
                }
                line.B = line.A + delta * enter;
                line.CB = Color.Lerp(line.CA, line.CB, enter);
                lines[i] = line;
            }
        }
    }
}
