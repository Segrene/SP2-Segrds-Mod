// Glyph layout and fixed-width cells follow FlightHUD 1.23. On SP2 the
// distant layer runs inside the flight camera's URP render graph.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

public partial class FlightHud
{
    Font hudFont;
    TextGenerator hudText;
    Material textTop, textDepth;
    struct HudText { public string S; public int Size; }
    readonly List<HudText> hudTexts = new List<HudText>(256);
    FarTextPass farText;
    int farLabelsDrawnFrame = -1, depthCheckedFrame = -1;

    void DisposeText()
    {
        if (textTop) Destroy(textTop);
        if (textDepth) Destroy(textDepth);
        if (farText != null && farText.Mesh) Destroy(farText.Mesh);
        farText = null;
        textTop = textDepth = null;
        hudText = null;
        farLabelsDrawnFrame = depthCheckedFrame = -1;
    }

    void QueueFarText(ScriptableRenderContext context, Camera camera)
    {
        if (!camera || camera != mainCam || camera.stereoEnabled || worldOpen || !InLevel() ||
            !cfg.DrawBehind || common.ClassicText || !HudVisible()) return;
        var extra = camera.GetComponent<UniversalAdditionalCameraData>();
        if (!extra || extra.scriptableRenderer == null) return;
        if (farText == null) farText = new FarTextPass(this);
        extra.scriptableRenderer.EnqueuePass(farText);
    }

    sealed class FarTextPass : ScriptableRenderPass
    {
        readonly FlightHud hud;
        public readonly Mesh Mesh = new Mesh { name = "FlightHUD distant labels", hideFlags = HideFlags.HideAndDontSave };
        readonly List<Vector3> points = new List<Vector3>(2048);
        readonly List<Color32> colors = new List<Color32>(2048);
        readonly List<Vector2> coords = new List<Vector2>(2048);
        readonly List<int> indices = new List<int>(3072);

        public FarTextPass(FlightHud owner)
        {
            hud = owner;
            Mesh.MarkDynamic();
            renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing + 1;
        }

        public void Add(IList<UIVertex> verts, Vector2 at, Color c)
        {
            int start = points.Count;
            int n = verts.Count - verts.Count % 4;
            for (int i = 0; i < n; ++i)
            {
                UIVertex v = verts[i];
                points.Add(at + (Vector2)v.position);
                coords.Add(v.uv0);
                colors.Add(c);
            }
            for (int j = start; j < points.Count; j += 4)
            {
                indices.Add(j); indices.Add(j + 1); indices.Add(j + 2);
                indices.Add(j); indices.Add(j + 2); indices.Add(j + 3);
            }
        }

        sealed class Batch
        {
            public FlightHud Hud;
            public Matrix4x4 Matrix;
        }

        static void Draw(Batch data, RasterGraphContext context)
        {
            var hud = data.Hud;
            context.cmd.DrawMesh(hud.farText.Mesh, data.Matrix, hud.textDepth, 0, 0);
            hud.farLabelsDrawnFrame = Time.frameCount;
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
        {
            var camera = frameData.Get<UniversalCameraData>().camera;
            var resources = frameData.Get<UniversalResourceData>();
            if (!hud || camera != hud.mainCam || hud.worldOpen || !hud.HudVisible() ||
                !resources.activeDepthTexture.IsValid() || !resources.activeColorTexture.IsValid()) return;
            if (hud.builtFrame != Time.frameCount) hud.BuildFrame();
            points.Clear(); colors.Clear(); coords.Clear(); indices.Clear();
            hud.depthCheckedFrame = Time.frameCount;
            if (!hud.EmitLabels(this) || points.Count == 0) return;
            Mesh.Clear();
            Mesh.SetVertices(points);
            Mesh.SetUVs(0, coords);
            Mesh.SetColors(colors);
            Mesh.SetTriangles(indices, 0);
            // Map screen pixels to a plane just behind the aircraft. Use the
            // camera's projection, including off-centre perspective.
            float z = Mathf.Clamp(hud.depthD, camera.nearClipPlane + 0.01f, camera.farClipPlane * 0.999f);
            Vector3 origin = camera.ViewportToWorldPoint(new Vector3(0, 0, z));
            var matrix = Matrix4x4.identity;
            matrix.SetColumn(0, (camera.ViewportToWorldPoint(new Vector3(1, 0, z)) - origin) / hud.W);
            matrix.SetColumn(1, (camera.ViewportToWorldPoint(new Vector3(0, 1, z)) - origin) / hud.H);
            matrix.SetColumn(2, camera.transform.forward);
            matrix.SetColumn(3, new Vector4(origin.x, origin.y, origin.z, 1));
            using (var builder = graph.AddRasterRenderPass<Batch>("FlightHUD distant labels", out var batch))
            {
                batch.Hud = hud;
                batch.Matrix = matrix;
                builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.Read);
                builder.SetRenderFunc<Batch>(Draw);
            }
        }
    }

    static Vector2 AnchorPivot(TextAnchor a)
    {
        int i = (int)a;   // UpperLeft 0 ... LowerRight 8
        return new Vector2((i % 3) * 0.5f, 1f - (i / 3) * 0.5f);
    }

    static TextGenerationSettings TextSettings(Font font, int size, TextAnchor anchor, Vector2 extents)
    {
        return new TextGenerationSettings
        {
            font = font, fontSize = size, fontStyle = FontStyle.Bold, color = Color.white,
            scaleFactor = 1f, lineSpacing = 1f, richText = false, textAnchor = anchor, alignByGeometry = false,
            pivot = AnchorPivot(anchor), generationExtents = extents,
            horizontalOverflow = HorizontalWrapMode.Overflow, verticalOverflow = VerticalWrapMode.Overflow,
            updateBounds = false, resizeTextForBestFit = false
        };
    }

