using UnityEngine;
using UnityEngine.UI;

namespace Radian
{
    /// <summary>Creates scaffold bays from the Blender models. Origin is bottom centre; the front faces -Z.</summary>
    public static class PieceFactory
    {
        public static BayRig Build(PieceSpec spec, float scale, Color[] palette, Transform parent, MaterialSet materials)
        {
            var bay = BayRig.Create(spec, scale, palette, parent, materials);
            if (spec.Type == PieceType.Sign) SignText(bay.transform, bay.Width);
            return bay;
        }

        public static void SignText(Transform parent, float width, Vector3 origin = default) =>
            WorldText.Create(parent, "RADIAN", new Vector3(0, 2.18f, -1.0f) - origin, new Vector2(width * 0.76f, 1.8f), Brand.Hazard, 1.1f);

        /// <summary>What a bay is made of, which decides what flies off it when it is hit.</summary>
        public static Stuff StuffOf(PieceType type)
        {
            switch (type)
            {
                case PieceType.Flat: case PieceType.Double: case PieceType.Checkpoint: return Stuff.Wood | Stuff.Brick;
                case PieceType.House: return Stuff.Wood | Stuff.Brick | Stuff.Paint;
                case PieceType.LoadingBay: return Stuff.Wood | Stuff.Brick | Stuff.Metal;
                case PieceType.Hoist: return Stuff.Brick | Stuff.Metal;
                case PieceType.WaterTank: case PieceType.Ladder: return Stuff.Wood | Stuff.Metal;
                case PieceType.Cabin: case PieceType.Container: case PieceType.Sign: case PieceType.RocketPad: return Stuff.Metal | Stuff.Paint;
                default: return Stuff.Metal;
            }
        }
    }

    /// <summary>Crisp text on objects in the world, facing the camera side (-Z).</summary>
    public static class WorldText
    {
        public static GameObject Create(Transform parent, string text, Vector3 position, Vector2 size, Color color, float selfLit = 0)
        {
            const float ppu = 100f;
            var go = new GameObject("Text " + text, typeof(Canvas));
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localScale = Vector3.one / ppu;
            go.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            ((RectTransform)go.transform).sizeDelta = size * ppu;
            var label = new GameObject("Label", typeof(RectTransform)).AddComponent<Text>();
            label.transform.SetParent(go.transform, false);
            label.rectTransform.sizeDelta = size * ppu;
            label.font = Brand.Display;
            label.text = text;
            label.color = color;
            label.alignment = TextAnchor.MiddleCenter;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 8;
            label.resizeTextMaxSize = 220;
            label.raycastTarget = false;
            label.material = Brand.Printed(selfLit);
            return go;
        }
    }
}
