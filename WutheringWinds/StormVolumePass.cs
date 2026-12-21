using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

// One instance for the flight camera. Never request a depth copy for UI,
// reflection, map or preview cameras.
internal sealed class StormVolumePass : ScriptableRenderPass, IDisposable
{
    const int Capacity = StormCellField.MaxCells;
    readonly Vector4[] centres = new Vector4[Capacity], shapes = new Vector4[Capacity], flashes = new Vector4[Capacity];
    readonly float[] distances = new float[Capacity];
    readonly Plane[] planes = new Plane[6];
    readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
    readonly Material material;
    internal readonly CanopyPass Glass;
    readonly Texture3D noise;
    readonly Shader shader;
    bool high;
    internal int LastDraw { get; private set; } = -100;

    readonly ParticleSystemRenderer rain;
    readonly LineRenderer[] bolts;
    readonly Material streaks;

    public StormVolumePass(ParticleSystemRenderer rain, LineRenderer[] bolts, Material streaks)
    {
        this.rain = rain;
        this.bolts = bolts;
        this.streaks = streaks;
        renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
        ConfigureInput(ScriptableRenderPassInput.Depth);
        AssetBundle bundle = null;
        try
        {
            using (var stream = typeof(StormVolumePass).Assembly.GetManifestResourceStream("storm.bundle"))
            using (var reader = new BinaryReader(stream))
                bundle = AssetBundle.LoadFromMemory(reader.ReadBytes((int)stream.Length));
            if (!bundle) throw new InvalidDataException("Cannot open cloud bundle");
            shader = bundle.LoadAsset<Shader>("assets/storm.shader");
            noise = bundle.LoadAsset<Texture3D>("assets/density.asset");
            if (!shader || !shader.isSupported || shader.passCount != 3 || !noise)
                throw new NotSupportedException("Cloud shader or density volume unavailable");
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            material.SetTexture("_Noise", noise);
            Glass = new CanopyPass(material);
        }
        finally
        {
            if (bundle) bundle.Unload(!material);
        }
    }

    public void Dispose()
    {
        Glass.Dispose();
        Object.Destroy(material);
        Object.Destroy(noise);
        Object.Destroy(shader);
    }

    sealed class Data
    {
        public TextureHandle depth, volume;
        public Material material;
        public MaterialPropertyBlock block;
        public StormVolumePass owner;
        public Vector4 pixel;
    }

    static readonly int DepthId = Shader.PropertyToID("_WWDepth");
    static readonly int VolumeId = Shader.PropertyToID("_WWVolume");
    static readonly int PixelId = Shader.PropertyToID("_WWPixel");

    static void Draw(Data data, RasterGraphContext context)
    {
        var block = data.block;
        block.Clear();
        block.SetTexture(DepthId, (Texture)data.depth);
        bool compose = data.volume.IsValid();
        if (compose)
        {
            block.SetTexture(VolumeId, (Texture)data.volume);
            block.SetVector(PixelId, data.pixel);
            data.owner.LastDraw = Time.frameCount;
        }
        context.cmd.DrawProcedural(Matrix4x4.identity, data.material, compose ? 1 : 0,
            MeshTopology.Triangles, 3, 1, block);
    }

    sealed class Foreground
    {
        public ParticleSystemRenderer rain;
        public LineRenderer[] bolts;
        public Material ink, rainInk;
    }

    static void DrawForeground(Foreground data, RasterGraphContext context)
    {
        context.cmd.DrawRenderer(data.rain, data.rainInk, 0, 0);
        foreach (var line in data.bolts)
            if (line && line.enabled) context.cmd.DrawRenderer(line, data.ink, 0, 0);
    }

