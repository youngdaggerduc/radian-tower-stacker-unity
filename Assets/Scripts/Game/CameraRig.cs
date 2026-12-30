using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Radian
{
    [RequireComponent(typeof(Camera))]
    public sealed class CameraRig : MonoBehaviour
    {
        const float Distance = 30f, Rise = 4.8f;
        Camera cam;
        float lookY = 4, distance = Distance * 1.2f, shake, punch, panX, drift;
        Vector3 swoopFrom;
        Quaternion swoopTurn;
        float swoopAge = 9, swoopTime = 1;

        /// <summary>Fixed viewpoint for automated close-ups; null in normal play.</summary>
        public (Vector3 from, Vector3 to)? Override;
        /// <summary>Viewpoint of the replay. Impacts still shake it.</summary>
        public (Vector3 from, Vector3 to)? Film;

        Volume steady;
        int steadyFrames;

        void Awake()
        {
            cam = GetComponent<Camera>();
            steady = new GameObject("No blur").AddComponent<Volume>();
            steady.isGlobal = true; steady.priority = 100; steady.weight = 0;
            steady.profile = ScriptableObject.CreateInstance<VolumeProfile>();
            steady.profile.Add<MotionBlur>().intensity.Override(0);
        }

        void LateUpdate() { if (steadyFrames > 0 && --steadyFrames == 0) steady.weight = 0; }

        public void Shake(float amount) => shake = Mathf.Max(shake, amount);
        public void Punch(float amount) => punch = Mathf.Max(punch, amount);

        public void Snap(float height) { lookY = height + 4.8f; shake = punch = 0; swoopAge = swoopTime; Cut(); }

        /// <summary>Tells temporal effects that the view jumped, so nothing smears across the cut.</summary>
        public void Cut()
        {
            cam.GetUniversalAdditionalCameraData().resetHistory = true;
            steady.weight = 1;
            steadyFrames = 3;   // this one and the next two
        }

        // Narrow and portrait screens pull back so the swing always fits.
        public float AspectScale => Mathf.Clamp(16f / 9f / cam.aspect, 0.9f, 2.4f);

        /// <summary>Half the world width visible at the tower, for keeping the swing on screen.</summary>
        public float HalfWidth => Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * cam.aspect * Distance * AspectScale * 0.94f;

        /// <summary>Flies in from a viewpoint to wherever the camera belongs.</summary>
        public void Swoop(Vector3 from, Vector3 lookAt, float seconds)
        {
            swoopFrom = from; swoopTurn = Quaternion.LookRotation(lookAt - from);
            swoopTime = seconds; swoopAge = 0;
            Cut();
        }

        /// <summary>Down out of the sky to the foot of a new tower.</summary>
        public void SwoopToSite() => Swoop(new Vector3(-24, 30, -46) * Mathf.Sqrt(AspectScale), new Vector3(2, 6, 0), 1.15f);

        /// <summary>Points the replay's camera, at once, so the first frame is already right.</summary>
        public void Shoot(Vector3 from, Vector3 to, bool cut)
        {
            Film = (from, to);
            Look(from + (Vector3)Random.insideUnitCircle * (shake * 0.35f), to);
            if (cut) Cut();
        }

        /// <summary>From where it is now, without a cut.</summary>
        public void Glide(float seconds)
        {
            swoopFrom = transform.position; swoopTurn = transform.rotation;
            swoopTime = seconds; swoopAge = 0;
        }

        /// <param name="offsetX">Shifts the tower sideways on screen; the title uses it to clear the menu.</param>
        /// <param name="fallingY">Average height of the wreckage once the tower is coming down.</param>
        /// <param name="danger">0 to 1: a fine tremble as the tower nears its limit.</param>
        /// <param name="wander">How far the camera drifts from side to side when nobody is playing.</param>
        public void Tick(float height, bool gameOver, float fallingY, float offsetX, float danger, float wander, float dt)
        {
            // In a collapse, pull well back and ride down with the wreckage.
            float goalY = gameOver ? Mathf.Max(6, Mathf.Min(height - 6, fallingY + 3)) : height + 4.8f;
            float goalDistance = Distance * AspectScale * (gameOver ? 1.75f : 1f);
            float k = 1 - Mathf.Exp(-(gameOver ? 2.6f : 5f) * dt);
            lookY = Mathf.Lerp(lookY, goalY, k);
            distance = Mathf.Lerp(distance, goalDistance, k);
            panX = Mathf.Lerp(panX, offsetX, k);
            drift = Mathf.Lerp(drift, wander, 1 - Mathf.Exp(-1.2f * dt));
            punch = Mathf.Max(0, punch - dt * 4);
            shake = Mathf.Max(0, shake - dt * 2.6f);
            swoopAge += dt;

            if (Override is var (at, to)) { Look(at, to); return; }
            var jitter = (Vector3)Random.insideUnitCircle * (shake * 0.35f + danger * danger * 0.035f);
            if (Film is var (filmAt, filmTo)) { Look(filmAt + jitter, filmTo); return; }

            var look = new Vector3(panX, lookY, 0);
            var side = new Vector3(Mathf.Sin(Time.time * 0.21f) * 5, Mathf.Sin(Time.time * 0.16f + 1) * 1.6f, 0) * drift;
            var pos = new Vector3(panX, lookY + Rise, -(distance - punch * 1.5f)) + side;
            var turn = Quaternion.LookRotation(look - pos);
            if (swoopAge < swoopTime)
            {
                float t = swoopAge / swoopTime, e = 1 - Mathf.Pow(1 - t, 3);
                e = Mathf.Lerp(t * t * (3 - 2 * t), e, 0.6f);
                pos = Vector3.Lerp(swoopFrom, pos, e);
                turn = Quaternion.Slerp(swoopTurn, turn, e);
            }
            transform.SetPositionAndRotation(pos + jitter, turn);
        }

        void Look(Vector3 from, Vector3 to) => transform.SetPositionAndRotation(from, Quaternion.LookRotation(to - from));
    }
}
