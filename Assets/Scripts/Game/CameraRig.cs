using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Radian
{
    [RequireComponent(typeof(Camera))]
    public sealed class CameraRig : MonoBehaviour
    {
        const float Distance = 30f, Rise = 4.8f;
        Camera cam;
        float lookY = 4, distance = Distance * 1.2f, shake, punch, panX;

        /// <summary>Fixed viewpoint for automated close-ups; null in normal play.</summary>
        public (Vector3 from, Vector3 to)? Override;

        void Awake() => cam = GetComponent<Camera>();

        public void Shake(float amount) => shake = Mathf.Max(shake, amount);
        public void Punch(float amount) => punch = Mathf.Max(punch, amount);

        public void Snap(float height) { lookY = height + 4.8f; shake = punch = 0; Cut(); }

        /// <summary>Tells temporal effects that the view jumped, so nothing smears across the cut.</summary>
        public void Cut() => cam.GetUniversalAdditionalCameraData().resetHistory = true;

        // Narrow and portrait screens pull back so the swing always fits.
        float AspectScale => Mathf.Clamp(16f / 9f / cam.aspect, 0.9f, 2.4f);

        /// <summary>Half the world width visible at the tower, for keeping the swing on screen.</summary>
        public float HalfWidth => Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * cam.aspect * Distance * AspectScale * 0.94f;

        /// <param name="offsetX">Shifts the tower sideways on screen; the title uses it to clear the menu.</param>
        /// <param name="fallingY">Average height of the wreckage once the tower is coming down.</param>
        /// <param name="danger">0 to 1: a fine tremble as the tower nears its limit.</param>
        public void Tick(float height, bool gameOver, float fallingY, float offsetX, float danger, float dt)
        {
            // In a collapse, pull well back and ride down with the wreckage.
            float goalY = gameOver ? Mathf.Max(6, Mathf.Min(height - 6, fallingY + 3)) : height + 4.8f;
            float goalDistance = Distance * AspectScale * (gameOver ? 1.75f : 1f);
            float k = 1 - Mathf.Exp(-(gameOver ? 2.6f : 5f) * dt);
            lookY = Mathf.Lerp(lookY, goalY, k);
            distance = Mathf.Lerp(distance, goalDistance, k);
            panX = Mathf.Lerp(panX, offsetX, k);
            punch = Mathf.Max(0, punch - dt * 4);
            shake = Mathf.Max(0, shake - dt * 2.6f);

            if (Override is var (from, to))
            {
                transform.position = from;
                transform.rotation = Quaternion.LookRotation(to - from);
                return;
            }

            var jitter = (Vector3)Random.insideUnitCircle * (shake * 0.35f + danger * danger * 0.035f);
            var pos = new Vector3(panX, lookY + Rise, -(distance - punch * 1.5f));
            transform.position = pos + jitter;
            transform.rotation = Quaternion.LookRotation(new Vector3(panX, lookY, 0) - pos);
        }
    }
}
