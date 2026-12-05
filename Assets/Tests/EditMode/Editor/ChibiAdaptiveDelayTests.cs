using NUnit.Framework;
using ChibiClash.Netcode;

namespace ChibiClash.Tests
{
    /// <summary>Protocol 8: the host pings the joiner during the handshake and both sides agree on the measured delay.</summary>
    public class ChibiAdaptiveDelayTests
    {
        const uint Seed = 0xADA7;

        static (ChibiOnlineMatch host, ChibiOnlineMatch join) Run(int latency, int jitter, int loss)
        {
            var link = new ChibiLoopbackLink(latency, jitter, loss);
            var host = ChibiOnlineMatch.Host(link.A, new ChibiScriptedInputSource(n => default), FighterClass.Melee, 0, 3, Seed,
                                             ChibiRollbackSettings.Default, adaptiveDelay: true);
            var join = ChibiOnlineMatch.Join(link.B, new ChibiScriptedInputSource(n => default), FighterClass.Heavy, 0);
            for (int t = 0; t < 900 && !(host.Phase == ChibiOnlinePhase.Playing && join.Phase == ChibiOnlinePhase.Playing); t++)
            {
                link.Advance(); host.Tick(); join.Tick();
            }
            return (host, join);
        }

        [Test]
        public void FastLink_GetsLessDelayThanSlowLink_AndBothSidesAgree()
        {
            var fast = Run(latency: 0, jitter: 0, loss: 0);
            var slow = Run(latency: 4, jitter: 0, loss: 0);

            Assert.AreEqual(ChibiOnlinePhase.Playing, fast.join.Phase);
            Assert.AreEqual(ChibiOnlinePhase.Playing, slow.join.Phase);
            int fastDelay = fast.host.Handshake.Settings.InputDelay, slowDelay = slow.host.Handshake.Settings.InputDelay;
            Assert.AreEqual(fastDelay, fast.join.Handshake.Settings.InputDelay, "the joiner plays with the host's choice");
            Assert.AreEqual(slowDelay, slow.join.Handshake.Settings.InputDelay);
            Assert.AreEqual(fast.host.Handshake.MatchHash, fast.join.Handshake.MatchHash);
            Assert.Less(fastDelay, slowDelay, "a faster link gets a snappier delay");
            Assert.GreaterOrEqual(fastDelay, ChibiDelayPicker.MinDelay);
        }

        [Test]
        public void LossyJitteryLink_StillAgrees()
        {
            var r = Run(latency: 3, jitter: 2, loss: 30);
            Assert.AreEqual(ChibiOnlinePhase.Playing, r.host.Phase);
            Assert.AreEqual(ChibiOnlinePhase.Playing, r.join.Phase);
            Assert.AreEqual(r.host.Handshake.MatchHash, r.join.Handshake.MatchHash);
        }
    }
}
