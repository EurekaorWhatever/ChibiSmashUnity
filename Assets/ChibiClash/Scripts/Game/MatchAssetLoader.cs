using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace ChibiClash
{
    /// <summary>
    /// Incremental match preload: every fighter's fight sheets (2-4) (<see cref="SpriteAnimLibrary.PreloadStep"/>, clips.txt sheet
    /// clips only) and then the shared FX textures (<see cref="ChibiMatch.WarmSharedFx"/>), a real-time budget per
    /// <see cref="Step"/> call. GameManager drives it once per frame while the wipe covers the screen (offline) or during
    /// the handshake / READY intro (online), so no single frame stalls on the whole load. View-side only: it never
    /// touches the simulation. Progress lives in <see cref="SpriteAnimLibrary"/>, so a new loader for the same pair
    /// resumes where an earlier one stopped.
    /// </summary>
    /// <example><code>
    /// var load = new MatchAssetLoader(FighterClass.Melee, FighterClass.Magic);
    /// // once per covered frame:
    /// if (load.Step(MatchAssetLoader.WipeFrameBudget)) StartMatch();
    /// </code></example>
    public sealed class MatchAssetLoader
    {
        /// <summary>Real-time budget per frame while the wipe covers the screen (keeps each covered frame well under 50 ms).</summary>
        public const float WipeFrameBudget = 0.02f;
        /// <summary>
        /// Real-time budget per frame behind the offline VS screen: the caption is a still image there, so a longer slice
        /// (about 8 frames per second while it loads) costs nothing visible and cuts the hold several times over (user
        /// 2026-11-30: the VS screen must take 2-3 s). Online keeps <see cref="WipeFrameBudget"/> (network pumps per frame).
        /// </summary>
        public const float CoveredFrameBudget = 0.12f;
        /// <summary>Real-time budget per frame while a fight is already running (online READY intro): a small slice.</summary>
        public const float RunningFrameBudget = 0.006f;

        readonly string[] _ids;   // distinct, non-empty character ids, in load order
        readonly bool _warmFx;
        int _stage;   // 0.._ids.Length-1 = fighters, _ids.Length = FX textures, _ids.Length + 1 = done

        /// <summary>Loads the characters that play <paramref name="c0"/> and <paramref name="c1"/> (CharacterRoster ids).</summary>
        public MatchAssetLoader(FighterClass c0, FighterClass c1, bool warmFx = true)
            : this(CharacterRoster.Of(c0).Id, CharacterRoster.Of(c1).Id, warmFx) { }

        /// <summary>Loads characters <paramref name="a"/> and <paramref name="b"/> (may be equal or empty); FX textures last when <paramref name="warmFx"/>.</summary>
        public MatchAssetLoader(string a, string b, bool warmFx = true) : this(new[] { a, b }, warmFx) { }

        /// <summary>
        /// Loads every character in <paramref name="ids"/> (2-4 fighters of a group match; repeats and empty ids are
        /// skipped), then the FX textures when <paramref name="warmFx"/>. A 3-4 player match must load all its fighters
        /// here: a sheet set loaded on a fight frame stalls that frame and, online, makes rollback catch up.
        /// </summary>
        public MatchAssetLoader(IEnumerable<string> ids, bool warmFx = true)
        {
            var list = new List<string>(4);
            if (ids != null)
                foreach (var id in ids)
                {
                    if (string.IsNullOrEmpty(id)) continue;
                    bool seen = false;
                    foreach (var have in list) if (string.Equals(have, id, StringComparison.OrdinalIgnoreCase)) { seen = true; break; }
                    if (!seen) list.Add(id);
                }
            _ids = list.ToArray();
            _warmFx = warmFx;
        }

        /// <summary>Loads the characters of <paramref name="classes"/>[0..<paramref name="count"/>) (CharacterRoster ids).</summary>
        public static MatchAssetLoader ForClasses(IList<FighterClass> classes, int count, bool warmFx = true) =>
            new MatchAssetLoader(Ids(classes, count), warmFx);

        /// <summary>Character ids of <paramref name="classes"/>[0..<paramref name="count"/>) (count clamped to the list).</summary>
        public static List<string> Ids(IList<FighterClass> classes, int count)
        {
            var ids = new List<string>(4);
            if (classes == null) return ids;
            for (int i = 0; i < count && i < classes.Count; i++) ids.Add(CharacterRoster.Of(classes[i]).Id);
            return ids;
        }

        /// <summary>The distinct character ids this loader loads, in order.</summary>
        public IReadOnlyList<string> CharacterIds => _ids;

        /// <summary>True once everything is loaded.</summary>
        public bool Done => _stage > _ids.Length;

        /// <summary>
        /// Loads for up to <paramref name="budgetSeconds"/> of real time (at least one clip when anything is left, so it
        /// always progresses). Returns true when everything is loaded.
        /// </summary>
        public bool Step(float budgetSeconds)
        {
            long start = Stopwatch.GetTimestamp();
            long limit = SpriteAnimLibrary.BudgetTicks(budgetSeconds);
            int last = _ids.Length + 1;
            while (_stage < last)
            {
                float left = budgetSeconds - (float)((Stopwatch.GetTimestamp() - start) / (double)Stopwatch.Frequency);
                if (_stage < _ids.Length)
                {
                    if (!SpriteAnimLibrary.PreloadStep(_ids[_stage], left)) return false;
                }
                else if (_warmFx) ChibiMatch.WarmSharedFx();
                _stage++;
                if (_stage < last && Stopwatch.GetTimestamp() - start >= limit) return false;
            }
            return true;
        }

        /// <summary>Loads everything left now (synchronous). Returns this loader.</summary>
        public MatchAssetLoader Finish()
        {
            while (!Step(float.MaxValue)) { }
            return this;
        }
    }
}
