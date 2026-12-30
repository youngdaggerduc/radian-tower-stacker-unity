using System.Collections.Generic;
using UnityEngine;

namespace Radian
{
    /// <summary>
    /// Something to look at on the way up: gulls that scatter when the tower falls, a survey drone that hovers by the
    /// work, and a Radian helicopter passing behind. All of it stays behind the tower, clear of the game, except the odd
    /// gull that doesn't look where it is going. None of it touches the rules. In space there is a satellite instead.
    /// </summary>
    public sealed class SkyLife : MonoBehaviour
    {
        static readonly string[] Parts = { "Heli_Body", "Heli_Rotor", "Heli_TailRotor", "Drone_Body", "Drone_Rotor", "Gull_Body", "Gull_Wing" };
        public static IEnumerable<string> Models { get { foreach (var p in Parts) yield return "Life/" + p; yield return "Levels/Satellite"; } }

        sealed class Gull { public Transform T, Left, Right; public Vector3 Offset; public float Phase, Rate; }

        readonly MaterialSet paint = new MaterialSet();
        readonly List<Gull> gulls = new List<Gull>();
        readonly Transform[] droneRotors = new Transform[4];
        Transform heli, rotor, tail, drone;
        SpriteRenderer heliRed, heliGreen, heliLamp, droneLamp;
        float wingSide = 1, flockX, flockY, flockZ, flockSpeed, flockIn = 1.5f, scatter;
        float heliX = 999, heliY, heliZ, heliWay = 1, heliIn = 9;
        Vector3 droneAt, droneSpeed;
        bool flocking;

        /// <summary>How near the helicopter is, 0 to 1, and which side it is on, for its sound.</summary>
        public float HeliNear { get; private set; }
        public float HeliSide { get; private set; }
        /// <summary>Brings the helicopter and gulls straight in; used by the automated check.</summary>
        public void Summon() { heliIn = flockIn = 0; }

        // The gull that flies into the tower.
        enum Mishap { None, Coming, Falling, Leaving }
        Gull clumsy;
        Mishap mishap;
        SpriteRenderer[] stars;
        System.Func<Vector3?> spot;
        Vector3 clumsyFrom, clumsyAt, clumsySpeed, clumsyGoal;
        float mishapIn = 8, mishapAge;
        int clumsySide;
        /// <summary>Picks a place on the side of the tower to fly into; the game sets this.</summary>
        public System.Func<int, System.Func<Vector3?>> Aim;
        /// <summary>Raised at the moment it hits, with the way it bounces off.</summary>
        public System.Action<Vector3, int> Bonked;
        /// <summary>Sends one in now; used by the automated check.</summary>
        public void SendBird() { if (mishap == Mishap.None) mishapIn = 0; }

        Transform satellite;
        float satelliteX, satelliteY;

        static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

        Transform Part(string name, Transform on, Vector3 at)
        {
            var t = ModelLibrary.Create("Life/" + name, on, paint).transform;
            t.localPosition = at;
            t.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return t;
        }

        static SpriteRenderer Lamp(Transform on, Vector3 at, Color c, float size)
        {
            var s = new GameObject("Lamp").AddComponent<SpriteRenderer>();
            s.transform.SetParent(on, false);
            s.transform.localPosition = at;
            s.transform.localScale = Vector3.one * size;
            s.sprite = Brand.Glow; s.color = c;
            return s;
        }

