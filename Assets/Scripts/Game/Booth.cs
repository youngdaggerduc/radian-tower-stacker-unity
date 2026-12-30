using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Radian
{
    /// <summary>
    /// Unattended use at a conference, switched on with "-booth" (Start Booth.cmd passes it and restarts the game
    /// if it stops). Visitors can't close the game or change its graphics; staff leave with Ctrl+Shift+Q.
    /// </summary>
    public static class Booth
    {
        /// <summary>Tells Start Booth.cmd that staff closed the game on purpose.</summary>
        const int StaffExit = 42;
        public static readonly bool On = Array.IndexOf(Environment.GetCommandLineArgs(), "-booth") >= 0;
        static bool leaving;
        static float still, behind;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Init()
        {
            if (!On) return;
            Application.wantsToQuit += () => leaving;
            // Keep the display awake while nobody is playing.
            if (Application.platform == RuntimePlatform.WindowsPlayer) SetThreadExecutionState(0x80000003);
        }

        public static void Quit(int code) { leaving = true; Application.Quit(code); }

        /// <summary>The game opens full screen every time, whatever size its window was last left at.</summary>
        public static void FillScreen()
        {
            if (Application.isEditor || Array.IndexOf(Environment.GetCommandLineArgs(), "-screen-fullscreen") >= 0) return;
            Screen.SetResolution(Display.main.systemWidth, Display.main.systemHeight, FullScreenMode.FullScreenWindow);
        }

        public static void Tick()
        {
            if (!On) return;
            var kb = Keyboard.current;
            if (kb != null && kb.ctrlKey.isPressed && kb.shiftKey.isPressed && kb.qKey.wasPressedThisFrame) Quit(StaffExit);
            // An arrow parked in the middle of a touch screen looks like a mistake.
            bool moved = Mouse.current != null && Mouse.current.delta.ReadValue().sqrMagnitude > 0;
            still = moved ? 0 : still + Time.unscaledDeltaTime;
            Cursor.visible = still < 3;
            // After a restart, or a pop-up, Windows can leave the game behind another window where keys don't reach it.
            if ((behind += Time.unscaledDeltaTime) > 2) { behind = 0; ComeToFront(); }
        }

        static void ComeToFront()
        {
            if (Application.platform != RuntimePlatform.WindowsPlayer || Leaderboard.Folder != null) return;   // not during automated checks
            var window = FindWindow("UnityWndClass", Application.productName);
            // Ask Windows: Unity believes it has focus when it was started in the background.
            bool minimised = IsIconic(window);
            if (window == IntPtr.Zero || window == GetForegroundWindow() && !minimised) return;
            // Windows refuses this from a program in the background unless a key was just pressed, so tap ALT.
            keybd_event(0x12, 0, 0, UIntPtr.Zero);
            keybd_event(0x12, 0, 2, UIntPtr.Zero);
            if (minimised) ShowWindow(window, 9);   // restore
            Debug.Log("BOOTH was behind another window; brought to the front: " + SetForegroundWindow(window));
        }

        [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string kind, string title);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int how);
        [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    }
}
