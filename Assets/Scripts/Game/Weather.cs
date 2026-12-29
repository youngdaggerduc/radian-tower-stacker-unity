using System.Collections.Generic;
using UnityEngine;

namespace Radian
{
    public enum Sky { Clear, Mist, Drizzle, Rain, Storm, Snow }

    /// <summary>
    /// Weather that changes as the tower climbs. Every run draws its own fronts: mostly calm or damp in the yard,
    /// rain and thunder in the middle, snow and clear stars at the top. It never changes the rules; the gusts you see
    /// are the ones the rules already blow.
    /// </summary>
    public sealed class Weather : MonoBehaviour
    {
        /// <summary>Holds one kind of weather; used by the automated check.</summary>
        public static Sky? Force;

        public Sky Current { get; private set; }
        /// <summary>Smoothed amounts, 0 to 1.</summary>
        public float Rain { get; private set; }
        public float Snow { get; private set; }
        public float Overcast { get; private set; }
        public float Haze { get; private set; }
        /// <summary>Brightness of a lightning flash right now, and where it is.</summary>
        public float Flash { get; private set; }
        public Vector3 FlashDirection { get; private set; } = Vector3.forward;
        /// <summary>Raised when lightning strikes, with how long the thunder takes to arrive.</summary>
        public System.Action<float> Struck;

        ParticleSystem rain, snow;
        Effects fx;
        Light flashLight;
        LineRenderer[] bolts;
        int nextFront;
        float rainDebt, snowDebt, splashDebt, strikeIn = 4, flashAge = 9, flashPower;

        public void Init(Effects effects)
        {
            fx = effects;
            rain = Falling("Rain", 4500, true);
            snow = Falling("Snow", 4000, false);
            flashLight = new GameObject("Lightning light").AddComponent<Light>();
            flashLight.transform.SetParent(transform, false);
            flashLight.type = LightType.Directional;
            flashLight.color = new Color(0.75f, 0.84f, 1f);
            flashLight.enabled = false;
            bolts = new LineRenderer[4];
            for (int i = 0; i < bolts.Length; i++)
            {
                var l = bolts[i] = new GameObject("Bolt").AddComponent<LineRenderer>();
                l.transform.SetParent(transform, false);
                l.material = Brand.LoadMaterial("Particle");
                l.numCornerVertices = 2;
                l.widthCurve = AnimationCurve.Linear(0, 1, 1, 0.25f);
                l.enabled = false;
            }
        }

