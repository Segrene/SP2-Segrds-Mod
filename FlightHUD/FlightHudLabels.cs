using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts.Craft;
using Assets.Scripts.Craft.Parts.Modifiers;
using Assets.Scripts.Flight.Cameras;
using Jundroo.Common.Utils;
using UnityEngine;
using UnityEngine.Rendering;

public partial class FlightHud
{
    const BindingFlags LabelFields = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly FieldInfo dynamicTextField = typeof(LabelScript).GetField("_dynamicText", LabelFields);
    static readonly FieldInfo overlayField = typeof(CameraManagerScript).GetField("_overlayCamera", LabelFields);
    readonly List<MeshRenderer> ftRenderers = new List<MeshRenderer>();
    readonly List<MeshRenderer> maskedRenderers = new List<MeshRenderer>();
    AircraftScript labelOwner;
    Camera labelOverlay, labelPass;
    float nextLabelScan;

    void PrepareLabelMask()
    {
        RestoreLabels(); // Also recover from an interrupted render pass.
        if (!cfg.HideFtLabels || worldOpen || !HudVisible() || !mainCam || !ac || dynamicTextField == null)
        {
            ClearLabelMask();
            return;
        }
        if (labelOwner == ac && Time.unscaledTime < nextLabelScan) return;
        nextLabelScan = Time.unscaledTime + 2f;
        labelOwner = ac;
        labelOverlay = overlayField?.GetValue(CameraManagerScript.Instance) as Camera;
        ftRenderers.Clear();
        foreach (var label in ac.GetComponentsInChildren<LabelScript>(true))
        {
            // SP2 creates a parser even for static placards.
            if (!label || !label.Label || label.PartScript?.Aircraft != ac ||
                !(dynamicTextField.GetValue(label) is DynamicExpressionText input) || !input.HasDynamicInput) continue;
            var text = label.Label;
            var main = text.GetComponent<MeshRenderer>();
            if (main) ftRenderers.Add(main);
            foreach (var sub in text.GetComponentsInChildren<TMPro.TMP_SubMesh>(true))
            {
                var child = sub.GetComponent<MeshRenderer>();
                if (child) ftRenderers.Add(child);
            }
        }
    }

    void BeginLabelMask(ScriptableRenderContext context, Camera cam)
    {
        if (labelPass || !cam || (cam != mainCam && cam != labelOverlay) || !labelOwner ||
            labelOwner != ac || worldOpen || !cfg.HideFtLabels || !HudVisible()) return;
        labelPass = cam;
        foreach (var renderer in ftRenderers)
        {
            // Leave stock visibility and WutheringWinds strike outages intact.
            if (!renderer || renderer.forceRenderingOff) continue;
            renderer.forceRenderingOff = true;
            maskedRenderers.Add(renderer);
        }
    }

    void EndLabelMask(ScriptableRenderContext context, Camera cam)
    {
        if (labelPass == cam) RestoreLabels();
    }

    void RestoreLabels()
    {
        foreach (var renderer in maskedRenderers) if (renderer) renderer.forceRenderingOff = false;
        maskedRenderers.Clear();
        labelPass = null;
    }

    void ClearLabelMask()
    {
        RestoreLabels();
        ftRenderers.Clear();
        labelOwner = null;
        labelOverlay = null;
    }
}
