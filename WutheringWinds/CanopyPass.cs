using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

// Enqueued after precipitation in either cloud mode. Only a wet first-person
// view needs a scene copy. Sampling the live color attachment is undefined.
internal sealed class CanopyPass : ScriptableRenderPass, IDisposable
{
    static readonly int Depth = Shader.PropertyToID("_WWDepth");
    static readonly int Scene = Shader.PropertyToID("_WWScene");
    static readonly int Glint = Shader.PropertyToID("_WWGlint");
    readonly CanopyDrops drops = new CanopyDrops();
    readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
    readonly Material material;
    float glint;
    int lastStep = -1, lastDraw = -100;
    public bool Active => lastDraw >= Time.frameCount - 1;
    // Sparse drizzle can have frames with no drops. Do not flash the full
    // overlay between them if the render path itself is available.
    public bool NeedsOverlay => lastStep < Time.frameCount - 1 || (drops.Visible && !Active);

    public CanopyPass(Material material)
    {
        this.material = material;
        renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
        ConfigureInput(ScriptableRenderPassInput.Depth);
        requiresIntermediateTexture = true;
    }

    public void Dispose() => drops.Dispose();

    public void Clear()
    {
        lastStep = -1;
        drops.Clear();
        lastDraw = -100;
    }

    public void Enqueue(Camera cam, float coverage, float alpha, Vector3 air, float light)
    {
        var extra = cam.GetComponent<UniversalAdditionalCameraData>();
        if (!extra || extra.scriptableRenderer == null) return;
        if (lastStep != Time.frameCount)
        {
            lastStep = Time.frameCount;
            drops.Step(Time.deltaTime, coverage, alpha, cam.aspect, cam.transform.InverseTransformDirection(air),
                cam.transform.InverseTransformDirection(Physics.gravity));
        }
        glint = light;
        if (drops.Visible) extra.scriptableRenderer.EnqueuePass(this);
    }

    sealed class Data
    {
        public TextureHandle depth, scene;
        public CanopyPass owner;
    }

    public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
    {
        var resources = frameData.Get<UniversalResourceData>();
        var color = resources.activeColorTexture;
        var depth = resources.cameraDepthTexture;
        if (resources.isActiveTargetBackBuffer || !color.IsValid() || !depth.IsValid()) return;
        var desc = graph.GetTextureDesc(color);
        desc.name = "WW scene behind glass";
        desc.msaaSamples = MSAASamples.None;
        desc.bindTextureMS = false;
        desc.clearBuffer = false;
        desc.filterMode = FilterMode.Bilinear;
        var copy = graph.CreateTexture(desc);
        graph.AddBlitPass(color, copy, Vector2.one, Vector2.zero, passName: "WW Copy scene");
        using (var builder = graph.AddRasterRenderPass<Data>("WW Canopy", out var data))
        {
            data.depth = depth;
            data.scene = copy;
            data.owner = this;
            builder.UseTexture(depth, AccessFlags.Read);
            builder.UseTexture(copy, AccessFlags.Read);
            builder.SetRenderAttachment(color, 0, AccessFlags.ReadWrite);
            builder.SetRenderFunc<Data>(Draw);
        }
    }

    static void Draw(Data data, RasterGraphContext context)
    {
        var owner = data.owner;
        var block = owner.block;
        block.SetTexture(Depth, (Texture)data.depth);
        block.SetTexture(Scene, (Texture)data.scene);
        block.SetFloat(Glint, owner.glint);
        context.cmd.DrawMesh(owner.drops.Geometry, Matrix4x4.identity, owner.material, 0, 2, block);
        owner.lastDraw = Time.frameCount;
    }
}
