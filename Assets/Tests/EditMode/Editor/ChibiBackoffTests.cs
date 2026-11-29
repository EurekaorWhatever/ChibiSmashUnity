using System;
using System.Collections.Generic;
using ChibiClash.Netcode;
using NUnit.Framework;

namespace ChibiClash.Tests
{
    /// <summary>
    /// ChibiBackoff (docs/architecture/netcode/scale-audit-2026-11-29.md): exponential back-off with equal jitter, poll
    /// jitter and the busy-code classifier. Pure functions with an injected random number: deterministic.
    /// </summary>
    public class ChibiBackoffTests
    {
        const float Base = ChibiBackoff.LobbyBaseSeconds, Cap = ChibiBackoff.LobbyCapSeconds;

        /// <summary>Fixed "random" numbers covering both ends and the middle (no RNG: same result every run).</summary>
        static readonly double[] Randoms = { 0.0, 0.1, 0.25, 0.5, 0.75, 0.9, 1.0 };

        [Test]
        public void Delay_FirstRetry_IsBetweenHalfAndFullBase()
        {
            Assert.AreEqual(Base * 0.5f, ChibiBackoff.Delay(0, Base, Cap, 0.0), 1e-4f);
            Assert.AreEqual(Base, ChibiBackoff.Delay(0, Base, Cap, 1.0), 1e-4f);
            Assert.AreEqual(Base * 0.75f, ChibiBackoff.Delay(0, Base, Cap, 0.5), 1e-4f);
        }

        [Test]
        public void Delay_WindowDoublesEachAttempt_UntilTheCap()
        {
            float prev = 0f;
            for (int n = 0; n < 10; n++)
            {
                float max = ChibiBackoff.Delay(n, Base, Cap, 1.0);
                float expected = Math.Min(Cap, Base * (float)Math.Pow(2, n));
                Assert.AreEqual(expected, max, 1e-3f, "attempt " + n);
                Assert.GreaterOrEqual(max, prev, "never shorter than the previous window");
                prev = max;
            }
            Assert.AreEqual(Cap, ChibiBackoff.Delay(30, Base, Cap, 1.0), 1e-3f);
            Assert.AreEqual(Cap, ChibiBackoff.Delay(int.MaxValue, Base, Cap, 1.0), 1e-3f, "huge attempt counts are clamped");
        }

        [Test]
        public void Delay_AlwaysInsideHalfWindowToWindow()
        {
            for (int n = 0; n < 12; n++)
            {
                float window = Math.Min(Cap, Base * (float)Math.Pow(2, n));
                foreach (double r in Randoms)
                {
                    float d = ChibiBackoff.Delay(n, Base, Cap, r);
                    Assert.GreaterOrEqual(d, window * 0.5f - 1e-4f, "n=" + n + " r=" + r);
                    Assert.LessOrEqual(d, window + 1e-4f, "n=" + n + " r=" + r);
                }
            }
        }

        [Test]
        public void Delay_SpreadsClients_DifferentRandomsGiveDifferentDelays()
        {
            var seen = new HashSet<float>();
            foreach (double r in Randoms) seen.Add(ChibiBackoff.Delay(2, Base, Cap, r));
            Assert.AreEqual(Randoms.Length, seen.Count, "no two clients with different randoms retry in the same instant");
        }

        [Test]
        public void Delay_IsDeterministic_ForTheSameInputs()
        {
            Assert.AreEqual(ChibiBackoff.Delay(3, Base, Cap, 0.37), ChibiBackoff.Delay(3, Base, Cap, 0.37));
        }

        [Test]
        public void Delay_ClampsBadInputs()
        {
            Assert.AreEqual(ChibiBackoff.Delay(0, Base, Cap, 0.0), ChibiBackoff.Delay(-5, Base, Cap, 0.0), "negative attempt = first");
            Assert.AreEqual(Base * 0.5f, ChibiBackoff.Delay(0, Base, Cap, -3.0), 1e-4f, "random below 0 clamps to 0");
            Assert.AreEqual(Base, ChibiBackoff.Delay(0, Base, Cap, 7.0), 1e-4f, "random above 1 clamps to 1");
            Assert.AreEqual(Base * 0.75f, ChibiBackoff.Delay(0, Base, Cap, double.NaN), 1e-4f, "NaN acts as the middle");
            Assert.Throws<ArgumentOutOfRangeException>(() => ChibiBackoff.Delay(0, 0f, Cap, 0.5));
            Assert.Throws<ArgumentOutOfRangeException>(() => ChibiBackoff.Delay(0, 10f, 5f, 0.5));
        }

