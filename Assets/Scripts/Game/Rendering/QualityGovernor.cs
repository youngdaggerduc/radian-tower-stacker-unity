using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;

namespace Radian
{
    /// <summary>
    /// Holds the frame rate on slower machines. If the graphics card can't keep up it steps effects and resolution
    /// down, one level at a time. F10 picks a level by hand and turns the automatic part off.
    /// </summary>
    public sealed class QualityGovernor : MonoBehaviour
    {
        public static readonly string[] Names = { "Ultra", "High", "Medium", "Fast" };
        const float TargetMs = 1000f / 60;

        public int Level { get; private set; }
        public bool Automatic = true;
        /// <summary>Raised when the player changes the level, with its name.</summary>
        public System.Action<string> Chosen;

        readonly FrameTiming[] timing = new FrameTiming[1];
        float slow, settle = 6;

        void Start() => Apply(0);

        public void Apply(int level)
        {
            Level = Mathf.Clamp(level, 0, Names.Length - 1);
            RenderQuality.ReflectionSteps = new[] { 48, 28, 16, 0 }[Level];
            RenderQuality.VolumetricSteps = new[] { 20, 12, 8, 0 }[Level];
            // Changing the asset in the editor would leave the project modified.
            if (!Application.isEditor && UniversalRenderPipeline.asset)
                UniversalRenderPipeline.asset.renderScale = new[] { 1f, 1f, 0.8f, 0.67f }[Level];
            settle = 4;
            slow = 0;
        }

        void Update()
        {
            if (!Booth.On && Keyboard.current != null && Keyboard.current.f10Key.wasPressedThisFrame)
            {
                Automatic = false;
                Apply((Level + 1) % Names.Length);
                Chosen?.Invoke(Names[Level]);
            }
            if (!Automatic || !Application.isFocused) return;
            float dt = Time.unscaledDeltaTime;
            if ((settle -= dt) > 0) return;
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, timing) == 0) return;
            // Only the graphics card's own time counts: a slow processor or a brief hitch isn't helped by less detail.
            bool struggling = timing[0].gpuFrameTime > TargetMs * 0.95f;
            slow = Mathf.Max(0, slow + (struggling ? dt : -dt * 2));
            if (slow > 2 && Level < Names.Length - 1) Apply(Level + 1);
        }
    }
}
