using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace ChibiClash
{
    /// <summary>State of one content pack.</summary>
    public enum PackState { NotLoaded, Downloading, Ready, Failed }

    /// <summary>
    /// Handle of an <see cref="ContentPacks.Ensure"/> call: yield it in a coroutine or poll <see cref="IsDone"/>.
    /// </summary>
    public sealed class ContentOp : CustomYieldInstruction
    {
        internal readonly List<string> Packs = new List<string>();
        internal Action<float> OnProgress;
        /// <summary>All requested packs are ready, or one failed (see <see cref="Failed"/>).</summary>
        public bool IsDone { get; internal set; }
        /// <summary>A pack could not be downloaded after its retries.</summary>
        public bool Failed { get; internal set; }
        /// <summary>Reason of the failure (empty otherwise).</summary>
        public string Error { get; internal set; } = "";
        /// <summary>0..1, weighted by pack size when the index is known.</summary>
        public float Progress { get; internal set; }
        /// <inheritdoc/>
        public override bool keepWaiting => !IsDone;
    }

    /// <summary>
    /// Content packs: the heavy art (fighter animation sheets, stage layers, fight sounds, the pose model) lives in
    /// AssetBundles that are fetched on demand instead of sitting in the initial WebGL download. Asset keys are the
    /// relative paths the code always used ("Animations/Kaia/Cast", "Stages/Mountain/Full"); <see cref="PackOf"/> maps a
    /// key to its pack. Paths that belong to no pack fall through to <c>Resources</c>.
    /// <para>
    /// Backends: Editor = straight from <c>Assets/ChibiClash/Content</c> with AssetDatabase (no bundle builds);
    /// Standalone = <c>StreamingAssets/Content/&lt;platform&gt;/</c> with AssetBundle.LoadFromFileAsync; WebGL =
    /// <c>Content/WebGL/</c> next to index.html with UnityWebRequestAssetBundle (hash + CRC from <c>index.txt</c>, so the
    /// browser cache keeps them between visits). All loads of a pack are asynchronous; <see cref="Load{T}"/> only reads
    /// from a pack that is already <see cref="PackState.Ready"/> and returns null otherwise, it never blocks or throws.
    /// </para>
    /// </summary>
    /// <example><code>
    /// var op = ContentPacks.Ensure(new[] { ContentPacks.AnimPack("Kaia"), ContentPacks.StagePack("Mountain") });
    /// yield return op;                                   // or poll op.IsDone / op.Progress
    /// var tex = ContentPacks.Load&lt;Texture2D&gt;("Animations/Kaia/Cast");
    /// </code></example>
    public static class ContentPacks
    {
        /// <summary>Editor source folder of every packed asset.</summary>
        public const string ContentRoot = "Assets/ChibiClash/Content";
        /// <summary>Camera pose model pack.</summary>
        public const string PosePack = "pose";
        /// <summary>Fight sound pack (everything under Audio/Sfx; the UI sounds stay in Resources/Audio/Ui).</summary>
        public const string SfxPack = "sfx";
        /// <summary>Resource ids of the design stages, in sim order (stage index 3..7).</summary>
        public static readonly string[] StageIds = { "Mountain", "Plain", "Volcano", "BirdLair", "Ocean" };
        /// <summary>Character ids (CharacterRoster ids).</summary>
        public static readonly string[] FighterIds = { "Kaia", "Bruna", "Ren", "Lyra", "Taro" };

        /// <summary>Tries per pack before it reports a failure: 1, 2, 4, 8, 8 s apart (about 23 s), for weak venue Wi-Fi.</summary>
        const int MaxAttempts = 6;
        const float MaxBackoffSeconds = 8f;
        /// <summary>A download whose progress has not moved for this long is cancelled and tried again (a dead connection).</summary>
        const float StallSeconds = 20f;
        /// <summary>A pack that failed in the background is tried again this long later (the connection may be back).</summary>
        const float BackgroundRetrySeconds = 30f;
        /// <summary>
        /// Most packs downloading at the same time. More only splits weak Wi-Fi between them, so every one arrives late;
        /// with a cap the pack asked for last (the fighters just picked) starts next and arrives first.
        /// </summary>
        public const int MaxParallel = 3;
        static int wantSeq;   // request order: a higher Want starts first

        // ------------------------------------------------------------------------------------------------ mapping

        /// <summary>Pack name of a character's animation pack ("Kaia" -> "anim_kaia").</summary>
        public static string AnimPack(string characterId) => string.IsNullOrEmpty(characterId) ? null : "anim_" + characterId.ToLowerInvariant();

        /// <summary>Pack name of a stage ("BirdLair" -> "stage_birdlair").</summary>
        public static string StagePack(string stageId) => string.IsNullOrEmpty(stageId) ? null : "stage_" + stageId.ToLowerInvariant();

        /// <summary>Pack of a sim stage index (3..7), null for the procedural stages 0..2.</summary>
        public static string StagePackOfSim(int stage) => stage >= 3 && stage - 3 < StageIds.Length ? StagePack(StageIds[stage - 3]) : null;

        /// <summary>Every fighter animation pack.</summary>
        public static string[] AllFighterPacks()
        {
            var r = new string[FighterIds.Length];
            for (int i = 0; i < r.Length; i++) r[i] = AnimPack(FighterIds[i]);
            return r;
        }

        /// <summary>Every stage pack.</summary>
        public static string[] AllStagePacks()
        {
            var r = new string[StageIds.Length];
            for (int i = 0; i < r.Length; i++) r[i] = StagePack(StageIds[i]);
            return r;
        }

        /// <summary>
        /// Scripts whose full font is a pack (Resources keeps Latn, Thai and the tiny *Names subsets). Thai moved back to
        /// Resources 2026-11-30: it has no names subset, so "ไทย" drew blank in the language window until it downloaded.
        /// </summary>
        public static readonly string[] FontScripts = { "Hans", "Jpan", "Kore" };

        /// <summary>Pack of a script full font ("Hans" -> "fonts_hans"), null for Latin and the Names subsets (they stay in Resources).</summary>
        public static string FontPack(string script)
        {
            foreach (var s in FontScripts)
                if (string.Equals(s, script, StringComparison.OrdinalIgnoreCase)) return "fonts_" + s.ToLowerInvariant();
            return null;
        }

        /// <summary>Every full-script font pack. Not part of <see cref="OnlinePacks"/> or <see cref="MatchPacks"/>.</summary>
        public static string[] AllFontPacks()
        {
            var r = new string[FontScripts.Length];
            for (int i = 0; i < r.Length; i++) r[i] = FontPack(FontScripts[i]);
            return r;
        }

        /// <summary>Every pack that exists.</summary>
        public static string[] AllPacks()
        {
            var l = new List<string>(AllFighterPacks());
            l.AddRange(AllStagePacks());
            l.AddRange(AllFontPacks());
            l.Add(SfxPack);
            l.Add(PosePack);
            return l.ToArray();
        }

        /// <summary>
        /// Everything an ONLINE match needs before the lockstep start (every fighter, every stage, the fight sounds):
        /// peers start together, a peer late by about 5 s is dropped, so none of it may arrive after the handshake.
        /// </summary>
        public static string[] OnlinePacks()
        {
            var l = new List<string>(AllFighterPacks());
            l.AddRange(AllStagePacks());
            l.Add(SfxPack);
            return l.ToArray();
        }

        /// <summary>Packs one local match needs: both fighters (any more via <paramref name="extraFighters"/>), the stage and the sounds.</summary>
        public static string[] MatchPacks(string a, string b, int simStage, IEnumerable<string> extraFighters = null)
        {
            var l = new List<string>();
            void Add(string p) { if (p != null && !l.Contains(p)) l.Add(p); }
            Add(AnimPack(a)); Add(AnimPack(b));
            if (extraFighters != null) foreach (var f in extraFighters) Add(AnimPack(f));
            Add(StagePackOfSim(simStage));
            Add(SfxPack);
            return l.ToArray();
        }

        /// <summary>
        /// The pack a key (or folder) belongs to, or null when it is a plain Resources asset. Animations/&lt;Id&gt;/... =
        /// anim_&lt;id&gt;; Stages/&lt;Id&gt;/... = stage_&lt;id&gt; (Stages/Fx stays in Resources); Models/... = pose; Audio/Sfx/... = sfx;
        /// Fonts/{Hans,Jpan,Kore,Thai}/... = fonts_&lt;script&gt; (Fonts/Latn and the *Names subsets stay in Resources).
        /// </summary>
        public static string PackOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            path = path.Replace('\\', '/').Trim('/');
            if (path.StartsWith("Animations/", StringComparison.OrdinalIgnoreCase)) return AnimPack(Segment(path, 1));
            if (path.StartsWith("Stages/", StringComparison.OrdinalIgnoreCase))
            {
                string id = Segment(path, 1);
                return string.IsNullOrEmpty(id) || string.Equals(id, "Fx", StringComparison.OrdinalIgnoreCase) ? null : StagePack(id);
            }
            if (path.StartsWith("Models/", StringComparison.OrdinalIgnoreCase)) return PosePack;
            if (path.StartsWith("Fonts/", StringComparison.OrdinalIgnoreCase)) return FontPack(Segment(path, 1));   // Latn / *Names: null
            if (string.Equals(path, "Audio/Sfx", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("Audio/Sfx/", StringComparison.OrdinalIgnoreCase)) return SfxPack;
            return null;
        }

        static string Segment(string path, int i)
        {
            var p = path.Split('/');
            return i < p.Length ? p[i] : "";
        }

        /// <summary>Platform folder name under StreamingAssets/Content (and Content/ on the web). ContentBuild uses the same names.</summary>
        public static string PlatformFolder(RuntimePlatform p)
        {
            switch (p)
            {
                case RuntimePlatform.WebGLPlayer: return "WebGL";
                case RuntimePlatform.WindowsPlayer: case RuntimePlatform.WindowsEditor: return "Windows";
                case RuntimePlatform.OSXPlayer: case RuntimePlatform.OSXEditor: return "OSX";
                case RuntimePlatform.LinuxPlayer: case RuntimePlatform.LinuxEditor: return "Linux";
                case RuntimePlatform.Android: return "Android";
                case RuntimePlatform.IPhonePlayer: return "iOS";
                default: return p.ToString();
            }
        }

        // ------------------------------------------------------------------------------------------------ state

        sealed class Pack
        {
            public string Name;
            public PackState State;
            public float Progress;
            public string Error = "";
            public AssetBundle Bundle;
            public int Attempts;
            public float Wait;                 // backoff seconds left
            public bool Backoff;
            public bool Started;
            public UnityWebRequest Web;
            public AssetBundleCreateRequest File;
            public bool ZeroCrc;               // CRC failure: web asks for a fresh copy (never the saved one); disk skips the check
            public ulong LastBytes;            // bytes received at the last progress check (web stall detection)
            public float SimLeft;              // editor simulation
            public float StallTime;            // seconds without download progress
            public float FailedAt = -1f;       // realtime of the last failure (background retry)
            public int Want;                   // request order (see MaxParallel): the newest request starts first
        }

        static readonly Dictionary<string, Pack> packs = new Dictionary<string, Pack>(StringComparer.OrdinalIgnoreCase);
        static readonly List<ContentOp> ops = new List<ContentOp>();
        static readonly List<string> prefetchQueue = new List<string>();
        static ContentIndex index;
        static UnityWebRequest indexWeb;
        static bool indexFailed;
        static bool indexBust;   // the last index answer was empty: the next request skips saved copies
        static float indexRetryAt;
        static float indexStartedAt;
        static bool simulate;
        static float prefetchT0 = -1f;      // realtime of the first Prefetch call (the all-packs-ready log)
        static bool allLogged;

        /// <summary>Seconds a simulated download takes per pack (editor only, see <see cref="SimulateRemote"/>).</summary>
        public static float SimulatedSecondsPerPack = 1.5f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => ResetForTests();

        /// <summary>Forgets all state (domain reload, tests). Loaded bundles are unloaded.</summary>
        public static void ResetForTests()
        {
            foreach (var p in packs.Values)
            {
                if (p.Web != null) p.Web.Dispose();
                if (p.Bundle != null) p.Bundle.Unload(false);
            }
            packs.Clear();
            ops.Clear();
            prefetchQueue.Clear();
            index = null;
            prefetchT0 = -1f;
            allLogged = false;
            indexFailed = false;
            indexBust = false;
            if (indexWeb != null) { indexWeb.Dispose(); indexWeb = null; }
#if UNITY_EDITOR
            editorKeys = null;
#endif
        }

        /// <summary>
        /// Editor only: behave like the web build (packs must be "downloaded" over <see cref="SimulatedSecondsPerPack"/>
        /// before their assets load) so the progress bar and the not-loaded fallbacks can be tried in Play Mode. Ignored in
        /// players. Persisted by the menu "Chibi Clash/Content/Simulate Pack Download".
        /// </summary>
        public static bool SimulateRemote
        {
            get
            {
#if UNITY_EDITOR
                return simulate || EditorPrefs.GetBool("ChibiClash.SimulatePackDownload", false);
#else
                return false;
#endif
            }
            set { simulate = value; }
        }

        /// <summary>True when assets are read straight from the Content folder (editor, simulation off): every pack counts as ready.</summary>
        static bool Direct
        {
            get
            {
#if UNITY_EDITOR
                return !SimulateRemote;
#else
                return false;
#endif
            }
        }

        static Pack Get(string name)
        {
            if (!packs.TryGetValue(name, out var p)) packs[name] = p = new Pack { Name = name };
            return p;
        }

        /// <summary>State of <paramref name="pack"/> (Ready for everything in the editor without simulation).</summary>
        public static PackState StateOf(string pack)
        {
            if (string.IsNullOrEmpty(pack)) return PackState.Ready;
            if (Direct) return PackState.Ready;
            return packs.TryGetValue(pack, out var p) ? p.State : PackState.NotLoaded;
        }

        /// <summary>True when <paramref name="pack"/> is loaded (a null / empty name, meaning plain Resources, is always ready).</summary>
        public static bool IsReady(string pack) => StateOf(pack) == PackState.Ready;

        /// <summary>True when every pack of <paramref name="names"/> is ready.</summary>
        public static bool AreReady(IEnumerable<string> names)
        {
            foreach (var n in names) if (!IsReady(n)) return false;
            return true;
        }

        /// <summary>True when the pack that holds <paramref name="path"/> is ready (or the path is a Resources asset).</summary>
        public static bool IsPathReady(string path) => IsReady(PackOf(path));

        /// <summary>Combined progress 0..1 of <paramref name="names"/> (ready = 1), weighted by size when known.</summary>
        public static float ProgressOf(IEnumerable<string> names)
        {
            double sum = 0, total = 0;
            foreach (var n in names)
            {
                double w = Weight(n);
                total += w;
                sum += w * (IsReady(n) ? 1.0 : packs.TryGetValue(n, out var p) ? p.Progress : 0f);
            }
            return total <= 0 ? 1f : (float)(sum / total);
        }

        static double Weight(string name)
        {
            if (index != null && index.TryGet(name, out var e) && e.bytes > 0) return e.bytes;
            return 1000000.0;
        }

        /// <summary>Size in bytes of a pack from the index (0 when unknown yet).</summary>
        public static long BytesOf(string pack) => index != null && index.TryGet(pack, out var e) ? e.bytes : 0;

        /// <summary>Last error text of a failed pack (empty otherwise).</summary>
        public static string ErrorOf(string pack) => packs.TryGetValue(pack ?? "", out var p) ? p.Error : "";

        // ------------------------------------------------------------------------------------------------ loading

        /// <summary>
        /// The asset at <paramref name="path"/> (the relative key, no extension), or null when its pack is not loaded yet
        /// or the asset does not exist. Never blocks on a download and never throws; paths outside every pack use Resources.
        /// </summary>
        /// <example><code>var s = ContentPacks.Load&lt;Sprite&gt;("Stages/Mountain/Far");   // null until stage_mountain is Ready</code></example>
        public static T Load<T>(string path) where T : UnityEngine.Object
        {
            string pack = PackOf(path);
            if (pack == null) return Resources.Load<T>(path);
            if (!IsReady(pack)) return null;
            if (packs.TryGetValue(pack, out var p) && p.Bundle != null) return LoadFromBundle<T>(p.Bundle, path);
#if UNITY_EDITOR
            return EditorLoad<T>(path);
#else
            return null;
#endif
        }

        /// <summary>Every asset of type T under <paramref name="folder"/> (recursive), like Resources.LoadAll; empty when the pack is not loaded.</summary>
        public static T[] LoadAll<T>(string folder) where T : UnityEngine.Object
        {
            string pack = PackOf(folder);
            if (pack == null) return Resources.LoadAll<T>(folder);
            var list = new List<T>();
            if (IsReady(pack))
            {
                string prefix = folder.Replace('\\', '/').Trim('/') + "/";
                if (packs.TryGetValue(pack, out var p) && p.Bundle != null)
                {
                    var names = p.Bundle.GetAllAssetNames();
                    Array.Sort(names, StringComparer.Ordinal);
                    foreach (var n in names)
                    {
                        string key = KeyOfBundleName(n);
                        if (!key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                        var a = p.Bundle.LoadAsset<T>(n);
                        if (a != null) list.Add(a);
                    }
                }
#if UNITY_EDITOR
                else
                {
                    foreach (var kv in EditorKeyMap())
                    {
                        if (!kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                        var a = AssetDatabase.LoadAssetAtPath<T>(kv.Value);
                        if (a != null) list.Add(a);
                    }
                }
#endif
            }
            return list.ToArray();
        }

        static T LoadFromBundle<T>(AssetBundle b, string path) where T : UnityEngine.Object
        {
            string key = path.Replace('\\', '/').Trim('/').ToLowerInvariant();
            return b.LoadAsset<T>(key);
        }

        /// <summary>"assets/chibiclash/content/animations/kaia/cast.png" or "animations/kaia/cast" -> "animations/kaia/cast".</summary>
        static string KeyOfBundleName(string n)
        {
            n = n.Replace('\\', '/').ToLowerInvariant();
            const string root = "assets/chibiclash/content/";
            if (n.StartsWith(root, StringComparison.Ordinal))
            {
                n = n.Substring(root.Length);
                int dot = n.LastIndexOf('.');
                if (dot > n.LastIndexOf('/')) n = n.Substring(0, dot);
            }
            return n;
        }

        // ------------------------------------------------------------------------------------------------ ensure / prefetch

        /// <summary>
        /// Starts fetching every pack of <paramref name="names"/> that is not ready and returns a handle that completes
        /// when all are ready (or one failed after its retries; call Ensure again to retry). <paramref name="progress"/>
        /// is called every frame with 0..1. Already-ready packs complete at once.
        /// </summary>
        public static ContentOp Ensure(IEnumerable<string> names, Action<float> progress = null)
        {
            var op = new ContentOp { OnProgress = progress };
            foreach (var n in names) if (!string.IsNullOrEmpty(n) && !op.Packs.Contains(n)) op.Packs.Add(n);
            foreach (var n in op.Packs)
            {
                if (Direct) continue;
                var p = Get(n);
                if (p.State == PackState.Failed) { p.State = PackState.NotLoaded; p.Attempts = 0; p.Error = ""; p.Backoff = false; p.Started = false; p.FailedAt = -1f; }
                if (p.State == PackState.NotLoaded) Begin(p);
                else if (p.State == PackState.Downloading && !p.Started) p.Want = ++wantSeq;   // asked again: now the newest
            }
            EnsureDriver();
            UpdateOp(op);
            if (!op.IsDone) ops.Add(op);
            return op;
        }

        /// <summary>Convenience: <see cref="Ensure"/> for one pack.</summary>
        public static ContentOp Ensure(string pack, Action<float> progress = null) => Ensure(new[] { pack }, progress);

        /// <summary>
        /// Queues packs for background download, in order, one at a time, and only while no <see cref="Ensure"/> is waiting
        /// (foreground work first). Safe to call repeatedly.
        /// </summary>
        public static void Prefetch(IEnumerable<string> ordered)
        {
            if (Direct) return;
            if (prefetchT0 < 0f) prefetchT0 = Time.realtimeSinceStartup;
            foreach (var n in ordered)
                if (!string.IsNullOrEmpty(n) && !prefetchQueue.Contains(n) && !IsReady(n)) prefetchQueue.Add(n);
            EnsureDriver();
        }

        /// <summary>
        /// Start <paramref name="pack"/> now, beside whatever is already downloading, instead of waiting for its turn in
        /// the background queue: the fighter under a character-select cursor (user 2026-11-30: the VS screen must take
        /// 2-3 s, so the picked fighters have to be on the device before FIGHT is pressed). No-op when ready or running.
        /// </summary>
        /// <example><code>ContentPacks.Prioritize(ContentPacks.AnimPack("Lyra"));</code></example>
        public static void Prioritize(string pack)
        {
            if (Direct || string.IsNullOrEmpty(pack)) return;
            prefetchQueue.Remove(pack);
            var p = Get(pack);
            if (p.State == PackState.Failed) { p.State = PackState.NotLoaded; p.Attempts = 0; p.Error = ""; }
            if (p.State == PackState.NotLoaded) Begin(p);
            else if (p.State == PackState.Downloading && !p.Started) p.Want = ++wantSeq;
            EnsureDriver();
        }

        static void Begin(Pack p)
        {
            p.Want = ++wantSeq;
            p.State = PackState.Downloading;
            p.Progress = 0f;
            p.Started = false;
            p.Backoff = false;
            p.SimLeft = SimulatedSecondsPerPack;
        }

        // ------------------------------------------------------------------------------------------------ tick

        /// <summary>Advances downloads and operations. The hidden driver calls it every frame; EditMode tests call it by hand.</summary>
        public static void Tick(float dt)
        {
            if (Direct) { FinishDirect(); return; }
#if UNITY_EDITOR
            bool real = false;
#else
            bool real = true;
#endif
            if (real && NeedsIndex()) PumpIndex();
            foreach (var p in packs.Values)
            {
                if (p.State != PackState.Downloading) continue;
                if (real) Step(p, dt); else StepSim(p, dt);
            }
            // background queue: only when nothing foreground is pending and nothing is downloading
            if (ops.Count == 0 && prefetchQueue.Count == 0 && !AnyDownloading()) RequeueFailed();
            if (ops.Count == 0 && prefetchQueue.Count > 0 && !AnyDownloading())
            {
                while (prefetchQueue.Count > 0)
                {
                    string n = prefetchQueue[0];
                    prefetchQueue.RemoveAt(0);
                    var p = Get(n);
                    if (p.State == PackState.NotLoaded) { Begin(p); break; }
                }
            }
            for (int i = ops.Count - 1; i >= 0; i--)
            {
                UpdateOp(ops[i]);
                if (ops[i].IsDone) ops.RemoveAt(i);
            }
            if (!allLogged && prefetchT0 >= 0f && prefetchQueue.Count == 0 && AreReady(AllPacks()))
            {
                allLogged = true;
                long bytes = 0;
                foreach (var n in AllPacks()) bytes += BytesOf(n);
                Debug.Log("[ContentPacks] all packs ready: " + AllPacks().Length + " packs, " +
                          (bytes / (1024.0 * 1024.0)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " MB in " +
                          Mathf.RoundToInt((Time.realtimeSinceStartup - prefetchT0) * 1000f) + " ms");
            }
        }

        /// <summary>Background: packs that failed a while ago go back in the queue, so they arrive once the network is back.</summary>
        static void RequeueFailed()
        {
            float now = Time.realtimeSinceStartup;
            foreach (var p in packs.Values)
            {
                if (p.State != PackState.Failed || p.FailedAt < 0f || now - p.FailedAt < BackgroundRetrySeconds) continue;
                p.State = PackState.NotLoaded; p.Attempts = 0; p.Error = ""; p.Backoff = false; p.Started = false; p.FailedAt = -1f;
                prefetchQueue.Add(p.Name);
            }
        }

        static void FinishDirect()
        {
            for (int i = ops.Count - 1; i >= 0; i--) { UpdateOp(ops[i]); if (ops[i].IsDone) ops.RemoveAt(i); }
        }

        static bool AnyDownloading()
        {
            foreach (var p in packs.Values) if (p.State == PackState.Downloading) return true;
            return false;
        }

        static void UpdateOp(ContentOp op)
        {
            if (op.IsDone) return;
            bool all = true;
            foreach (var n in op.Packs)
            {
                if (IsReady(n)) continue;
                all = false;
                if (packs.TryGetValue(n, out var p) && p.State == PackState.Failed)
                {
                    op.Failed = true;
                    op.Error = p.Error;
                }
            }
            op.Progress = all ? 1f : ProgressOf(op.Packs);
            op.OnProgress?.Invoke(op.Progress);
            if (all || op.Failed) op.IsDone = true;
        }

        static void StepSim(Pack p, float dt)
        {
            p.SimLeft -= dt;
            p.Progress = Mathf.Clamp01(1f - p.SimLeft / Mathf.Max(0.01f, SimulatedSecondsPerPack));
            if (p.SimLeft <= 0f) { p.State = PackState.Ready; p.Progress = 1f; }
        }

        // ------------------------------------------------------------------------------------------------ player backends

        static bool IsWeb => Application.platform == RuntimePlatform.WebGLPlayer;

        static string WebBase()
        {
            string u = Application.absoluteURL ?? "";
            int q = u.IndexOfAny(new[] { '?', '#' });
            if (q >= 0) u = u.Substring(0, q);
            int s = u.LastIndexOf('/');
            return s >= 0 ? u.Substring(0, s + 1) : "";
        }

        static string PackFolderUrlOrPath()
        {
            string folder = PlatformFolder(Application.platform);
            return IsWeb ? WebBase() + "Content/" + folder + "/"
                         : Path.Combine(Path.Combine(Application.streamingAssetsPath, "Content"), folder) + Path.DirectorySeparatorChar;
        }

        static bool NeedsIndex()
        {
            if (index != null) return false;
            foreach (var p in packs.Values) if (p.State == PackState.Downloading) return true;
            return false;
        }

        static void PumpIndex()
        {
            if (indexFailed)
            {
                if (Time.realtimeSinceStartup < indexRetryAt) return;
                indexFailed = false;
            }
            string loc = PackFolderUrlOrPath() + ContentIndex.FileName;
            if (!IsWeb && !loc.Contains("://"))
            {
                try { index = ContentIndex.Parse(File.ReadAllText(loc)); Debug.Log("[ContentPacks] index loaded: " + index.Count + " packs"); }
                catch (Exception e) { indexFailed = true; indexRetryAt = Time.realtimeSinceStartup + 3f; FailAll("content index unreadable: " + e.Message); }
                return;
            }
            if (indexWeb == null)
            {
                // The index must match THIS build's packs, never a cached copy from an earlier deploy. Version its URL by
                // the player build (Application.buildGUID): new on every build, so a deploy always fetches the new index,
                // yet the same for every visit of one build, so GitHub's CDN and the browser cache can serve it. A unique
                // per-request query (tried first) missed the CDN every time: ~2 s TTFB before any pack could start.
                // After an empty answer, ask past every saved copy (&r=; sw.js never answers it from its cache).
                indexWeb = UnityWebRequest.Get(loc + "?v=" + IndexVersion() + (indexBust ? "&r=" + DateTime.UtcNow.Ticks : ""));
                indexWeb.SendWebRequest();
                indexStartedAt = Time.realtimeSinceStartup;
                return;
            }
            if (!indexWeb.isDone)
            {
                if (Time.realtimeSinceStartup - indexStartedAt > StallSeconds) indexWeb.Abort();   // a dead connection
                return;
            }
            if (indexWeb.result == UnityWebRequest.Result.Success)
            {
                index = ContentIndex.Parse(indexWeb.downloadHandler.text);
                Debug.Log("[ContentPacks] index loaded: " + index.Count + " packs");
                if (index.Count > 0) indexBust = false;
                if (index.Count == 0)
                {
                    // An empty or broken answer (a captive portal page, a cut-off file): ask again like a network error.
                    index = null;
                    indexBust = true;
                    indexFailed = true;
                    indexRetryAt = Time.realtimeSinceStartup + 3f;
                    FailAll("content index was empty");
                }
            }
            else { indexFailed = true; indexRetryAt = Time.realtimeSinceStartup + 3f; FailAll("content index: " + indexWeb.error); }
            indexWeb.Dispose();
            indexWeb = null;
        }

        /// <summary>
        /// Version tag for the index URL: the player's build GUID (unique per build, stable across visits), or the clock
        /// when a player reports none.
        /// </summary>
        static string IndexVersion()
        {
            string id = Application.buildGUID;
            return string.IsNullOrEmpty(id) || id.Trim('0').Length == 0 ? DateTime.UtcNow.Ticks.ToString() : Uri.EscapeDataString(id);
        }

        /// <summary>True when fewer than <see cref="MaxParallel"/> packs are downloading and no newer request is waiting.</summary>
        static bool MayStart(Pack p)
        {
            int active = 0;
            foreach (var q in packs.Values)
            {
                if (q == p || q.State != PackState.Downloading || q.Backoff) continue;
                if (q.Started) active++;
                else if (q.Want > p.Want) return false;
            }
            return active < MaxParallel;
        }

        static void FailAll(string why)
        {
            foreach (var p in packs.Values) if (p.State == PackState.Downloading) Retry(p, why);
        }

        static void Step(Pack p, float dt)
        {
            if (p.Backoff)
            {
                p.Wait -= dt;
                if (p.Wait > 0f) return;
                p.Backoff = false;
                p.Started = false;
            }
            if (!p.Started)
            {
                if (index == null) return;                         // waiting for the index
                if (!MayStart(p)) return;                          // MaxParallel already downloading, or a newer request waits
                if (!index.TryGet(p.Name, out var e)) { Fail(p, "pack " + p.Name + " is not in the content index"); return; }
                string loc = PackFolderUrlOrPath() + p.Name;
                p.Started = true;
                p.StallTime = 0f;
                if (IsWeb)
                {
                    var hash = Hash128.Parse(e.hash);
                    // The pack's hash in its URL: a new deploy is a new URL (never an old copy from the CDN, the browser
                    // or sw.js), and one build's pack can be kept and reused offline. After a CRC failure the check stays
                    // on and the retry asks for a fresh download (&r=, which sw.js never answers from its saved copy).
                    string url = loc + "?h=" + Uri.EscapeDataString(e.hash) +
                                 (p.ZeroCrc ? "&r=" + DateTime.UtcNow.Ticks.ToString() : "");
                    p.LastBytes = 0;
                    p.Web = UnityWebRequestAssetBundle.GetAssetBundle(url, hash, e.crc);
                    p.Web.SendWebRequest();
                }
                else p.File = AssetBundle.LoadFromFileAsync(loc, p.ZeroCrc ? 0u : e.crc);
                return;
            }
            if (p.Web != null)
            {
                // Stalled = no new bytes (downloadProgress can stay 0 when the server sends no length, e.g. gzip).
                ulong bytes = p.Web.downloadedBytes;
                if (bytes > p.LastBytes) { p.LastBytes = bytes; p.StallTime = 0f; } else p.StallTime += dt;
                p.Progress = Mathf.Max(p.Progress, p.Web.downloadProgress);
                if (!p.Web.isDone)
                {
                    // A connection that died without an error would wait forever: cancel it and try again.
                    if (p.StallTime > StallSeconds) { p.StallTime = 0f; p.Web.Abort(); }
                    return;
                }
                if (p.Web.result == UnityWebRequest.Result.Success)
                {
                    var b = DownloadHandlerAssetBundle.GetContent(p.Web);
                    p.Web.Dispose(); p.Web = null;
                    if (b != null) { Ready(p, b); return; }
                    Retry(p, "bundle " + p.Name + " is empty");
                    return;
                }
                string err = p.Web.error;
                p.Web.Dispose(); p.Web = null;
                if (err != null && err.IndexOf("CRC", StringComparison.OrdinalIgnoreCase) >= 0) p.ZeroCrc = true;   // skip the check on the retry
                Retry(p, err);
                return;
            }
            if (p.File != null)
            {
                p.Progress = Mathf.Max(p.Progress, p.File.progress);
                if (!p.File.isDone) return;
                var b = p.File.assetBundle;
                p.File = null;
                if (b != null) Ready(p, b); else Retry(p, "could not open bundle " + p.Name);
            }
        }

        static void Ready(Pack p, AssetBundle b)
        {
            p.Bundle = b;
            p.State = PackState.Ready;
            p.Progress = 1f;
            p.Error = "";
        }

        static void Retry(Pack p, string why)
        {
            p.Attempts++;
            if (p.Attempts >= MaxAttempts) { Fail(p, why); return; }
            p.Backoff = true;
            p.Wait = Mathf.Min(MaxBackoffSeconds, Mathf.Pow(2f, p.Attempts - 1));   // 1, 2, 4, 8, 8 s
        }

        static void Fail(Pack p, string why)
        {
            p.State = PackState.Failed;
            p.Error = why ?? "download failed";
            p.Started = false;
            p.FailedAt = Time.realtimeSinceStartup;
            Debug.LogWarning("[ContentPacks] FAILED " + p.Name + ": " + p.Error);
        }

        // ------------------------------------------------------------------------------------------------ driver

        sealed class Driver : MonoBehaviour
        {
            void Update() => Tick(Time.unscaledDeltaTime);
        }

        static Driver driver;

        static void EnsureDriver()
        {
            if (!Application.isPlaying || driver != null) return;
            var go = new GameObject("ContentPacks") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            driver = go.AddComponent<Driver>();
        }

        // ------------------------------------------------------------------------------------------------ editor

#if UNITY_EDITOR
        static Dictionary<string, string> editorKeys;

        static Dictionary<string, string> EditorKeyMap()
        {
            if (editorKeys != null) return editorKeys;
            editorKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!Directory.Exists(ContentRoot)) return editorKeys;
            var all = Directory.GetFiles(ContentRoot, "*", SearchOption.AllDirectories);
            Array.Sort(all, StringComparer.Ordinal);
            foreach (var f in all)
            {
                if (f.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
                string rel = f.Replace('\\', '/').Substring(ContentRoot.Length + 1);
                int dot = rel.LastIndexOf('.');
                if (dot > rel.LastIndexOf('/')) rel = rel.Substring(0, dot);
                if (!editorKeys.ContainsKey(rel)) editorKeys[rel] = f.Replace('\\', '/');
            }
            return editorKeys;
        }

        /// <summary>Editor: forget the scanned file list (after files were added or moved).</summary>
        public static void RefreshEditorIndex() => editorKeys = null;

        static T EditorLoad<T>(string path) where T : UnityEngine.Object
        {
            string key = path.Replace('\\', '/').Trim('/');
            return EditorKeyMap().TryGetValue(key, out var asset) ? AssetDatabase.LoadAssetAtPath<T>(asset) : null;
        }

        /// <summary>Editor: every content key (relative path without extension) found under the Content folder.</summary>
        public static IEnumerable<string> EditorKeys() => EditorKeyMap().Keys;

        /// <summary>Editor: asset path of a key, or null.</summary>
        public static string EditorAssetPath(string key) => EditorKeyMap().TryGetValue(key, out var p) ? p : null;

        /// <summary>Editor: keys that share a name once the extension is dropped (two files, one key). Must be empty.</summary>
        public static List<string> EditorDuplicateKeys()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var dup = new List<string>();
            if (!Directory.Exists(ContentRoot)) return dup;
            foreach (var f in Directory.GetFiles(ContentRoot, "*", SearchOption.AllDirectories))
            {
                if (f.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
                string rel = f.Replace('\\', '/').Substring(ContentRoot.Length + 1);
                int dot = rel.LastIndexOf('.');
                if (dot > rel.LastIndexOf('/')) rel = rel.Substring(0, dot);
                if (!seen.Add(rel)) dup.Add(rel);
            }
            return dup;
        }

        [MenuItem("Chibi Clash/Content/Simulate Pack Download")]
        static void ToggleSimulate() => EditorPrefs.SetBool("ChibiClash.SimulatePackDownload", !EditorPrefs.GetBool("ChibiClash.SimulatePackDownload", false));

        [MenuItem("Chibi Clash/Content/Simulate Pack Download", true)]
        static bool ToggleSimulateCheck()
        {
            Menu.SetChecked("Chibi Clash/Content/Simulate Pack Download", EditorPrefs.GetBool("ChibiClash.SimulatePackDownload", false));
            return true;
        }
#endif
    }
}
