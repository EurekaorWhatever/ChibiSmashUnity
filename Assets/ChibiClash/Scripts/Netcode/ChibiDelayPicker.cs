using System;

namespace ChibiClash.Netcode
{
    /// <summary>
    /// Adaptive input delay (protocol 8): the host pings each guest during the handshake and picks the match's input
    /// delay from the measured round trip, instead of one fixed delay for every connection. A LAN / same-city link
    /// gets 1 frame (crisp), a 100+ ms link gets more delay so it rolls back fewer frames (smooth). The chosen delay
    /// travels in Start and is part of the match hash, so both sides always agree. Pure C#; ChibiDelayPickerTests.
    /// </summary>
    /// <example><code>
    /// var p = new ChibiDelayPicker();
    /// p.Add(rttTicks);                          // each Pong
    /// int delay = p.Pick(players: 2, fallback: 2, maxPrediction: 8);
    /// </code></example>
    public sealed class ChibiDelayPicker
    {
        /// <summary>Pings the host collects per guest before it decides.</summary>
        public const int Samples = 6;
        /// <summary>Ticks between pings.</summary>
        public const int PingTicks = 2;
        /// <summary>Most ticks the probe may add to the handshake (0.75 s); then whatever arrived is used.</summary>
        public const int MaxProbeTicks = 45;
        /// <summary>Delay range for a 1v1 (groups add one frame: four players share one star host).</summary>
        public const int MinDelay = 1, MaxDelay = 4;

        readonly int[] _rtt = new int[Samples];
        readonly int[] _sorted = new int[Samples];

        /// <summary>Round trips collected so far.</summary>
        public int Count { get; private set; }
        /// <summary>True once <see cref="Samples"/> round trips arrived.</summary>
        public bool Full => Count >= Samples;

        /// <summary>Add one round trip in ticks (negative or huge values are clamped to 0..60).</summary>
        public void Add(int rttTicks)
        {
            if (Full) return;
            _rtt[Count++] = rttTicks < 0 ? 0 : rttTicks > 60 ? 60 : rttTicks;
        }

        /// <summary>Median round trip in ticks (-1 with no samples).</summary>
        public int MedianRtt
        {
            get
            {
                if (Count == 0) return -1;
                Array.Copy(_rtt, _sorted, Count);
                Array.Sort(_sorted, 0, Count);
                return _sorted[Count / 2];
            }
        }

        /// <summary>Spread above the median in ticks (worst sample minus median; 0 with fewer than 2 samples).</summary>
        public int Jitter
        {
            get
            {
                if (Count < 2) return 0;
                int med = MedianRtt, max = 0;
                for (int i = 0; i < Count; i++) if (_rtt[i] > max) max = _rtt[i];
                return max - med;
            }
        }

        /// <summary>
        /// Delay for this link: about half the median round trip (the one-way time), plus one frame for a jittery link,
        /// plus one for a 3-4 player match. <paramref name="fallback"/> when nothing was measured. Never reaches
        /// <paramref name="maxPrediction"/> (the session needs room to predict).
        /// </summary>
        public int Pick(int players, int fallback, int maxPrediction)
        {
            if (Count == 0) return fallback;
            int d = (MedianRtt + 1) / 2;
            if (Jitter >= 3) d++;
            d = d < MinDelay ? MinDelay : d > MaxDelay ? MaxDelay : d;
            if (players > 2) d++;
            int cap = Math.Max(MinDelay, maxPrediction - 1);
            return d > cap ? cap : d;
        }

        /// <summary>Several links (a 3-4 player star): the slowest link decides, so nobody rolls back far.</summary>
        public static int PickWorst(ChibiDelayPicker[] links, int from, int to, int players, int fallback, int maxPrediction)
        {
            int best = -1;
            for (int i = from; i < to; i++)
            {
                if (links[i] == null || links[i].Count == 0) continue;
                int d = links[i].Pick(players, fallback, maxPrediction);
                if (d > best) best = d;
            }
            return best < 0 ? fallback : best;
        }
    }
}
