using ChibiClash.EditorTools;
using NUnit.Framework;

namespace ChibiClash.Tests
{
    /// <summary>
    /// Web loading work (docs/web-loading-perf.md): the startup log line the web page and the load tools look for, and
    /// the public-safe asset paths written to build-info.txt (published next to index.html).
    /// </summary>
    public class WebLoadingPerfTests
    {
        [Test]
        public void MenuReadyLine_Seconds_RoundedToMilliseconds()
        {
            Assert.AreEqual("[Startup] menu ready in 1235 ms", StartupTiming.MenuReadyLine(1.2346f));
        }

        [Test]
        public void MenuReadyLine_NegativeTime_CountsAsZero()
        {
            Assert.AreEqual("[Startup] menu ready in 0 ms", StartupTiming.MenuReadyLine(-1f));
        }

        [Test]
        public void MenuReadyPrefix_MatchesTheWebPageHook()
        {
            // Assets/WebGLTemplates/ChibiClash/index.html (window.dump) matches lines starting with this text.
            StringAssert.StartsWith("[Startup] menu ready", StartupTiming.MenuReadyPrefix);
            StringAssert.StartsWith(StartupTiming.MenuReadyPrefix, StartupTiming.MenuReadyLine(2f));
        }

        [TestCase("Assets\\ChibiClash\\Resources\\Fonts\\Hans\\Font.otf", "Assets/ChibiClash/Resources/Fonts/Hans/Font.otf")]
        [TestCase("Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader", "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader")]
        [TestCase("Resources/unity_builtin_extra", "Resources/unity_builtin_extra")]
        public void PublicPath_ProjectPath_KeptAsIs(string path, string expected)
        {
            Assert.AreEqual(expected, WebBuildPerf.PublicPath(path));
        }

        [TestCase("C:/Users/someone/Project/a.png")]
        [TestCase("D:\\build\\a.png")]
        [TestCase("/home/runner/work/a.png")]
        [TestCase("../outside/a.png")]
        [TestCase("~/a.png")]
        public void PublicPath_MachinePath_ReducedToFileName(string path)
        {
            Assert.AreEqual("(outside the project) a.png", WebBuildPerf.PublicPath(path));
        }

        [Test]
        public void PublicPath_NoPath_IsBuiltIn()
        {
            Assert.AreEqual("(built-in)", WebBuildPerf.PublicPath(null));
            Assert.AreEqual("(built-in)", WebBuildPerf.PublicPath(""));
        }
    }
}
