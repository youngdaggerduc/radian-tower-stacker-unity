using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Radian
{
    /// <summary>
    /// The people on the job: four in the yard, and two on a climbing platform that keeps up with the tower so there is
    /// always someone in view, holding up a sign with the tower's height. They cheer perfect drops, wince at bad ones and run when it wobbles. Purely visual.
    /// </summary>
    public sealed class Crew : MonoBehaviour
    {
        static readonly string[] Parts = { "Crew_Torso", "Crew_UpperArm", "Crew_Forearm", "Crew_Thigh", "Crew_Shin", "Crew_Sign", "Climber_Platform", "Climber_Mast" };
        public static IEnumerable<string> Models { get { foreach (var p in Parts) yield return "Life/" + p; } }

        enum Mood { Watch, Cheer, Wince, Panic }

        /// <summary>Joint angles in degrees. Arms and legs swing forwards for positive values; Out lifts an arm sideways.</summary>
        struct Pose
        {
            public float ArmL, ArmR, OutL, OutR, ElbowL, ElbowR, LegL, LegR, KneeL, KneeR, Lean, Look, Turn, Lift;
            public static Pose Lerp(in Pose a, in Pose b, float k) => new Pose
            {
                ArmL = Mathf.Lerp(a.ArmL, b.ArmL, k), ArmR = Mathf.Lerp(a.ArmR, b.ArmR, k), OutL = Mathf.Lerp(a.OutL, b.OutL, k), OutR = Mathf.Lerp(a.OutR, b.OutR, k),
                ElbowL = Mathf.Lerp(a.ElbowL, b.ElbowL, k), ElbowR = Mathf.Lerp(a.ElbowR, b.ElbowR, k), LegL = Mathf.Lerp(a.LegL, b.LegL, k), LegR = Mathf.Lerp(a.LegR, b.LegR, k),
                KneeL = Mathf.Lerp(a.KneeL, b.KneeL, k), KneeR = Mathf.Lerp(a.KneeR, b.KneeR, k), Lean = Mathf.Lerp(a.Lean, b.Lean, k), Look = Mathf.Lerp(a.Look, b.Look, k),
                Turn = Mathf.Lerp(a.Turn, b.Turn, k), Lift = Mathf.Lerp(a.Lift, b.Lift, k)
            };
        }

        const float Hip = 0.9f, Thigh = 0.43f, UpperArm = 0.27f;

        sealed class Member
        {
            public Transform Root, Torso, Head;
            public readonly Transform[] Arm = new Transform[2], Fore = new Transform[2], Leg = new Transform[2], Shin = new Transform[2];
            public Vector3 Home, At;
            public float Phase, Stride, Heading, HomeHeading, Delay;
            public bool Aloft, Moving;
            public int Hold = -1;   // which hand is on the sign, if any
            public Mood Mood;
            public Pose Pose;
        }

        readonly List<Member> yard = new List<Member>(), aloft = new List<Member>();
        readonly MaterialSet site = new MaterialSet(), climberPaint = new MaterialSet();
        Transform platform, mast, sign;
        Text metres;
        int shownMetres = -1;
        float counted, deck, deckSpeed, mastTop, cheering, wincing;
        bool fled;

        static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

        public void Init()
        {
            Color[] shirts = { Brand.Hex(0xe0502e), Brand.Hex(0x2e6df6), Brand.Hex(0x3fae5a), Brand.Hex(0x9a4fc0), Brand.Hex(0x1f8a8a), Brand.Hex(0xd9a021) };
            Vector3[] spots = { V(-7.4f, 0, -2.2f), V(8.2f, 0, -1.4f), V(9.8f, 0, -2.9f), V(7.7f, 0, -4.6f) };
            for (int i = 0; i < spots.Length; i++) yard.Add(Hire(shirts[i], transform, spots[i], false));

            platform = ModelLibrary.Create("Life/Climber_Platform", transform, climberPaint).transform;
            WorldText.Create(platform, "RADIAN", V(0, 0.2f, -0.842f), new Vector2(3.6f, 0.42f), Brand.Purple, 0.35f);
            mast = new GameObject("Mast").transform;
            mast.SetParent(transform, false);
            for (int i = 0; i < 9; i++) ModelLibrary.Create("Life/Climber_Mast", mast, climberPaint).transform.localPosition = V(0, -3 * (i + 1), 0);
            foreach (var r in mast.GetComponentsInChildren<MeshRenderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            aloft.Add(Hire(shirts[4], platform, V(-1.4f, 0, -0.12f), true));
            aloft.Add(Hire(shirts[5], platform, V(1.4f, 0, -0.12f), true));
            // The two inner hands hold the sign between them.
            aloft[0].Hold = 1; aloft[1].Hold = 0;

            sign = ModelLibrary.Create("Life/Crew_Sign", platform, climberPaint).transform;
            sign.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            WorldText.Create(sign, "YOU'RE", V(0, 2.98f, -0.04f), new Vector2(3.4f, 0.78f), Brand.Paper, 0.9f);
            WorldText.Create(sign, "HIGH!", V(0, 1.24f, -0.04f), new Vector2(3.4f, 0.78f), Brand.Paper, 0.9f);
            metres = WorldText.Create(sign, "0 M", V(0, 2.11f, -0.04f), new Vector2(3.6f, 1.1f), Brand.Hazard, 1.2f).GetComponentInChildren<Text>();
            // One size for every height, with its digits drawn beforehand, so counting never costs a frame.
            metres.resizeTextForBestFit = false;
            metres.fontSize = 112;
            metres.horizontalOverflow = HorizontalWrapMode.Overflow; metres.verticalOverflow = VerticalWrapMode.Overflow;
            metres.font.RequestCharactersInTexture("0123456789 M", metres.fontSize);
        }

        Member Hire(Color shirt, Transform parent, Vector3 at, bool up)
        {
            var paint = new[] { shirt, shirt, shirt };
            Transform Part(string name, Transform on, Vector3 joint)
            {
                var t = ModelLibrary.Create(name, on, site, paint).transform;
                t.localPosition = joint;
                if (up) t.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                return t;
            }
            var m = new Member { Home = at, At = at, Aloft = up, Phase = Random.value * 10 };
            m.Root = new GameObject("Crew").transform;
            m.Root.SetParent(parent, false);
            m.Torso = Part("Life/Crew_Torso", m.Root, V(0, Hip, 0));
            m.Head = Part("Site/Worker_Head", m.Torso, V(0, 1.5f - Hip, 0.045f));
            for (int s = 0; s < 2; s++)
            {
                float x = s == 0 ? -1 : 1;
                m.Arm[s] = Part("Life/Crew_UpperArm", m.Torso, V(x * 0.235f, 0.47f, 0.04f));
                m.Fore[s] = Part("Life/Crew_Forearm", m.Arm[s], V(0, -UpperArm, 0));
                m.Leg[s] = Part("Life/Crew_Thigh", m.Root, V(x * 0.1f, Hip, 0));
                m.Shin[s] = Part("Life/Crew_Shin", m.Leg[s], V(0, -Thigh, 0));
            }
            // Everyone faces the tower, turned a little towards us.
            m.HomeHeading = m.Heading = up ? HeadingTo(V(0.4f, 0, -1)) : HeadingTo(V(-at.x, 0, -at.z - 5));
            return m;
        }

        // The models' front is -Z.
        static float HeadingTo(Vector3 way) => Mathf.Atan2(-way.x, -way.z) * Mathf.Rad2Deg;

        /// <summary>Everyone back to their places for a new tower.</summary>
        public void Begin(float height)
        {
            cheering = wincing = 0;
            fled = false;
            deck = DeckGoal(height); deckSpeed = 0; mastTop = MastGoal();
            Count(counted = height);
            foreach (var m in yard) { m.At = m.Home; m.Heading = m.HomeHeading; }
        }

        public void Cheer(float seconds) { cheering = Mathf.Max(cheering, seconds); wincing = 0; foreach (var m in aloft) m.Delay = Random.value * 0.12f; foreach (var m in yard) m.Delay = Random.value * 0.25f; }
        public void Wince() { wincing = 0.8f; cheering = 0; }

        static float DeckGoal(float height) => Mathf.Max(0.35f, height - 2.7f);
        float MastGoal() => Mathf.Ceil((deck + 2.2f) / 3) * 3;

        /// <param name="danger">0 calm to 1 about to topple.</param>
        public void Tick(float height, float towerX, float danger, bool falling, float dt)
        {
            float time = Time.time;
            cheering -= dt; wincing -= dt;
            fled |= falling;
            bool panic = falling || danger > 0.45f;

            // The platform climbs with the tower, and drops out of the way when it falls.
            if (fled) { deckSpeed = Mathf.MoveTowards(deckSpeed, -13, dt * 16); deck = Mathf.Max(0.35f, deck + deckSpeed * dt); }
            else deck = Mathf.SmoothDamp(deck, DeckGoal(height), ref deckSpeed, 0.45f, 40, Mathf.Max(dt, 1e-4f));
            mastTop = Mathf.MoveTowards(mastTop, MastGoal(), dt * 7);
            float x = Mathf.Min(-10.4f, towerX - 9.4f), shiver = danger * 0.03f * Mathf.Sin(time * 37);
            platform.localPosition = V(x + shiver, deck, 3f);
            mast.localPosition = V(x, mastTop, 4.15f);

            foreach (var m in aloft) { Decide(m, panic); Move(m, m.Home, 1.2f, dt); Animate(m, height - deck - 1.6f, time, dt); }
            Carry();
            // Counts up as the platform climbs.
            Count(counted = Mathf.MoveTowards(counted, height, Mathf.Max(6, Mathf.Abs(height - counted) * 5) * dt));
            bool visible = height < 34 || falling;
            foreach (var m in yard)
            {
                if (m.Root.gameObject.activeSelf != visible) m.Root.gameObject.SetActive(visible);
                if (!visible) continue;
                Decide(m, panic);
                // Straight out from the tower, and back once it has settled.
                var away = V(Mathf.Sign(m.Home.x) * (falling ? 25 : 14.5f), 0, m.Home.z - (falling ? 1.5f : 0.4f) * Mathf.Abs(m.Phase % 2));
                Move(m, panic || fled ? away : m.Home, panic || fled ? 6.4f : 2f, dt);
                Animate(m, height - 1.6f, time, dt);
            }
        }

        void Count(float height)
        {
            int whole = Mathf.RoundToInt(height);
            if (whole == shownMetres) return;
            shownMetres = whole;
            metres.text = whole + " M";
        }

        /// <summary>The sign goes wherever the two hands on it go, so it bounces and tips with the people.</summary>
        void Carry()
        {
            Vector3 Grip(Member m) => platform.InverseTransformPoint(m.Fore[m.Hold].TransformPoint(V(0, -0.3f, 0)));
            Vector3 a = Grip(aloft[0]), b = Grip(aloft[1]), across = b - a;
            sign.localPosition = (a + b) / 2;
            sign.localRotation = Quaternion.Euler(0, -Mathf.Atan2(across.z, across.x) * Mathf.Rad2Deg, Mathf.Atan2(across.y, across.x) * Mathf.Rad2Deg);
        }

        void Decide(Member m, bool panic)
        {
            m.Delay -= Time.deltaTime;
            m.Mood = panic ? Mood.Panic : wincing > 0 ? Mood.Wince : cheering > 0 && m.Delay <= 0 ? Mood.Cheer : Mood.Watch;
        }

        static void Move(Member m, Vector3 goal, float speed, float dt)
        {
            var way = goal - m.At;
            float left = way.magnitude, step = Mathf.Min(left, speed * dt);
            m.Moving = left > 0.02f;
            if (m.Moving)
            {
                m.At += way / left * step;
                m.Stride += step * (speed > 3 ? 175 : 210);   // degrees of leg swing per metre
                m.Heading = Mathf.MoveTowardsAngle(m.Heading, HeadingTo(way), 700 * dt);
            }
            else m.Heading = Mathf.MoveTowardsAngle(m.Heading, m.HomeHeading, 400 * dt);
        }

        static void Animate(Member m, float above, float time, float dt)
        {
            float t = time + m.Phase, distance = Vector2.Distance(new Vector2(m.At.x, m.At.z), Vector2.zero);
            bool moving = m.Moving;
            float look = m.Aloft ? Mathf.Clamp(above * 9, -10, 40) : Mathf.Atan2(above, Mathf.Max(6, distance)) * Mathf.Rad2Deg;
            var p = new Pose { Look = Mathf.Min(52, look) + Mathf.Sin(t * 0.8f) * 4 };
            float sway = Mathf.Sin(t * 1.1f);
            switch (m.Mood)
            {
                case Mood.Cheer:
                    float hop = Mathf.Abs(Mathf.Sin(t * 8.5f)), pump = Mathf.Sin(t * 17);
                    p.ArmL = 168 + pump * 9; p.ArmR = 168 - pump * 9; p.OutL = p.OutR = 16; p.ElbowL = 18 + pump * 16; p.ElbowR = 18 - pump * 16;
                    p.Lift = hop * 0.24f; p.KneeL = p.KneeR = (1 - hop) * 34; p.LegL = p.LegR = (1 - hop) * 17;
                    break;
                case Mood.Wince:
                    p.ArmL = p.ArmR = 128; p.OutL = p.OutR = 14; p.ElbowL = p.ElbowR = 118;   // hands to the hard hat
                    p.Lean = 12; p.KneeL = p.KneeR = 22; p.LegL = p.LegR = 11; p.Look *= 0.4f;
                    break;
                case Mood.Panic:
                    p.ArmL = 150 + Mathf.Sin(t * 13) * 26; p.ArmR = 150 - Mathf.Sin(t * 13) * 26; p.OutL = p.OutR = 26; p.ElbowL = p.ElbowR = 30;
                    p.Turn = Mathf.Sin(t * 7) * 24; p.KneeL = p.KneeR = 16; p.LegL = p.LegR = 8;
                    break;
                default:
                    // Weight from foot to foot, one hand on the hip; now and then a wave to the crane.
                    p.ArmL = -14; p.OutL = 34; p.ElbowL = 62; p.ArmR = 4 + sway * 3; p.OutR = 7; p.ElbowR = 14;
                    p.Turn = sway * 6; p.LegL = 3; p.KneeL = 6 + sway * 3;
                    float wave = Mathf.Clamp01(Mathf.Sin(t * 0.45f) * 8 - 6.6f);
                    if (wave > 0) { p.ArmR = Mathf.Lerp(p.ArmR, 152, wave); p.OutR = Mathf.Lerp(p.OutR, 18 + Mathf.Sin(t * 9) * 16, wave); }
                    break;
            }
            if (moving)
            {
                bool running = m.Mood == Mood.Panic;
                float s = Mathf.Sin(m.Stride * Mathf.Deg2Rad), c = Mathf.Cos(m.Stride * Mathf.Deg2Rad), reach = running ? 50 : 27;
                p.LegL = s * reach + (running ? 12 : 2); p.LegR = -s * reach + (running ? 12 : 2);
                p.KneeL = 10 + Mathf.Max(0, c) * (running ? 82 : 42); p.KneeR = 10 + Mathf.Max(0, -c) * (running ? 82 : 42);
                p.Lift = Mathf.Abs(c) * (running ? 0.09f : 0.03f);
                p.Lean = running ? 15 : 3; p.Turn = 0; p.Look = running ? 0 : 6;
                if (!running) { p.ArmL = -s * 24; p.ArmR = s * 24; p.OutL = p.OutR = 6; p.ElbowL = p.ElbowR = 26; }
            }
            if (m.Hold >= 0)
            {
                // One fist stays round the pole; the other arm is free to wave.
                float shake = m.Mood == Mood.Panic ? Mathf.Sin(t * 13) * 9 : m.Mood == Mood.Cheer ? Mathf.Sin(t * 8.5f) * 7 : sway * 1.5f;
                float arm = 50 + shake, elbow = 95;
                if (m.Hold == 0) { p.ArmL = arm; p.ElbowL = elbow; p.OutL = 4; } else { p.ArmR = arm; p.ElbowR = elbow; p.OutR = 4; }
                p.Turn *= 0.25f;
            }
            m.Stride = Mathf.Repeat(m.Stride, 360);
            m.Pose = Pose.Lerp(m.Pose, p, 1 - Mathf.Exp(-(moving ? 26 : 14) * dt));
            Apply(m);
        }

        static void Apply(Member m)
        {
            var p = m.Pose;
            m.Root.localPosition = m.At + Vector3.up * p.Lift;
            m.Root.localRotation = Quaternion.Euler(0, m.Heading, 0);
            // Bent knees bring the hips down, so the feet stay on the ground.
            float Drop(float leg, float knee) => Thigh * (1 - Mathf.Cos(leg * Mathf.Deg2Rad)) + 0.465f * (1 - Mathf.Cos((leg - knee) * Mathf.Deg2Rad));
            float hip = Hip - Mathf.Min(Drop(p.LegL, p.KneeL), Drop(p.LegR, p.KneeR));
            m.Torso.localPosition = V(0, hip, 0);
            m.Torso.localRotation = Quaternion.Euler(-p.Lean, p.Turn, 0);
            m.Head.localRotation = Quaternion.Euler(p.Look + p.Lean, 0, 0);
            Limb(0, p.ArmL, p.OutL, p.ElbowL, p.LegL, p.KneeL);
            Limb(1, p.ArmR, p.OutR, p.ElbowR, p.LegR, p.KneeR);
            void Limb(int s, float arm, float spread, float elbow, float leg, float knee)
            {
                m.Arm[s].localRotation = Quaternion.Euler(0, 0, s == 0 ? -spread : spread) * Quaternion.Euler(arm, 0, 0);
                m.Fore[s].localRotation = Quaternion.Euler(elbow, 0, 0);
                m.Leg[s].localPosition = V(s == 0 ? -0.1f : 0.1f, hip, 0);
                m.Leg[s].localRotation = Quaternion.Euler(leg, 0, 0);
                m.Shin[s].localRotation = Quaternion.Euler(-knee, 0, 0);
            }
        }
    }
}
