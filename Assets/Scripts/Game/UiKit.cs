using System;
using UnityEngine;
using UnityEngine.UI;

namespace Radian
{
    /// <summary>Small helpers for building uGUI from code. Positions are in 1920x1080 reference pixels.</summary>
    public static class UiKit
    {
        public static readonly Vector2 TopLeft = new Vector2(0, 1), Top = new Vector2(0.5f, 1), TopRight = new Vector2(1, 1),
            Left = new Vector2(0, 0.5f), Center = new Vector2(0.5f, 0.5f), Right = new Vector2(1, 0.5f),
            BottomLeft = new Vector2(0, 0), Bottom = new Vector2(0.5f, 0), BottomRight = new Vector2(1, 0);

        static Sprite rounded;
        static Sprite Rounded
        {
            get
            {
                if (rounded) return rounded;
                const int n = 48; const float r = 14;
                var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    float dx = Mathf.Max(0, Mathf.Abs(x + 0.5f - n / 2f) - (n / 2f - r)), dy = Mathf.Max(0, Mathf.Abs(y + 0.5f - n / 2f) - (n / 2f - r));
                    t.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(r - Mathf.Sqrt(dx * dx + dy * dy))));
                }
                t.Apply();
                return rounded = Sprite.Create(t, new Rect(0, 0, n, n), Center, 100, 0, SpriteMeshType.FullRect, Vector4.one * (r + 1));
            }
        }

        public static RectTransform Node(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size)
        {
            var rt = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = anchor;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        public static RectTransform Fill(string name, Transform parent)
        {
            var rt = Node(name, parent, Center, Vector2.zero, Vector2.zero);
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            return rt;
        }

        public static Image Panel(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, Color color, bool round = true)
        {
            var img = Node(name, parent, anchor, pos, size).gameObject.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            if (round) { img.sprite = Rounded; img.type = Image.Type.Sliced; }
            return img;
        }

        public static Text Label(string text, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, int fontSize, Color color,
            TextAnchor align = TextAnchor.MiddleCenter, bool display = false, bool shadow = false)
        {
            var t = Node("Label", parent, anchor, pos, size).gameObject.AddComponent<Text>();
            t.font = display ? Brand.Display : Brand.Condensed;
            t.fontSize = fontSize; t.color = color; t.alignment = align; t.text = text;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            if (shadow)
            {
                var s = t.gameObject.AddComponent<Shadow>();
                s.effectColor = new Color(0.03f, 0.05f, 0.09f, 0.9f);
                s.effectDistance = new Vector2(3, -4);
            }
            return t;
        }

        public static Button Button(string text, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, int fontSize, Color fill, Color ink, Action onClick, bool display = false)
        {
            var img = Panel("Button " + text, parent, anchor, pos, size, fill);
            img.raycastTarget = true;
            // Turn about the middle, so it springs evenly.
            img.rectTransform.pivot = Center;
            img.rectTransform.anchoredPosition += (Center - anchor) * size;
            img.gameObject.AddComponent<Springy>();
            var b = img.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            var c = b.colors;
            c.highlightedColor = new Color(1, 1, 1, 0.88f);
            c.pressedColor = new Color(0.75f, 0.75f, 0.75f, 1);
            c.selectedColor = Color.white;
            b.colors = c;
            b.navigation = new Navigation { mode = Navigation.Mode.None };  // Space is the drop key, not "press the last button"
            b.onClick.AddListener(() => onClick());
            Label(text, img.transform, Center, Vector2.zero, size, fontSize, ink, TextAnchor.MiddleCenter, display);
            return b;
        }

        public static Image Picture(Sprite sprite, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size)
        {
            var img = Node("Image", parent, anchor, pos, size).gameObject.AddComponent<Image>();
            img.sprite = sprite; img.preserveAspect = true; img.raycastTarget = false;
            return img;
        }
    }
}