        public void Init()
        {
            heli = Part("Heli_Body", transform, Vector3.zero);
            rotor = Part("Heli_Rotor", heli, V(0, 3.28f, 0));
            tail = Part("Heli_TailRotor", heli, V(0.2f, 2.15f, 6.75f));
            foreach (int s in new[] { -1, 1 })
            {
                var side = new GameObject("Side").transform;
                side.SetParent(heli, false);
                side.localPosition = V(s * 1.2f, 1.02f, 0.1f);
                side.localRotation = Quaternion.Euler(0, s < 0 ? 90 : -90, 0);
                WorldText.Create(side, "RADIAN", Vector3.zero, new Vector2(3.6f, 0.8f), Brand.Hazard, 0.9f);
            }
            heliRed = Lamp(heli, V(-1.1f, 2.4f, 5.5f), Brand.Danger, 1.6f);
            heliGreen = Lamp(heli, V(1.1f, 2.4f, 5.5f), Brand.Green, 1.6f);
            heliLamp = Lamp(heli, V(0, 0.4f, -2.8f), new Color(1.6f, 1.5f, 1.2f), 3.2f);
            heli.gameObject.SetActive(false);

            drone = Part("Drone_Body", transform, Vector3.zero);
            drone.localScale = Vector3.one * 1.9f;
            for (int i = 0; i < 4; i++) droneRotors[i] = Part("Drone_Rotor", drone, V(i % 2 == 0 ? -0.44f : 0.44f, 0.12f, i < 2 ? -0.42f : 0.42f));
            droneLamp = Lamp(drone, V(0, 0.02f, -0.3f), new Color(1, 0.95f, 0.85f), 0.55f);

            wingSide = Mathf.Sign(ModelLibrary.BoundsOf("Life/Gull_Wing").center.x);
            for (int i = 0; i < 7; i++)
            {
                var g = Bird(Random.Range(1.9f, 2.4f));
                g.Phase = i * 1.7f; g.Rate = Random.Range(0.85f, 1.2f);
                g.Offset = V(-i * 1.5f - Random.value, (i % 2 * 2 - 1) * i * 0.45f, Random.Range(-1.5f, 2.5f));
                gulls.Add(g);
            }
            clumsy = Bird(3.1f);
            stars = new SpriteRenderer[4];
            for (int i = 0; i < stars.Length; i++) { stars[i] = Lamp(transform, Vector3.zero, new Color(2.4f, 1.9f, 0.4f), 0.5f); stars[i].enabled = false; }

            satellite = ModelLibrary.Create("Levels/Satellite", transform, paint).transform;
            satellite.localScale = Vector3.one * 1.3f;
            satellite.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            WorldText.Create(satellite, "RADIAN", V(0, 0, -0.81f), new Vector2(1.2f, 0.4f), Brand.Hazard, 0.9f);
            Lamp(satellite, V(0, -1.4f, -0.5f), new Color(2.4f, 0.4f, 0.3f), 0.9f);
            satellite.gameObject.SetActive(false);
        }

        Gull Bird(float size)
        {
            var g = new Gull { T = Part("Gull_Body", transform, Vector3.zero), Rate = 1 };
            g.T.localScale = Vector3.one * size;
            g.Right = Part("Gull_Wing", g.T, V(wingSide * 0.05f, 0.03f, 0));
            g.Left = Part("Gull_Wing", g.T, V(-wingSide * 0.05f, 0.03f, 0));
            g.Left.localScale = V(-1, 1, 1);
            g.T.gameObject.SetActive(false);
            return g;
        }

        void Flap(Gull g, float angle)
        {
            g.Right.localRotation = Quaternion.Euler(0, 0, wingSide * angle);
            g.Left.localRotation = Quaternion.Euler(0, 0, -wingSide * angle);
        }

        public void Begin(float height)
        {
            scatter = 0;
            droneAt = V(30, height + 14, 9); droneSpeed = Vector3.zero;
            heliIn = Mathf.Min(heliIn, Random.Range(7f, 11f));   // early enough that a short run still sees it
            flockIn = Mathf.Min(flockIn, 2);
            EndMishap();
            mishapIn = Random.Range(6f, 10f);
            satellite.gameObject.SetActive(false);
        }

        /// <summary>The noise of a collapse puts every bird up.</summary>
        public void Startle() => scatter = 0.01f;

