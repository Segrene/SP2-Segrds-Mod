using System.Collections.Generic;
using Assets.Scripts.Flight;
using Assets.Scripts.Flight.Combat;
using Assets.Scripts.Flight.UI;
using Assets.Scripts.Flight.UI.Targeting;
using UnityEngine;

public partial class FlightHud
{
    FlightUIScript markerUi;
    Transform markerRoot;
    readonly List<ITargetBox> boxes = new List<ITargetBox>();
    Dictionary<Component, CanvasGroup> shownBoxes = new Dictionary<Component, CanvasGroup>();
    Dictionary<Component, CanvasGroup> nextBoxes = new Dictionary<Component, CanvasGroup>();

    static Target VisibleTarget(TrackedTarget entry)
    {
        var target = entry?.Target;
        if (target == null || entry.Occluded || !target.Visible || target.IsDead) return null;
        if (target.MaxVisibleRange > 0 && entry.Distance > target.MaxVisibleRange) return null;
        return target;
    }

    // F9 fades the flight UI root. SP2 still updates each box, including its size,
    // team color, distance and lock animation. Keep just those widgets visible.
    void UpdateTargetBoxes()
    {
        var ui = FlightSceneScript.Instance?.FlightUI;
        if (ui == null || ui.Visible || !cfg.KeepMarkers || ac == null || mainCam == null || !HudVisible() ||
            ui.TargetingSystem == null || ui.TargetingSystem.Aircraft != ac)
        {
            ReleaseTargetBoxes();
            return;
        }
        if (markerUi != ui || markerRoot == null)
        {
            ReleaseTargetBoxes();
            markerUi = ui;
            markerRoot = ui.RootWidget?.FindWidget("target-boxes")?.transform;
            if (markerRoot == null) return;
        }

        markerRoot.GetComponentsInChildren(false, boxes);
        foreach (var box in boxes)
        {
            var view = box as Component;
            if (view == null) continue;
            var entry = box.TrackedTarget;
            if (entry == null || !entry.IsTracking || VisibleTarget(entry) == null) continue;

            if (!shownBoxes.TryGetValue(view, out var group) || group == null)
            {
                // Never take ownership of another component's input or opacity settings.
                if (view.TryGetComponent<CanvasGroup>(out _)) continue;
                group = view.gameObject.AddComponent<CanvasGroup>();
                group.interactable = false;
                group.blocksRaycasts = false;
                group.ignoreParentGroups = true;
            }
            shownBoxes.Remove(view);
            nextBoxes[view] = group;
        }
        boxes.Clear();
        // Anything left in the old set lost visibility or left this aircraft.
        RestoreGroups(shownBoxes);
        var empty = shownBoxes;
        shownBoxes = nextBoxes;
        nextBoxes = empty;
    }

    static void RestoreGroups(Dictionary<Component, CanvasGroup> groups)
    {
        foreach (var group in groups.Values)
        {
            if (group == null) continue;
            // Destroy is deferred. Restore stock rendering and clicks this frame.
            group.ignoreParentGroups = false;
            group.interactable = true;
            group.blocksRaycasts = true;
            Destroy(group);
        }
        groups.Clear();
    }

    void ReleaseTargetBoxes()
    {
        if (ReferenceEquals(markerUi, null)) return;
        RestoreGroups(shownBoxes);
        RestoreGroups(nextBoxes);
        boxes.Clear();
        markerUi = null;
        markerRoot = null;
    }
}
