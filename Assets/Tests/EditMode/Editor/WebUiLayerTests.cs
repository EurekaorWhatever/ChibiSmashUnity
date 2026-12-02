using NUnit.Framework;
using UnityEngine;

namespace ChibiClash.Tests
{
    /// <summary>
    /// Web UI colour layer (user report 2026-12-02): it must never touch the editor / Windows picture, and the web build
    /// must find its shader. The colours themselves are checked in a WebGL build (docs/web-ui-colours.md).
    /// </summary>
    public class WebUiLayerTests
    {
        [Test]
        public void WebUiLayer_OutsideTheBrowser_IsOff()
        {
            Assert.IsFalse(WebUiLayer.Active);
            Assert.IsFalse(WebUiLayer.Picture(new Rect(0f, 0f, 8f, 8f), Texture2D.whiteTexture, new Rect(0f, 0f, 1f, 1f), Color.white));
        }

        [Test]
        public void WebUiLayer_Shader_IsInResourcesWithThreePasses()
        {
            var sh = Resources.Load<Shader>(WebUiLayer.ShaderPath);
            Assert.IsNotNull(sh);
            Assert.IsTrue(sh.isSupported);
            Assert.AreEqual(3, sh.passCount);
        }
    }
}