        /// <param name="height">Of the tower.</param>
        /// <param name="lookY">Height of the middle of the picture.</param>
        /// <param name="halfWidth">Half the width of the picture at the tower.</param>
        public void Tick(Level level, float height, float lookY, float towerX, float halfWidth, bool falling, float dt)
        {
            Birds(level, lookY, dt);
            Clumsy(level, height, lookY, halfWidth, falling, dt);
            Helicopter(level, lookY, dt);
            Drone(height, towerX, falling || level == Level.Space, dt);
            Satellite(level, lookY, dt);
        }

        /// <summary>
        /// Now and then a gull flies into the side of the tower, just below the work: a bonk, a puff of
        /// feathers, a dazed tumble, and off it goes. Only for laughs; the tower doesn't feel it.
        /// </summary>
        void Clumsy(Level level, float height, float lookY, float halfWidth, bool falling, float dt)
        {
            if (mishap == Mishap.None)
            {
                if ((mishapIn -= dt) > 0 || level >= Level.Ice || height < 11 || falling || Aim == null) return;
                clumsySide = Random.value < 0.5f ? -1 : 1;
                spot = Aim(clumsySide);
                clumsyFrom = clumsyAt = V(clumsySide * (halfWidth + 4), lookY + Random.Range(-1f, 4f), 1.5f);
                mishap = Mishap.Coming; mishapAge = 0;
                clumsyGoal = spot() ?? clumsyFrom;
                clumsy.T.gameObject.SetActive(true);
            }
            mishapAge += dt;
            float t = Time.time, way = mishap == Mishap.Coming ? -clumsySide : clumsySide;
            var facing = Quaternion.Euler(0, way > 0 ? -90 : 90, 0);
            if (mishap == Mishap.Coming)
            {
                float along = mishapAge * 13 / (halfWidth + 4);
                var at = spot();
                if (at == null) { Leave(); return; }   // the tower went first
                clumsyGoal = Vector3.Lerp(clumsyGoal, at.Value, 1 - Mathf.Exp(-9 * dt));   // a new top bay moves it
                var was = clumsyAt;
                clumsyAt = Vector3.Lerp(clumsyFrom, clumsyGoal, along) + Vector3.up * Mathf.Sin(along * Mathf.PI) * 1.4f;
                float climb = Mathf.Atan2(clumsyAt.y - was.y, Mathf.Max(0.01f, Mathf.Abs(clumsyAt.x - was.x))) * Mathf.Rad2Deg;
                clumsy.T.localPosition = clumsyAt;
                clumsy.T.localRotation = facing * Quaternion.Euler(climb * 0.6f, 0, 0);
                Flap(clumsy, Mathf.Sin(t * 17) * 40 + 6);
                if (along < 1) return;
                mishap = Mishap.Falling; mishapAge = 0;
                clumsySpeed = V(clumsySide * 5.5f, 7.5f, -2.2f);
                Bonked?.Invoke(clumsyAt, clumsySide);
                return;
            }
            bool dazed = mishap == Mishap.Falling;
            if (dazed)
            {
                clumsySpeed += Vector3.down * 13 * dt;
                clumsySpeed.x *= Mathf.Exp(-1.2f * dt); clumsySpeed.z *= Mathf.Exp(-2 * dt);
                clumsy.T.localRotation = facing * Quaternion.Euler(-mishapAge * 640, 0, mishapAge * 170);
                Flap(clumsy, 52 + Mathf.Sin(t * 31) * 9);   // wings up round its ears
                if (mishapAge > 1.05f) Leave();
            }
            else
            {
                float recover = Mathf.Clamp01(mishapAge / 0.8f);
                clumsySpeed = Vector3.Lerp(clumsySpeed, V(clumsySide * 9, 2.6f + Mathf.Sin(t * 5) * 1.6f, 0.8f), 1 - Mathf.Exp(-2.2f * dt));
                clumsy.T.localRotation = Quaternion.Slerp(clumsy.T.localRotation, facing * Quaternion.Euler(12, 0, Mathf.Sin(t * 6) * 24 * (1.3f - recover)), 1 - Mathf.Exp(-9 * dt));
                Flap(clumsy, Mathf.Sin(t * 21) * 44 + 8);
                if (Mathf.Abs(clumsyAt.x) > halfWidth + 6 || mishapAge > 8) { EndMishap(); mishapIn = Random.Range(11f, 19f); return; }
            }
            clumsyAt += clumsySpeed * dt;
            clumsy.T.localPosition = clumsyAt;
            for (int i = 0; i < stars.Length; i++)
            {
                stars[i].enabled = dazed || mishapAge < 0.7f;
                float a = t * 9 + i * Mathf.PI * 2 / stars.Length;
                stars[i].transform.localPosition = clumsyAt + V(Mathf.Cos(a) * 0.9f, 0.75f + Mathf.Sin(a) * 0.22f, Mathf.Sin(a) * 0.5f - 0.3f);
            }
        }

