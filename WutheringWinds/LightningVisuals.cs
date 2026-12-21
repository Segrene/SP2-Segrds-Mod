using UnityEngine;

public partial class WutheringWinds
{
    Light impactLight;
    float strokeDuration, strokeAge, strokeWidth;
    Vector3 impactPoint;
    bool coronaReady;
    readonly Vector3[] tips = new Vector3[4];
    readonly Vector3[] arc = new Vector3[7];

    void BeginStroke(Vector3 end, float distance, bool direct)
    {
        strokeAge = 0;
        strokeDuration = direct ? 0.44f : 0.34f;
        strokeWidth = direct ? Mathf.Clamp(distance * 0.003f, 1.5f, 8f) : 5f;
        impactPoint = end + Vector3.up * 4f;
        impactLight.enabled = direct;
        var core = trunk.ToArray();
        for (int i = 0; i <= Glow; i++)
        {
            var line = bolts[i];
            bool main = i == 0 || i == Glow;
            if (!main && i > branches.Count) { line.enabled = false; continue; }
            var points = main ? core : branches[i - 1].ToArray();
            line.positionCount = points.Length;
            line.SetPositions(points);
            line.enabled = true;
        }
        SetStroke(WeatherOffset, 1);
    }

    void UpdateStroke(Vector3 offset)
    {
        if (strokeDuration <= 0) return;
        strokeAge += Time.deltaTime;
        float t = strokeAge / strokeDuration;
        if (t >= 1)
        {
            for (int i = 0; i <= Glow; ++i) bolts[i].enabled = false;
            impactLight.enabled = false;
            strokeDuration = 0;
            return;
        }
        // Two return strokes followed by a fading channel, as in SP1.
        float level = t < 0.16f ? 1f : t < 0.27f ? 0.28f : t < 0.44f ? 0.92f :
            Mathf.Pow((1f - t) / 0.56f, 1.8f) * (0.65f + 0.35f * Mathf.Sin(strokeAge * 95f));
        SetStroke(offset, level);
    }

    void SetStroke(Vector3 offset, float level)
    {
        float width = strokeWidth * Mathf.Lerp(0.45f, 1.1f, level);
        for (int i = 0; i <= Glow; i++)
        {
            var line = bolts[i];
            line.transform.position = -offset;
            line.startWidth = width * (i == 0 ? 1 : i == Glow ? 3.4f : 0.55f);
            line.endWidth = width * (i == 0 ? 0.65f : i == Glow ? 2.1f : 0.12f);
            var color = i == Glow ? new Color(0.42f, 0.68f, 1, level * 0.34f) :
                i == 0 ? new Color(0.96f, 0.99f, 1, level) : new Color(0.75f, 0.88f, 1, level * 0.85f);
            line.startColor = color;
            if (i != 0 && i != Glow) color.a = 0;
            line.endColor = color;
        }
        // Local light only. Leave the game's primary directional sun alone.
        if (!impactLight.enabled) return;
        impactLight.transform.position = impactPoint - offset;
        impactLight.intensity = 45f * level;
    }

    // Find the extremities of attached parts once per warning. Store in
    // cockpit coordinates so rolls and origin shifts carry the arcs along.
    void FindTips(Transform cockpitTransform)
    {
        for (int i = 0; i < tips.Length; ++i) tips[i] = Vector3.zero;
        foreach (var part in aircraft.SyncParts)
        {
            if (!part || part.Aircraft != aircraft || !part.Body || part.Body.IsDebris ||
                !part.Body.ConnectedToMainCockpit) continue;
            var p = cockpitTransform.InverseTransformPoint(part.transform.position);
            if (p.x < tips[0].x) tips[0] = p;
            if (p.x > tips[1].x) tips[1] = p;
            if (p.z < tips[2].z) tips[2] = p;
            if (p.z > tips[3].z) tips[3] = p;
        }
        coronaReady = true;
    }

    void UpdateCorona()
    {
        if (countdown <= 0 || aircraft == null || aircraft.MainCockpit == null || aircraft.SyncParts == null)
        {
            for (int i = Corona; i < bolts.Length; ++i) bolts[i].enabled = false;
            coronaReady = false;
            return;
        }
        var frame = aircraft.MainCockpit.transform;
        if (!coronaReady) FindTips(frame);
        float charge = Mathf.Clamp01(1 - countdown / Mathf.Max(0.01f, cfg.StrikeWarningSec));
        int tick = Mathf.FloorToInt(simTime * 28);
        // Stagger the three channels so they do not all blink out together.
        float phase = Mathf.Repeat(tick * 0.618034f, 1);
        for (int i = 0; i < 3; ++i)
        {
            var line = bolts[Corona + i];
            Vector3 a = tips[i], b = tips[3];
            float length = Vector3.Distance(a, b);
            uint seed = unchecked((uint)tick * 374761393u + (uint)i * 668265263u);
            float Next()
            {
                seed = unchecked(seed * 1664525u + 1013904223u);
                return (seed >> 8) / 16777216f;
            }
            line.enabled = length > 0.1f && Mathf.Repeat(phase + i / 3f, 1) < 0.36f + 0.64f * charge;
            if (!line.enabled) continue;
            float size = Mathf.Clamp(length * 0.07f, 0.1f, 1.4f);
            for (int k = 0; k < arc.Length; k++)
            {
                Vector3 p = Vector3.Lerp(a, b, k / (arc.Length - 1f));
                if (k != 0 && k != arc.Length - 1)
                {
                    // Lift the channel above the skin between its contact points.
                    p.y += size * Mathf.Sin(Mathf.PI * k / (arc.Length - 1));
                    p += new Vector3(Next() - 0.5f, Next() - 0.25f, Next() - 0.5f) * (2 * size * charge);
                }
                arc[k] = p;
            }
            line.transform.SetPositionAndRotation(frame.position, frame.rotation);
            line.positionCount = arc.Length;
            line.SetPositions(arc);
            line.startWidth = Mathf.Lerp(0.035f, 0.11f, charge);
            line.endWidth = line.startWidth * 0.6f;
            line.startColor = line.endColor = new Color(0.55f, 0.85f, 1, 0.35f + 0.55f * charge);
        }
    }
}
