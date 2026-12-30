using System.Collections.Generic;
using UnityEngine;

namespace Radian
{
    /// <summary>
    /// What lies beyond the yard: a quay, open water, oil rigs at work and ships going by. Only the first few floors
    /// can see it, so all of it is switched off higher up.
    /// </summary>
    public sealed class Seascape : MonoBehaviour
    {
        /// <summary>Where the yard stops, and how far below it the water is.</summary>
        public const float Edge = 24, Water = -2.3f;
        static readonly string[] Parts = { "OilRig", "ContainerShip", "Tanker", "SupplyBoat", "Quay" };
        public static IEnumerable<string> Models { get { foreach (var p in Parts) yield return "Levels/" + p; } }

        sealed class Ship { public Transform T; public float Speed, Bob, Roll, Phase; }

        readonly MaterialSet paint = new MaterialSet();
        readonly List<Ship> ships = new List<Ship>();
        readonly List<(SpriteRenderer lamp, float phase, Color color)> lamps = new List<(SpriteRenderer, float, Color)>();
        readonly List<(SpriteRenderer sprite, Vector3 home, float size)> flames = new List<(SpriteRenderer, Vector3, float)>();
        Material sea;
        static readonly int Broad = Shader.PropertyToID("_BaseMap"), Fine = Shader.PropertyToID("_DetailAlbedoMap");

        static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

        public void Build()
        {
            Surface();
            var quay = ModelLibrary.Row("Levels/Quay", transform, paint, 29, 8);
            quay.transform.localPosition = V(0, 0, Edge);
            quay.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Rig(V(-47, Water, 88), 16, 0.72f);
            Rig(V(60, Water, 128), -24, 0.62f);
            // Nearer ships look faster, which gives the water its depth.
            var box = Sail("ContainerShip", V(24, Water, 72), 0.85f, 1.7f, 0.10f);
            foreach (int side in new[] { -1, 1 })
            {
                var name = new GameObject("Name").transform;
                name.SetParent(box, false);
                name.localPosition = V(2, 1.75f, side * 3.36f);
                name.localRotation = Quaternion.Euler(0, side < 0 ? 0 : 180, 0);
                WorldText.Create(name, "RADIAN", Vector3.zero, new Vector2(15, 2.5f), Brand.Paper, 0.5f);
            }
            Sail("Tanker", V(-14, Water, 108), 0.95f, -1.3f, 0.08f);
            Sail("SupplyBoat", V(-32, Water, 46), 0.62f, 2.3f, 0.22f);
        }

        Transform Part(string name, Transform on, Vector3 at, float yaw, float scale)
        {
            var t = ModelLibrary.Create("Levels/" + name, on, paint).transform;
            t.localPosition = at;
            t.localRotation = Quaternion.Euler(0, yaw, 0);
            t.localScale = Vector3.one * scale;
            t.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return t;
        }

        SpriteRenderer Lamp(Transform on, Vector3 at, Color c, float size, float phase = -1)
        {
            var s = new GameObject("Lamp").AddComponent<SpriteRenderer>();
            s.transform.SetParent(on, false);
            s.transform.localPosition = at;
            s.transform.localScale = Vector3.one * size;
            s.sprite = Brand.Glow; s.color = c;
            if (phase >= 0) lamps.Add((s, phase, c));
            return s;
        }

        void Rig(Vector3 at, float yaw, float scale)
        {
            var t = Part("OilRig", transform, at, yaw, scale);
            Lamp(t, V(1.6f, 30.2f, -1.4f), new Color(3, 0.5f, 0.35f), 3.4f, 0);
            Lamp(t, V(-9.8f, 19.4f, -3), new Color(0.5f, 2.4f, 1), 2.2f, 0.5f);
            foreach (float x in new[] { -8f, 0, 8 }) Lamp(t, V(x, 12.4f, -7.6f), new Color(1.7f, 1.4f, 0.9f, 0.7f), 3);
            // Gas burning off at the end of the boom.
            for (int i = 0; i < 4; i++)
            {
                var home = V(18.7f + i * 0.25f, 20.3f + i * 0.75f, 2.4f);
                float size = 3.4f - i * 0.6f;
                flames.Add((Lamp(t, home, i == 0 ? new Color(3.4f, 2.1f, 0.8f) : new Color(3, 1.15f, 0.3f, 0.85f), size), home, size));
            }
            Lamp(t, V(19, 21, 2.2f), new Color(1.4f, 0.55f, 0.16f, 0.4f), 13);
        }