        void Leave() { if (mishap == Mishap.Coming) clumsySpeed = Vector3.zero; mishap = Mishap.Leaving; mishapAge = 0; }
        void EndMishap()
        {
            mishap = Mishap.None;
            clumsy.T.gameObject.SetActive(false);
            foreach (var s in stars) s.enabled = false;
        }

        void Satellite(Level level, float lookY, float dt)
        {
            bool here = satellite.gameObject.activeSelf;
            if (level != Level.Space && !here) return;
            if (!here)
            {
                satelliteX = -46; satelliteY = lookY + 8;
                satellite.gameObject.SetActive(true);
            }
            satelliteX += 3.4f * dt;
            satelliteY = Mathf.Max(satelliteY + 0.3f * dt, lookY + 3);
            if (satelliteX > 60) satelliteX = -60;
            float t = Time.time;
            satellite.localPosition = V(satelliteX, satelliteY, 26);
            satellite.localRotation = Quaternion.Euler(12 + Mathf.Sin(t * 0.23f) * 10, 24 + Mathf.Sin(t * 0.31f) * 26, -16 + t * 1.5f % 360);
        }

        void Birds(Level level, float lookY, float dt)
        {
            if (!flocking)
            {
                if ((flockIn -= dt) > 0 || level >= Level.Ice) return;
                flocking = true;
                flockSpeed = Random.Range(6f, 8.5f) * (Random.value < 0.5f ? -1 : 1);
                flockZ = Random.Range(13f, 24f);
                flockX = -Mathf.Sign(flockSpeed) * (24 + flockZ * 0.8f);
                flockY = lookY + Random.Range(1f, 8f);
                foreach (var g in gulls) g.T.gameObject.SetActive(true);
            }
            if (level == Level.Space && scatter == 0) Startle();   // no place for a gull
            if (scatter > 0) scatter += dt;
            float way = Mathf.Sign(flockSpeed);
            flockX += flockSpeed * (1 + Mathf.Min(1.6f, scatter * 2)) * dt;
            // They ride up with a fast climb, more slowly, so they still sink past.
            flockY = Mathf.Max(flockY, lookY - 13);
            if (Mathf.Abs(flockX) > 52 + flockZ && Mathf.Sign(flockX) == way)
            {
                flocking = false; scatter = 0;
                flockIn = Random.Range(5f, 11f);
                foreach (var g in gulls) g.T.gameObject.SetActive(false);
                return;
            }
            foreach (var g in gulls)
            {
                float t = Time.time * g.Rate + g.Phase, burst = Mathf.Clamp01(scatter);
                // A few beats, then a glide; flat out when frightened.
                float beat = Mathf.Max(burst, Mathf.SmoothStep(0, 1, Mathf.Sin(t * 0.9f) * 2 + 0.7f)), flap = Mathf.Sin(t * (11 + burst * 6)) * 38 * beat + 7;
                var spread = V(Mathf.Sin(g.Phase * 5) * 2.4f, 3 + Mathf.Abs(Mathf.Sin(g.Phase * 3)) * 5, Mathf.Cos(g.Phase * 4)) * scatter;
                g.T.localPosition = V(flockX + g.Offset.x * way, flockY + g.Offset.y + Mathf.Sin(t * 0.8f) * 0.5f, flockZ + g.Offset.z) + spread;
                g.T.localRotation = Quaternion.Euler(0, way > 0 ? -90 : 90, 0) * Quaternion.Euler(burst * 24, 0, Mathf.Sin(t * 0.7f) * 9);
                Flap(g, flap);
            }
        }

