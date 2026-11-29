// Story type: Logic (URL switch of the read-only web self-test) -- evidence: automated EditMode unit test -- gate: BLOCKING
using NUnit.Framework;

namespace ChibiClash.Tests
{
    /// <summary>WebSelfTest.IsRequested: only an exact selftest=1 query parameter switches the self-test on.</summary>
    public class WebSelfTestTests
    {
        [TestCase("https://h.github.io/ChibiSmashUnity/?selftest=1")]
        [TestCase("https://h.github.io/ChibiSmashUnity/index.html?selftest=1")]
        [TestCase("https://h.github.io/ChibiSmashUnity/?lang=th&selftest=1")]
        [TestCase("https://h.github.io/ChibiSmashUnity/?selftest=1&lang=th")]
        [TestCase("https://h.github.io/ChibiSmashUnity/?SelfTest=1#top")]
        public void IsRequested_SelftestOne_ReturnsTrue(string url)
        {
            Assert.IsTrue(WebSelfTest.IsRequested(url));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("https://h.github.io/ChibiSmashUnity/")]
        [TestCase("https://h.github.io/ChibiSmashUnity/?selftest=0")]
        [TestCase("https://h.github.io/ChibiSmashUnity/?selftest=10")]
        [TestCase("https://h.github.io/ChibiSmashUnity/?selftest")]
        [TestCase("https://h.github.io/ChibiSmashUnity/?xselftest=1")]
        [TestCase("https://h.github.io/ChibiSmashUnity/#selftest=1")]
        [TestCase("https://h.github.io/selftest=1/")]
        public void IsRequested_OtherUrls_ReturnsFalse(string url)
        {
            Assert.IsFalse(WebSelfTest.IsRequested(url));
        }
    }
}