    Material TextMaterial(CompareFunction depth)
    {
        var m = new Material(Canvas.GetDefaultCanvasMaterial()) { hideFlags = HideFlags.HideAndDontSave };
        m.SetInt("unity_GUIZTestMode", (int)depth);
        m.SetVector("_TextureSampleAdd", new Vector4(1f, 1f, 1f, 0f));
        return m;
    }

    void DrawLabelsFlat()
    {
        if (lbls.Count == 0) return;
        if (common.ClassicText) { FlushLabels(); return; }
        GL.PushMatrix();
        GL.LoadPixelMatrix(0f, W, 0f, H);
        bool drawn;
        try { drawn = EmitLabels(null); }
        finally { GL.PopMatrix(); }
        if (!drawn) FlushLabels();
    }

    bool EmitLabels(FarTextPass depth)
    {
        if (!hudFont) hudFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (!hudFont) return false;
        if (hudText == null) hudText = new TextGenerator(64);
        hudTexts.Clear();
        bool any = false;
        bool farDone = farLabelsDrawnFrame == Time.frameCount;
        for (int i = 0; i < lbls.Count; i++)
        {
            var l = lbls[i];
            bool skip = l.Far && mapVisible && map.Contains(l.P, -l.Size);
            if (depth != null)
            {
                // SP2 shares the terrain and aircraft depth buffer. Keep ladder
                // numbers off that buffer unless the aircraft overlaps the text.
                if (!skip && l.Far && occludeLabels && !string.IsNullOrEmpty(l.S))
                {
                    float half = 0.5f * hudText.GetPreferredWidth(l.S,
                        TextSettings(hudFont, l.Size, l.Anchor, new Vector2(600f, l.Size * 1.7f)));
                    l.Depth = AircraftOverlapsLabel(l.P, half, l.Size);
                    lbls[i] = l;
                }
                skip |= !l.Depth;
            }
            else if (l.Far && occludeLabels)
            {
                if (farDone) skip |= l.Depth;
                else if (l.Depth || depthCheckedFrame != Time.frameCount) skip |= LabelBehindAircraft(l.P);
            }
            if (skip || string.IsNullOrEmpty(l.S))
            {
                hudTexts.Add(default);
                continue;
            }
            string s = l.S;
            int size = Mathf.Max(1, l.Size);
            if (l.MaxWidth > 0f) FitText(hudFont, l, ref s, ref size);
            hudFont.RequestCharactersInTexture(s, size, FontStyle.Bold);
            hudTexts.Add(new HudText { S = s, Size = size });
            any = true;
        }
        if (!any) return true;
        if (depth != null)
        {
            if (!textDepth) textDepth = TextMaterial(CompareFunction.LessEqual);
            textDepth.mainTexture = hudFont.material.mainTexture;
        }
        else
        {
            if (!textTop) textTop = TextMaterial(CompareFunction.Always);
            textTop.mainTexture = hudFont.material.mainTexture;
            if (!textTop.SetPass(0)) return false;
            GL.Begin(GL.QUADS);
        }
        bool linear = depth != null && QualitySettings.activeColorSpace == ColorSpace.Linear;
        float o = cfg.Outline ? Mathf.Max(1f, Mathf.Round(1.2f * S)) : 0f;
        try
        {
            for (int i = 0; i < hudTexts.Count; i++)
            {
                var t = hudTexts[i];
                if (t.S == null) continue;
                var l = lbls[i];
                if (!hudText.Populate(t.S, TextSettings(hudFont, t.Size, l.Anchor, new Vector2(600f, l.Size * 1.7f)))) continue;
                var verts = hudText.verts;
                if (verts.Count < 4) continue;
                Color c = linear ? l.C.linear : l.C;
                Vector2 first = l.P + (Vector2)verts[0].position;
                Vector2 at = l.P + new Vector2(Mathf.Round(first.x) - first.x, Mathf.Round(first.y) - first.y);
                if (o > 0f)
                {
                    Color shadow = new Color(0f, 0f, 0f, c.a * 0.7f);
                    Glyphs(depth, verts, at + Vector2.left * o, shadow);
                    Glyphs(depth, verts, at + Vector2.right * o, shadow);
                    Glyphs(depth, verts, at + Vector2.down * o, shadow);
                    Glyphs(depth, verts, at + Vector2.up * o, shadow);
                }
                Glyphs(depth, verts, at, c);
            }
        }
        finally { if (depth == null) GL.End(); }
        return true;
    }

    static void Glyphs(FarTextPass depth, IList<UIVertex> verts, Vector2 at, Color ink)
    {
        if (depth != null) { depth.Add(verts, at, ink); return; }
        GL.Color(ink);
        EmitText(verts, at);
    }

    void FitText(Font font, Lbl l, ref string s, ref int size)
    {
        var st = TextSettings(font, size, l.Anchor, new Vector2(600f, l.Size * 1.7f));
        float width = hudText.GetPreferredWidth(s, st);
        if (width <= l.MaxWidth) return;
        int minSize = l.Anchor == TextAnchor.MiddleLeft ? Mathf.CeilToInt(l.Size * 0.8f) : 1;
        size = Mathf.Max(minSize, Mathf.FloorToInt(l.Size * l.MaxWidth / width));
        st.fontSize = size;
        while (size > minSize && hudText.GetPreferredWidth(s, st) > l.MaxWidth) st.fontSize = --size;
        string full = s;
        int end = full.Length;
        while (end > 0 && hudText.GetPreferredWidth(s, st) > l.MaxWidth)
        {
            end--;
            if (end > 0 && char.IsHighSurrogate(full[end - 1])) end--;
            s = full.Substring(0, end) + "...";
        }
    }
}