        void Helicopter(Level level, float lookY, float dt)
        {
            if (!heli.gameObject.activeSelf)
            {
                HeliNear = 0;
                if ((heliIn -= dt) > 0 || level >= Level.Storm) return;
                heliWay = Random.value < 0.5f ? -1 : 1;
                heliZ = Random.Range(30f, 40f);
                heliX = -heliWay * (34 + heliZ * 0.95f);
                heliY = lookY + Random.Range(3.5f, 8f);
                heli.gameObject.SetActive(true);
            }
            heliX += heliWay * 15 * dt;
            heliY = Mathf.Max(heliY, lookY - 12);
            if (heliX * heliWay > 42 + heliZ) { heli.gameObject.SetActive(false); heliIn = Random.Range(18f, 30f); return; }
            float t = Time.time;
            heli.localPosition = V(heliX, heliY + Mathf.Sin(t * 0.9f) * 0.5f, heliZ);
            // Nose down for speed, and turned a little towards us.
            heli.localRotation = Quaternion.Euler(0, heliWay > 0 ? -74 : 74, 0) * Quaternion.Euler(-9 + Mathf.Sin(t * 1.3f) * 1.5f, 0, Mathf.Sin(t * 0.7f) * 3);
            rotor.localRotation = Quaternion.Euler(0, t * 1500 % 360, 0);
            tail.localRotation = Quaternion.Euler(t * 2300 % 360, 0, 0);
            heliRed.enabled = t % 1 < 0.5f; heliGreen.enabled = t % 1 >= 0.5f;
            heliLamp.color = new Color(1.6f, 1.5f, 1.2f, 0.7f + 0.2f * Mathf.Sin(t * 20));
            HeliNear = Mathf.Clamp01(1.15f - Mathf.Abs(heliX) / 62);
            HeliSide = Mathf.Clamp(heliX / 50, -0.8f, 0.8f);
        }

        void Drone(float height, float towerX, bool falling, float dt)
        {
            float t = Time.time;
            var goal = falling ? V(34, height + 16, 14)
                : V(towerX + 11.2f + Mathf.Sin(t * 0.43f) * 1.5f, height + 1.2f + Mathf.Sin(t * 0.61f) * 0.9f, 5.5f + Mathf.Sin(t * 0.37f) * 1.2f);
            droneAt = Vector3.SmoothDamp(droneAt, goal, ref droneSpeed, falling ? 0.5f : 0.85f, 30, Mathf.Max(dt, 1e-4f));
            drone.localPosition = droneAt;
            // Camera on the work, leaning the way it flies.
            var look = V(towerX, height, 0) - droneAt;
            var facing = Quaternion.LookRotation(-V(look.x, 0, look.z));
            var lean = Quaternion.Inverse(facing) * droneSpeed;
            drone.localRotation = facing * Quaternion.Euler(Mathf.Clamp(lean.z * 3, -24, 24), 0, Mathf.Clamp(-lean.x * 3, -24, 24));
            for (int i = 0; i < 4; i++) droneRotors[i].localRotation = Quaternion.Euler(0, (i % 3 == 0 ? 1 : -1) * t * 2100 % 360, 0);
            droneLamp.enabled = t % 1.4f < 0.7f;
        }
    }
}
