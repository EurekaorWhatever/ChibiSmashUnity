using System;

namespace ChibiClash.Netcode
{
    /// <summary>
    /// Retry timing for every Unity service call (Lobby, Relay, Authentication, Cloud Code). Pure functions: the caller
    /// passes the random number (0..1), so tests are deterministic and many clients never retry in lock-step.
    /// Design and published limits: docs/architecture/netcode/scale-audit-2026-11-29.md.
    /// <para>
    /// Back-off is exponential with "equal jitter": the window for attempt n is d = min(cap, base * 2^n) and the delay is
    /// d/2 + r * d/2. Half the window is a floor (a throttled client always waits), the other half spreads clients out.
    /// </para>
    /// </summary>
    /// <example><code>
    /// float wait = ChibiBackoff.Delay(_throttles++, ChibiBackoff.LobbyBaseSeconds, ChibiBackoff.LobbyCapSeconds, UnityEngine.Random.value);
    /// _pollAt = Time.unscaledTime + ChibiBackoff.Jitter(2f, ChibiBackoff.PollSpread, UnityEngine.Random.value);
    /// </code></example>
    public static class ChibiBackoff
    {
        /// <summary>Lobby "too many requests" (searches, invite polls): first wait 5-10 s, doubling up to 60-120 s.</summary>
        public const float LobbyBaseSeconds = 10f, LobbyCapSeconds = 120f;
        /// <summary>Room screen poll after "too many requests": 2-4 s first, up to 30-60 s (the room must feel alive).</summary>
        public const float RoomPollBaseSeconds = 4f, RoomPollCapSeconds = 60f;
        /// <summary>Quick match: a busy Lobby / Relay (429, 5xx, timeout, no relay free) retries: 3-6 s first, up to 30-60 s.</summary>
        public const float BusyBaseSeconds = 6f, BusyCapSeconds = 60f;
        /// <summary>Quick match: busy-service retries before the search stops with "servers are busy" (about 3-4 minutes).</summary>
        public const int MaxBusyRetries = 6;
        /// <summary>Regular polls are spread by +/- this fraction of their interval so clients drift apart.</summary>
        public const float PollSpread = 0.15f;
        /// <summary>Sign-in (services init + anonymous sign-in) gives up after this long (no hang on a stalled network).</summary>
        public const float SignInTimeoutSeconds = 20f;
        /// <summary>Exponents above this are clamped (2^16 times any base is far past every cap).</summary>
        const int MaxExponent = 16;

        /// <summary>
        /// Delay before retry number <paramref name="attempt"/> (0 = first retry), in seconds.
        /// Always within [d/2, d] where d = min(<paramref name="capSeconds"/>, <paramref name="baseSeconds"/> * 2^attempt).
        /// </summary>
        /// <param name="attempt">Retries already made (negative counts as 0).</param>
        /// <param name="baseSeconds">Window of the first retry (&gt; 0).</param>
        /// <param name="capSeconds">Largest window (&gt;= base).</param>
        /// <param name="random01">Random number in [0, 1] (clamped).</param>
        public static float Delay(int attempt, float baseSeconds, float capSeconds, double random01)
        {
            if (baseSeconds <= 0f) throw new ArgumentOutOfRangeException(nameof(baseSeconds));
            if (capSeconds < baseSeconds) throw new ArgumentOutOfRangeException(nameof(capSeconds));
            int n = Math.Max(0, Math.Min(attempt, MaxExponent));
            double window = Math.Min(capSeconds, baseSeconds * Math.Pow(2.0, n));
            double r = Clamp01(random01);
            return (float)(window * 0.5 + window * 0.5 * r);
        }

        /// <summary>
        /// A regular interval spread by +/- <paramref name="spread"/> (fraction, 0..0.9): Jitter(2, 0.15, r) is 1.7..2.3 s.
        /// r = 0.5 gives exactly <paramref name="seconds"/>.
        /// </summary>
        public static float Jitter(float seconds, float spread, double random01)
        {
            if (seconds < 0f) throw new ArgumentOutOfRangeException(nameof(seconds));
            double s = Math.Max(0.0, Math.Min(0.9, spread));
            return (float)(seconds * (1.0 + s * (2.0 * Clamp01(random01) - 1.0)));
        }

        /// <summary>
        /// True when a Unity service error code means "busy, try again later" rather than "wrong request":
        /// rate limited (x429), request timeout (x408), server errors (x500, x502, x503, x504), network error (x998),
        /// and Relay's "no suitable relay" (15010, region full). Lobby codes are 16xxx, Relay 15xxx; plain HTTP codes work too.
        /// </summary>
        /// <param name="errorCode">RequestFailedException.ErrorCode (LobbyServiceException / RelayServiceException).</param>
        public static bool IsBusyCode(int errorCode)
        {
            if (errorCode == 15010) return true;   // RelayExceptionReason.NoSuitableRelay
            int http = errorCode % 1000;
            return http == 429 || http == 408 || http == 500 || http == 502 || http == 503 || http == 504 || http == 998;
        }

        /// <summary>True for a "too many requests" code (Lobby 16429, Relay 15429, HTTP 429).</summary>
        public static bool IsRateLimitCode(int errorCode) => errorCode % 1000 == 429;

        /// <summary>Whole seconds to show in "retrying in N s" (at least 1).</summary>
        public static int ShownSeconds(float seconds) => Math.Max(1, (int)Math.Ceiling(seconds));

        static double Clamp01(double v) => double.IsNaN(v) ? 0.5 : v < 0.0 ? 0.0 : v > 1.0 ? 1.0 : v;
    }
}
