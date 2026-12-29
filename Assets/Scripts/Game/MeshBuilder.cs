using System.Collections.Generic;
using UnityEngine;

namespace Radian
{
    public enum Surface { Paint, Steel, Cloth }

    /// <summary>
    /// Builds small parts from primitives. UVs are one unit per metre, like the Blender models, so these parts wear
    /// the same physically based materials as everything else.
    /// </summary>
    public sealed class MeshBuilder
    {
        static readonly string[] Slots = { "White", "Steel", "Fabric" };
        static MaterialSet materials = new MaterialSet();
        readonly List<Vector3> verts = new List<Vector3>(), normals = new List<Vector3>();
        readonly List<Vector2> uvs = new List<Vector2>();
        readonly Dictionary<(Surface, Color32), List<int>> parts = new Dictionary<(Surface, Color32), List<int>>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => materials = new MaterialSet();

        List<int> Part(Surface s, Color c)
        {
            if (!parts.TryGetValue((s, c), out var t)) parts[(s, c)] = t = new List<int>();
            return t;
        }

        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, List<int> tris)
        {
            int i = verts.Count;
            var n = Vector3.Cross(b - a, c - a).normalized;
            float w = (d - a).magnitude, h = (b - a).magnitude;
            verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
            uvs.Add(Vector2.zero); uvs.Add(new Vector2(0, h)); uvs.Add(new Vector2(w, h)); uvs.Add(new Vector2(w, 0));
            for (int k = 0; k < 4; k++) normals.Add(n);
            tris.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
        }

        void Tri(Vector3 a, Vector3 b, Vector3 c, List<int> tris)
        {
            int i = verts.Count;
            var n = Vector3.Cross(b - a, c - a).normalized;
            verts.Add(a); verts.Add(b); verts.Add(c);
            uvs.Add(Vector2.zero); uvs.Add(new Vector2((b - a).magnitude, 0)); uvs.Add(new Vector2(0, (c - a).magnitude));
            for (int k = 0; k < 3; k++) normals.Add(n);
            tris.AddRange(new[] { i, i + 1, i + 2 });
        }

        public MeshBuilder Box(Vector3 center, Vector3 size, Color color, Surface s = Surface.Paint)
        {
            var t = Part(s, color);
            var h = size / 2;
            Vector3 P(float x, float y, float z) => center + new Vector3(x * h.x, y * h.y, z * h.z);
            Vector3 a = P(-1, -1, -1), b = P(-1, 1, -1), c = P(1, 1, -1), d = P(1, -1, -1);
            Vector3 e = P(-1, -1, 1), f = P(-1, 1, 1), g = P(1, 1, 1), i = P(1, -1, 1);
            Quad(a, b, c, d, t); Quad(i, g, f, e, t);
            Quad(e, f, b, a, t); Quad(d, c, g, i, t);
            Quad(b, f, g, c, t); Quad(e, a, d, i, t);
            return this;
        }

        /// <summary>Cylinder running from one point to another.</summary>
        public MeshBuilder Tube(Vector3 from, Vector3 to, float r, Color color, Surface s = Surface.Steel, int sides = 8)
        {
            var t = Part(s, color);
            float length = (to - from).magnitude;
            var axis = (to - from) / length;
            var u = Vector3.Cross(axis, Mathf.Abs(axis.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
            var v = Vector3.Cross(axis, u);
            for (int k = 0; k < sides; k++)
            {
                float a0 = Mathf.PI * 2 * k / sides, a1 = Mathf.PI * 2 * (k + 1) / sides;
                var d0 = u * Mathf.Cos(a0) + v * Mathf.Sin(a0);
                var d1 = u * Mathf.Cos(a1) + v * Mathf.Sin(a1);
                int i = verts.Count;
                verts.Add(from + d0 * r); verts.Add(to + d0 * r); verts.Add(to + d1 * r); verts.Add(from + d1 * r);
                normals.Add(d0); normals.Add(d0); normals.Add(d1); normals.Add(d1);
                uvs.Add(new Vector2(a0 * r, 0)); uvs.Add(new Vector2(a0 * r, length)); uvs.Add(new Vector2(a1 * r, length)); uvs.Add(new Vector2(a1 * r, 0));
                t.AddRange(new[] { i, i + 2, i + 1, i, i + 3, i + 2 });
                Tri(to, to + d0 * r, to + d1 * r, t);
                Tri(from, from + d1 * r, from + d0 * r, t);
            }
            return this;
        }

        /// <summary>Just the shape, one submesh per surface and colour. The caller owns it.</summary>
        public Mesh Mesh()
        {
            var mesh = new Mesh();
            mesh.SetVertices(verts); mesh.SetNormals(normals); mesh.SetUVs(0, uvs);
            mesh.subMeshCount = parts.Count;
            int k = 0;
            foreach (var t in parts.Values) mesh.SetTriangles(t, k++);
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        public GameObject Build(string name, Transform parent)
        {
            var mesh = Mesh();
            mesh.name = name;
            var used = new List<Material>();
            foreach (var kv in parts) used.Add(materials.Get(Slots[(int)kv.Key.Item1], kv.Key.Item2));
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = used.ToArray();
            go.AddComponent<OwnedMesh>().Mesh = mesh;
            return go;
        }
    }

    /// <summary>Frees a generated mesh with its object; Unity does not do that on its own.</summary>
    public sealed class OwnedMesh : MonoBehaviour
    {
        public Mesh Mesh;
        void OnDestroy() { if (Mesh) Destroy(Mesh); }
    }
}