        ParticleSystem Falling(string name, int max, bool streaks)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = max;
            var emission = ps.emission;
            emission.enabled = false;
            // They start anywhere in view, not just above it, so there is never a gap when the camera drops fast.
            var fade = ps.colorOverLifetime;
            fade.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0) }, new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.15f), new GradientAlphaKey(1, 0.85f), new GradientAlphaKey(0, 1) });
            fade.color = g;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.material = Brand.LoadMaterial("Particle");
            r.material.mainTexture = Brand.Glow.texture;
            // Anti-aliasing blends each frame with the last few, which would average fast streaks away; make up for it.
            if (streaks) { r.material.SetColor("_Color", new Color(3, 3, 3, 1)); r.renderMode = ParticleSystemRenderMode.Stretch; r.velocityScale = 0.036f; r.lengthScale = 1; }
            else
            {
                var n = ps.noise;
                n.enabled = true;
                n.strength = 1.3f; n.frequency = 0.25f; n.scrollSpeed = 0.3f;
            }
            return ps;
        }

        // ---- Choosing ---------------------------------------------------------------------------------

        public void Begin()
        {
            Current = Draw(0);
            nextFront = Random.Range(6, 11);
            rain.Clear(); snow.Clear();
            (Rain, Snow, Overcast, Haze) = Target(Current);
        }

        /// <summary>Weather for a height in metres, never the same twice running.</summary>
        Sky Draw(float height)
        {
            // Clear, Mist, Drizzle, Rain, Storm, Snow
            int[] odds = height < 30 ? new[] { 45, 15, 25, 15, 0, 0 } : height < 100 ? new[] { 20, 12, 13, 30, 25, 0 }
                : height < 170 ? new[] { 22, 8, 0, 15, 35, 20 } : new[] { 50, 0, 0, 0, 5, 45 };
            if (nextFront > 0) odds[(int)Current] = 0;
            int total = 0;
            foreach (int o in odds) total += o;
            int pick = Random.Range(0, total);
            for (int i = 0; i < odds.Length; i++) if ((pick -= odds[i]) < 0) return (Sky)i;
            return Sky.Clear;
        }

        static (float rain, float snow, float overcast, float haze) Target(Sky s)
        {
            switch (s)
            {
                case Sky.Mist: return (0, 0, 0.35f, 1);
                case Sky.Drizzle: return (0.35f, 0, 0.5f, 0.35f);
                case Sky.Rain: return (0.75f, 0, 0.8f, 0.5f);
                case Sky.Storm: return (1, 0, 1, 0.55f);
                case Sky.Snow: return (0, 1, 0.6f, 0.4f);
                default: return (0, 0, 0, 0);
            }
        }

        // ---- Running ----------------------------------------------------------------------------------

        /// <param name="wind">Sideways wind in the rules' own units.</param>
        /// <param name="top">Where the current deck is, and how wide it is.</param>
        public void Tick(int floors, float height, float lookY, float wind, Vector3 top, float deck, float dt)
        {
            if (Force is Sky forced) Current = forced;
            else if (floors >= nextFront) { Current = Draw(height); nextFront = floors + Random.Range(7, 13); }

            var goal = Target(Current);
            float k = Force.HasValue ? 1 : 1 - Mathf.Exp(-0.45f * dt);
            Rain = Mathf.Lerp(Rain, goal.rain, k);
            Snow = Mathf.Lerp(Snow, goal.snow, k);
            Overcast = Mathf.Lerp(Overcast, goal.overcast, k);
            Haze = Mathf.Lerp(Haze, goal.haze, k);

            // Falling things take the colour of the sky they fall through.
            float shade = 1 - 0.35f * Overcast;
            var light = new Color(0.78f, 0.84f, 0.98f) * shade + Color.white * (Flash * 0.5f);

            if (Rain > 0.02f)
            {
                for (rainDebt += Rain * 2000 * dt; rainDebt >= 1; rainDebt--)
                {
                    float z = Random.Range(-15f, 16f), drift = wind * 2.6f, far = Mathf.InverseLerp(-15, 16, z);
                    rain.Emit(new ParticleSystem.EmitParams
                    {
                        position = new Vector3(Random.Range(-30f, 30f) - drift * 0.5f, lookY + Random.Range(-14f, 21f), z),
                        velocity = new Vector3(drift + Random.Range(-0.4f, 0.4f), Random.Range(-31f, -26f), 0),
                        startSize = Random.Range(0.05f, 0.085f), startLifetime = Random.Range(0.5f, 0.9f),
                        startColor = light.Alpha(Mathf.Lerp(0.12f, 0.50f, far))   // fainter up close, so it never gets in the way
                    }, 1);
                }
                for (splashDebt += Rain * 130 * dt; splashDebt >= 1; splashDebt--)
                {
                    bool onDeck = lookY > 45 || Random.value < 0.25f;
                    fx.Splash(onDeck ? top + new Vector3(Random.Range(-0.5f, 0.5f) * deck, 0.03f, Random.Range(-1f, 1f))
                        : new Vector3(Random.Range(-22f, 22f), Random.value < 0.3f ? 0.02f : -0.13f, Random.Range(-9f, 10f)), light);
                }
            }
            if (Snow > 0.02f)
                for (snowDebt += Snow * 420 * dt; snowDebt >= 1; snowDebt--)
                    snow.Emit(new ParticleSystem.EmitParams
                    {
                        position = new Vector3(Random.Range(-32f, 32f) - wind * 4, lookY + Random.Range(-14f, 20f), Random.Range(-14f, 18f)),
                        velocity = new Vector3(wind * 2.2f + Random.Range(-0.8f, 0.8f), Random.Range(-4.6f, -2.8f), 0),
                        startSize = Random.Range(0.13f, 0.34f), startLifetime = 5, startColor = (light * 1.4f).Alpha(0.9f)
                    }, 1);
            Lightning(lookY, dt);
        }

        void Lightning(float lookY, float dt)
        {
            if (Current == Sky.Storm && Overcast > 0.6f && (strikeIn -= dt) <= 0) Strike(lookY);
            // One bright flash and one weaker flicker, never a strobe: strikes are at least four seconds apart.
            flashAge += dt;
            float f = Mathf.Exp(-flashAge * 9) + (flashAge > 0.14f ? 0.55f * Mathf.Exp(-(flashAge - 0.14f) * 6) : 0);
            Flash = flashAge < 2 ? f * flashPower : 0;
            flashLight.enabled = Flash > 0.02f;
            flashLight.intensity = Flash * 1.6f;
            foreach (var b in bolts)
            {
                b.enabled = flashAge < 0.3f && b.positionCount > 1;
                float glow = 10 * Mathf.Clamp01(1.1f - flashAge * 3.6f);
                if (b.enabled) b.material.SetColor("_Color", new Color(0.72f * glow, 0.82f * glow, glow, Mathf.Clamp01(glow)));
            }
        }

        public void Strike(float lookY)
        {
            strikeIn = Random.Range(4.5f, 11f);
            flashAge = 0;
            flashPower = Random.Range(0.6f, 1f);
            float x = Random.Range(18f, 62f) * (Random.value < 0.5f ? -1 : 1), z = Random.Range(85f, 125f);
            Vector3 from = new Vector3(x, lookY + 62, z), to = new Vector3(x + Random.Range(-22f, 22f), lookY - 34, z);
            var trunk = Jagged(from, to, 26, 3.2f);
            Draw(bolts[0], trunk, 0.7f);
            for (int i = 1; i < bolts.Length; i++)
            {
                int start = Random.Range(5, 18);
                var tip = trunk[start] + new Vector3(Random.Range(12f, 26f) * (Random.value < 0.5f ? -1 : 1), Random.Range(-30f, -14f), 0);
                Draw(bolts[i], Jagged(trunk[start], tip, 10, 1.8f), 0.32f);
            }
            FlashDirection = new Vector3(x, 25, z).normalized;
            flashLight.transform.rotation = Quaternion.LookRotation(-new Vector3(x, 60, z * -0.25f));   // from high up on the bolt's side, so faces we see light up
            Struck?.Invoke(z / 340f * Random.Range(1.2f, 4f));
        }

        static List<Vector3> Jagged(Vector3 a, Vector3 b, int steps, float rough)
        {
            var p = new List<Vector3>();
            var wander = Vector3.zero;
            for (int i = 0; i <= steps; i++)
            {
                if (i > 0) wander = wander * 0.8f + new Vector3(Random.Range(-1f, 1f), Random.Range(-0.3f, 0.3f), 0) * rough;
                p.Add(Vector3.Lerp(a, b, (float)i / steps) + wander);
            }
            return p;
        }

        static void Draw(LineRenderer l, List<Vector3> points, float width)
        {
            l.positionCount = points.Count;
            l.SetPositions(points.ToArray());
            l.widthMultiplier = width;
        }
    }
}
