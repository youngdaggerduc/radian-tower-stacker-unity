using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Radian
{
    /// <summary>Gives a control some bounce: it squashes under a finger, springs back, and can be kicked.</summary>
    public sealed class Springy : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerEnterHandler, IPointerExitHandler
    {
        /// <summary>Size at rest.</summary>
        public float Rest = 1;
        /// <summary>Slow breathing, to invite a press.</summary>
        public float Breath;
        float scale = 1, speed, shown = -1;
        bool held, over;

        public static Springy On(GameObject go) => go.TryGetComponent<Springy>(out var s) ? s : go.AddComponent<Springy>();
        /// <summary>Starts at another size, moving, and settles.</summary>
        public void Pop(float from, float kick = 0) { scale = from; speed = kick; Apply(); }

        public void OnPointerDown(PointerEventData e) => held = true;
        public void OnPointerUp(PointerEventData e) => held = false;
        public void OnPointerEnter(PointerEventData e) => over = true;
        public void OnPointerExit(PointerEventData e) => over = held = false;
        void OnDisable() { held = over = false; scale = Rest; speed = 0; Apply(); }

        void Update()
        {
            float goal = Rest * (held ? 0.92f : over ? 1.03f : 1) * (1 + Breath * Mathf.Sin(Time.unscaledTime * 4));
            // Two half steps keep the spring stable at low frame rates.
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.04f) / 2;
            for (int i = 0; i < 2; i++) { speed += ((goal - scale) * 520 - speed * 19) * dt; scale += speed * dt; }
            Apply();
        }

        void Apply()
        {
            if (Mathf.Abs(scale - shown) < 0.0004f) return;
            shown = scale;
            transform.localScale = Vector3.one * scale;
        }
    }

    /// <summary>Slides something in from off screen each time it appears, a little past its place and back.</summary>
    public sealed class SlideIn : MonoBehaviour
    {
        const float Time0 = 0.42f;
        Vector2 home, from;
        float delay, age;

        /// <summary>Call with the thing in its proper place.</summary>
        public static void Set(Component on, Vector2 from, float delay)
        {
            var rt = (RectTransform)on.transform;
            var home = rt.anchoredPosition;   // read first: adding the component moves it
            if (!rt.TryGetComponent<SlideIn>(out var s)) s = rt.gameObject.AddComponent<SlideIn>();
            s.from = from; s.delay = delay; s.home = home; s.age = 99;
            rt.anchoredPosition = home;
        }

        void OnEnable() { age = 0; Apply(); }
        void Update() { if (age > delay + Time0) return; age += Mathf.Min(Time.unscaledDeltaTime, 0.05f); Apply(); }
        void Apply()
        {
            float t = Mathf.Clamp01((age - delay) / Time0) - 1, back = 1 + 2.4f * t * t * t + 1.4f * t * t;
            ((RectTransform)transform).anchoredPosition = home + from * (1 - back);
        }
    }

    /// <summary>A band of hazard stripes that sweeps across between scenes and hides the change behind it.</summary>
    public sealed class Wipe : MonoBehaviour
    {
        const float In = 0.2f, Hold = 0.06f, Out = 0.28f;
        RectTransform band;
        Action middle;
        float age;
        public bool Busy => gameObject.activeSelf;

        public static Wipe Create(Transform root)
        {
            var w = UiKit.Fill("Wipe", root).gameObject.AddComponent<Wipe>();
            w.band = UiKit.Fill("Band", w.transform);
            var stripes = new GameObject("Stripes", typeof(RectTransform)).AddComponent<RawImage>();
            stripes.transform.SetParent(w.band, false);
            var rt = stripes.rectTransform;
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(-260, 0); rt.offsetMax = new Vector2(260, 0);
            stripes.texture = Stripes();
            stripes.uvRect = new Rect(0, 0, 7, 4);
            stripes.raycastTarget = true;   // nothing underneath can be pressed meanwhile
            foreach (float x in new[] { 0f, 1f })
            {
                var edge = UiKit.Panel("Edge", stripes.transform, new Vector2(x, 0.5f), Vector2.zero, new Vector2(26, 0), Brand.Ink, false).rectTransform;
                edge.anchorMin = new Vector2(x, 0); edge.anchorMax = new Vector2(x, 1);
            }
            var plate = UiKit.Panel("Plate", w.band, UiKit.Center, Vector2.zero, new Vector2(360, 360), Brand.Ink);
            UiKit.Picture(Brand.Logo, plate.transform, UiKit.Center, Vector2.zero, new Vector2(270, 270));
            w.gameObject.SetActive(false);
            return w;
        }

        static Texture2D Stripes()
        {
            const int n = 128;
            var t = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Mathf.Abs(Mathf.Repeat((x + y) / (float)n, 1) - 0.5f) * n;   // pixels from the middle of the dark stripe
                    px[y * n + x] = Color.Lerp(Brand.Ink, Brand.Hazard, Mathf.Clamp01(d - n / 4f + 0.5f));
                }
            t.SetPixels32(px); t.Apply();
            return t;
        }

        /// <param name="covered">Runs while the screen is hidden.</param>
        public void Run(Action covered)
        {
            if (Busy) return;
            middle = covered;
            age = 0;
            transform.SetAsLastSibling();
            gameObject.SetActive(true);
            Place(-1);
        }

        void Update()
        {
            age += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            if (age < In) { float t = age / In; Place(-1 + t * (2 - t)); return; }
            if (middle != null) { Place(0); var m = middle; middle = null; m(); age = In; return; }
            if (age < In + Hold) return;
            float o = (age - In - Hold) / Out;
            if (o >= 1) gameObject.SetActive(false); else Place(o * o);
        }

        void Place(float at) => band.anchoredPosition = new Vector2(at * (((RectTransform)transform).rect.width + 560), 0);
    }
}