        Transform Sail(string model, Vector3 at, float scale, float speed, float bob)
        {
            var t = Part(model, transform, at, speed > 0 ? 0 : 180, scale);
            ships.Add(new Ship { T = t, Speed = speed, Bob = bob, Roll = bob * 8, Phase = ships.Count * 2.1f });
            var b = ModelLibrary.BoundsOf("Levels/" + model);
            Lamp(t, V(b.min.x * 0.7f, b.max.y, 0), new Color(2, 1.9f, 1.6f), 1.1f);
            Lamp(t, V(b.max.x * 0.88f, b.max.y * 0.6f, 0), new Color(2, 1.9f, 1.6f), 0.9f);
            Lamp(t, V(b.min.x * 0.72f, b.max.y * 0.72f, -b.extents.z), new Color(0.5f, 2.2f, 0.9f), 1.4f, 0.3f);
            return t;
        }

        /// <summary>
        /// Dark, very smooth water in the ordinary lit material, so it mirrors the sky, rigs and ships like the wet
        /// yard does. Two sizes of wave slide across each other to keep it moving.
        /// </summary>
        void Surface()
        {
            sea = new Material(Resources.Load<Material>("Materials/Slots/Sea"));
            var waves = Waves();
            sea.SetTexture("_BumpMap", waves);
            sea.SetTexture("_DetailNormalMap", waves);
            const float wide = 320, far = 330;
            var mesh = new Mesh { name = "Sea" };
            mesh.vertices = new[] { V(-wide, 0, Edge + 0.6f), V(-wide, 0, far), V(wide, 0, far), V(wide, 0, Edge + 0.6f) };
            mesh.uv = new[] { new Vector2(-wide, Edge), new Vector2(-wide, far), new Vector2(wide, far), new Vector2(wide, Edge) };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            var go = new GameObject("Sea");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = V(0, Water, 0);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<OwnedMesh>().Mesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = sea;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>A tileable normal map of many small waves running mostly one way.</summary>
        static Texture2D Waves()
        {
            const int n = 256;
            var rng = new System.Random(3);
            var parts = new List<(int kx, int ky, float amp, float phase)>();
            for (int i = 0; i < 26; i++)
            {
                int ky = rng.Next(1, 13), kx = rng.Next(-ky, ky + 1);
                parts.Add((kx, ky, 1 / Mathf.Pow(kx * kx + ky * ky, 0.42f), (float)rng.NextDouble() * 6.283f));
            }
            var pixels = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = 0, dy = 0;
                    foreach (var (kx, ky, amp, phase) in parts)
                    {
                        float c = Mathf.Cos((kx * x + ky * y) * (Mathf.PI * 2 / n) + phase) * amp;
                        dx += c * kx; dy += c * ky;
                    }
                    var v = V(-dx * 0.045f, -dy * 0.045f, 1).normalized;
                    pixels[y * n + x] = new Color32((byte)(v.x * 127 + 128), (byte)(v.y * 127 + 128), 255, 255);
                }
            var t = new Texture2D(n, n, TextureFormat.RGBA32, true, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 8 };
            t.SetPixels32(pixels);
            t.Apply(true, true);
            return t;
        }

        void OnDestroy() { if (sea) Destroy(sea); }

        public void Tick(float time, float dt, float rough)
        {
            sea.SetTextureOffset(Broad, new Vector2(time * 0.010f, -time * 0.026f));
            sea.SetTextureOffset(Fine, new Vector2(-time * 0.034f, -time * 0.05f));
            sea.SetFloat("_BumpScale", 0.55f + rough * 0.6f);
            foreach (var s in ships)
            {
                var p = s.T.localPosition;
                float edge = 62 + p.z * 0.95f;
                p.x += s.Speed * dt;
                if (Mathf.Abs(p.x) > edge && p.x * s.Speed > 0) p.x = -Mathf.Sign(s.Speed) * edge;
                p.y = Water + Mathf.Sin(time * 0.7f + s.Phase) * s.Bob * (1 + rough);
                s.T.localPosition = p;
                s.T.localRotation = Quaternion.Euler(Mathf.Sin(time * 0.6f + s.Phase) * s.Roll, s.Speed > 0 ? 0 : 180, Mathf.Sin(time * 0.5f + s.Phase * 2) * s.Roll * 0.6f);
            }
            foreach (var (lamp, phase, color) in lamps) lamp.color = color.Alpha(color.a * Mathf.Clamp01(Mathf.Sin((time * 0.55f + phase) * Mathf.PI * 2) * 4));
            for (int i = 0; i < flames.Count; i++)
            {
                var (s, home, size) = flames[i];
                float k = i % 4, a = Mathf.PerlinNoise(time * 5.5f, i * 3.1f) - 0.5f, b = Mathf.PerlinNoise(i * 5.3f, time * 7);
                s.transform.localPosition = home + V(a * (0.5f + k * 0.8f) + k * 0.25f, b * k * 0.5f, 0);
                s.transform.localScale = V(0.8f + a * 0.5f, 0.9f + b * 0.5f, 1) * size;
            }
        }
    }
}
