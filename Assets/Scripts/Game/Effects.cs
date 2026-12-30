using System;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Radian
{
    [Flags] public enum Stuff { Wood = 1, Brick = 2, Metal = 4, Paint = 8 }

    /// <summary>
    /// Everything that flies: lit dust and smoke, hot sparks that bounce off the decks, and solid chips of whatever
    /// was hit. Amounts scale with how hard the hit was.
    /// </summary>
    public sealed class Effects : MonoBehaviour
    {
        ParticleSystem sparks, smoke, wind, embers, drops, feathers, ice;
        readonly Dictionary<Stuff, ParticleSystem> chips = new Dictionary<Stuff, ParticleSystem>();
        readonly List<(SpriteRenderer sprite, float age, float size)> rings = new List<(SpriteRenderer, float, float)>();
        readonly List<Mesh> meshes = new List<Mesh>();

        static readonly Color WoodDust = new Color(0.62f, 0.50f, 0.37f), BrickDust = new Color(0.60f, 0.34f, 0.25f), GreyDust = new Color(0.52f, 0.51f, 0.50f);

        public void Init()
        {
            sparks = Billboards("Sparks", 1500, 1.7f, true);
            Hot(sparks, 7);
            Bounce(sparks, 0.45f, 0.3f);
            embers = Billboards("Embers", 600, -0.06f, false);
            Hot(embers, 5);
            Turbulence(embers, 1.6f, 0.5f);
            wind = Billboards("Wind", 400, 0, true);
            drops = Billboards("Drops", 1500, 1.5f, true);

            smoke = Billboards("Smoke", 1500, -0.015f, false);
            var r = smoke.GetComponent<ParticleSystemRenderer>();
            r.material = Brand.LoadMaterial("Smoke");
            r.sortMode = ParticleSystemSortMode.Distance;
            var sheet = smoke.textureSheetAnimation;
            sheet.enabled = true;
            sheet.numTilesX = sheet.numTilesY = 4;
            sheet.frameOverTime = new ParticleSystem.MinMaxCurve(0);
            sheet.startFrame = new ParticleSystem.MinMaxCurve(0, 0.999f);
            var grow = smoke.sizeOverLifetime;
            grow.size = new ParticleSystem.MinMaxCurve(1, new AnimationCurve(new Keyframe(0, 0.35f, 0, 3.2f), new Keyframe(0.35f, 0.85f), new Keyframe(1, 1.25f)));
            var fade = smoke.colorOverLifetime;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0) }, new[] { new GradientAlphaKey(0.4f, 0), new GradientAlphaKey(1, 0.08f), new GradientAlphaKey(0.7f, 0.4f), new GradientAlphaKey(0, 1) });
            fade.color = g;
            var drag = smoke.limitVelocityOverLifetime;
            drag.enabled = true;
            drag.drag = 2.6f; drag.multiplyDragByParticleSize = false; drag.multiplyDragByParticleVelocity = true;
            var spin = smoke.rotationOverLifetime;
            spin.enabled = true;
            spin.z = new ParticleSystem.MinMaxCurve(-0.6f, 0.6f);
            Turbulence(smoke, 0.5f, 0.35f);

            chips[Stuff.Wood] = Solid("Splinters", "Deck", new Vector3(0.30f, 0.035f, 0.05f));
            chips[Stuff.Brick] = Solid("Brick crumbs", "Brick", new Vector3(0.10f, 0.07f, 0.08f));
            chips[Stuff.Metal] = Solid("Bolts", "Steel", new Vector3(0.05f, 0.16f, 0.05f));
            ice = Solid("Ice chips", "Ice", new Vector3(0.12f, 0.07f, 0.09f));
            feathers = Solid("Feathers", "White", new Vector3(0.34f, 0.014f, 0.10f));
            var flutter = feathers.main;
            flutter.gravityModifier = 0.22f;
            var air = feathers.limitVelocityOverLifetime;
            air.enabled = true; air.drag = 2.4f; air.multiplyDragByParticleSize = false;
            Turbulence(feathers, 0.9f, 0.6f);
            chips[Stuff.Paint] = Solid("Paint chips", "White", new Vector3(0.13f, 0.012f, 0.09f));
        }

        // ---- Systems ----------------------------------------------------------------------------------

        ParticleSystem Base(string name, int max, float gravity)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = gravity;
            main.maxParticles = max;
            var emission = ps.emission;
            emission.enabled = false;
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            return ps;
        }

        ParticleSystem Billboards(string name, int max, float gravity, bool stretch)
        {
            var ps = Base(name, max, gravity);
            var size = ps.sizeOverLifetime;
            size.size = new ParticleSystem.MinMaxCurve(1, AnimationCurve.Linear(0, 1, 1, 0));
            var fade = ps.colorOverLifetime;
            fade.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0) }, new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(0, 1) });
            fade.color = g;
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.material = Brand.LoadMaterial("Particle");
            r.material.mainTexture = Brand.Glow.texture;
            if (stretch) { r.renderMode = ParticleSystemRenderMode.Stretch; r.velocityScale = 0.045f; r.lengthScale = 1.2f; }
            return ps;
        }

        /// <summary>White-hot, cooling through orange to dull red. Bright enough to bloom.</summary>
        static void Hot(ParticleSystem ps, float brightness)
        {
            ps.GetComponent<ParticleSystemRenderer>().material.SetColor("_Color", new Color(brightness, brightness, brightness, 1));
            var fade = ps.colorOverLifetime;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(new Color(1, 0.62f, 0.25f), 0.35f), new GradientColorKey(new Color(0.55f, 0.12f, 0.04f), 1) },
                new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(1, 0.6f), new GradientAlphaKey(0, 1) });
            fade.color = g;
        }

        static void Bounce(ParticleSystem ps, float bounce, float lifetimeLoss)
        {
            var c = ps.collision;
            c.enabled = true;
            c.type = ParticleSystemCollisionType.World;
            c.quality = ParticleSystemCollisionQuality.High;
            c.bounce = new ParticleSystem.MinMaxCurve(bounce * 0.6f, bounce);
            c.dampen = 0.25f;
            c.lifetimeLoss = lifetimeLoss;
            c.radiusScale = 0.3f;
            c.maxCollisionShapes = 32;
        }

        static void Turbulence(ParticleSystem ps, float strength, float frequency)
        {
            var n = ps.noise;
            n.enabled = true;
            n.strength = strength;
            n.frequency = frequency;
            n.scrollSpeed = 0.4f;
            n.quality = ParticleSystemNoiseQuality.Medium;
        }

        /// <summary>Real little objects in the game's own materials, so they catch light and cast shadows.</summary>
        ParticleSystem Solid(string name, string slot, Vector3 size)
        {
            var ps = Base(name, 260, 1.6f);
            var main = ps.main;
            main.startRotation3D = true;
            var shrink = ps.sizeOverLifetime;
            shrink.size = new ParticleSystem.MinMaxCurve(1, new AnimationCurve(new Keyframe(0, 1), new Keyframe(0.8f, 1), new Keyframe(1, 0)));
            var spin = ps.rotationOverLifetime;
            spin.enabled = true;
            spin.separateAxes = true;
            spin.x = spin.y = spin.z = new ParticleSystem.MinMaxCurve(-9, 9);
            Bounce(ps, 0.35f, 0.1f);
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Mesh;
            r.alignment = ParticleSystemRenderSpace.World;
            var shape = new MeshBuilder().Box(Vector3.zero, size, Color.white).Mesh();
            meshes.Add(shape);
            r.mesh = shape;
            r.sharedMaterial = Resources.Load<Material>("Materials/Slots/" + slot);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            return ps;
        }

        /// <summary>Frost thrown up by a load skidding over an icy deck.</summary>
        public void Skid(Vector3 at, float width, int way)
        {
            for (int i = 0; i < 16; i++)
            {
                var from = at + new Vector3(Random.Range(-0.5f, 0.5f) * width, 0.05f, Random.Range(-1.6f, -0.9f));
                ice.Emit(new ParticleSystem.EmitParams
                {
                    position = from, velocity = new Vector3(way * Random.Range(1.5f, 6f), Random.Range(0.6f, 3f), Random.Range(-1.5f, 0.2f)),
                    startSize = Random.Range(0.5f, 1.4f), startLifetime = Random.Range(0.6f, 1.3f),
                    rotation3D = new Vector3(Random.Range(0, 360f), Random.Range(0, 360f), Random.Range(0, 360f))
                }, 1);
                if (i % 2 == 0) Puff(from, new Vector3(way * Random.Range(1f, 4f), Random.Range(0.2f, 1f), -0.5f), new Color(0.86f, 0.93f, 1), 0.6f, Random.Range(0.8f, 1.7f), Random.Range(0.5f, 1f));
            }
        }

        /// <summary>What is left in the air where a bird has just been.</summary>
        public void Feathers(Vector3 at, int way)
        {
            for (int i = 0; i < 22; i++)
                feathers.Emit(new ParticleSystem.EmitParams
                {
                    position = at + Random.insideUnitSphere * 0.3f + Vector3.back * 0.6f, velocity = new Vector3(way * Random.Range(0.5f, 5f), Random.Range(-0.5f, 4f), Random.Range(-2.5f, 0.3f)),
                    startSize = Random.Range(0.6f, 1.4f), startLifetime = Random.Range(1.4f, 3f),
                    rotation3D = new Vector3(Random.Range(0, 360f), Random.Range(0, 360f), Random.Range(0, 360f))
                }, 1);
            Puff(at + Vector3.back * 0.8f, new Vector3(way, 0.6f, -0.4f), Color.white, 0.5f, 1.3f, 0.5f);
        }

        void OnDestroy() { foreach (var m in meshes) Destroy(m); }

        // ---- Emitters ---------------------------------------------------------------------------------

        void Puff(Vector3 at, Vector3 velocity, Color color, float alpha, float size, float life) => smoke.Emit(new ParticleSystem.EmitParams
        {
            position = at, velocity = velocity, startColor = color.Alpha(alpha), startSize = size, startLifetime = life, rotation = Random.Range(0, 360f)
        }, 1);

        public void Chips(Vector3 at, Vector3 push, Stuff stuff, int count, float speed)
        {
            foreach (var kv in chips)
            {
                if ((stuff & kv.Key) == 0) continue;
                for (int i = 0; i < count; i++)
                    kv.Value.Emit(new ParticleSystem.EmitParams
                    {
                        position = at + new Vector3(Random.Range(-0.3f, 0.3f), Random.Range(0, 0.2f), Random.Range(-0.5f, 0.1f)),
                        velocity = push + new Vector3(Random.Range(-1f, 1f), Random.Range(0.3f, 1.3f), Random.Range(-1f, 0.1f)) * speed,
                        startSize = Random.Range(0.5f, 1.35f), startLifetime = Random.Range(1.1f, 2.2f),
                        rotation3D = new Vector3(Random.Range(0, 360f), Random.Range(0, 360f), Random.Range(0, 360f))
                    }, 1);
            }
        }

        public void Sparks(Vector3 at, int count, float speed, params Color[] colors)
        {
            for (int i = 0; i < count; i++)
            {
                var d = Random.onUnitSphere;
                d.y = Mathf.Abs(d.y) * 0.9f;
                d.z = -Mathf.Abs(d.z);
                sparks.Emit(new ParticleSystem.EmitParams
                {
                    position = at + new Vector3(Random.Range(-0.3f, 0.3f), 0.05f, -1.1f),
                    velocity = d * speed * Random.Range(0.3f, 1.2f),
                    startSize = Random.Range(0.05f, 0.13f),
                    startLifetime = Random.Range(0.35f, 1.2f),
                    startColor = colors.Length > 0 ? colors[Random.Range(0, colors.Length)] : new Color(1, 0.86f, 0.6f)
                }, 1);
            }
        }

        /// <summary>
        /// One thing landing on another. Air squeezed out of the joint drives the dust sideways, and each material
        /// throws its own debris.
        /// </summary>
        /// <param name="power">About 0.4 for a light bay, 1 for a heavy one, more for a crash.</param>
        public void Impact(Vector3 at, float width, float power, Stuff stuff)
        {
            var dust = (stuff & Stuff.Brick) != 0 ? Color.Lerp(BrickDust, WoodDust, 0.4f) : (stuff & Stuff.Wood) != 0 ? WoodDust : GreyDust;
            int n = Mathf.RoundToInt(8 + power * 14);
            for (int i = 0; i < n; i++)
            {
                float x = Random.Range(-1f, 1f), edge = Mathf.Sign(x) * Mathf.Pow(Mathf.Abs(x), 0.5f);
                Puff(at + new Vector3(edge * width / 2, Random.Range(-0.05f, 0.15f), Random.Range(-2.2f, -0.9f)),
                    new Vector3(edge * Random.Range(2f, 7f) * power, Random.Range(0.2f, 1.4f) * power, Random.Range(-2.5f, 0.3f)),
                    Color.Lerp(dust, GreyDust, Random.value * 0.4f), Random.Range(0.4f, 0.75f) * Mathf.Min(1, power + 0.3f), Random.Range(0.9f, 2.1f) * (0.7f + power * 0.5f), Random.Range(0.6f, 1.5f));
            }
            foreach (int side in new[] { -1, 1 })
            {
                var corner = at + new Vector3(side * width / 2, 0, -0.9f);
                var push = new Vector3(side * 2.2f * power, 0, 0);
                // Every deck is timber on steel, so there is always a little of both.
                Chips(corner, push, stuff | Stuff.Wood, Mathf.RoundToInt(1 + power * 3), 2.2f + power * 1.8f);
                Sparks(corner + Vector3.forward, Mathf.RoundToInt(((stuff & Stuff.Metal) != 0 ? 12 : 4) * power), 5 + power * 4);
            }
        }

        /// <summary>A bolt shears out of a coupler.</summary>
        public void PopBolt(Vector3 at)
        {
            Chips(at, Vector3.up * 1.5f, Stuff.Metal, 1, 4);
            Sparks(at + Vector3.forward * 0.8f, 14, 6);
        }

        /// <summary>Grit shaken out from between two decks.</summary>
        public void Trickle(Vector3 at)
        {
            for (int i = 0; i < 7; i++) Puff(at + new Vector3(Random.Range(-0.7f, 0.7f), 0, -1.6f), new Vector3(0, -2.2f, 0), WoodDust, 0.45f, Random.Range(0.4f, 0.9f), Random.Range(0.6f, 1.1f));
        }

        /// <summary>Glowing motes that drift up, for a run of perfect drops.</summary>
        public void Embers(Vector3 at, float width, int count)
        {
            for (int i = 0; i < count; i++)
                embers.Emit(new ParticleSystem.EmitParams
                {
                    position = at + new Vector3(Random.Range(-0.5f, 0.5f) * width, Random.Range(-1f, 0.5f), Random.Range(-1.6f, 1f)),
                    velocity = new Vector3(Random.Range(-1f, 1f), Random.Range(1f, 4f), Random.Range(-0.6f, 0.4f)),
                    startSize = Random.Range(0.05f, 0.14f), startLifetime = Random.Range(0.9f, 2.4f), startColor = new Color(1, 0.8f, 0.4f)
                }, 1);
        }

        /// <summary>A rain drop breaking on a surface.</summary>
        public void Splash(Vector3 at, Color light)
        {
            for (int i = 0; i < 2; i++)
                drops.Emit(new ParticleSystem.EmitParams
                {
                    position = at, velocity = new Vector3(Random.Range(-1.1f, 1.1f), Random.Range(1f, 2.4f), Random.Range(-0.8f, 0.4f)),
                    startSize = Random.Range(0.025f, 0.05f), startLifetime = Random.Range(0.12f, 0.26f), startColor = light.Alpha(0.6f)
                }, 1);
        }

        public void WindStreak(float y, int dir)
        {
            wind.Emit(new ParticleSystem.EmitParams
            {
                position = new Vector3(-dir * 26, y + Random.Range(-10f, 8f), Random.Range(-3f, 5f)),
                velocity = new Vector3(dir * Random.Range(30f, 48f), Random.Range(-1f, 1f), 0),
                startSize = Random.Range(0.04f, 0.10f), startLifetime = 1.4f, startColor = new Color(0.75f, 0.88f, 1f, 0.4f)
            }, 1);
            if (Random.value < 0.35f)
                Puff(new Vector3(-dir * 24, y + Random.Range(-10f, 6f), Random.Range(1f, 6f)), new Vector3(dir * Random.Range(26f, 40f), 0, 0), GreyDust, 0.16f, Random.Range(2.5f, 5f), 1.6f);
        }

        public void Ring(Vector3 at, Color color, float size)
        {
            var s = new GameObject("Shockwave").AddComponent<SpriteRenderer>();
            s.transform.SetParent(transform, false);
            s.transform.position = at + Vector3.back * 1.6f;
            s.transform.localScale = Vector3.zero;
            s.sprite = Brand.Ring;
            s.color = color;
            rings.Add((s, 0, size));
        }

        public void Tick(float dt)
        {
            for (int i = rings.Count - 1; i >= 0; i--)
            {
                var (s, age, size) = rings[i];
                age += dt * 2.2f;
                if (age >= 1) { Destroy(s.gameObject); rings.RemoveAt(i); continue; }
                float e = 1 - (1 - age) * (1 - age);
                s.transform.localScale = Vector3.one * size * e;
                s.color = s.color.Alpha((1 - age) * 0.7f);
                rings[i] = (s, age, size);
            }
        }

        public void Clear()
        {
            foreach (var ps in GetComponentsInChildren<ParticleSystem>()) ps.Clear();
            foreach (var r in rings) Destroy(r.sprite.gameObject);
            rings.Clear();
        }
    }
}
