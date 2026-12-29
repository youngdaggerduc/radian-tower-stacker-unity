using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Radian
{
    /// <summary>Costs that can be traded for speed while the game runs. See <see cref="QualityGovernor"/>.</summary>
    public static class RenderQuality
    {
        public static int ReflectionSteps = 48, VolumetricSteps = 20;
        /// <summary>Set by the world: beams are only worth marching while the floodlit yard is in view.</summary>
        public static bool BeamsVisible = true;
    }

    /// <summary>
    /// The screen-space effects URP lacks: traced reflections, volumetric light and atmospheric haze.
    /// Runs on the main game camera only, after opaque lighting and before transparents.
    /// </summary>
    public sealed class RadianRenderFeature : ScriptableRendererFeature
    {
        [SerializeField] Shader reflections, atmosphere;
        Material reflectionMaterial, atmosphereMaterial;
        ReflectionPass reflectionPass;
        AtmospherePass atmospherePass;

        public void SetShaders(Shader r, Shader a) { reflections = r; atmosphere = a; }

        public override void Create()
        {
            if (!reflections || !atmosphere) return;
            CoreUtils.Destroy(reflectionMaterial);
            CoreUtils.Destroy(atmosphereMaterial);
            reflectionMaterial = CoreUtils.CreateEngineMaterial(reflections);
            atmosphereMaterial = CoreUtils.CreateEngineMaterial(atmosphere);
            reflectionPass = new ReflectionPass(reflectionMaterial) { renderPassEvent = RenderPassEvent.BeforeRenderingTransparents };
            atmospherePass = new AtmospherePass(atmosphereMaterial) { renderPassEvent = RenderPassEvent.BeforeRenderingTransparents };
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData data)
        {
            if (reflectionPass == null || data.cameraData.cameraType != CameraType.Game || !data.cameraData.postProcessEnabled) return;
            Shader.SetGlobalFloat("_RadianFrame", Time.frameCount % 1024);
            if (RenderQuality.ReflectionSteps > 0) renderer.EnqueuePass(reflectionPass);
            renderer.EnqueuePass(atmospherePass);
        }

        protected override void Dispose(bool disposing)
        {
            CoreUtils.Destroy(reflectionMaterial);
            CoreUtils.Destroy(atmosphereMaterial);
        }

        sealed class ReflectionPass : ScriptableRenderPass
        {
            static readonly int G0 = Shader.PropertyToID("_RadianG0"), G1 = Shader.PropertyToID("_RadianG1"), G2 = Shader.PropertyToID("_RadianG2"), Steps = Shader.PropertyToID("_RadianSsrSteps");
            readonly Material material;
            sealed class Data { public TextureHandle color, copy, g0, g1, g2; public Material material; }

            public ReflectionPass(Material m)
            {
                material = m;
                profilingSampler = new ProfilingSampler("Radian reflections");
                ConfigureInput(ScriptableRenderPassInput.Depth);
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                var res = frame.Get<UniversalResourceData>();
                var g = res.gBuffer;
                if (g == null || g.Length < 3 || !g[2].IsValid()) return;   // forward renderer: nothing to trace with
                var desc = graph.GetTextureDesc(res.activeColorTexture);
                desc.name = "_RadianSceneMips";
                desc.useMipMap = true;
                desc.autoGenerateMips = false;
                desc.clearBuffer = false;
                desc.msaaSamples = MSAASamples.None;
                desc.filterMode = FilterMode.Trilinear;
                desc.wrapMode = TextureWrapMode.Clamp;
                using var builder = graph.AddUnsafePass<Data>("Radian reflections", out var d, profilingSampler);
                d.material = material;
                d.color = res.activeColorTexture; d.copy = graph.CreateTexture(desc);
                d.g0 = g[0]; d.g1 = g[1]; d.g2 = g[2];
                builder.UseTexture(d.color, AccessFlags.ReadWrite);
                builder.UseTexture(d.copy, AccessFlags.ReadWrite);
                builder.UseTexture(d.g0); builder.UseTexture(d.g1); builder.UseTexture(d.g2);
                builder.UseTexture(res.cameraDepthTexture);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (Data data, UnsafeGraphContext ctx) =>
                {
                    var cmd = CommandBufferHelpers.GetNativeCommandBuffer(ctx.cmd);
                    Blitter.BlitCameraTexture(cmd, data.color, data.copy);
                    cmd.GenerateMips(data.copy);
                    cmd.SetGlobalTexture(G0, data.g0);
                    cmd.SetGlobalTexture(G1, data.g1);
                    cmd.SetGlobalTexture(G2, data.g2);
                    cmd.SetGlobalFloat(Steps, RenderQuality.ReflectionSteps);
                    // Pixels with nothing to reflect are discarded, so the existing image must be loaded.
                    Blitter.BlitCameraTexture(cmd, data.copy, data.color, RenderBufferLoadAction.Load, RenderBufferStoreAction.Store, data.material, 0);
                });
            }
        }

        sealed class AtmospherePass : ScriptableRenderPass
        {
            static readonly int Beams = Shader.PropertyToID("_RadianBeams"), Volumetric = Shader.PropertyToID("_RadianVolumetric"), On = Shader.PropertyToID("_RadianBeamsOn");
            readonly Material material;
            sealed class Data { public TextureHandle beams, color; public Material material; public Vector4 settings; public bool on; }

            public AtmospherePass(Material m)
            {
                material = m;
                profilingSampler = new ProfilingSampler("Radian atmosphere");
                ConfigureInput(ScriptableRenderPassInput.Depth);
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                var res = frame.Get<UniversalResourceData>();
                int lights = Mathf.Min(frame.Get<UniversalLightData>().additionalLightsCount, 8);
                bool on = RenderQuality.BeamsVisible && RenderQuality.VolumetricSteps > 0 && lights > 0;
                var beams = TextureHandle.nullHandle;
                if (on)
                {
                    var desc = graph.GetTextureDesc(res.activeColorTexture);
                    desc.name = "_RadianBeams";
                    desc.width = Mathf.Max(1, desc.width / 2);
                    desc.height = Mathf.Max(1, desc.height / 2);
                    desc.format = GraphicsFormat.B10G11R11_UFloatPack32;
                    desc.msaaSamples = MSAASamples.None;
                    desc.filterMode = FilterMode.Bilinear;
                    desc.clearBuffer = false;
                    beams = graph.CreateTexture(desc);
                    using var builder = graph.AddRasterRenderPass<Data>("Radian volumetric light", out var d, profilingSampler);
                    d.material = material;
                    d.settings = new Vector4(RenderQuality.VolumetricSteps, lights, 3f, 75);
                    builder.UseTexture(res.cameraDepthTexture);
                    if (res.additionalShadowsTexture.IsValid()) builder.UseTexture(res.additionalShadowsTexture);
                    builder.SetRenderAttachment(beams, 0, AccessFlags.WriteAll);
                    builder.AllowGlobalStateModification(true);
                    builder.SetRenderFunc(static (Data data, RasterGraphContext ctx) =>
                    {
                        ctx.cmd.SetGlobalVector(Volumetric, data.settings);
                        Blitter.BlitTexture(ctx.cmd, new Vector4(1, 1, 0, 0), data.material, 0);
                    });
                }
                using (var builder = graph.AddRasterRenderPass<Data>("Radian haze", out var d, profilingSampler))
                {
                    d.material = material; d.beams = beams; d.on = on;
                    if (on) builder.UseTexture(beams);
                    builder.UseTexture(res.cameraDepthTexture);
                    builder.SetRenderAttachment(res.activeColorTexture, 0, AccessFlags.ReadWrite);
                    builder.AllowGlobalStateModification(true);
                    builder.SetRenderFunc(static (Data data, RasterGraphContext ctx) =>
                    {
                        ctx.cmd.SetGlobalFloat(On, data.on ? 1 : 0);
                        if (data.on) ctx.cmd.SetGlobalTexture(Beams, data.beams);
                        Blitter.BlitTexture(ctx.cmd, new Vector4(1, 1, 0, 0), data.material, 1);
                    });
                }
            }
        }
    }
}
