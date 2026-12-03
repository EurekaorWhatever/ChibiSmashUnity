using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using ChibiClash.Netcode;
using Unity.InferenceEngine;
using Unity.Services.Lobbies;
using Unity.Services.Relay;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace ChibiClash
{
    /// <summary>
    /// Web self-test: a READ-ONLY health check that runs only when the page URL contains <c>selftest=1</c>
    /// (<c>https://host/ChibiSmashUnity/?selftest=1</c>). The CI smoke test (tools/web/smoke_load.mjs) loads the built
    /// site that way and waits for the <c>[SelfTest] PASS</c> line.
    /// <para>
    /// Why this is allowed in a release build: every step only READS something the game reads in normal use (loads an asset
    /// from a content pack, asks the name server for its public counters, lists one lobby, lists Relay regions, runs the
    /// pose model once on a blank image). It never writes a save or PlayerPrefs of its own, claims no name, creates or joins
    /// no lobby or Relay allocation, sends no invite and touches no UI or page. Its purpose is to prove that managed-code
    /// stripping, Wasm 2023 and the content packs did not break online play or the camera on the web, which no EditMode
    /// test can see. The one shared side effect is the anonymous Unity Services sign-in, which the game itself performs
    /// at the menu (ChibiNameRegistry.JoinOncePerLaunch); this class reuses that path and adds nothing to it.
    /// </para>
    /// Log lines: <c>[SelfTest] &lt;step&gt; ok (&lt;ms&gt; ms)</c>, <c>[SelfTest] &lt;step&gt; FAIL: &lt;Type: message&gt;</c>, then
    /// <c>[SelfTest] PASS &lt;n&gt; checks in &lt;ms&gt; ms</c> or <c>[SelfTest] FAIL &lt;steps&gt;</c>.
    /// </summary>
    /// <example><code>bool on = WebSelfTest.IsRequested("https://x.github.io/Game/?a=1&amp;selftest=1");   // true</code></example>
    public sealed class WebSelfTest : MonoBehaviour
    {
        /// <summary>Seconds the scene runs before the checks start (lets the menu and the pack prefetch settle).</summary>
        const float StartDelaySeconds = 5f;
        /// <summary>Longest wait for one step; a content pack download on a slow link is the long one.</summary>
        const float PacksTimeoutSeconds = 420f;
        const float ServiceTimeoutSeconds = 40f;

        /// <summary>
        /// True when <paramref name="url"/> has the query parameter <c>selftest=1</c> (before any '#'). Pure: no Unity API.
        /// "selftest=10", "xselftest=1" and a null or empty url are all false.
        /// </summary>
        public static bool IsRequested(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            int hash = url.IndexOf('#');
            if (hash >= 0) url = url.Substring(0, hash);
            int q = url.IndexOf('?');
            if (q < 0) return false;
            foreach (var pair in url.Substring(q + 1).Split('&'))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                if (string.Equals(pair.Substring(0, eq), "selftest", StringComparison.OrdinalIgnoreCase) && pair.Substring(eq + 1) == "1") return true;
            }
            return false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (!IsRequested(Application.absoluteURL)) return;
            var go = new GameObject("WebSelfTest") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            go.AddComponent<WebSelfTest>();
        }

        readonly List<string> failed = new List<string>();
        int checks;

        async void Start()
        {
            try { await RunAll(); }
            catch (Exception e) { Debug.Log("[SelfTest] FAIL runner: " + e.GetType().Name + ": " + e.Message); }
        }

        async Task RunAll()
        {
            var total = Stopwatch.StartNew();
            float until = Time.realtimeSinceStartup + StartDelaySeconds;
            while (Time.realtimeSinceStartup < until) await Task.Yield();

            await Step("packs-ensure-all", async () =>
            {
                var op = ContentPacks.Ensure(ContentPacks.AllPacks());
                await Poll(() => op.IsDone, PacksTimeoutSeconds, "content packs");
                if (op.Failed) throw new Exception(op.Error);
            });
            await Step("pack-fighter-animation", () => Require(ContentPacks.Load<Texture2D>("Animations/Kaia/Cast"), "Animations/Kaia/Cast"));
            await Step("pack-stage-layer", () => Require(ContentPacks.Load<Texture2D>("Stages/Mountain/Full"), "Stages/Mountain/Full"));
            await Step("pack-sfx-clip", () =>
            {
                var clips = ContentPacks.LoadAll<AudioClip>("Audio/Sfx");
                if (clips.Length == 0) throw new Exception("no AudioClip in Audio/Sfx");
                return Task.CompletedTask;
            });
            await Step("pack-pose-model", () => Require(ContentPacks.Load<ModelAsset>("Models/movenet_lightning"), "Models/movenet_lightning"));

            // A player whose saved age does not allow online play (under 13) never signs in, not even through this test
            // link (security review 2026-12-03). A fresh profile with no age yet (the CI smoke test) still runs it.
            var gm = FindAnyObjectByType<GameManager>();
            bool childProfile = gm != null && gm.Save != null && !PlayerIdentity.NeedsAge(gm.Save.ageBand) &&
                                !PlayerIdentity.OnlineAllowed(gm.Save.ageBand);
            if (childProfile) UnityEngine.Debug.Log("[SelfTest] online steps skipped: this player's age does not allow online play");
            else
            {
                await Step("services-sign-in", async () =>
                {
                    string err = await WithTimeout(NetworkRoomManager.EnsureSignedInAsync(), ServiceTimeoutSeconds, "sign-in");
                    if (err != null) throw new Exception(err);
                });
                await Step("name-server-stats", async () =>
                {
                    // never throws: failure comes back as ServiceUnavailable. Up to 3 tries (2 s, 4 s apart), like a player
                    // retrying: one transient Cloud Code hiccup from the CI runner must not block a deploy (2026-11-29 run).
                    ChibiNameReply r = default;
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        if (attempt > 0)
                        {
                            float until = Time.realtimeSinceStartup + 2f * attempt;
                            while (Time.realtimeSinceStartup < until) await Task.Yield();
                        }
                        r = await new ChibiNameRegistry().StatsAsync();
                        if (r.Status != ChibiNameStatus.ServiceUnavailable) break;
                        Debug.Log("[SelfTest] name-server-stats attempt " + (attempt + 1) + " unavailable");
                    }
                    if (r.Status == ChibiNameStatus.ServiceUnavailable) throw new Exception("name server unavailable after 3 tries");
                });
                await Step("lobby-query", async () =>
                {
                    var resp = await WithTimeout(LobbyService.Instance.QueryLobbiesAsync(new QueryLobbiesOptions { Count = 1 }), ServiceTimeoutSeconds, "lobby query");
                    if (resp == null) throw new Exception("null response");
                });
                await Step("relay-regions", async () =>
                {
                    var regions = await WithTimeout(RelayService.Instance.ListRegionsAsync(), ServiceTimeoutSeconds, "relay regions");
                    if (regions == null || regions.Count == 0) throw new Exception("no Relay regions");
                });
            }
            await Step("pose-inference", RunPoseInference);

            if (failed.Count == 0) Debug.Log("[SelfTest] PASS " + checks + " checks in " + total.ElapsedMilliseconds + " ms");
            else Debug.Log("[SelfTest] FAIL " + string.Join(", ", failed));
        }

        async Task Step(string name, Func<Task> body)
        {
            var sw = Stopwatch.StartNew();
            checks++;
            try
            {
                await body();
                Debug.Log("[SelfTest] " + name + " ok (" + sw.ElapsedMilliseconds + " ms)");
            }
            catch (Exception e)
            {
                failed.Add(name);
                Debug.Log("[SelfTest] " + name + " FAIL: " + e.GetType().Name + ": " + e.Message);
            }
        }

        static Task Require(UnityEngine.Object asset, string key)
        {
            if (asset == null) throw new Exception(key + " did not load");
            return Task.CompletedTask;
        }

        /// <summary>Same load as MoveNetPoseSource.EnsureLoaded, then ONE inference on a blank 192x192 input (no webcam).</summary>
        static async Task RunPoseInference()
        {
            var asset = ContentPacks.Load<ModelAsset>("Models/movenet_lightning");
            if (asset == null) throw new Exception("pose model not loaded");
            Worker worker = null;
            Tensor<int> input = null;
            try
            {
                var model = ModelLoader.Load(asset);
                var backend = SystemInfo.supportsComputeShaders ? BackendType.GPUCompute : BackendType.CPU;
                worker = new Worker(model, backend);
                input = new Tensor<int>(new TensorShape(1, 192, 192, 3));   // zero-filled: a black image
                worker.Schedule(input);
                var output = worker.PeekOutput() as Tensor<float>;
                if (output == null) throw new Exception("model output is not a float tensor");
                output.ReadbackRequest();
                await Poll(() => output.IsReadbackRequestDone(), ServiceTimeoutSeconds, "inference readback");
                var values = output.DownloadToArray();
                if (values == null || values.Length != 17 * 3) throw new Exception("unexpected output length " + (values == null ? -1 : values.Length));
                foreach (float v in values) if (float.IsNaN(v)) throw new Exception("output contains NaN");
            }
            finally
            {
                worker?.Dispose();
                input?.Dispose();
            }
        }

        static async Task Poll(Func<bool> done, float timeoutSeconds, string what)
        {
            float deadline = Time.realtimeSinceStartup + timeoutSeconds;
            while (!done())
            {
                if (Time.realtimeSinceStartup > deadline) throw new TimeoutException(what + " timed out after " + timeoutSeconds + " s");
                await Task.Yield();
            }
        }

        /// <summary>Frame-polled timeout (no timer threads: the web build is single-threaded).</summary>
        static async Task<T> WithTimeout<T>(Task<T> task, float timeoutSeconds, string what)
        {
            await Poll(() => task.IsCompleted, timeoutSeconds, what);
            return await task;   // rethrows the original exception
        }
    }
}
