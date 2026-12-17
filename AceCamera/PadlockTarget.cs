using Assets.Scripts.Flight.Combat;
using System;
using UnityEngine;

// The game can remove a dead target and select its replacement in one update.
// Retain only the target actually framed by the camera, independent of weapon selection.
public sealed class PadlockTarget
{
    ITarget tracked;
    Vector3 lastPosition;
    Vector3 lastOffset;
    float elapsed;
    public bool AfterDeath { get; private set; }

    public void Reset()
    {
        tracked = null;
        elapsed = 0f;
        AfterDeath = false;
    }

    public void ApplyFloatingOriginShift(Vector3 delta)
    {
        lastPosition += delta;
    }

    static bool Dead(ITarget target)
    {
        try { return target.IsDead; }
        catch (MissingReferenceException) { return true; }
        catch (NullReferenceException) { return true; }
    }

    static bool TryPosition(ITarget target, out Vector3 position)
    {
        position = Vector3.zero;
        try { position = target.Position; }
        catch (MissingReferenceException) { return false; }
        catch (NullReferenceException) { return false; }
        return position.sqrMagnitude < float.PositiveInfinity;
    }

    public static bool TryLivePosition(ITarget target, out Vector3 position)
    {
        position = Vector3.zero;
        return target != null && !Dead(target) && TryPosition(target, out position);
    }

    public bool Resolve(ITarget selected, Vector3 focus, bool requested, float duration, float dt, out Vector3 position)
    {
        position = Vector3.zero;
        if (!requested)
        {
            Reset();
            return false;
        }

        if (!AfterDeath && tracked != null && Dead(tracked))
            AfterDeath = true;

        if (AfterDeath)
        {
            elapsed += dt;
            if (elapsed < duration)
            {
                // A wreck can keep moving while its transform survives. Stop reading it
                // if it vanishes or jumps to a distant respawn / pool location.
                float maxStep = 100f + 2000f * dt;
                if (tracked != null && TryPosition(tracked, out var wreck) &&
                    (wreck - lastPosition).sqrMagnitude <= maxStep * maxStep &&
                    (wreck - focus).sqrMagnitude > 1f)
                {
                    lastPosition = wreck;
                    lastOffset = wreck - focus;
                }
                else
                {
                    tracked = null;
                }
                position = focus + lastOffset;
                return true;
            }
            Reset();
        }

        if (!TryLivePosition(selected, out position) || (position - focus).sqrMagnitude <= 1f)
        {
            Reset();
            return false;
        }
        tracked = selected;
        lastPosition = position;
        lastOffset = position - focus;
        return true;
    }
}
