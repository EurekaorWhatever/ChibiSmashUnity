using System;

namespace ChibiClash.Netcode
{
    /// <summary>
    /// Averaged, two-sided rollback time sync (GGPO-style; closes rollback-gap-report 2.7).
    /// Each send, the peer adds its lead over the others (in half frames: local minus remote frame advantage).
    /// The dilation follows the average of the last <see cref="Window"/> samples, so one late packet no longer makes
    /// the speed flicker, and a peer that is BEHIND now speeds up (dilation below 1) instead of waiting for the
    /// leader to stall at MaxPrediction. Wall-clock pacing only: it never touches sim state, so determinism holds.
    /// Pure C#, Unity-free; ChibiTimeSyncTests.
    /// </summary>
    /// <example><code>
    /// var sync = new ChibiTimeSync();
    /// sync.Add(localAdv - remoteAdv);   // every send
    /// float dil = sync.Dilation;        // &gt; 1 = ticks last longer (slow down), &lt; 1 = catch up
    /// </code></example>
    public sealed class ChibiTimeSync
    {
        /// <summary>Samples averaged (about half a second of sends at 60 Hz).</summary>
        public const int Window = 32;
        /// <summary>Average leads under this many frames are ignored (no hunting around zero).</summary>
        public const float DeadBandFrames = 0.5f;
        /// <summary>Dilation change per frame of average lead.</summary>
        public const float PerFrame = 0.02f;
        /// <summary>Fastest catch-up (4 % faster) and strongest slow-down (6 % slower): too small to see.</summary>
        public const float MinDilation = 0.96f, MaxDilation = 1.06f;

        readonly int[] _ring = new int[Window];
        int _count, _next, _sum;

        /// <summary>Average lead in frames over the window (positive = this peer is ahead).</summary>
        public float AverageLeadFrames => _count == 0 ? 0f : _sum / (2f * _count);

        /// <summary>Tick length multiplier for <see cref="ChibiTickClock.Run"/>.</summary>
        public float Dilation
        {
            get
            {
                float lead = AverageLeadFrames;
                if (Math.Abs(lead) < DeadBandFrames) return 1f;
                float d = 1f + lead * PerFrame;
                return d < MinDilation ? MinDilation : d > MaxDilation ? MaxDilation : d;
            }
        }

        /// <summary>Add one sample: local minus remote frame advantage (twice the true lead). Clamped to +-16.</summary>
        public void Add(int leadTimesTwo)
        {
            if (leadTimesTwo > 16) leadTimesTwo = 16; else if (leadTimesTwo < -16) leadTimesTwo = -16;
            if (_count == Window) _sum -= _ring[_next]; else _count++;
            _ring[_next] = leadTimesTwo;
            _sum += leadTimesTwo;
            _next = (_next + 1) % Window;
        }

        /// <summary>Forget all samples (new match).</summary>
        public void Reset() { Array.Clear(_ring, 0, Window); _count = _next = _sum = 0; }
    }
}
