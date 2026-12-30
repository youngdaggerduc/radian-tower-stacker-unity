using System.Collections.Generic;
using UnityEngine;

namespace Radian
{
    /// <summary>
    /// A scaffold bay in the world. Near the camera its lamps, banners and cables swing and its cargo rattles as the
    /// tower moves; further down it is drawn as one mesh. Purely visual.
    /// </summary>
    public sealed class BayRig : MonoBehaviour
    {
        sealed class Item
        {
            public ModelPart Part;
            public Transform T;
            public Vector3 Home;
            public float Length, Phase;
            public float Angle, Spin, Pitch, PitchSpin;   // hanging things, radians from straight down
            public float Lift, LiftSpeed, Yaw, Slide;      // cargo
        }

        const float Gravity = 20;   // a little stronger than life, so things look their weight at this scale

        public PieceSpec Spec { get; private set; }
        public float Width { get; private set; }
        public Color[] Palette { get; private set; }
        public MaterialSet Materials { get; private set; }
        public BayModel Model { get; private set; }
        public bool Detailed { get; private set; }

        readonly List<Item> items = new List<Item>();
        MeshFilter filter;
        MeshRenderer body;
        MaterialPropertyBlock block;
        SlackCable cable;
        Vector3 lastPosition, lastVelocity;
        bool moved, glowing;

        public static BayRig Create(PieceSpec spec, float scale, Color[] palette, Transform parent, MaterialSet materials)
        {
            float width = spec.Width * scale;
            var model = ModelLibrary.Bay("Bays/" + spec.Type, width);
            var go = ModelLibrary.Spawn(spec.Type.ToString(), parent, model.Whole, model.WholeSlots, materials, palette);
            var rig = go.AddComponent<BayRig>();
            rig.Spec = spec; rig.Width = width; rig.Palette = palette; rig.Materials = materials; rig.Model = model;
            rig.filter = go.GetComponent<MeshFilter>();
            rig.body = go.GetComponent<MeshRenderer>();
            return rig;
        }

        /// <summary>Moves the bay to another material group, as when the crane's load becomes part of the tower.</summary>
        public void Use(MaterialSet set)
        {
            Materials = set;
            body.sharedMaterials = ModelLibrary.Dress(Detailed ? Model.CoreSlots : Model.WholeSlots, set, Palette);
            foreach (var i in items) i.T.GetComponent<MeshRenderer>().sharedMaterials = ModelLibrary.Dress(i.Part.Slots, set, Palette);
        }

        /// <summary>Hangs snow and icicles along the front of the top deck.</summary>
        public void Ice()
        {
            if (iced) return;
            iced = true;
            int metres = Mathf.Max(1, Mathf.RoundToInt(Width));
            var one = ModelLibrary.Row("Levels/IceFringe", transform, Materials, metres, 1);
            one.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            one.transform.localPosition = new Vector3(0, Spec.Height, -1.07f);
            one.transform.localScale = new Vector3(Width / metres, 1.35f, 1.35f);
        }
        bool iced;

        public void SetDetailed(bool on)
        {
            if (on == Detailed) return;
            Detailed = on;
            filter.sharedMesh = on ? Model.Core : Model.Whole;
            body.sharedMaterials = ModelLibrary.Dress(on ? Model.CoreSlots : Model.WholeSlots, Materials, Palette);
            foreach (var i in items) Destroy(i.T.gameObject);
            items.Clear();
            if (cable && !on) { Destroy(cable.gameObject); cable = null; }
            moved = false;
            if (!on) return;
            foreach (var p in Model.Loose)
            {
                var t = ModelLibrary.Spawn(p.Name, transform, p.Mesh, p.Slots, Materials, Palette).transform;
                t.localPosition = p.Pivot;
                items.Add(new Item { Part = p, T = t, Home = p.Pivot, Length = Mathf.Max(0.25f, -p.Mesh.bounds.min.y * 0.7f), Phase = Random.value * 9 });
            }
        }

