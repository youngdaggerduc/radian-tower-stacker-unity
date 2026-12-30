using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Radian.EditorTools
{
    /// <summary>Generates the render pipeline, materials and scene, and builds the player. Safe to re-run.</summary>
    public static class ProjectSetup
    {
        const string ScenePath = "Assets/Scenes/Main.unity", Settings = "Assets/Settings";

        [MenuItem("Radian/Rebuild scene and settings")]
        public static void Setup()
        {
            foreach (var d in new[] { Settings, "Assets/Scenes", "Assets/Resources/Materials/Slots" }) Directory.CreateDirectory(d);
            AssetDatabase.Refresh();
            var pipeline = Pipeline();
            GraphicsSettings.defaultRenderPipeline = pipeline;
            for (int i = 0; i < QualitySettings.names.Length; i++) { QualitySettings.SetQualityLevel(i, false); QualitySettings.renderPipeline = pipeline; }
            SkyBaker.Bake();
            Materials();
            Player();
            Scene();
            AssetDatabase.SaveAssets();
            Debug.Log("RADIAN setup complete");
        }

        static T LoadOrCreate<T>(string path, System.Func<T> make) where T : Object
        {
            var a = AssetDatabase.LoadAssetAtPath<T>(path);
            if (a) return a;
            a = make();
            AssetDatabase.CreateAsset(a, path);
            return a;
        }

        /// <summary>Adds a renderer feature as a sub-asset, the way the inspector does.</summary>
        static void AddFeature(UniversalRendererData renderer, ScriptableRendererFeature feature, string name)
        {
            feature.name = name;
            AssetDatabase.AddObjectToAsset(feature, renderer);
            renderer.rendererFeatures.Add(feature);
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long id);
            var so = new SerializedObject(renderer);
            var map = so.FindProperty("m_RendererFeatureMap");
            map.arraySize = renderer.rendererFeatures.Count;
            map.GetArrayElementAtIndex(map.arraySize - 1).longValue = id;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static Shader Find(string shader)
        {
            var s = Shader.Find(shader);
            if (!s) throw new System.Exception("Missing shader " + shader);
            return s;
        }

        static void Set(Object target, params (string path, object value)[] values)
        {
            var so = new SerializedObject(target);
            foreach (var (path, value) in values)
            {
                var p = so.FindProperty(path);
                if (p == null) throw new System.Exception($"{target.GetType().Name} has no setting {path}");
                switch (value)
                {
                    case bool b: p.boolValue = b; break;
                    case float f: p.floatValue = f; break;
                    case int i: p.intValue = i; break;
                    case Object o: p.objectReferenceValue = o; break;
                    case Vector3 v: p.vector3Value = v; break;
                }
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static UniversalRenderPipelineAsset Pipeline()
        {
            var post = AssetDatabase.LoadAssetAtPath<PostProcessData>("Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset");
            var renderer = LoadOrCreate(Settings + "/Renderer.asset", () => ScriptableObject.CreateInstance<UniversalRendererData>());
            var thumbnail = LoadOrCreate(Settings + "/ThumbnailRenderer.asset", () => ScriptableObject.CreateInstance<UniversalRendererData>());
            renderer.postProcessData = thumbnail.postProcessData = post;
            // Deferred gives the reflection pass normals and smoothness for every pixel; clustered lights reach
            // transparent things too. Precise normals keep mirror-like surfaces from banding.
            renderer.renderingMode = RenderingMode.DeferredPlus;
            renderer.accurateGbufferNormals = true;
            thumbnail.renderingMode = RenderingMode.ForwardPlus;

            foreach (var f in renderer.rendererFeatures) if (f) Object.DestroyImmediate(f, true);
            renderer.rendererFeatures.Clear();
            var ao = ScriptableObject.CreateInstance<ScreenSpaceAmbientOcclusion>();
            AddFeature(renderer, ao, "Ambient occlusion");
            Set(ao, ("m_Settings.Intensity", 1.6f), ("m_Settings.Radius", 0.45f), ("m_Settings.DirectLightingStrength", 0.15f), ("m_Settings.Falloff", 90f),
                ("m_Settings.AfterOpaque", false), ("m_Settings.Downsample", false));
            // URP's screen-space shadow pass is internal, but its shader slot is serialised: ours adds contact shadows.
            var shadows = (ScriptableRendererFeature)ScriptableObject.CreateInstance(typeof(UniversalRendererData).Assembly.GetType("UnityEngine.Rendering.Universal.ScreenSpaceShadows", true));
            AddFeature(renderer, shadows, "Contact shadows");
            Set(shadows, ("m_Shader", Find("Hidden/Radian/ContactShadows")));
            var radian = ScriptableObject.CreateInstance<RadianRenderFeature>();
            radian.SetShaders(Find("Hidden/Radian/ScreenSpaceReflections"), Find("Hidden/Radian/Atmosphere"));
            AddFeature(renderer, radian, "Reflections and atmosphere");
            EditorUtility.SetDirty(renderer);
            EditorUtility.SetDirty(thumbnail);

            var p = LoadOrCreate(Settings + "/Pipeline.asset", () => UniversalRenderPipelineAsset.Create(renderer));
            p.supportsHDR = true;
            p.hdrColorBufferPrecision = HDRColorBufferPrecision._64Bits;
            p.colorGradingMode = ColorGradingMode.HighDynamicRange;
            p.msaaSampleCount = 1;   // temporal anti-aliasing takes over
            p.supportsCameraDepthTexture = true;
            p.shadowDistance = 95;
            p.shadowCascadeCount = 4;
            p.mainLightShadowmapResolution = 4096;
            p.maxAdditionalLightsCount = 8;
            p.upscalingFilter = UpscalingFilterSelection.FSR;   // used only when the quality governor lowers resolution
            p.fsrOverrideSharpness = true;
            p.fsrSharpness = 0.7f;
            Set(p, ("m_SoftShadowsSupported", true), ("m_SoftShadowQuality", (int)SoftShadowQuality.High), ("m_AdditionalLightShadowsSupported", true),
                ("m_AdditionalLightsShadowmapResolution", 4096), ("m_AdditionalLightsShadowResolutionTierHigh", 2048),
                // Splits placed around the tower, which stands about 30 m from the camera.
                ("m_Cascade4Split", new Vector3(0.24f, 0.36f, 0.55f)), ("m_ShadowDepthBias", 0.6f), ("m_ShadowNormalBias", 0.5f));
            var so = new SerializedObject(p);
            var list = so.FindProperty("m_RendererDataList");
            list.arraySize = 2;
            list.GetArrayElementAtIndex(0).objectReferenceValue = renderer;
            list.GetArrayElementAtIndex(1).objectReferenceValue = thumbnail;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(p);
            return p;
        }

        static Material Mat(string name, string shader)
        {
            var s = Shader.Find(shader);
            if (!s) throw new System.Exception("Missing shader " + shader);
            var m = LoadOrCreate($"Assets/Resources/Materials/{name}.mat", () => new Material(s));
            m.shader = s;
            EditorUtility.SetDirty(m);
            return m;
        }

        static void Materials()
        {
            foreach (var old in new[] { "Matte", "Metal", "Glow", "LightBeam" }) AssetDatabase.DeleteAsset($"Assets/Resources/Materials/{old}.mat");
            Mat("Particle", "Sprites/Default");
            Mat("Sky", "Radian/HdriSky");
            Mat("Cloud", "Radian/Cloud").SetFloat("_Opacity", 0.92f);
            Mat("Printed", "Radian/Printed");
            var smoke = Mat("Smoke", "Radian/Smoke");
            smoke.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Resources/Effects/Smoke.png"));
            smoke.SetFloat("_SoftDepth", 0.25f);
            Slots();
        }

        /// <summary>One PBR material per slot name used by the Blender models (see Art/ART_SPEC.md).</summary>
        static void Slots()
        {
            Color C(int hex) => Brand.Hex(hex);
            Slot("Frame", "Paint", 1, C(0xffe94d));
            Slot("Accent", "Paint", 1, C(0x2e3744));
            Slot("Hazard", "Paint", 1, C(0xffd93a));
            Slot("Orange", "Paint", 1, C(0xff7a00));
            Slot("Purple", "Paint", 1, C(0x7b3f98));
            Slot("White", "Paint", 1, C(0xe9e6dc));
            Slot("Deck", "Timber", 2, C(0xe0b184));
            Slot("Steel", "Galvanised", 0.5f, Color.white);
            Slot("DarkMetal", "DarkMetal", 1, Color.white);
            Slot("Rubber", "Rubber", 0.5f, Color.white);
            Slot("Brick", "Brick", 1, Color.white);
            Slot("Concrete", "Concrete", 4, Color.white);
            var asphalt = Slot("Asphalt", "Asphalt", 14, C(0xb9c0cc), 1);   // damp patches mirror the real yard
            asphalt.SetFloat("_BumpScale", 0.6f);
            // The detail layer carries rain ripples, swapped in frame by frame at run time. The keyword has to be on
            // here or the build leaves that shader variant out.
            asphalt.EnableKeyword("_DETAIL_MULX2");
            asphalt.SetTexture("_DetailNormalMap", asphalt.GetTexture("_BumpMap"));
            asphalt.SetFloat("_DetailNormalMapScale", 0);
            asphalt.SetTextureScale("_DetailAlbedoMap", Vector2.one * 9);
            Slot("Corrugated", "Corrugated", 1, C(0x4d6f92));
            Slot("Fabric", "Fabric", 0.25f, C(0x2c3f63));
            Slot("Skin", "Skin", 0.25f, C(0xd9a27a));
            Slot("Glass", "Glass", 1, C(0x101a28));
            Slot("Panel", "Glass", 1, C(0x16307a));
            Slot("Ice", "Glass", 1, C(0xbfe4f5)).SetColor("_EmissionColor", C(0x7fc4e8) * 0.10f);
            // Water: no texture of its own. Seascape makes the waves; these only keep the shader variant in the build.
            var sea = Slot("Sea", "Glass", 1, C(0x0b2430));
            sea.SetTexture("_BaseMap", null); sea.SetTexture("_MetallicGlossMap", null); sea.SetTexture("_OcclusionMap", null);
            sea.DisableKeyword("_METALLICSPECGLOSSMAP"); sea.DisableKeyword("_OCCLUSIONMAP");
            sea.SetFloat("_Metallic", 0); sea.SetFloat("_Smoothness", 0.93f);
            sea.SetTextureScale("_BaseMap", Vector2.one / 23f);
            sea.EnableKeyword("_DETAIL_MULX2");
            sea.SetTexture("_DetailNormalMap", sea.GetTexture("_BumpMap"));
            sea.SetFloat("_DetailNormalMapScale", 0.7f);
            sea.SetTextureScale("_DetailAlbedoMap", Vector2.one / 7.3f);
            int[] logo = { 0xffcb29, 0xf87b11, 0x884394, 0xeb3f31, 0xa456a6 };
            string[] names = { "Logo_Yellow", "Logo_Orange", "Logo_Purple", "Logo_Red", "Logo_Violet" };
            for (int i = 0; i < 5; i++)
            {
                var m = Slot(names[i], "Plastic", 0.5f, C(logo[i]));
                m.SetColor("_EmissionColor", C(logo[i]) * 0.35f);   // the brand stays vivid at night
            }
            // Lit windows and lamps are glass with light behind it, so they still catch reflections.
            Slot("Glow", "Glass", 1, C(0x2a2a2a)).SetColor("_EmissionColor", new Color(4.2f, 2.9f, 1.45f, 1));
        }

        static Material Slot(string name, string surface, float metres, Color tint, float smoothness = 1)
        {
            var m = Mat("Slots/" + name, "Universal Render Pipeline/Lit");
            m.SetColor("_BaseColor", tint);
            m.SetFloat("_Smoothness", smoothness);
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            m.SetColor("_EmissionColor", Color.black);
            Texture2D T(string kind)
            {
                var t = AssetDatabase.LoadAssetAtPath<Texture2D>($"Assets/Resources/Surfaces/{surface}_{kind}.png");
                if (!t) throw new System.Exception($"Missing texture {surface}_{kind}");
                return t;
            }
            m.SetTexture("_BaseMap", T("Albedo"));
            m.SetTexture("_BumpMap", T("Normal"));
            m.SetTexture("_MetallicGlossMap", T("Mask"));
            m.SetTexture("_OcclusionMap", T("Mask"));
            m.SetTextureScale("_BaseMap", Vector2.one / metres);
            m.EnableKeyword("_NORMALMAP");
            m.EnableKeyword("_METALLICSPECGLOSSMAP");
            m.EnableKeyword("_OCCLUSIONMAP");
            return m;
        }

        static void Player()
        {
            PlayerSettings.companyName = "Radian";
            PlayerSettings.productName = "Radian Tower Stacker";
            PlayerSettings.bundleVersion = "1.0.0";
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.defaultScreenWidth = 1920;
            PlayerSettings.defaultScreenHeight = 1080;
            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = true;
            // Direct3D 11 first: 12 stalled for 35-60 ms about twice a second when handing frames to Windows (tested 2026-12).
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { UnityEngine.Rendering.GraphicsDeviceType.Direct3D11, UnityEngine.Rendering.GraphicsDeviceType.Direct3D12 });
            PlayerSettings.enableFrameTimingStats = true;   // GPU times, used by the quality governor
            var icon = (TextureImporter)AssetImporter.GetAtPath("Assets/Resources/logo.png");
            if (icon.textureType != TextureImporterType.Default || icon.mipmapEnabled == false || icon.npotScale != TextureImporterNPOTScale.None)
            {
                icon.textureType = TextureImporterType.Default;
                icon.npotScale = TextureImporterNPOTScale.None;
                icon.mipmapEnabled = true;
                icon.alphaIsTransparency = true;
                icon.wrapMode = TextureWrapMode.Clamp;
                icon.SaveAndReimport();
            }
            PlayerSettings.SetIcons(UnityEditor.Build.NamedBuildTarget.Unknown, new[] { AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Resources/logo.png") }, IconKind.Any);
        }

        static void Scene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.skybox = AssetDatabase.LoadAssetAtPath<Material>("Assets/Resources/Materials/Sky.mat");
            // Sky light, reflections and haze all come from the HDRIs at run time; see SkyLighting.
            RenderSettings.ambientMode = AmbientMode.Custom;
            RenderSettings.fog = false;

            var cam = new GameObject("Main Camera") { tag = "MainCamera" }.AddComponent<Camera>();
            cam.transform.position = new Vector3(0, 9, -27);
            cam.fieldOfView = 50;
            cam.nearClipPlane = 0.5f;
            cam.farClipPlane = 400;
            cam.allowMSAA = false;
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.gameObject.AddComponent<AudioListener>();
            var data = cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.TemporalAntiAliasing;
            data.taaSettings.quality = TemporalAAQuality.VeryHigh;
            data.taaSettings.baseBlendFactor = 0.9f;
            data.taaSettings.varianceClampScale = 0.9f;
            data.taaSettings.contrastAdaptiveSharpening = 0.35f;
            data.stopNaN = true;
            data.dithering = true;

            var key = new GameObject("Key light").AddComponent<Light>();
            key.type = LightType.Directional;
            key.color = new Color(1f, 0.91f, 0.79f);
            key.intensity = 1.55f;
            key.shadows = LightShadows.Soft;
            key.shadowStrength = 0.92f;
            key.transform.rotation = Quaternion.Euler(42, -32, 0);
            RenderSettings.sun = key;   // the shadowed main light stays the work light, whatever the sky is doing
            // Colour, strength and direction follow the sun or moon in the HDRI.
            var sun = new GameObject("Sun light").AddComponent<Light>();
            sun.type = LightType.Directional;

            const string profilePath = Settings + "/PostProcessing.asset";
            AssetDatabase.DeleteAsset(profilePath);
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, profilePath);
            var bloom = profile.Add<Bloom>();
            bloom.threshold.Override(1.15f); bloom.intensity.Override(0.28f); bloom.scatter.Override(0.68f);
            bloom.clamp.Override(24); bloom.highQualityFiltering.Override(true);
            var tone = profile.Add<Tonemapping>();
            tone.mode.Override(TonemappingMode.ACES);
            var grade = profile.Add<ColorAdjustments>();
            grade.postExposure.Override(0.45f); grade.contrast.Override(4); grade.saturation.Override(8);
            var tones = profile.Add<ShadowsMidtonesHighlights>();
            tones.shadows.Override(new Vector4(0.94f, 0.97f, 1.08f, 0)); tones.highlights.Override(new Vector4(1.04f, 1f, 0.95f, 0));
            var blur = profile.Add<MotionBlur>();
            blur.mode.Override(MotionBlurMode.CameraAndObjects); blur.quality.Override(MotionBlurQuality.High);
            blur.intensity.Override(0.22f); blur.clamp.Override(0.03f);
            var lens = profile.Add<ChromaticAberration>();
            lens.intensity.Override(0.05f);
            var grain = profile.Add<FilmGrain>();
            grain.type.Override(FilmGrainLookup.Thin1); grain.intensity.Override(0.14f); grain.response.Override(0.85f);
            var vig = profile.Add<Vignette>();
            vig.intensity.Override(0.24f); vig.smoothness.Override(0.5f);
            foreach (var c in profile.components) AssetDatabase.AddObjectToAsset(c, profile);
            EditorUtility.SetDirty(profile);
            var volume = new GameObject("Post processing").AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = profile;

            const string thumbnailPath = Settings + "/ThumbnailPost.asset";
            AssetDatabase.DeleteAsset(thumbnailPath);
            var small = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(small, thumbnailPath);
            small.Add<Tonemapping>().mode.Override(TonemappingMode.ACES);
            small.Add<ColorAdjustments>().postExposure.Override(0.9f);
            foreach (var c in small.components) AssetDatabase.AddObjectToAsset(c, small);
            EditorUtility.SetDirty(small);
            var smallVolume = new GameObject("Thumbnail post processing") { layer = 4 }.AddComponent<Volume>();
            smallVolume.isGlobal = true;
            smallVolume.sharedProfile = small;

            new GameObject("Game").AddComponent<GameManager>();
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }

        /// <summary>Command-line entry point: regenerate everything, then build.</summary>
        public static void SetupAndBuild() { Setup(); Build(); }

        [MenuItem("Radian/Build Windows game")]
        public static void Build()
        {
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath }, locationPathName = "Build/RadianTowerStacker.exe",
                target = BuildTarget.StandaloneWindows64, options = BuildOptions.None
            });
            System.IO.File.Copy("Booth/Start Booth.cmd", "Build/Start Booth.cmd", true);
            Debug.Log($"RADIAN build {report.summary.result}: {report.summary.totalSize / 1048576} MB, {report.summary.totalErrors} errors");
            if (Application.isBatchMode && report.summary.result != BuildResult.Succeeded) EditorApplication.Exit(1);
        }
    }
}
