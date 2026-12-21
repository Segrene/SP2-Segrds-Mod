using System.Collections.Generic;
using UnityEngine;

public partial class WutheringWinds
{
    static readonly string[] targetIds = { "target-boxes", "center-reticle", "offscreen-indicator" };
    static readonly string[] gaugeIds = { "speed-text", "altitude-text", "fuel-text", "throttle-text" };
    readonly List<CanvasRenderer> renderers = new List<CanvasRenderer>();
    readonly List<(CanvasRenderer renderer, float before, float written)> dimmed =
        new List<(CanvasRenderer, float, float)>();

    // Keep layout, raycasts, button state and the F9 CanvasGroups intact.
    void FlickerWidgets()
    {
        if (!cfg.StrikeHudGlitch || strikeAge >= 3.2f || scene == null ||
            scene.FlightUI == null || scene.FlightUI.RootWidget == null) return;
        var root = scene.FlightUI.RootWidget;
        int frame = Mathf.FloorToInt(strikeAge * 18);
        float fade = (1 - strikeAge / 3.2f) * Mathf.Repeat(frame * 0.618f + strikeSeed % 31 * 0.17f, 1f);
        if (fade < 0.12f) return;
        if (cfg.StrikeTargetGlitch) Dim(targetIds);
        if (cfg.StrikeGaugeGlitch) Dim(gaugeIds);

        void Dim(string[] names)
        {
            foreach (string id in names)
            {
                var widget = root.FindWidget(id);
                if (widget == null) continue;
                widget.GetComponentsInChildren(false, renderers);
                foreach (var renderer in renderers)
                {
                    float before = renderer.GetAlpha();
                    float written = before * (1 - fade);
                    renderer.SetAlpha(written);
                    dimmed.Add((renderer, before, written));
                }
                renderers.Clear();
            }
        }
    }

    void RestoreWidgets()
    {
        foreach (var item in dimmed)
            if (item.renderer != null && Mathf.Approximately(item.renderer.GetAlpha(), item.written))
                item.renderer.SetAlpha(item.before);
        dimmed.Clear();
    }
}