        /// <summary>Hangs a loose service cable from one end of the deck.</summary>
        public void AddCable(int side)
        {
            var go = new GameObject("Cable");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(side * (Width / 2 - Random.Range(0.45f, 0.9f)), Spec.Height - 0.2f, -1.2f);
            cable = go.AddComponent<SlackCable>();
            cable.Init(Random.Range(1.1f, 2.3f));
        }

        /// <summary>A jolt from a landing: cargo jumps, hanging things kick.</summary>
        public void Jolt(float strength)
        {
            foreach (var i in items)
            {
                if (i.Part.Kind == 'C')
                {
                    if (i.Lift <= 0.001f) i.LiftSpeed = strength * Random.Range(0.7f, 1.9f);
                    i.Yaw += Random.Range(-1f, 1f) * strength * 1.6f;
                }
                else { i.Spin += Random.Range(-1f, 1f) * strength * 1.8f; i.PitchSpin += Random.Range(-1f, 1f) * strength * 1.6f; }
            }
        }

        /// <summary>Lights the painted steel of this bay on top of whatever its group is doing; black turns it off.</summary>
        public void Glow(Color c)
        {
            bool on = c.maxColorComponent > 0.004f;
            if (!on && !glowing) return;
            glowing = on;
            var slots = Detailed ? Model.CoreSlots : Model.WholeSlots;
            if (on) { block ??= new MaterialPropertyBlock(); block.SetColor("_EmissionColor", c); }
            for (int k = 0; k < slots.Length; k++) if (MaterialSet.Glows(slots[k])) body.SetPropertyBlock(on ? block : null, k);
        }

        /// <param name="wind">Sideways wind, about -1 to 1.</param>
        public void Tick(float wind, float dt)
        {
            if (!Detailed || dt <= 0) return;
            // Things swing because of how the bay really moved since the last frame.
            var position = transform.position;
            var velocity = moved ? (position - lastPosition) / dt : Vector3.zero;
            float push = moved ? Mathf.Clamp((velocity.x - lastVelocity.x) / dt, -60, 60) : 0;
            lastPosition = position; lastVelocity = velocity; moved = true;
            float roll = Mathf.DeltaAngle(0, transform.eulerAngles.z), time = Time.time;
            float h = Mathf.Min(dt, 0.033f);

            foreach (var i in items)
            {
                if (i.Part.Kind == 'C')
                {
                    if (i.Lift > 0 || i.LiftSpeed > 0)
                    {
                        i.LiftSpeed -= Gravity * h;
                        i.Lift += i.LiftSpeed * h;
                        if (i.Lift <= 0) { i.Lift = 0; i.LiftSpeed = i.LiftSpeed < -0.5f ? -i.LiftSpeed * 0.35f : 0; }
                    }
                    // Friction holds it until the floor is steep, then it creeps downhill a little way.
                    float slope = Mathf.Abs(roll) > 3 ? -Mathf.Sign(roll) * Mathf.Min(0.10f, (Mathf.Abs(roll) - 3) * 0.02f) : 0;
                    i.Slide = Mathf.MoveTowards(i.Slide, slope, h * 0.12f);
                    i.Yaw = Mathf.Clamp(i.Yaw, -4, 4);
                    i.T.localPosition = i.Home + new Vector3(i.Slide, i.Lift, 0);
                    i.T.localRotation = Quaternion.Euler(0, i.Yaw, i.Lift * 28 * Mathf.Sin(i.Phase));
                    continue;
                }
                bool cloth = i.Part.Kind == 'S';
                float gust = wind * (cloth ? 1.4f : 0.5f) * (1 + 0.6f * Mathf.Sin(time * 3.1f + i.Phase) + 0.3f * Mathf.Sin(time * 7.3f + i.Phase * 2));
                float damping = cloth ? 2.4f : 0.9f, w2 = Gravity / i.Length;
                i.Spin += (-w2 * Mathf.Sin(i.Angle) - push / i.Length * 0.5f + gust * w2 * 0.35f - i.Spin * damping) * h;
                i.Angle = Mathf.Clamp(i.Angle + i.Spin * h, -0.9f, 0.9f);
                float flutter = cloth ? (0.03f + Mathf.Abs(wind) * 0.12f) * Mathf.Sin(time * (4 + Mathf.Abs(wind) * 6) + i.Phase) : 0;
                i.PitchSpin += (-w2 * (i.Pitch - flutter) - i.PitchSpin * damping) * h;
                i.Pitch = Mathf.Clamp(i.Pitch + i.PitchSpin * h, -0.35f, 0.35f);
                // Angle is measured from true vertical, so undo the bay's own roll.
                float limit = cloth ? 14 : 38;
                i.T.localRotation = Quaternion.Euler(i.Pitch * Mathf.Rad2Deg, 0, Mathf.Clamp(i.Angle * Mathf.Rad2Deg - roll, -limit, limit));
            }
            if (cable) cable.Tick(wind, h);
        }

