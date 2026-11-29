using UnityEngine;

namespace ChibiClash
{
    /// <summary>
    /// Startup timing (docs/web-loading-perf.md). Logs "[Startup] menu ready in N ms" once, with
    /// Time.realtimeSinceStartup at the first repaint of the first screen after the loading page: the main menu, or a
    /// first-launch dialog such as the age question. On the web the engine clock starts after the download, so this
    /// line measures the game's own startup; the web page logs the download part ("[Web] ..." lines in the console).
    /// </summary>
    public partial class GameManager
    {
        /// <summary>Time.realtimeSinceStartup (seconds) of the first menu repaint; negative until then.</summary>
        float menuReadyAt = -1f;

        /// <summary>
        /// One-line hook at the top of DrawMenus, after the loading page. Runs on every menu OnGUI pass and returns at
        /// once after the first Repaint, so it costs nothing per frame.
        /// </summary>
        void MarkMenuReady()
        {
            if (menuReadyAt >= 0f) return;
            var e = Event.current;
            if (e == null || e.type != EventType.Repaint) return;
            menuReadyAt = Time.realtimeSinceStartup;
            Debug.Log(StartupTiming.MenuReadyLine(menuReadyAt));
        }
    }

    /// <summary>Text of the startup log line. Pure, so EditMode tests can check it.</summary>
    public static class StartupTiming
    {
        /// <summary>Start of the line. The web page (Assets/WebGLTemplates/ChibiClash) and the load tools look for it.</summary>
        public const string MenuReadyPrefix = "[Startup] menu ready in ";

        /// <summary>"[Startup] menu ready in 1234 ms" for 1.234 s; a negative time counts as 0.</summary>
        /// <param name="seconds">Seconds since the engine started (Time.realtimeSinceStartup).</param>
        public static string MenuReadyLine(float seconds) =>
            MenuReadyPrefix + Mathf.RoundToInt(Mathf.Max(0f, seconds) * 1000f) + " ms";
    }
}
