using System.Collections.Generic;
using UnityEngine;

namespace Radian
{
    /// <summary>The night-shift Radian construction site at the foot of the tower, and the sky above it.</summary>
    public sealed class WorldBuilder : MonoBehaviour
    {
        readonly List<(Transform t, float speed)> clouds = new List<(Transform, float)>();
        readonly MaterialSet site = new MaterialSet();
        Transform mixerDrum;
        Light beaconLight;
        SkyLighting sky;
        Renderer ground;
        Seascape sea;
        Material cloudMaterial;
        float climb, space;
        /// <summary>Shows the sky and air of another part of the climb (see TowerSim.Climb); used by the automated check.</summary>
        public static float? PreviewClimb;

        static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

        public void Build()
        {
            sea = new GameObject("Sea and shipping").AddComponent<Seascape>();
            sea.transform.SetParent(transform, false);
            sea.Build();
            Ground(); Signage(); Vehicles(); Clutter(); Floodlights(); Clouds();
            sky = gameObject.AddComponent<SkyLighting>();
            sky.Init(GameObject.Find("Sun light").GetComponent<Light>());
        }

        Transform Place(string model, float x, float z, float yaw = 0, Color[] palette = null)
        {
            var t = ModelLibrary.Create("Site/" + model, transform, site, palette).transform;
            t.localPosition = V(x, model == "SlabPad" ? 0 : -0.15f, z);
            t.localRotation = Quaternion.Euler(0, yaw, 0);
            return t;
        }

