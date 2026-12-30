using UnityEngine;

namespace Radian
{
    /// <summary>Shared colours, fonts and materials, so the world and the HUD read as one art direction.</summary>
    public static class Brand
    {
        public static readonly Color Hazard = Hex(0xffe94d), Amber = Hex(0xffb400), Orange = Hex(0xff7a00), Danger = Hex(0xff3355);
        public static readonly Color Steel = Hex(0x9aa7b8), Gunmetal = Hex(0x2e3744), Timber = Hex(0xb8834f), Ink = Hex(0x0d1118);
        public static readonly Color Cyan = Hex(0x38d6ff), Green = Hex(0x5fe08a), Magenta = Hex(0xff5ad0), Purple = Hex(0x7b3f98), Paper = Hex(0xf3efe4);

        /// <summary>Paint sets as [frame, accent, decking]. The first is the literal brand colourway.</summary>
        public static readonly Color[][] PiecePalettes =
        {
            new[] { Hazard, Gunmetal, Timber },
            new[] { Orange, Hex(0x3a4454), Timber },
            new[] { Steel, Hazard, Hex(0xa06a3a) },
            new[] { Hex(0x2e6df6), Steel, Timber },
            new[] { Hex(0xd94f2b), Gunmetal, Hex(0xc9974f) },
            new[] { Hex(0x3fae5a), Steel, Timber },
            new[] { Hazard, Orange, Hex(0x8a5a30) },
            new[] { Hex(0x54657a), Hazard, Timber },
            new[] { Hex(0x1f8a8a), Steel, Hex(0xc9974f) },
            new[] { Hex(0xe8e3d5), Orange, Hex(0xa06a3a) },
        };

        static Font display, condensed;
        public static Font Display => display ? display : display = Resources.Load<Font>("Fonts/BlackOpsOne-Regular");
        public static Font Condensed => condensed ? condensed : condensed = Resources.Load<Font>("Fonts/SairaCondensed-Bold");

        static Sprite logo;
        public static Sprite Logo
        {
            get
            {
                if (logo) return logo;
                var t = Resources.Load<Texture2D>("logo");
                return logo = Sprite.Create(t, new Rect(0, 0, t.width, t.height), new Vector2(0.5f, 0.5f), Mathf.Max(t.width, t.height));
            }
        }

        public static Color Hex(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        public static Color Alpha(this Color c, float a) { c.a = a; return c; }

        public static Material LoadMaterial(string name) => new Material(Resources.Load<Material>("Materials/" + name));

        static readonly System.Collections.Generic.Dictionary<float, Material> printed = new System.Collections.Generic.Dictionary<float, Material>();
        /// <summary>Material for lettering and logos in the world: lit like the surface beneath, plus its own glow.</summary>
        public static Material Printed(float selfLit)
        {
            if (printed.TryGetValue(selfLit, out var m) && m) return m;
            m = LoadMaterial("Printed");
            m.SetFloat("_Emission", selfLit);
            return printed[selfLit] = m;
        }

        // Soft round and ring sprites, generated so the project needs no image assets for effects.
        static Sprite glow, ring, disc;
        public static Sprite Glow => glow ? glow : glow = Radial(r => Mathf.Pow(Mathf.Clamp01(1 - r), 2.2f));
        public static Sprite Ring => ring ? ring : ring = Radial(r => Mathf.Clamp01(1 - Mathf.Abs(r - 0.86f) / 0.1f));
        public static Sprite Disc => disc ? disc : disc = Radial(r => Mathf.Clamp01((0.97f - r) * 40f));

        static Sprite side;
        /// <summary>Solid on the left, fading to nothing on the right: for light at the edges of the screen.</summary>
        public static Sprite Side
        {
            get
            {
                if (side) return side;
                var t = new Texture2D(64, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                for (int i = 0; i < 64; i++) t.SetPixel(i, 0, new Color(1, 1, 1, Mathf.Pow(1 - i / 63f, 2)));
                t.Apply();
                return side = Sprite.Create(t, new Rect(0, 0, 64, 1), new Vector2(0.5f, 0.5f), 64);
            }
        }

        static Sprite pixel;
        /// <summary>One plain white square, one unit across.</summary>
        public static Sprite Pixel
        {
            get
            {
                if (pixel) return pixel;
                var t = new Texture2D(4, 4, TextureFormat.RGBA32, false);
                var px = new Color32[16];
                for (int i = 0; i < 16; i++) px[i] = new Color32(255, 255, 255, 255);
                t.SetPixels32(px);
                t.Apply();
                return pixel = Sprite.Create(t, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4);
            }
        }

        static Sprite Radial(System.Func<float, float> alpha)
        {
            const int n = 128;
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float r = new Vector2((x + 0.5f) / n * 2 - 1, (y + 0.5f) / n * 2 - 1).magnitude;
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(255 * Mathf.Clamp01(alpha(r))));
                }
            t.SetPixels32(px);
            t.Apply();
            return Sprite.Create(t, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), n);
        }
    }
}
