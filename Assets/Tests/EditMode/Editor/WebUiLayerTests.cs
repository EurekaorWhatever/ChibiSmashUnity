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

        /// <summary>Regression (live site, 2026-12-02): the GPU decodes text colours, so the layer must get them encoded.</summary>
        [Test]
        public void EncodeText_DecodedAgain_IsTheSameColour()
        {
            var c = new Color(245f / 255f, 52f / 255f, 77f / 255f, 0.5f);
            var e = WebUiLayer.EncodeText(c);
            Assert.AreEqual(c.r, Mathf.GammaToLinearSpace(e.r), 0.002f);
            Assert.AreEqual(c.g, Mathf.GammaToLinearSpace(e.g), 0.002f);
            Assert.AreEqual(c.b, Mathf.GammaToLinearSpace(e.b), 0.002f);
            Assert.AreEqual(0.5f, e.a, 1e-6f);
        }

        [Test]
        public void EncodeRichText_ColourTag_IsEncodedAndTheRestStays()
        {
            Assert.AreEqual("a <color=#FFFFFF80>b</color> <b>c</b>", WebUiLayer.EncodeRichText("a <color=#FFFFFF80>b</color> <b>c</b>"));
            Assert.AreNotEqual("<color=#9AA6BC>b</color>", WebUiLayer.EncodeRichText("<color=#9AA6BC>b</color>"));
        }

        [Test]
        public void TextColor_OutsideTheBrowser_IsUnchanged()
        {
            Assert.AreEqual(Color.red, WebUiLayer.TextColor(Color.red));
            Assert.AreEqual("<color=#9AA6BC>b</color>", WebUiLayer.RichText("<color=#9AA6BC>b</color>"));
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
