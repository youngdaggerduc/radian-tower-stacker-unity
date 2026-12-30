using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Radian
{
    /// <summary>
    /// Image-based lighting. Blends the HDRI skies as the tower climbs and drives everything that depends on them:
    /// diffuse sky light, the sun or moon, haze, and a reflection capture that rides up with the tower.
    /// </summary>
    public sealed class SkyLighting : MonoBehaviour
    {
        static readonly int SkyA = Shader.PropertyToID("_RadianSkyA"), SkyB = Shader.PropertyToID("_RadianSkyB"), TintA = Shader.PropertyToID("_RadianSkyTintA"), TintB = Shader.PropertyToID("_RadianSkyTintB");
        static readonly int Air = Shader.PropertyToID("_RadianAir"), Cloudy = Shader.PropertyToID("_RadianOvercast"), Strike = Shader.PropertyToID("_RadianFlash"), SunDir = Shader.PropertyToID("_RadianSunDir"), SunColor = Shader.PropertyToID("_RadianSunColor"), Space = Shader.PropertyToID("_RadianSpace");

        SkySet set;
        Light sun;
        ReflectionProbe probe;
        RenderTexture front, back;
        int pending = -1;
        /// <summary>True while a reflection capture is being drawn; used to measure its cost.</summary>
        public static bool Capturing { get; private set; }
        // Follows SkyRadiance in RadianSky.hlsl but keeps more light, so the tower stays easy to read in a storm.
        static readonly Vector3 CloudTint = new Vector3(0.60f, 0.67f, 0.82f);
        const float CloudAmount = 0.85f;
        float capturedOvercast, capturedPosition = -1, capturedHeight = -999, capturedAt, position = -1;

        public void Init(Light sunLight)
        {
            sun = sunLight;
            set = Resources.Load<SkySet>("Skies/SkySet");
            RenderSettings.ambientMode = AmbientMode.Custom;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            front = Cube(); back = Cube();
            probe = new GameObject("Reflection capture").AddComponent<ReflectionProbe>();
            probe.transform.SetParent(transform, false);
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.NoTimeSlicing;
            probe.size = Vector3.one * 0.01f;   // used as the global environment, never as a local volume
            probe.hdr = true;
            probe.resolution = front.width;
            probe.nearClipPlane = 0.5f;
            probe.farClipPlane = 60;   // the yard and the tower; ships and rigs would be specks
            RenderPipelineManager.beginCameraRendering += BeforeCamera;
            RenderPipelineManager.endCameraRendering += AfterCamera;
        }

        // URP redraws every shadow map for each face of a capture. A blurry 128-pixel reflection doesn't need them.
        float shadowDistance = -1;
        void BeforeCamera(ScriptableRenderContext context, Camera camera)
        {
            if (camera.cameraType != CameraType.Reflection || shadowDistance >= 0) return;
            shadowDistance = UniversalRenderPipeline.asset.shadowDistance;
            UniversalRenderPipeline.asset.shadowDistance = 0;
        }
        void AfterCamera(ScriptableRenderContext context, Camera camera)
        {
            if (shadowDistance < 0) return;
            UniversalRenderPipeline.asset.shadowDistance = shadowDistance;
            shadowDistance = -1;
        }

        static RenderTexture Cube()
        {
            var rt = new RenderTexture(128, 128, 24, RenderTextureFormat.ARGBHalf)
            {
                dimension = TextureDimension.Cube, useMipMap = true, autoGenerateMips = false, filterMode = FilterMode.Trilinear, name = "Sky reflections"
            };
            rt.Create();
            return rt;
        }

        void OnDestroy()
        {
            RenderPipelineManager.beginCameraRendering -= BeforeCamera;
            RenderPipelineManager.endCameraRendering -= AfterCamera;
            RenderSettings.customReflectionTexture = null;
            if (front) front.Release();
            if (back) back.Release();
        }

        float overcast, haze, flash, lit = -1;
        /// <summary>Weather, as amounts from 0 to 1. Clouds grey and dim the sky everywhere it is used.</summary>
        public void SetWeather(float overcastAmount, float hazeAmount, float flashAmount, Vector3 flashDirection)
        {
            overcast = overcastAmount; haze = hazeAmount; flash = flashAmount;
            Shader.SetGlobalFloat(Cloudy, overcast);
            Shader.SetGlobalVector(Strike, new Vector4(flashDirection.x, flashDirection.y, flashDirection.z, flash));
        }

        // Raw sunlight from over the viewer's shoulder, so in the blackest sky the work is the brightest thing.
        static readonly Vector3 SpaceSun = new Vector3(0.62f, 0.55f, -0.56f).normalized;
        static readonly Color SpaceSunColor = new Color(1, 0.97f, 0.92f);

        /// <param name="altitude">Picks the sky; see the heights in SkyBaker.</param>
        /// <param name="space">0 inside the air to 1 above it.</param>
        /// <param name="height">Where the work is, for reflections.</param>
        public void Tick(float altitude, float space, float height, bool cut)
        {
            var skies = set.Skies;
            int i = 0;
            while (i < skies.Length - 2 && altitude > skies[i + 1].Height) i++;
            float t = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(skies[i].Height, skies[i + 1].Height, altitude));
            SkySet.Sky a = skies[i], b = skies[i + 1];

            Shader.SetGlobalTexture(SkyA, a.Texture);
            Shader.SetGlobalTexture(SkyB, b.Texture);
            Shader.SetGlobalVector(TintA, new Vector4(a.Tint.x, a.Tint.y, a.Tint.z, a.Rotation));
            Shader.SetGlobalVector(TintB, new Vector4(b.Tint.x, b.Tint.y, b.Tint.z, b.Rotation));
            Shader.SetGlobalFloat(Space, space);
            var dir = Vector3.Slerp(Vector3.Slerp(a.SunDirection, b.SunDirection, t), SpaceSun, space);
            var tint = Color.Lerp(Color.Lerp(a.SunColor, b.SunColor, t), SpaceSunColor, space);
            float strength = Mathf.Lerp(Mathf.Lerp(a.SunIntensity, b.SunIntensity, t) * (1 - 0.75f * overcast), 2.3f, space);
            var color = tint.linear * strength;
            Shader.SetGlobalVector(SunDir, new Vector4(dir.x, dir.y, dir.z, t));
            Shader.SetGlobalVector(SunColor, color);
            Shader.SetGlobalVector(Air, new Vector4(0.013f * (1 + haze * 1.4f), 9, 0.0038f * (1 + haze * 2.2f), Mathf.Lerp(37, 31, haze)));
            sun.transform.rotation = Quaternion.LookRotation(-dir);
            sun.color = tint;
            sun.intensity = strength;

            float state = overcast + flash * 7 + space * 20;
            if (Mathf.Abs(i + t - position) > 0.002f || Mathf.Abs(state - lit) > 0.01f)
            {
                position = i + t;
                lit = state;
                var sh = new SphericalHarmonicsL2();
                a.AddTo(ref sh, 1 - t);
                b.AddTo(ref sh, t);
                // Grey the light along with the sky.
                for (int c = 0; c < 9; c++)
                {
                    float grey = sh[0, c] * 0.2126f + sh[1, c] * 0.7152f + sh[2, c] * 0.0722f;
                    for (int rgb = 0; rgb < 3; rgb++) sh[rgb, c] = Mathf.Lerp(sh[rgb, c], grey * CloudTint[rgb], overcast * CloudAmount);
                }
                if (space > 0)
                {
                    // Earthlight from below, and enough all round to read a silhouette by.
                    var dark = new SphericalHarmonicsL2();
                    dark.AddAmbientLight(new Color(0.10f, 0.12f, 0.19f));
                    dark.AddDirectionalLight(Vector3.down, new Color(0.18f, 0.42f, 0.85f), 0.45f);
                    sh = sh * (1 - space) + dark * space;
                }
                sh.AddAmbientLight(new Color(0.30f, 0.36f, 0.50f) * flash);
                RenderSettings.ambientProbe = sh;
            }
            airless = space;
            Capture(height, cut);
        }
        float airless, capturedSpace;

        void Capture(float height, bool cut)
        {
            if (pending >= 0)
            {
                if (!probe.IsFinishedRendering(pending)) return;
                pending = -1;
                Capturing = false;
                RenderSettings.customReflectionTexture = back;
                (front, back) = (back, front);
            }
            bool first = capturedPosition < 0;
            bool moved = Mathf.Abs(height - capturedHeight) > 6 || Mathf.Abs(position - capturedPosition) > 0.12f || Mathf.Abs(overcast - capturedOvercast) > 0.2f || Mathf.Abs(airless - capturedSpace) > 0.24f;
            if (!first && !cut && !(moved && Time.unscaledTime - capturedAt > 1.3f)) return;
            if (flash > 0.05f && !first) return;   // never freeze a lightning flash into the reflections
            capturedOvercast = overcast; capturedSpace = airless; capturedHeight = height; capturedPosition = position; capturedAt = Time.unscaledTime;
            // In front of the tower and just above the work, where the visible faces look.
            probe.transform.position = new Vector3(0, height + 3, -5);
            // The first capture must be ready at once; later ones spread over many frames so none of them hitch.
            probe.timeSlicingMode = first ? ReflectionProbeTimeSlicingMode.NoTimeSlicing : ReflectionProbeTimeSlicingMode.IndividualFaces;
            pending = probe.RenderProbe(back);
            Capturing = true;
        }
    }
}
