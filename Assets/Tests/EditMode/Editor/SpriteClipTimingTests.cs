// Story type: Logic (sheet-pose clip timing) -- evidence: automated EditMode unit test -- gate: BLOCKING
// Source: production/qa/smoothness-audit-2026-11-29.md V2 (squeezed startups never showed the smear drawing at 60 Hz).
using NUnit.Framework;

namespace ChibiClash.Tests
{
    /// <summary>
    /// SpriteClip.PhasedIndex: the strike frame lands on the first active frame, and a startup too short to show every
    /// wind-up drawing at 60 Hz still shows the smear drawn right before the strike. Uses the generator's move layout
    /// (18 drawings, strike 6, recover 12; tools/art/sheet_anims.py) as fixture constants.
    /// </summary>
    public class SpriteClipTimingTests
    {
        const int Count = 18, Strike = 6, Recover = 12;
        const float Tick = 1f / 60f;
        const float Active = 5 * Tick, Recovery = 18 * Tick;

        /// <summary>Indices shown at 60 Hz render frames 1..n of the startup (the view samples after adding dt).</summary>
        static int[] StartupPicks(int startupTicks)
        {
            float startup = startupTicks * Tick;
            var picks = new int[startupTicks - 1];
            for (int k = 1; k < startupTicks; k++)
                picks[k - 1] = SpriteClip.PhasedIndex(k * Tick + 1e-6f, startup, Active, Recovery, Strike, Recover, Count);
            return picks;
        }

        [Test]
        public void SqueezedStartup_FiveTicks_ShowsSmearBeforeStrike()
        {
            // Arrange / Act
            int[] picks = StartupPicks(5);   // 6 drawings in 5 ticks: one has to be dropped

            // Assert: the last startup frame on screen is the smear (Strike - 1), and no frame is the strike early
            Assert.AreEqual(Strike - 1, picks[picks.Length - 1], "smear drawing must be shown right before the strike");
            foreach (int i in picks) Assert.Less(i, Strike, "strike frame shown before the first active frame");
        }

        [Test]
        public void SqueezedStartup_FourTicks_ShowsSmearBeforeStrike()
        {
            // Arrange / Act
            int[] picks = StartupPicks(4);

            // Assert
            CollectionAssert.AreEqual(new[] { 2, 3, Strike - 1 }, picks);
        }

        [Test]
        public void UnsqueezedStartup_FifteenTicks_KeepsFloorTiming()
        {
            // Arrange
            float startup = 15 * Tick;   // 24 drawings/s: every drawing fits, timing must not change

            // Act / Assert: plain floor of t / startup * strike, as before the fix
            for (int k = 0; k < 15; k++)
            {
                float t = k * Tick + 1e-6f;
                int expected = UnityEngine.Mathf.FloorToInt(t / startup * Strike);
                Assert.AreEqual(expected, SpriteClip.PhasedIndex(t, startup, Active, Recovery, Strike, Recover, Count), "tick " + k);
            }
        }

        [Test]
        public void AnyStartup_AtFirstActiveFrame_ShowsStrikeFrame()
        {
            for (int ticks = 1; ticks <= 20; ticks++)
            {
                // Arrange
                float startup = ticks * Tick;

                // Act
                int i = SpriteClip.PhasedIndex(startup, startup, Active, Recovery, Strike, Recover, Count);

                // Assert
                Assert.AreEqual(Strike, i, "startup " + ticks + " ticks");
            }
        }

        [Test]
        public void AfterTheMove_HoldsLastFrame()
        {
            // Arrange
            float startup = 5 * Tick;

            // Act
            int i = SpriteClip.PhasedIndex(startup + Active + Recovery + 1f, startup, Active, Recovery, Strike, Recover, Count);

            // Assert
            Assert.AreEqual(Count - 1, i);
        }

        [Test]
        public void ActiveAndRecovery_SqueezedStartup_UnchangedFloorMapping()
        {
            // Arrange
            float startup = 5 * Tick;
            float tActive = startup + Active * 0.55f, tRecovery = startup + Active + Recovery * 0.55f;

            // Act
            int a = SpriteClip.PhasedIndex(tActive, startup, Active, Recovery, Strike, Recover, Count);
            int r = SpriteClip.PhasedIndex(tRecovery, startup, Active, Recovery, Strike, Recover, Count);

            // Assert: 55 % through each phase = drawing 3 of its 6 (floor of 3.3)
            Assert.AreEqual(Strike + (Recover - Strike) / 2, a);
            Assert.AreEqual(Recover + (Count - Recover) / 2, r);
        }
    }
}