        void Ground()
        {
            // World-scale UVs. The yard is wet; around it, rings of ever drier asphalt, because mirror-bright
            // patches repeating to the horizon look like open water.
            const float size = 300;
            float[] reach = { 20, 25, 30, 36, 43, 52, 64, size };
            float[] wetness = { 1, 0.9f, 0.8f, 0.7f, 0.6f, 0.5f, 0.42f, 0.36f };
            var mesh = new Mesh { name = "Ground" };
            var verts = new List<Vector3>();
            var parts = new List<int[]>();
            var materials = new List<Material>();
            const float middle = 4;
            for (int i = 0; i < reach.Length; i++)
            {
                float o = reach[i], n = i == 0 ? 0 : reach[i - 1];
                var tris = new List<int>();
                void Strip(float x0, float x1, float z0, float z1)
                {
                    z1 = Mathf.Min(z1, Seascape.Edge - middle);   // the yard stops at the quay
                    if (z0 >= z1) return;
                    int k = verts.Count;
                    verts.Add(V(x0, 0, middle + z0)); verts.Add(V(x0, 0, middle + z1)); verts.Add(V(x1, 0, middle + z1)); verts.Add(V(x1, 0, middle + z0));
                    tris.AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3 });
                }
                if (n > 0) { Strip(-o, -n, -o, o); Strip(n, o, -o, o); Strip(-n, n, n, o); Strip(-n, n, -o, -n); }
                else Strip(-o, o, -o, o);
                parts.Add(tris.ToArray());
                var m = new Material(site.Get("Asphalt"));
                m.SetFloat("_Smoothness", wetness[i]);
                materials.Add(m);
            }
            mesh.SetVertices(verts);
            mesh.SetUVs(0, verts.ConvertAll(v => new Vector2(v.x, v.z)));
            mesh.subMeshCount = parts.Count;
            for (int i = 0; i < parts.Count; i++) mesh.SetTriangles(parts[i], i);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            var go = new GameObject("Ground");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = V(0, -0.15f, 0);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<OwnedMesh>().Mesh = mesh;
            ground = go.AddComponent<MeshRenderer>();
            ground.sharedMaterials = asphalt = materials.ToArray();
            dryness = wetness;
            ripples = MakeRipples();
            var box = go.AddComponent<BoxCollider>();
            box.center = V(0, -5, 0);
            box.size = V(size * 2, 10, size);
            Place("SlabPad", 0, 0);
            for (int i = 0; i < 14; i++) Place("Fence", -28 + i * 4, 14);
        }

        void Signage()
        {
            var sign = Place("SiteSign", 0, 12);
            WorldText.Create(sign, "RADIAN", V(1.3f, 6.5f, SignFace), new Vector2(7.6f, 1.8f), Brand.Hazard, 1.2f);
            WorldText.Create(sign, "SCAFFOLDING", V(1.3f, 5.1f, SignFace), new Vector2(7.6f, 0.9f), Brand.Paper, 0.9f);
            Logo(sign, V(-4.1f, 6, SignFace), 2.7f, 1);
        }

        // Just in front of the blank panels on the models.
        const float SignFace = -0.42f, TruckFace = -1.27f;

        static void Logo(Transform parent, Vector3 pos, float size, float selfLit = 0)
        {
            var s = new GameObject("Logo").AddComponent<SpriteRenderer>();
            s.transform.SetParent(parent, false);
            s.transform.localPosition = pos;
            s.transform.localScale = Vector3.one * size;
            s.sprite = Brand.Logo;
            s.sharedMaterial = Brand.Printed(selfLit);
        }

        void Vehicles()
        {
            var truck = Place("Truck", -15, 8.5f, 8);
            WorldText.Create(truck, "RADIAN", V(0f, 2.95f, TruckFace), new Vector2(4.2f, 1.2f), Brand.Purple);
            WorldText.Create(truck, "SCAFFOLDING CO.", V(0f, 2.05f, TruckFace), new Vector2(4.2f, 0.6f), Brand.Gunmetal);
            Logo(truck, V(-3.4f, 2.6f, TruckFace), 1.9f);
            Place("SiteOffice", 16, 9.5f, -10);
            Place("Forklift", 12.5f, 3.6f, 145);
            var body = Place("Mixer_Body", -9.2f, 3.8f, 20);
            mixerDrum = ModelLibrary.Create("Site/Mixer_Drum", body, site).transform;
            mixerDrum.localPosition = V(0, 1.28f, 0);
            mixerDrum.localRotation = Quaternion.Euler(0, 0, -38);
        }

        void Clutter()
        {
            foreach (var p in new[] { (-8.3f, -4.2f), (8.3f, -4.2f), (-10.2f, -0.5f), (10.4f, 0.4f), (-7f, 6f), (7.6f, 6.2f) }) Place("Cone", p.Item1, p.Item2);
            Place("BrickPallet", -11.8f, 0.8f, 12);
            Place("TubeRack", 9.4f, 6.6f, -4);
            Place("Sandbags", 11.5f, -2f, -15);
            Place("Barrier", -11.5f, -3.4f, 14);
            Place("Barrier", 14.3f, -3f, -12);
            Place("Skip", -21.5f, 4.5f, 24);
            Place("CableDrum", 15.6f, 1.4f, 30);
            Place("Toolbox", -8.4f, 1.2f, -20);

            beaconLight = new GameObject("Beacon").AddComponent<Light>();
            beaconLight.transform.SetParent(transform, false);
            beaconLight.transform.localPosition = V(12.5f, 2.9f, 3.2f);
            beaconLight.type = LightType.Point;
            beaconLight.color = Brand.Orange;
            beaconLight.range = 10;
        }

        void Floodlights()
        {
            foreach (int side in new[] { -1, 1 })
            {
                var tower = Place("LightTower", side * 12.5f, 7.5f, -side * 30);
                var l = new GameObject("Beam").AddComponent<Light>();
                l.transform.SetParent(transform, false);
                l.transform.position = tower.TransformPoint(0.72f, 7f, -0.4f);   // centre of the four lamp faces
                l.transform.LookAt(V(-side * 1.5f, 2, -1));
                l.transform.position += l.transform.forward * 1.1f;   // clear of the lamp housings, which it would otherwise burn out
                l.type = LightType.Spot;
                l.color = Brand.Hex(0xffe3b0);
                l.range = 48;
                l.spotAngle = 74;
                l.innerSpotAngle = 30;
                l.intensity = 340;
                l.shadows = LightShadows.Soft;
                l.shadowNearPlane = 0.3f;
            }
        }

        void Clouds()
        {
            var rng = new System.Random(7);
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            var tints = new MaterialSet();
            var cloud = cloudMaterial = Brand.LoadMaterial("Cloud");
            const int low = 16;   // far banks behind the yard and the lower floors, then the thicker layers higher up
            for (int i = -low; i < 46; i++)
            {
                var c = ModelLibrary.Create("Props/Cloud_" + "ABC"[(i + low) % 3], transform, tints).transform;
                var r = c.GetComponent<MeshRenderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.sharedMaterial = cloud;
                float z = i < 0 ? R(70, 125) : R(24, 70);
                c.localPosition = V(R(-1, 1) * (45 + z * 0.9f), i < 0 ? 24 + (i + low) * 3.4f + R(-2, 2) : 75 + i * 9 + R(-4, 4), z);
                c.localScale = Vector3.one * (i < 0 ? R(1.8f, 3.2f) : R(0.9f, 2.1f));
                // Side on, more or less: seen from the end they look like curls of smoke.
                c.localRotation = Quaternion.Euler(0, R(-32, 32) + (i % 2 == 0 ? 180 : 0), 0);
                clouds.Add((c, 60 / (z + 20) * R(0.8f, 1.5f)));
            }
        }

        const int RippleFrames = 16;
        Texture2D[] ripples;
        Material[] asphalt;
        float[] dryness;
        static readonly int RippleMap = Shader.PropertyToID("_DetailNormalMap"), RippleScale = Shader.PropertyToID("_DetailNormalMapScale"), Smoothness = Shader.PropertyToID("_Smoothness");

        /// <summary>
        /// A short loop of rain rings spreading on water, as tileable normal maps. The asphalt material blends it in, so
        /// every puddle reflection breaks up where drops land.
        /// </summary>
        static Texture2D[] MakeRipples()
        {
            const int n = 128, drops = 26;
            var rng = new System.Random(5);
            var spots = new Vector4[drops];   // position, start time, reach
            for (int i = 0; i < drops; i++) spots[i] = new Vector4((float)rng.NextDouble() * n, (float)rng.NextDouble() * n, (float)rng.NextDouble(), 9 + (float)rng.NextDouble() * 9);
            var frames = new Texture2D[RippleFrames];
            var height = new float[n * n];
            for (int f = 0; f < RippleFrames; f++)
            {
                System.Array.Clear(height, 0, height.Length);
                foreach (var s in spots)
                {
                    float age = ((float)f / RippleFrames + s.z) % 1, front = age * s.w, strength = (1 - age) * (1 - age);
                    int reach = Mathf.CeilToInt(front) + 3;
                    for (int y = -reach; y <= reach; y++)
                        for (int x = -reach; x <= reach; x++)
                        {
                            float d = Mathf.Sqrt(x * x + y * y) - front;
                            if (Mathf.Abs(d) > 3) continue;
                            int px = ((int)s.x + x + n) % n, py = ((int)s.y + y + n) % n;
                            height[py * n + px] += Mathf.Cos(d * 1.9f) * Mathf.Exp(-d * d * 0.5f) * strength;
                        }
                }
                var pixels = new Color32[n * n];
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float dx = height[y * n + (x + 1) % n] - height[y * n + (x + n - 1) % n], dy = height[(y + 1) % n * n + x] - height[(y + n - 1) % n * n + x];
                        var v = new Vector3(-dx, -dy, 1.6f).normalized;
                        pixels[y * n + x] = new Color32((byte)(v.x * 127 + 128), (byte)(v.y * 127 + 128), 255, 255);
                    }
                var t = new Texture2D(n, n, TextureFormat.RGBA32, true, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
                t.SetPixels32(pixels);
                t.Apply(true, true);
                frames[f] = t;
            }
            return frames;
        }

        void Wet(float rain, float time)
        {
            var frame = ripples[(int)(time * 18) % RippleFrames];
            for (int i = 0; i < asphalt.Length; i++)
            {
                asphalt[i].SetTexture(RippleMap, frame);
                asphalt[i].SetFloat(RippleScale, rain * 0.9f);
                asphalt[i].SetFloat(Smoothness, Mathf.Lerp(dryness[i], Mathf.Min(1, dryness[i] + 0.14f), rain));
            }
        }

        // The sky of each level, as the altitudes the skies were set up with: sunset, dusk by the storm, night on the ice.
        static readonly float[] Altitudes = { 0, 34, 92, 165, 200 };

        /// <param name="progress">How far up the levels the tower is; see TowerSim.Climb.</param>
        public void Tick(float height, float progress, Weather weather, float time, float dt)
        {
            if (mixerDrum) mixerDrum.localRotation *= Quaternion.Euler(0, 90 * dt, 0);
            beaconLight.intensity = 8f * Mathf.Max(0, Mathf.Sin(time * 5f));
            // Nearer banks slide past faster, which gives the empty air some depth.
            foreach (var (c, speed) in clouds)
            {
                var p = c.localPosition;
                float edge = 45 + p.z * 0.9f;
                p.x += dt * speed;
                if (p.x > edge) p.x = -edge;
                c.localPosition = p;
            }

            progress = PreviewClimb ?? progress;
            bool jump = PreviewClimb.HasValue || progress < climb - 0.5f;   // a new tower
            climb = jump ? progress : Mathf.Lerp(climb, progress, 1 - Mathf.Exp(-1.1f * dt));
            float goal = Mathf.InverseLerp((int)Level.Space - 0.25f, (int)Level.Space, progress);
            space = jump ? goal : Mathf.MoveTowards(space, goal, dt * 0.5f);
            Space = Mathf.SmoothStep(0, 1, space);
            int from = Mathf.Clamp((int)climb, 0, Altitudes.Length - 2);

            if (ground.enabled) Wet(weather.Rain, time);
            sky.SetWeather(weather.Overcast, weather.Haze, weather.Flash, weather.FlashDirection);
            sky.Tick(Mathf.Lerp(Altitudes[from], Altitudes[from + 1], climb - from), Space, height, jump && !wasJump);
            wasJump = jump;
            cloudMaterial.SetFloat("_Opacity", 0.92f * (1 - Space));
            foreach (var (c, _) in clouds) if (c.gameObject.activeSelf != Space < 0.99f) c.gameObject.SetActive(Space < 0.99f);
            // From here up the yard is lost in haze: stop drawing it, and stop marching its light beams.
            ground.enabled = height < 170 && Space < 0.5f;
            bool coast = height < 110 && Space < 0.5f;
            if (sea.gameObject.activeSelf != coast) sea.gameObject.SetActive(coast);
            if (coast) sea.Tick(time, dt, weather.Overcast);
            RenderQuality.BeamsVisible = height < 60 && Space < 0.5f;
        }

        bool wasJump;
        /// <summary>0 inside the air to 1 above it.</summary>
        public float Space { get; private set; }
    }
}
