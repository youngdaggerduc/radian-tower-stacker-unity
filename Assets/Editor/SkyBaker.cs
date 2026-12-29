using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Radian.EditorTools
{
    /// <summary>Reads the HDRI files and bakes their diffuse lighting into the SkySet asset.</summary>
    public static class SkyBaker
    {
        const string Folder = "Assets/Resources/Skies/";

        public static void Bake()
        {
            var set = AssetDatabase.LoadAssetAtPath<SkySet>(Folder + "SkySet.asset");
            if (!set) AssetDatabase.CreateAsset(set = ScriptableObject.CreateInstance<SkySet>(), Folder + "SkySet.asset");
            // Image azimuth of each sun (degrees right of centre) was measured from the brightest pixel.
            set.Skies = new[]
            {
                Make("belfast_sunset", 0, new Vector3(0.175f, 0.145f, 0.175f), 38, 24, 5, new Color(1f, 0.55f, 0.28f), 1.5f),
                Make("qwantani_dusk_2", 85, new Vector3(0.17f, 0.125f, 0.215f), 32, 20, 12, new Color(1f, 0.55f, 0.60f), 1.2f),
                Make("kloppenheim_02", 200, new Vector3(0.30f, 0.25f, 0.46f), 36, 17, 17, new Color(0.68f, 0.74f, 1f), 1.6f),
            };
            EditorUtility.SetDirty(set);
        }

        static SkySet.Sky Make(string file, float height, Vector3 tint, float imageAzimuth, float azimuth, float elevation, Color sun, float intensity)
        {
            float rotation = (imageAzimuth - azimuth) / 360f, a = azimuth * Mathf.Deg2Rad, e = elevation * Mathf.Deg2Rad;
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + file + ".hdr");
            if (!texture) throw new Exception("Missing sky " + file);
            return new SkySet.Sky
            {
                Texture = texture, Height = height, Tint = tint, Rotation = rotation, SunColor = sun, SunIntensity = intensity,
                SunDirection = new Vector3(Mathf.Sin(a) * Mathf.Cos(e), Mathf.Sin(e), Mathf.Cos(a) * Mathf.Cos(e)),
                Harmonics = Project(File.ReadAllBytes(Folder + file + ".hdr"), rotation)
            };
        }

        /// <summary>Decodes a Radiance RGBE lat-long image and projects it onto second-order harmonics.</summary>
        static float[] Project(byte[] b, float rotation)
        {
            int p = 0;
            while (!(b[p] == '\n' && b[p + 1] == '\n')) p++;
            p += 2;
            string size = "";
            while (b[p] != '\n') size += (char)b[p++];
            p++;
            var parts = size.Split(' ');   // -Y height +X width
            int h = int.Parse(parts[1]), w = int.Parse(parts[3]);
            const int cols = 128, rows = 64;
            var sum = new Vector3[cols * rows];
            var line = new byte[w * 4];
            for (int y = 0; y < h; y++)
            {
                if (b[p] != 2 || b[p + 1] != 2) throw new Exception("Unexpected HDR encoding");
                p += 4;
                for (int c = 0; c < 4; c++)
                    for (int x = 0; x < w;)
                    {
                        int n = b[p++];
                        if (n > 128) { byte v = b[p++]; for (n -= 128; n > 0; n--) line[x++ * 4 + c] = v; }
                        else for (; n > 0; n--) line[x++ * 4 + c] = b[p++];
                    }
                for (int x = 0; x < w; x++)
                {
                    int e = line[x * 4 + 3];
                    if (e == 0) continue;
                    float f = Mathf.Pow(2, e - 136);
                    // The shader clamps radiance at 60 too, so a small moon lights the scene through its own light instead.
                    sum[y * rows / h * cols + x * cols / w] += Vector3.Min(new Vector3(line[x * 4], line[x * 4 + 1], line[x * 4 + 2]) * f, Vector3.one * 60);
                }
            }
            float perCell = 1f / ((h / rows) * (w / cols));
            var sh = new SphericalHarmonicsL2();
            for (int y = 0; y < rows; y++)
            {
                float el = (0.5f - (y + 0.5f) / rows) * Mathf.PI, solid = Mathf.Cos(el) * (Mathf.PI / rows) * (2 * Mathf.PI / cols);
                for (int x = 0; x < cols; x++)
                {
                    float az = ((x + 0.5f) / cols - 0.5f - rotation) * 2 * Mathf.PI;
                    var d = new Vector3(Mathf.Sin(az) * Mathf.Cos(el), Mathf.Sin(el), Mathf.Cos(az) * Mathf.Cos(el));
                    var v = sum[y * cols + x] * perCell;
                    // Unity's lights carry an implicit 1/pi, so radiance times solid angle over pi is a light's intensity.
                    sh.AddDirectionalLight(d, new Color(v.x, v.y, v.z), solid / Mathf.PI);
                }
            }
            var result = new float[27];
            for (int c = 0; c < 3; c++) for (int i = 0; i < 9; i++) result[c * 9 + i] = sh[c, i];
            return result;
        }
    }
}