        [Test]
        public void Policies_AreOrderedAndBounded()
        {
            Assert.Greater(ChibiBackoff.LobbyCapSeconds, ChibiBackoff.LobbyBaseSeconds);
            Assert.Greater(ChibiBackoff.RoomPollCapSeconds, ChibiBackoff.RoomPollBaseSeconds);
            Assert.Greater(ChibiBackoff.BusyCapSeconds, ChibiBackoff.BusyBaseSeconds);
            // A full quick-match busy sequence ends in minutes, not forever (worst case: every wait at its maximum).
            float total = 0f;
            for (int n = 0; n < ChibiBackoff.MaxBusyRetries; n++)
                total += ChibiBackoff.Delay(n, ChibiBackoff.BusyBaseSeconds, ChibiBackoff.BusyCapSeconds, 1.0);
            Assert.LessOrEqual(total, 300f, "the busy retries give up within 5 minutes");
            Assert.Greater(ChibiBackoff.SignInTimeoutSeconds, 0f);
        }

        [Test]
        public void Jitter_StaysWithinSpread_AndMiddleIsExact()
        {
            Assert.AreEqual(2f, ChibiBackoff.Jitter(2f, ChibiBackoff.PollSpread, 0.5), 1e-5f);
            Assert.AreEqual(2f * (1f - ChibiBackoff.PollSpread), ChibiBackoff.Jitter(2f, ChibiBackoff.PollSpread, 0.0), 1e-5f);
            Assert.AreEqual(2f * (1f + ChibiBackoff.PollSpread), ChibiBackoff.Jitter(2f, ChibiBackoff.PollSpread, 1.0), 1e-5f);
            foreach (double r in Randoms)
            {
                float j = ChibiBackoff.Jitter(2f, ChibiBackoff.PollSpread, r);
                Assert.GreaterOrEqual(j, 1.7f - 1e-4f);
                Assert.LessOrEqual(j, 2.3f + 1e-4f);
            }
            Assert.AreEqual(0.2f, ChibiBackoff.Jitter(2f, 5f, 0.0), 1e-5f, "spread is clamped to 0.9: never zero or negative");
            Assert.AreEqual(2f, ChibiBackoff.Jitter(2f, -1f, 0.0), 1e-5f, "negative spread = none");
        }

        [Test]
        public void IsBusyCode_KnowsBusyFromWrongRequest()
        {
            // Busy: Lobby (16xxx), Relay (15xxx) and plain HTTP.
            foreach (int code in new[] { 16429, 15429, 429, 16500, 16502, 16503, 16504, 15503, 16408, 15408, 16998, 15998, 15010 })
                Assert.IsTrue(ChibiBackoff.IsBusyCode(code), code.ToString());
            // Not busy: not found, full, bad code, forbidden, region not found, unknown.
            foreach (int code in new[] { 16004, 16404, 16403, 16400, 15007, 15009, 15404, 15999, 0 })
                Assert.IsFalse(ChibiBackoff.IsBusyCode(code), code.ToString());
        }

        [Test]
        public void IsRateLimitCode_OnlyFor429()
        {
            Assert.IsTrue(ChibiBackoff.IsRateLimitCode(16429));
            Assert.IsTrue(ChibiBackoff.IsRateLimitCode(15429));
            Assert.IsFalse(ChibiBackoff.IsRateLimitCode(16503));
        }

        [Test]
        public void ShownSeconds_RoundsUp_AndIsAtLeastOne()
        {
            Assert.AreEqual(1, ChibiBackoff.ShownSeconds(0f));
            Assert.AreEqual(1, ChibiBackoff.ShownSeconds(0.2f));
            Assert.AreEqual(5, ChibiBackoff.ShownSeconds(4.01f));
            Assert.AreEqual(4, ChibiBackoff.ShownSeconds(4f));
        }
    }
}
