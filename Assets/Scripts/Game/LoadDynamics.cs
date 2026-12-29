using UnityEngine;

namespace Radian
{
    /// <summary>
    /// Gives the crane load visible weight: it lags behind the trolley, over-swings, twists on its cable and
    /// kicks when hit. Purely visual. Its position always matches the simulation, so what you see is where it lands.
    /// </summary>
    public sealed class LoadDynamics
    {
        float tilt, tiltVelocity, yaw, yawVelocity, pitch, pitchVelocity, lastX, lastSpeed;
        public Quaternion Rotation => Quaternion.Euler(pitch, yaw, tilt);

        public void Reset(float x)
        {
            lastX = x;
            lastSpeed = 0;
            tilt = pitch = tiltVelocity = pitchVelocity = 0;
            yaw = Random.Range(-14f, 14f);
            yawVelocity = Random.Range(-20f, 20f);
        }

        public void Kick(float direction)
        {
            tiltVelocity += direction * 160;
            yawVelocity += Random.Range(-1f, 1f) * 220;
            pitchVelocity += Random.Range(-1f, 1f) * 80;
        }

        public void Tick(float x, float simTilt, bool dropping, float wind, float weight, float dt)
        {
            if (dt <= 0) return;
            float speed = (x - lastX) / dt;
            float acceleration = Mathf.Clamp((speed - lastSpeed) / dt, -120, 120);
            lastX = x; lastSpeed = speed;

            // On release the load squares itself up well before touchdown, so its footprint is honest.
            float stiffness = dropping ? 900 : 46 / weight, damping = dropping ? 48 : 3.2f / weight;   // heavy loads swing slow and long
            float goal = dropping ? 0 : simTilt * 0.7f - acceleration * 0.05f + wind * 1.2f;
            Spring(ref tilt, ref tiltVelocity, goal, stiffness, damping, dt);
            Spring(ref yaw, ref yawVelocity, 0, dropping ? 900 : 5 / weight, dropping ? 48 : 0.7f, dt);
            Spring(ref pitch, ref pitchVelocity, dropping ? 0 : Mathf.Abs(speed) * 0.12f, stiffness, damping, dt);
            tilt = Mathf.Clamp(tilt, -24, 24);
            yaw = Mathf.Clamp(yaw, -28, 28);
            pitch = Mathf.Clamp(pitch, -12, 12);
        }

        static void Spring(ref float value, ref float velocity, float goal, float k, float c, float dt)
        {
            // Sub-stepped semi-implicit Euler stays stable at the stiff release setting on slow frames.
            int steps = Mathf.CeilToInt(dt / 0.006f);
            float h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                velocity += ((goal - value) * k - velocity * c) * h;
                value += velocity * h;
            }
        }
    }

    /// <summary>
    /// How a bay comes to rest: it bounces (light ones more), and if it landed off-centre it rocks from one edge of
    /// what holds it to the other until it settles. Purely visual, and over well before the next piece can arrive.
    /// </summary>
    public sealed class Settle
    {
        const float Gravity = 62, RockGravity = 420;
        float height, speed, rock, rockSpeed, left, right, bounce;
        public bool Resting { get; private set; }
        /// <summary>How hard each touch after the first one is, for jolting what the bay carries.</summary>
        public System.Action<float> Touched;

        /// <param name="left">Edges of the contact patch, measured from the middle of the bay.</param>
        /// <param name="overhang">0 centred to 1 barely on.</param>
        public Settle(float left, float right, float overhang, int side, float weight)
        {
            this.left = left; this.right = right;
            bounce = Mathf.Lerp(0.42f, 0.16f, Mathf.InverseLerp(0.6f, 1.5f, weight));
            speed = Mathf.Lerp(6.2f, 2.4f, Mathf.InverseLerp(0.6f, 1.5f, weight));
            rockSpeed = -side * (6 + 62 * Mathf.Min(0.55f, overhang)) * Mathf.Lerp(1.15f, 0.85f, weight - 0.5f);
        }

        public void Tick(float dt)
        {
            if (Resting) return;
            int steps = Mathf.CeilToInt(dt / 0.005f);
            float h = dt / Mathf.Max(1, steps);
            for (int i = 0; i < steps; i++)
            {
                if (height > 0 || speed > 0)
                {
                    speed -= Gravity * h;
                    height += speed * h;
                    if (height <= 0) { height = 0; float hit = -speed; speed = hit > 1.2f ? hit * bounce : 0; if (hit > 1.2f) Touched?.Invoke(hit * 0.14f); }
                }
                if (rockSpeed != 0)
                {
                    float before = rock;
                    // A block on two edges: gravity always pulls it flat, and it loses energy at each clap.
                    float lean = rock != 0 ? Mathf.Sign(rock) : Mathf.Sign(rockSpeed);
                    rockSpeed -= lean * RockGravity * h;
                    rock += rockSpeed * h;
                    if (before != 0 && rock * before <= 0)
                    {
                        rockSpeed *= 0.52f;
                        Touched?.Invoke(Mathf.Abs(rockSpeed) * 0.02f);
                        if (Mathf.Abs(rockSpeed) < 5) { rock = rockSpeed = 0; }
                    }
                }
            }
            Resting = height <= 0 && speed <= 0 && rockSpeed == 0;
        }

        /// <summary>Extra offset and roll in degrees, relative to the bay's resting place.</summary>
        public (Vector3 offset, float roll) Pose()
        {
            if (Resting) return default;
            // Tipping clockwise (negative) turns about the right-hand edge of the contact, and the other way round.
            var pivot = new Vector3(rock < 0 ? right : left, 0, 0);
            return (Vector3.up * height + pivot - Quaternion.Euler(0, 0, rock) * pivot, rock);
        }
    }

    /// <summary>A shock that runs down the tower from each landing, shaking every bay a moment after the one above.</summary>
    public sealed class TowerRipple
    {
        const float FloorsPerSecond = 26, Life = 1.1f;
        float age = 99, strength;
        int side;

        public void Hit(float amount, int direction) { age = 0; strength = amount; side = direction; }
        public void Tick(float dt) => age += dt;

        /// <summary>Returns sideways shift, twist in degrees and vertical squash for a bay this many floors down.</summary>
        public (float shift, float roll, float squash) Sample(int floorsFromTop)
        {
            float t = age - floorsFromTop / FloorsPerSecond;
            if (t < 0 || t > Life) return default;
            float envelope = strength * Mathf.Exp(-t * 6.5f) * Mathf.Exp(-floorsFromTop * 0.16f);
            float wave = Mathf.Sin(t * 34);
            return (side * wave * envelope * 0.10f, -side * wave * envelope * 1.1f, Mathf.Cos(t * 24) * envelope * 0.13f);
        }
    }
}
