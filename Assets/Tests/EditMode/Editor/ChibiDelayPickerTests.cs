using NUnit.Framework;
using ChibiClash.Netcode;

namespace ChibiClash.Tests
{
    /// <summary>ChibiDelayPicker (protocol 8 adaptive input delay) and the Ping / Pong codec.</summary>
    public class ChibiDelayPickerTests
    {
        static ChibiDelayPicker With(params int[] rtts)
        {
            var p = new ChibiDelayPicker();
            foreach (int r in rtts) p.Add(r);
            return p;
        }

        [Test]
        public void NoSamples_UsesFallback()
        {
            Assert.AreEqual(2, new ChibiDelayPicker().Pick(2, 2, 8));
        }

        [TestCase(0, 1)]    // same machine / LAN: one frame
        [TestCase(1, 1)]    // ~17 ms
        [TestCase(3, 2)]    // ~50 ms
        [TestCase(5, 3)]    // ~83 ms
        [TestCase(7, 4)]    // ~117 ms
        [TestCase(20, 4)]   // very far: capped, rollback does the rest
        public void SteadyLink_DelayIsAboutHalfTheRoundTrip(int rtt, int expected)
        {
            Assert.AreEqual(expected, With(rtt, rtt, rtt, rtt, rtt, rtt).Pick(2, 2, 8));
        }

        [Test]
        public void JitteryLink_AddsOneFrame()
        {
            var p = With(3, 3, 3, 3, 3, 7);
            Assert.AreEqual(3, p.MedianRtt);
            Assert.AreEqual(4, p.Jitter);
            Assert.AreEqual(3, p.Pick(2, 2, 8));
        }

        [Test]
        public void Group_AddsOneFrame_AndSlowestLinkDecides()
        {
            var links = new ChibiDelayPicker[4];
            links[1] = With(1, 1, 1, 1, 1, 1);
            links[2] = With(5, 5, 5, 5, 5, 5);
            links[3] = new ChibiDelayPicker();   // nothing came back from this one
            Assert.AreEqual(4, ChibiDelayPicker.PickWorst(links, 1, 4, 4, 3, 10));
        }

        [Test]
        public void Delay_StaysBelowMaxPrediction()
        {
            Assert.AreEqual(2, With(20, 20, 20, 20, 20, 20).Pick(2, 2, 3));
        }

        [Test]
        public void PingPong_RoundTripThroughTheCodec()
        {
            foreach (var type in new[] { ChibiControlType.Ping, ChibiControlType.Pong })
            {
                var tx = new BitBuffer(ChibiControlCodec.MaxBytes);
                ChibiControlCodec.Write(tx, new ChibiControlMessage { Type = type, Stamp = 0xBEEF });
                var rx = new BitBuffer(ChibiControlCodec.MaxBytes);
                rx.LoadFrom(tx.Bytes, tx.ByteLength);
                var m = new ChibiControlMessage();
                Assert.IsTrue(ChibiControlCodec.TryRead(rx, m));
                Assert.AreEqual(type, m.Type);
                Assert.AreEqual(0xBEEF, m.Stamp);
            }
        }
    }
}