    public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
    {
        var resources = frameData.Get<UniversalResourceData>();
        var depth = resources.cameraDepthTexture;
        var color = resources.activeColorTexture;
        if (!depth.IsValid() || !color.IsValid()) return;
        var desc = graph.GetTextureDesc(color);
        float scale = Mathf.Min(high ? 0.75f : 0.5f, (high ? 1920f : 1280f) / desc.width);
        desc.width = Mathf.Max(1, Mathf.RoundToInt(desc.width * scale));
        desc.height = Mathf.Max(1, Mathf.RoundToInt(desc.height * scale));
        desc.name = "WW cloud radiance";
        desc.colorFormat = UnityEngine.Experimental.Rendering.GraphicsFormat.R16G16B16A16_SFloat;
        desc.msaaSamples = MSAASamples.None;
        desc.bindTextureMS = false;
        desc.clearBuffer = false;
        desc.filterMode = FilterMode.Bilinear;
        var buffer = graph.CreateTexture(desc);
        for (int i = 0; i < 2; i++)
        {
            bool composite = i == 1;
            using (var builder = graph.AddRasterRenderPass<Data>(composite ? "WW Composite" : "WW Clouds", out var data))
            {
                data.depth = depth;
                data.volume = composite ? buffer : default;
                data.material = material;
                data.block = properties;
                data.owner = this;
                data.pixel = new Vector4(1f / desc.width, 1f / desc.height, 0, 0);
                builder.UseTexture(depth, AccessFlags.Read);
                if (composite) builder.UseTexture(buffer, AccessFlags.Read);
                builder.SetRenderAttachment(composite ? color : buffer, 0, composite ? AccessFlags.ReadWrite : AccessFlags.Write);
                builder.SetRenderFunc<Data>(Draw);
            }
        }

        // Crest is transparent. Composite after water, then draw nearby rain
        // and bolts against the live depth attachment so they survive dense cells.
        if (rain && streaks && resources.activeDepthTexture.IsValid())
        {
            using (var builder = graph.AddRasterRenderPass<Foreground>("WW Precipitation", out var data))
            {
                data.rain = rain;
                data.rainInk = rain.sharedMaterial;
                data.bolts = bolts;
                data.ink = streaks;
                builder.SetRenderAttachment(color, 0, AccessFlags.ReadWrite);
                builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.Read);
                builder.SetRenderFunc<Foreground>(DrawForeground);
            }
        }
    }

    public void Enqueue(Camera camera, Vector3 eye, WutheringWindsConfig cfg, StormCellField field,
        int flashSeed, Vector3 flashPoint, float flash, float darkness, float above)
    {
        var extra = camera.GetComponent<UniversalAdditionalCameraData>();
        if (!extra || extra.scriptableRenderer == null) return;
        var syncedPosition = camera.transform.position;
        Light sun = RenderSettings.sun;
        high = cfg.CloudQuality == 2;
        float slope = Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f);
        material.SetVector("_RayX", camera.transform.right * (slope * camera.aspect));
        material.SetVector("_RayY", camera.transform.up * slope);
        material.SetVector("_RayZ", camera.transform.forward);
        material.SetFloat("_Far", Mathf.Min(160000f, camera.farClipPlane));
        material.SetFloat("_Haze", cfg.SkyStormOverride ? cfg.StormFogBoost * 0.002f * (1 - above) : 0f);
        bool deck = cfg.CloudDeckEnabled && cfg.CloudDeckDensity > 0.5f;
        float veil = StormFieldSolver.CellVeil(eye, field, cfg);
        material.SetFloat("_Veil", veil * cfg.CloudWhiteout * 0.01f);
        material.SetVector("_SeaFog", new Vector4(eye.y, cfg.SeaFog * 0.01f, 0f, 0f));
        float lod = cfg.Clouds3DEnabled ? Mathf.Clamp01(cfg.CloudCellCount / 20f) : 0f;
        material.SetVector("_Banks", new Vector4(cfg.CloudBaseAltM - eye.y, cfg.CloudTopAltM - eye.y, lod, 0));
        material.SetVector("_BankEye", eye - field.WindTravel * 0.22f);
        int count = 0;
        if (cfg.Clouds3DEnabled)
        {
            GeometryUtility.CalculateFrustumPlanes(camera, planes);
            for (int index = 0; index < field.Count; index++)
            {
                var c = field.Cells[index];
                Vector3 offset = c.AbsCenter - eye;
                // The GPU ray test extends the ellipsoid by sqrt(1.33).
                Vector3 size = new Vector3(2f * c.Radius, c.TopAlt - c.BaseAlt, 2f * c.Radius);
                if (!GeometryUtility.TestPlanesAABB(planes, new Bounds(syncedPosition + offset, size * 1.16f))) continue;
                float distance = offset.magnitude;
                float fade = c.Visibility;
                if (fade <= 0.001f) continue;
                // Front-to-back order allows early termination under dense cover.
                int i = count++;
                while (i > 0 && distances[i - 1] > distance)
                {
                    distances[i] = distances[i - 1];
                    centres[i] = centres[i - 1];
                    shapes[i] = shapes[i - 1];
                    flashes[i] = flashes[i - 1];
                    i--;
                }
                distances[i] = distance;
                centres[i] = new Vector4(offset.x, offset.y, offset.z, 1f / c.Radius);
                flashes[i] = flashPoint - c.AbsCenter;
                shapes[i] = new Vector4(2f / (c.TopAlt - c.BaseAlt), (c.Seed & 65535) / 65536f, fade, c.Seed == flashSeed ? flash : 0f);
            }
        }
        material.SetInt("_Count", count);
        material.SetInt("_Steps", high ? 52 : 32);
        material.SetVectorArray("_Cells", centres);
        material.SetVectorArray("_Shape", shapes);
        material.SetVectorArray("_Flashes", flashes);
        material.SetFloat("_Darkness", darkness);
        material.SetVector("_Deck", new Vector4(cfg.CloudDeckBaseAltM - eye.y, cfg.CloudDeckTopAltM - eye.y,
            deck ? cfg.CloudDeckDensity * 0.01f * (1f - veil) : 0f, flash));
        material.SetVector("_Travel", eye - field.DeckTravel);
        material.SetVector("_Sun", sun != null ? -sun.transform.forward : Vector3.up);
        float daylight = sun != null ? Mathf.Sqrt(Mathf.Clamp01(sun.intensity)) : 0.83f;
        Color tint = sun != null ? Color.Lerp(Color.white, sun.color, 0.25f) : Color.white;
        float storm = cfg.SkyStormOverride ? Mathf.Clamp01(cfg.Intensity * 0.01f) : 0f;
        float below = deck ? Mathf.InverseLerp(cfg.CloudDeckTopAltM, cfg.CloudDeckBaseAltM, eye.y) : 1f;
        // Model the loss of direct light below the deck in stops. Keep
        // overcast strength continuous across custom presets and deck exits.
        float cover = deck ? Mathf.Clamp01(cfg.CloudDeckDensity / 150f) * below : 0f;
        float severity = storm * Mathf.Clamp01(cfg.Intensity / 135f);
        float shadow = cover * severity;
        float stops = (3.9f * shadow * shadow + 1.3f * darkness) * (1f - Mathf.Clamp01(flash));
        bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
        float transmission = Mathf.Pow(2f, -stops * (linear ? 1f : 1f / 2.2f));
        material.SetVector("_WWTransmission", new Vector4(transmission,
            Mathf.Lerp(1f, transmission, 0.65f), Mathf.Pow(transmission, 0.64f), 0));
        Color lit = tint * Mathf.Lerp(0.20f, 0.985f, daylight) * (1f - 0.23f * storm * below);
        Color dark = new Color(0.37f, 0.46f, 0.59f) * Mathf.Lerp(0.19f, 1f, daylight) * (1f - 0.39f * storm * below);
        float thick = shadow * shadow;
        lit *= Color.Lerp(Color.white, new Color(0.47f, 0.49f, 0.55f), thick) * (1f - 0.67f * darkness);
        dark *= Color.Lerp(Color.white, new Color(0.32f, 0.33f, 0.40f), thick) * (1f - 0.68f * darkness);
        material.SetVector("_Light", linear ? lit.linear : lit);
        material.SetVector("_Shade", linear ? dark.linear : dark);
        extra.scriptableRenderer.EnqueuePass(this);
    }
}