        /// <summary>Takes the loose cargo out of the bay so it can fly on its own. Returns the objects, still in place.</summary>
        public List<(GameObject go, Bounds bounds)> ReleaseCargo(float chance)
        {
            var freed = new List<(GameObject, Bounds)>();
            for (int k = items.Count - 1; k >= 0; k--)
            {
                if (items[k].Part.Kind != 'C' || Random.value > chance) continue;
                freed.Add((items[k].T.gameObject, items[k].Part.Mesh.bounds));
                released.Add(items[k].Part.Name);
                items.RemoveAt(k);
            }
            return freed;
        }
        readonly HashSet<string> released = new HashSet<string>();
        public bool Released(string part) => released.Contains(part);
    }

    /// <summary>A hanging cable: a chain of points under gravity and wind, drawn as a lit line.</summary>
    public sealed class SlackCable : MonoBehaviour
    {
        const int Points = 8;
        readonly Vector3[] now = new Vector3[Points], before = new Vector3[Points];
        LineRenderer line;
        float spacing, phase;
        bool started;

        public void Init(float length)
        {
            spacing = length / (Points - 1);
            phase = Random.value * 9;
            line = gameObject.AddComponent<LineRenderer>();
            line.sharedMaterial = Resources.Load<Material>("Materials/Slots/Rubber");
            line.widthMultiplier = 0.05f;
            line.positionCount = Points;
            line.numCapVertices = 3;
            line.numCornerVertices = 2;
            line.generateLightingData = true;
            line.textureMode = LineTextureMode.Tile;
        }

        public void Tick(float wind, float dt)
        {
            var top = transform.position;
            // A new cable, or a tower that jumped a long way: start straight.
            if (!started || (top - now[0]).sqrMagnitude > 4) { started = true; for (int i = 0; i < Points; i++) now[i] = before[i] = top + Vector3.down * (spacing * i); }
            var force = new Vector3(wind * (9 + 5 * Mathf.Sin(Time.time * 4 + phase)), -20, Mathf.Sin(Time.time * 1.7f + phase) * 0.8f) * (dt * dt);
            for (int i = 1; i < Points; i++)
            {
                var v = (now[i] - before[i]) * 0.985f;
                before[i] = now[i];
                now[i] += Vector3.ClampMagnitude(v, 0.6f) + force;
            }
            for (int pass = 0; pass < 10; pass++)
            {
                now[0] = top;
                for (int i = 1; i < Points; i++)
                {
                    var d = now[i] - now[i - 1];
                    var fix = d * (1 - spacing / Mathf.Max(d.magnitude, 1e-4f));
                    if (i > 1) { now[i - 1] += fix * 0.5f; now[i] -= fix * 0.5f; } else now[i] -= fix;
                }
            }
            line.SetPositions(now);
        }
    }
}
