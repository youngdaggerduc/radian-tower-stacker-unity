using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Radian
{
    /// <summary>
    /// A group of slot materials that glow together (the tower, the crane load, the site). Tinted copies are
    /// made on demand from Resources/Materials/Slots and shared, so the renderer can batch them.
    /// </summary>
    public sealed class MaterialSet
    {
        readonly Dictionary<(string, Color32), Material> cache = new Dictionary<(string, Color32), Material>();
        Color emission = Color.black;
        /// <summary>How iced over everything in this group is, 0 to 1. Set it before the first use.</summary>
        public float Frost;

        public Material Get(string slot, Color? tint = null)
        {
            var key = (slot, (Color32)(tint ?? Color.clear));
            if (cache.TryGetValue(key, out var m)) return m;
            var source = Resources.Load<Material>("Materials/Slots/" + slot);
            if (!source) { Debug.LogError("No material for model slot " + slot); source = Resources.Load<Material>("Materials/Slots/Steel"); }
            m = new Material(source) { name = slot };
            if (tint.HasValue) m.SetColor("_BaseColor", tint.Value);
            if (Frost > 0 && slot != "Glow" && slot != "Ice")
            {
                m.SetColor("_BaseColor", Color.Lerp(m.GetColor("_BaseColor"), new Color(0.80f, 0.90f, 0.97f), Frost));
                m.SetFloat("_Smoothness", Mathf.Lerp(m.GetFloat("_Smoothness"), 1, Frost));
            }
            if (Glows(slot)) m.SetColor("_EmissionColor", emission);
            else if (slot == "Glow" && lamps != 1) m.SetColor("_EmissionColor", LampColor * lamps);
            return cache[key] = m;
        }

        public static bool Glows(string slot) => slot == "Frame" || slot == "Accent" || slot == "Steel";

        float lamps = 1;
        /// <summary>Brightness of the lamps and lit windows in this group: 1 is normal, 0 is a power cut.</summary>
        public void SetLamps(float level)
        {
            if (Mathf.Abs(level - lamps) < 0.01f) return;
            lamps = level;
            foreach (var kv in cache) if (kv.Key.Item1 == "Glow") kv.Value.SetColor("_EmissionColor", LampColor * level);
        }
        static Color LampColor => Resources.Load<Material>("Materials/Slots/Glow").GetColor("_EmissionColor");

        public void SetEmission(Color c)
        {
            if (c == emission) return;
            emission = c;
            foreach (var kv in cache) if (Glows(kv.Key.Item1)) kv.Value.SetColor("_EmissionColor", c);
        }
    }

    /// <summary>
    /// One separately moving piece of a bay. Kinds: F frame section, U centrepiece, C loose cargo, H hanging thing,
    /// S cloth. Its mesh is relative to Pivot, which for H and S is the point it hangs from.
    /// </summary>
    public sealed class ModelPart
    {
        public string Name;
        public char Kind;
        public Vector3 Pivot;
        public Mesh Mesh;
        public string[] Slots;
        public bool Loose => Kind == 'C' || Kind == 'H' || Kind == 'S';
    }

    /// <summary>A bay at one width: drawn whole when far away, or as a fixed core plus loose parts up close.</summary>
    public sealed class BayModel
    {
        public Mesh Whole;
        public string[] WholeSlots, CoreSlots;
        internal string Path;
        internal float Width;
        Mesh core;
        ModelPart[] loose, sections;
        public Mesh Core => core ? core : core = ModelLibrary.Core(Path, Width);
        public ModelPart[] Loose => loose ??= ModelLibrary.Resize(Path, Width, p => p.Loose);
        /// <summary>Makes one missing piece, so a bay can be readied over a few frames while it is still "next".</summary>
        public void Warm() { if (!core) _ = Core; else _ = Loose; }
        /// <summary>Every piece it can break into. Built on first use, because most bays never break.</summary>
        public ModelPart[] Sections => sections ??= ModelLibrary.Resize(Path, Width, p => true);
    }

    /// <summary>Loads the Blender models, one combined mesh each, and dresses them in slot materials.</summary>
    public static class ModelLibrary
    {
        sealed class Baked { public Mesh Whole, Core; public string[] WholeSlots, CoreSlots; public ModelPart[] Parts; }

        // The outer strip of a bay that holds its corner posts. It moves when a bay is widened, but never stretches.
        const float EndZone = 0.35f;
        // Blender fronts (-Y) import facing +Z; the game camera is on the -Z side.
        static readonly Matrix4x4 FaceCamera = Matrix4x4.Rotate(Quaternion.Euler(0, 180, 0));
        static readonly Dictionary<string, Baked> models = new Dictionary<string, Baked>();
        static readonly Dictionary<(string, int), BayModel> bays = new Dictionary<(string, int), BayModel>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { models.Clear(); bays.Clear(); resized.Clear(); shapes.Clear(); rows.Clear(); }

        /// <param name="palette">[frame, accent, deck] tints, or null for each material's own colour.</param>
        /// <param name="width">Resize a bay to this width; 0 keeps the modelled size.</param>
        public static GameObject Create(string path, Transform parent, MaterialSet set, Color[] palette = null, float width = 0)
        {
            string name = path.Substring(path.LastIndexOf('/') + 1);
            if (width > 0) { var b = Bay(path, width); return Spawn(name, parent, b.Whole, b.WholeSlots, set, palette); }
            var model = Load(path);
            return Spawn(name, parent, model.Whole, model.WholeSlots, set, palette);
        }

        static readonly Dictionary<(string, int), Mesh> rows = new Dictionary<(string, int), Mesh>();
        /// <summary>Copies of a model side by side along X, centred, drawn as one object.</summary>
        public static GameObject Row(string path, Transform parent, MaterialSet set, int count, float step)
        {
            var go = Create(path, parent, set);
            var filter = go.GetComponent<MeshFilter>();
            if (!rows.TryGetValue((path, count), out var row) || !row)
            {
                var one = filter.sharedMesh;
                var slots = new CombineInstance[one.subMeshCount];
                for (int s = 0; s < slots.Length; s++)
                {
                    var copies = new CombineInstance[count];
                    for (int i = 0; i < count; i++) copies[i] = new CombineInstance { mesh = one, subMeshIndex = s, transform = Matrix4x4.Translate(new Vector3((i - (count - 1) / 2f) * step, 0, 0)) };
                    slots[s].mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
                    slots[s].mesh.CombineMeshes(copies, true, true);
                }
                row = new Mesh { name = one.name + " x" + count, indexFormat = IndexFormat.UInt32 };
                row.CombineMeshes(slots, false, false);
                foreach (var s in slots) Object.Destroy(s.mesh);
                rows[(path, count)] = row;
            }
            filter.sharedMesh = row;
            return go;
        }

        public static GameObject Spawn(string name, Transform parent, Mesh mesh, string[] slots, MaterialSet set, Color[] palette)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = Dress(slots, set, palette);
            return go;
        }

        public static Material[] Dress(string[] slots, MaterialSet set, Color[] palette)
        {
            var materials = new Material[slots.Length];
            for (int i = 0; i < materials.Length; i++)
            {
                string s = slots[i];
                Color? tint = palette == null ? (Color?)null : s == "Frame" ? palette[0] : s == "Accent" ? palette[1] : s == "Deck" ? palette[2] : (Color?)null;
                materials[i] = set.Get(s, tint);
            }
            return materials;
        }

        /// <summary>Prepares models while the game loads. Done on first use, each one costs a visible hitch mid-run.</summary>
        public static void Preload(IEnumerable<string> paths) { foreach (var p in paths) Load(p); }

        public static Bounds BoundsOf(string path) => Load(path).Whole.bounds;

        static (Mesh mesh, string[] slots) Combine(string name, List<MeshFilter> sources, Vector3 pivot)
        {
            var place = Matrix4x4.Translate(-pivot) * FaceCamera;
            var bySlot = new SortedDictionary<string, List<CombineInstance>>(System.StringComparer.Ordinal);
            foreach (var mf in sources)
            {
                var mats = mf.GetComponent<MeshRenderer>().sharedMaterials;
                for (int s = 0; s < mf.sharedMesh.subMeshCount; s++)
                {
                    string slot = mats[Mathf.Min(s, mats.Length - 1)].name;
                    if (!bySlot.TryGetValue(slot, out var list)) bySlot[slot] = list = new List<CombineInstance>();
                    list.Add(new CombineInstance { mesh = mf.sharedMesh, subMeshIndex = s, transform = place * mf.transform.localToWorldMatrix });
                }
            }
            var parts = new List<CombineInstance>();
            foreach (var list in bySlot.Values)
            {
                var part = new Mesh { indexFormat = IndexFormat.UInt32 };
                part.CombineMeshes(list.ToArray(), true, true);
                parts.Add(new CombineInstance { mesh = part });
            }
            var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            mesh.CombineMeshes(parts.ToArray(), false, false);
            foreach (var p in parts) if (Application.isPlaying) Object.Destroy(p.mesh); else Object.DestroyImmediate(p.mesh);
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            var slots = new string[bySlot.Count];
            bySlot.Keys.CopyTo(slots, 0);
            return (mesh, slots);
        }

        static Baked Load(string path)
        {
            if (models.TryGetValue(path, out var b)) return b;
            var prefab = Resources.Load<GameObject>("Models/" + path);
            if (!prefab) throw new System.IO.FileNotFoundException("Missing model " + path);

            b = new Baked();
            var all = new List<MeshFilter>(prefab.GetComponentsInChildren<MeshFilter>());
            (b.Whole, b.WholeSlots) = Combine(path, all, Vector3.zero);
            // The generator names separate pieces like "C3__Flat"; see Art/scripts/bays.py.
            var parts = new List<ModelPart>();
            var core = new List<MeshFilter>();
            foreach (var mf in all)
            {
                int cut = mf.name.IndexOf("__");
                if (cut < 1) continue;
                var part = new ModelPart { Name = mf.name.Substring(0, cut), Kind = mf.name[0], Pivot = FaceCamera.MultiplyPoint3x4(mf.transform.position) };
                (part.Mesh, part.Slots) = Combine(mf.name, new List<MeshFilter> { mf }, part.Pivot);
                parts.Add(part);
                if (!part.Loose) core.Add(mf);
            }
            b.Parts = parts.ToArray();
            if (core.Count > 0) (b.Core, b.CoreSlots) = Combine(path + " core", core, Vector3.zero);
            return models[path] = b;
        }

        public static BayModel Bay(string path, float width)
        {
            var key = (path, Mathf.RoundToInt(width * 100));
            if (bays.TryGetValue(key, out var bay)) return bay;
            var source = Load(path);
            float half = source.Whole.bounds.extents.x;
            return bays[key] = new BayModel
            {
                Path = path, Width = width, WholeSlots = source.WholeSlots, CoreSlots = source.CoreSlots,
                Whole = Widen(source.Whole, half, width / 2, 0, false)
            };
        }

        internal static Mesh Core(string path, float width)
        {
            var source = Load(path);
            return Widen(source.Core, source.Whole.bounds.extents.x, width / 2, 0, false);
        }

        static readonly List<Mesh> resized = new List<Mesh>();
        static readonly Dictionary<Mesh, Vector3[]> shapes = new Dictionary<Mesh, Vector3[]>();
        static readonly List<Vector3> scratch = new List<Vector3>();

        /// <summary>
        /// Frees every resized bay. There are hundreds of sizes across the modes, too many to keep on a machine left running.
        /// Call it only when no bays are left in the world.
        /// </summary>
        public static void ForgetBays()
        {
            foreach (var m in resized) if (m) Object.Destroy(m);
            resized.Clear();
            bays.Clear();
        }

        internal static ModelPart[] Resize(string path, float width, System.Predicate<ModelPart> which)
        {
            var source = Load(path);
            float half = source.Whole.bounds.extents.x;
            return System.Array.ConvertAll(System.Array.FindAll(source.Parts, which), p => new ModelPart
            {
                Name = p.Name, Kind = p.Kind, Slots = p.Slots,
                Pivot = new Vector3(Remap(p.Pivot.x, half, width / 2), p.Pivot.y, p.Pivot.z),
                Mesh = Widen(p.Mesh, half, width / 2, p.Pivot.x, p.Loose)
            });
        }

        static float Remap(float x, float half, float target)
        {
            float a = Mathf.Abs(x), inner = half - EndZone;
            return Mathf.Sign(x) * (a > inner ? a + target - half : a * (target - EndZone) / inner);
        }

        /// <param name="rigid">Loose things move with the bay but keep their shape; they only shrink if it does.</param>
        static Mesh Widen(Mesh source, float half, float target, float pivot, bool rigid)
        {
            if (Mathf.Abs(half - target) < 0.005f) return source;
            float squeeze = Mathf.Min(1, (target - EndZone) / (half - EndZone));
            if (rigid && squeeze > 0.999f) return source;
            var mesh = Object.Instantiate(source);
            resized.Add(mesh);
            // Reading vertices back makes a fresh copy each time, so keep one per model and reuse the output list.
            if (!shapes.TryGetValue(source, out var v)) shapes[source] = v = source.vertices;
            scratch.Clear();
            float moved = Remap(pivot, half, target);
            foreach (var p in v) scratch.Add(new Vector3(rigid ? p.x * squeeze : Remap(p.x + pivot, half, target) - moved, p.y, p.z));
            mesh.SetVertices(scratch);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>A buckled copy of a frame section: bowed along its length, as if it took a heavy side load.</summary>
        public static Mesh Bend(Mesh source, Vector3 direction, float amount)
        {
            var mesh = Object.Instantiate(source);
            var v = mesh.vertices;
            var b = source.bounds;
            int axis = b.size.x > b.size.y ? 0 : 1;
            float length = Mathf.Max(0.01f, b.size[axis]), kink = Random.Range(0.3f, 0.7f);
            if (axis == 0) direction = new Vector3(0, direction.x, direction.z);
            for (int i = 0; i < v.Length; i++)
            {
                float t = (v[i][axis] - b.min[axis]) / length;
                float bow = t < kink ? t / kink : (1 - t) / (1 - kink);
                v[i] += direction * (amount * bow * bow * (3 - 2 * bow));
            }
            mesh.vertices = v;
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
