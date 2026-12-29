using System;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Radian
{
    /// <summary>
    /// Turns the top of the tower into jointed rigid bodies. The joints hold until the load is too much, then the
    /// tower snaps into sections. A bay that is hit hard comes apart: its frame buckles into four bent pieces, its
    /// centrepiece drops out and its cargo spills.
    /// </summary>
    public sealed class CollapseDirector : MonoBehaviour
    {
        const int MaxDebris = 140, MaxBroken = 14, PerFrame = 1;
        /// <summary>Loose things ignore each other, which keeps the physics cheap, but hit whole bays and the ground.</summary>
        public const int LooseLayer = 8;
        public static readonly string[] DebrisModels = { "Props/Debris_Tube", "Props/Debris_Tube", "Props/Debris_Plank", "Props/Debris_Clamp", "Props/Debris_Brace" };

        readonly List<Rigidbody> bays = new List<Rigidbody>();
        readonly List<GameObject> loose = new List<GameObject>();
        readonly Queue<GameObject> debris = new Queue<GameObject>();
        readonly Queue<RubblePiece> breaking = new Queue<RubblePiece>();
        MaterialSet materials;
        int broken;
        /// <summary>Position, strength (0-1) and materials of each heavy impact, for dust, sound and camera shake.</summary>
        public Action<Vector3, float, Stuff> Impact;

        public void Init(MaterialSet set)
        {
            materials = set;
            Physics.IgnoreLayerCollision(LooseLayer, LooseLayer, true);
        }

        public void Clear()
        {
            foreach (var b in bays) if (b) Destroy(b.gameObject);
            foreach (var l in loose) if (l) Destroy(l);
            foreach (var d in debris) if (d) Destroy(d);
            bays.Clear(); loose.Clear(); debris.Clear(); breaking.Clear();
            broken = 0;
        }

        /// <summary>Average height of the bays that are still falling, for the camera to follow.</summary>
        public float FocusY(float fallback)
        {
            float sum = 0; int n = 0;
            foreach (var b in bays) if (b) { sum += b.worldCenterOfMass.y; n++; }
            return n == 0 ? fallback : sum / n;
        }

        Rigidbody AddBay(BayRig bay)
        {
            float width = bay.Width, height = bay.Spec.Height;
            foreach (var c in bay.GetComponents<Collider>()) Destroy(c);
            var box = bay.gameObject.AddComponent<BoxCollider>();
            box.center = new Vector3(0, height / 2, 0);
            box.size = new Vector3(width * 0.97f, height * 0.985f, 2.05f);
            var rb = Body(bay.gameObject, 60 * bay.Spec.Weight * width / bay.Spec.Width);
            bays.Add(rb);
            var r = bay.gameObject.AddComponent<RubblePiece>();
            r.Director = this; r.Bay = bay; r.Body = rb;
            return rb;
        }

        static Rigidbody Body(GameObject go, float mass)
        {
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = mass;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.angularDamping = 0.15f;
            rb.maxAngularVelocity = 8;
            return rb;
        }

        /// <param name="tower">Bays from lowest to highest.</param>
        public void Collapse(List<BayRig> tower, int side)
        {
            Rigidbody below = null;
            for (int i = 0; i < tower.Count; i++)
            {
                float k = (i + 1f) / tower.Count;
                var rb = AddBay(tower[i]);
                rb.linearVelocity = new Vector3(side * (0.6f + k * k * 8f), 0, Random.Range(-0.5f, 0.2f));
                rb.angularVelocity = new Vector3(Random.Range(-0.1f, 0.1f), Random.Range(-0.25f, 0.25f), -side * k * 0.7f);
                if (below)
                {
                    var joint = rb.gameObject.AddComponent<FixedJoint>();
                    joint.connectedBody = below;
                    // Uneven strength makes it snap in different places every time.
                    joint.breakForce = Random.Range(4500f, 26000f);
                    joint.breakTorque = Random.Range(6000f, 30000f);
                }
                below = rb;
                // As the floors tip, whatever was only standing on them slides out.
                foreach (var (go, bounds) in tower[i].ReleaseCargo(0.65f))
                    Free(go, bounds, 4, rb.linearVelocity * Random.Range(0.9f, 1.5f) + new Vector3(side * Random.Range(0f, 2.5f), Random.Range(0f, 1.5f), Random.Range(-3f, -1f)), 2.5f);
            }
        }

        void Free(GameObject go, Bounds bounds, float mass, Vector3 velocity, float spin)
        {
            go.transform.SetParent(transform, true);
            go.layer = LooseLayer;
            var box = go.AddComponent<BoxCollider>();
            box.center = bounds.center;
            box.size = Vector3.Max(bounds.size * 0.9f, Vector3.one * 0.08f);
            var rb = Body(go, mass);
            rb.linearVelocity = velocity;
            rb.angularVelocity = Random.insideUnitSphere * spin;
            loose.Add(go);
        }

        public void Tumble(BayRig bay, int side)
        {
            var rb = AddBay(bay);
            rb.linearVelocity = new Vector3(side * 5, -7, -0.5f);
            rb.angularVelocity = new Vector3(0.4f, Random.Range(-0.6f, 0.6f), -side * 1.6f);
        }

        // Taking a bay apart builds several meshes, so spread it out: one per frame.
        void Update()
        {
            for (int i = 0; i < PerFrame && breaking.Count > 0; i++) { var r = breaking.Dequeue(); if (r) Break(r); }
        }

        void Break(RubblePiece r)
        {
            var bay = r.Bay;
            var from = bay.transform;
            foreach (var part in bay.Model.Sections)
            {
                if (bay.Released(part.Name)) continue;
                var mesh = part.Mesh;
                bool frame = part.Kind == 'F';
                if (frame) mesh = ModelLibrary.Bend(mesh, new Vector3(Random.Range(-1f, 1f), 0, Random.Range(-1f, 1f)).normalized, Random.Range(0.18f, 0.55f));
                var go = ModelLibrary.Spawn(part.Name, transform, mesh, part.Slots, bay.Materials, bay.Palette);
                if (frame) go.AddComponent<OwnedMesh>().Mesh = mesh;
                go.transform.SetPositionAndRotation(from.TransformPoint(part.Pivot), from.rotation);
                if (part.Kind == 'U' && bay.Spec.Type == PieceType.Sign) PieceFactory.SignText(go.transform, bay.Width, part.Pivot);
                var middle = go.transform.TransformPoint(mesh.bounds.center);
                var outward = (middle - r.Body.worldCenterOfMass).normalized;
                Free(go, mesh.bounds, frame ? 12 : part.Kind == 'U' ? 30 : 4,
                    r.Body.GetPointVelocity(middle) + outward * Random.Range(0.8f, 3f) + Random.insideUnitSphere, frame ? 2.2f : 1.6f);
            }
            var at = r.Body.worldCenterOfMass;
            Impact?.Invoke(at, 0.8f, PieceFactory.StuffOf(bay.Spec.Type));
            Shed(at, 5, r.Body.linearVelocity * 0.6f, bay.Width / 3);
            bays.Remove(r.Body);
            Destroy(bay.gameObject);
        }

        /// <summary>Throws loose parts from a point.</summary>
        public void Shed(Vector3 at, int count, Vector3 push, float spread)
        {
            for (int i = 0; i < count; i++)
            {
                var go = ModelLibrary.Create(DebrisModels[Random.Range(0, DebrisModels.Length)], transform, materials, Brand.PiecePalettes[Random.Range(0, 3)]);
                go.layer = LooseLayer;
                go.transform.position = at + new Vector3(Random.Range(-spread, spread), Random.Range(-0.4f, 0.8f), Random.Range(-1.6f, -0.9f));
                go.transform.rotation = Random.rotation;
                var rb = go.AddComponent<Rigidbody>();
                rb.mass = 2;
                rb.linearVelocity = push + Random.insideUnitSphere * 5 + Vector3.up * Random.Range(1f, 5f) + Vector3.back * 2;
                rb.angularVelocity = Random.insideUnitSphere * 14;
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                debris.Enqueue(go);
                if (debris.Count > MaxDebris) Destroy(debris.Dequeue());
            }
        }

        internal void OnImpact(RubblePiece piece, Vector3 at, float strength, Vector3 velocity)
        {
            Impact?.Invoke(at, strength, PieceFactory.StuffOf(piece.Bay.Spec.Type));
            Shed(at, 1 + Mathf.RoundToInt(strength * 4), velocity * 0.4f, 1.2f);
            if (strength > 0.22f && !piece.Doomed && broken < MaxBroken) { piece.Doomed = true; broken++; breaking.Enqueue(piece); }
        }
    }

    /// <summary>Reports hard hits and joint breaks on one falling bay, at a limited rate.</summary>
    public sealed class RubblePiece : MonoBehaviour
    {
        internal CollapseDirector Director;
        internal BayRig Bay;
        internal Rigidbody Body;
        internal bool Doomed;
        float quietUntil;
        int hits;

        void OnCollisionEnter(Collision c)
        {
            float speed = c.relativeVelocity.magnitude;
            if (speed < 5 || Time.time < quietUntil || hits >= 4) return;
            quietUntil = Time.time + 0.25f;
            hits++;
            Director.OnImpact(this, c.GetContact(0).point, Mathf.Clamp01((speed - 5) / 25), c.relativeVelocity);
        }

        void OnJointBreak(float force) => Director.OnImpact(this, transform.position, 0.45f, Vector3.zero);
    }
}
