using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Radian.Tests
{
    /// <summary>The Blender models must match the sizes the rules use, or landings will look wrong.</summary>
    public class ModelTests
    {
        GameObject go;

        [TearDown]
        public void Cleanup() { if (go) Object.DestroyImmediate(go); }

        [Test]
        public void Bay_fills_exactly_the_space_the_rules_expect([Values] PieceType type)
        {
            var spec = GameRules.Piece(type);
            var b = ModelLibrary.BoundsOf("Bays/" + type);
            Assert.AreEqual(spec.Width, b.size.x, 0.02f, "width");
            Assert.AreEqual(spec.Height, b.max.y, 0.02f, "height");
            Assert.AreEqual(0, b.min.y, 0.02f, "feet on the ground");
            Assert.AreEqual(0, b.center.x, 0.02f, "centred");
        }

        [Test]
        public void Widened_bay_reaches_the_new_width([Values(0.72f, 1.15f, 1.5f)] float scale)
        {
            var set = new MaterialSet();
            go = ModelLibrary.Create("Bays/Flat", null, set, Brand.PiecePalettes[0], GameRules.Piece(PieceType.Flat).Width * scale);
            Assert.AreEqual(GameRules.Piece(PieceType.Flat).Width * scale, go.GetComponent<MeshFilter>().sharedMesh.bounds.size.x, 0.02f);
        }

        [Test]
        public void Bay_comes_apart_into_all_of_itself([Values] PieceType type)
        {
            var bay = ModelLibrary.Bay("Bays/" + type, GameRules.Piece(type).Width);
            long Triangles(Mesh m) { long n = 0; for (int i = 0; i < m.subMeshCount; i++) n += m.GetIndexCount(i); return n / 3; }
            Assert.AreEqual(Triangles(bay.Whole), Triangles(bay.Core) + bay.Loose.Sum(p => Triangles(p.Mesh)), "core plus loose parts");
            Assert.AreEqual(Triangles(bay.Whole), bay.Sections.Sum(p => Triangles(p.Mesh)), "sections");
            var all = new Bounds();
            foreach (var p in bay.Sections) { var b = p.Mesh.bounds; b.center += p.Pivot; all.Encapsulate(b); }
            Assert.AreEqual(bay.Whole.bounds.size.x, all.size.x, 0.02f, "parts are in place");
            Assert.AreEqual(bay.Whole.bounds.max.y, all.max.y, 0.02f);
        }

        [Test]
        public void A_landing_settles_before_the_next_piece_arrives([Values(0.5f, 1f, 1.6f)] float weight, [Values(0f, 0.3f, 0.6f)] float overhang)
        {
            var s = new Settle(-3 + overhang * 6, 3, overhang, 1, weight);
            float time = 0, highest = 0, steepest = 0;
            while (!s.Resting && time < 3)
            {
                s.Tick(1 / 60f);
                time += 1 / 60f;
                var (offset, roll) = s.Pose();
                highest = Mathf.Max(highest, offset.y); steepest = Mathf.Max(steepest, Mathf.Abs(roll));
                Assert.GreaterOrEqual(offset.y, -0.4f, "sinks into the tower");
            }
            Debug.Log($"RADIAN settle weight {weight} overhang {overhang}: {time:0.00}s high {highest:0.00}m roll {steepest:0.0}");
            Assert.Less(time, 0.6f, "takes too long");
            Assert.Less(highest, 0.6f, "bounces too high");
            Assert.Less(steepest, 5, "rocks too far");
        }

        // The camera looks along +Z, so a front face must have the lowest Z.
        [TestCase("Bays/Sign", "DarkMetal", 2f, 0.9f)]
        [TestCase("Site/SiteSign", "DarkMetal", 6f, 1.6f)]
        public void Fronts_face_the_camera(string model, string slot, float height, float halfHeight)
        {
            go = ModelLibrary.Create(model, null, new MaterialSet());
            var mesh = go.GetComponent<MeshFilter>().sharedMesh;
            int sub = go.GetComponent<MeshRenderer>().sharedMaterials.ToList().FindIndex(m => m.name == slot);
            Assert.GreaterOrEqual(sub, 0, "slot missing");
            var v = mesh.vertices; var n = mesh.normals;
            // The blank panel is by far the largest flat face in this slot: find it by triangle area.
            var t = mesh.GetTriangles(sub);
            float best = 0; Vector3 normal = default, centre = default;
            for (int i = 0; i < t.Length; i += 3)
            {
                var c = (v[t[i]] + v[t[i + 1]] + v[t[i + 2]]) / 3;
                float area = Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]).magnitude;
                if (area > best && Mathf.Abs(c.y - height) < halfHeight) { best = area; normal = n[t[i]]; centre = c; }
            }
            Debug.Log($"RADIAN panel {model}: centre {centre} normal {normal}");
            Assert.Less(centre.z, 0, "panel should be on the camera side");
        }

        [Test]
        public void Music_layers_loop_without_a_click([Values] MusicScore.Layer layer)
        {
            var d = MusicScore.Render(layer);
            Assert.AreEqual(MusicScore.Length * 2, d.Length);
            float peak = 0, step = 0;
            for (int i = 0; i < d.Length; i++) { Assert.IsFalse(float.IsNaN(d[i])); peak = Mathf.Max(peak, Mathf.Abs(d[i])); if (i > 1) step = Mathf.Max(step, Mathf.Abs(d[i] - d[i - 2])); }
            Assert.That(peak, Is.InRange(0.5f, 1f));
            Assert.LessOrEqual(Mathf.Abs(d[0] - d[d.Length - 2]), step, "jump where the loop joins");
        }

        [Test]
        public void Replay_puts_things_back_and_shows_what_was_broken()
        {
            go = new GameObject("a", typeof(MeshRenderer));
            var part = new GameObject("b", typeof(MeshRenderer));
            part.transform.SetParent(go.transform.parent);
            try
            {
                var r = new Replay();
                r.Record();
                r.Add(go, true);
                for (int i = 1; i <= 10; i++)
                {
                    if (i == 6) { r.Retire(go); r.Add(part); }   // a breaks up into b halfway
                    (i < 6 ? go : part).transform.position = Vector3.right * i;
                    r.Capture(0.1f);
                }
                Assert.IsFalse(go.GetComponent<Renderer>().enabled);
                r.Play(0);
                r.Seek(0.35f, (a, b, c) => { });
                Assert.IsTrue(go.GetComponent<Renderer>().enabled);
                Assert.IsFalse(part.GetComponent<Renderer>().enabled);
                Assert.AreEqual(3.5f, go.transform.position.x, 0.01f);
                Assert.AreEqual(3, r.Focus(0.3f).x, 1.01f, "follows the bay");
                Assert.AreEqual(5, r.Focus(0.9f).x, 0.01f, "stays where it broke");
                r.Stop();
                Assert.IsFalse(go.GetComponent<Renderer>().enabled);
                Assert.IsTrue(part.GetComponent<Renderer>().enabled);
                Assert.AreEqual(10, part.transform.position.x, 0.01f);
                Assert.AreEqual(SimulationMode.FixedUpdate, Physics.simulationMode);
            }
            finally { Object.DestroyImmediate(part); }
        }
    }
}
