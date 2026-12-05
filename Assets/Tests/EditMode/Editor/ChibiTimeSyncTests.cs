using NUnit.Framework;
using ChibiClash.Netcode;

namespace ChibiClash.Tests
{
    /// <summary>ChibiTimeSync (averaged two-sided time sync) and ChibiTickClock online catch-up.</summary>
    public class ChibiTimeSyncTests
    {
        [Test]
        public void TimeSync_NoSamples_RunsAtNormalSpeed()
        {
            Assert.AreEqual(1f, new ChibiTimeSync().Dilation);
        }

        [Test]
        public void TimeSync_SteadyLead_SlowsDown()
        {
            var s = new ChibiTimeSync();
            for (int i = 0; i < ChibiTimeSync.Window; i++) s.Add(4);   // 2 frames ahead
            Assert.AreEqual(1.04f, s.Dilation, 1e-5f);
        }

        [Test]
        public void TimeSync_SteadyBehind_SpeedsUp()
        {
            var s = new ChibiTimeSync();
            for (int i = 0; i < ChibiTimeSync.Window; i++) s.Add(-2);   // 1 frame behind
            Assert.AreEqual(0.98f, s.Dilation, 1e-5f);
        }

        [Test]
        public void TimeSync_OneJitterySample_StaysInDeadBand()
        {
            var s = new ChibiTimeSync();
            for (int i = 0; i < ChibiTimeSync.Window - 1; i++) s.Add(0);
            s.Add(16);   // one very late packet: average lead 0.25 frames
            Assert.AreEqual(1f, s.Dilation);
        }

        [Test]
        public void TimeSync_HugeLead_IsClamped()
        {
            var s = new ChibiTimeSync();
            for (int i = 0; i < ChibiTimeSync.Window; i++) s.Add(1000);
            Assert.AreEqual(ChibiTimeSync.MaxDilation, s.Dilation);
            for (int i = 0; i < ChibiTimeSync.Window; i++) s.Add(-1000);
            Assert.AreEqual(ChibiTimeSync.MinDilation, s.Dilation);
        }

        [Test]
        public void TimeSync_OldSamplesLeaveTheWindow()
        {
            var s = new ChibiTimeSync();
            for (int i = 0; i < ChibiTimeSync.Window; i++) s.Add(8);
            for (int i = 0; i < ChibiTimeSync.Window; i++) s.Add(0);
            Assert.AreEqual(1f, s.Dilation);
            Assert.AreEqual(0f, s.AverageLeadFrames);
        }

        [Test]
        public void Clock_Offline_DropsBacklogAfterHitch()
        {
            var c = new ChibiTickClock();
            int n = c.Advance(ChibiTickClock.TickSeconds * 10.5f, 1f);
            Assert.AreEqual(ChibiTickClock.MaxTicksPerRenderFrame, n);
            Assert.AreEqual(0, c.Advance(0f, 1f));
        }

        [Test]
        public void Clock_Online_CatchesUpAfterHitch()
        {
            var c = new ChibiTickClock(ChibiTickClock.OnlineBacklogTicks);
            int first = c.Advance(ChibiTickClock.TickSeconds * 10.5f, 1f);
            int second = c.Advance(0f, 1f);
            Assert.AreEqual(5, first);
            Assert.AreEqual(5, second);   // the rest of the hitch runs next frame
        }

        [Test]
        public void Clock_Online_BacklogIsCapped()
        {
            var c = new ChibiTickClock(ChibiTickClock.OnlineBacklogTicks);
            int total = c.Advance(ChibiTickClock.TickSeconds * 100.5f, 1f);
            for (int i = 0; i < 10; i++) total += c.Advance(0f, 1f);
            int max = ChibiTickClock.MaxTicksPerRenderFrame + ChibiTickClock.OnlineBacklogTicks;
            Assert.That(total, Is.InRange(max - 1, max));   // float subtraction may leave the last tick a hair short
        }
    }
}
