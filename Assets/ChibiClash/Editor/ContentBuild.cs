using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace ChibiClash.EditorTools
{
    /// <summary>
    /// Builds the content packs (AssetBundles of Assets/ChibiClash/Content, see <see cref="ContentPacks"/>) for a target.
    /// Web: <see cref="BuildForWebBuild"/> is called by WebBuild after the player is built and writes the packs next to
    /// index.html (Content/WebGL/). Windows / other standalone: a build preprocessor writes them into
    /// Assets/StreamingAssets/Content/&lt;platform&gt;/ so the player picks them up, and removes them again afterwards.
    /// Editor Play Mode needs no bundles (ContentPacks reads the Content folder directly).
    /// </summary>
    public sealed class ContentBuild : IPreprocessBuildWithReport, IPostprocessBuildWithReport
    {
        /// <summary>Command-line flag: build LZMA bundles instead of LZ4 (see docs/web-loading.md for the measurement).</summary>
        public const string LzmaFlag = "-chibiPackLzma";
        const string StreamingRoot = "Assets/StreamingAssets";
        const string StreamingContent = "Assets/StreamingAssets/Content";
        const string CreatedKey = "ChibiClash.ContentBuild.CreatedStreaming";
        const int WebCrunchQuality = 50;

        /// <inheritdoc/>
        public int callbackOrder => -100;

        /// <summary>Platform folder name for <paramref name="t"/> (same names as ContentPacks.PlatformFolder at runtime).</summary>
        public static string FolderFor(BuildTarget t)
        {
            switch (t)
            {
                case BuildTarget.WebGL: return "WebGL";
                case BuildTarget.StandaloneWindows: case BuildTarget.StandaloneWindows64: return "Windows";
                case BuildTarget.StandaloneOSX: return "OSX";
                case BuildTarget.StandaloneLinux64: return "Linux";
                case BuildTarget.Android: return "Android";
                case BuildTarget.iOS: return "iOS";
                default: return t.ToString();
            }
        }

        /// <summary>True for the standalone desktop targets whose packs go into StreamingAssets.</summary>
        public static bool IsStandalone(BuildTarget t) =>
            t == BuildTarget.StandaloneWindows || t == BuildTarget.StandaloneWindows64 ||
            t == BuildTarget.StandaloneOSX || t == BuildTarget.StandaloneLinux64;

        /// <summary>Groups every file of the Content folder into one AssetBundleBuild per pack (name = pack, address = key).</summary>
        public static List<AssetBundleBuild> Collect(List<string> unmapped = null)
        {
            var assets = new Dictionary<string, List<string>>();
            var keys = new Dictionary<string, List<string>>();
            if (!Directory.Exists(ContentPacks.ContentRoot)) return new List<AssetBundleBuild>();
            var files = Directory.GetFiles(ContentPacks.ContentRoot, "*", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.Ordinal);
            foreach (var f in files)
            {
                if (f.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
                string asset = f.Replace('\\', '/');
                string key = asset.Substring(ContentPacks.ContentRoot.Length + 1);
                int dot = key.LastIndexOf('.');
                if (dot > key.LastIndexOf('/')) key = key.Substring(0, dot);
                string pack = ContentPacks.PackOf(key);
                if (pack == null) { unmapped?.Add(asset); continue; }
                if (!assets.TryGetValue(pack, out var a)) { assets[pack] = a = new List<string>(); keys[pack] = new List<string>(); }
                a.Add(asset);
                keys[pack].Add(key);
            }
            return assets.Keys.OrderBy(k => k, StringComparer.Ordinal).Select(p => new AssetBundleBuild
            {
                assetBundleName = p,
                assetNames = assets[p].ToArray(),
                addressableNames = keys[p].ToArray(),
            }).ToList();
        }

        /// <summary>
        /// Builds every pack for <paramref name="target"/> into <paramref name="outDir"/> (cleared first), writes index.txt and
        /// removes the .manifest files. Returns one text block with a line per pack (size, hash). Throws on a failed build.
        /// </summary>
        public static string BuildPacks(BuildTarget target, string outDir, bool lzma = false)
        {
            var builds = Collect();
            if (builds.Count == 0) throw new InvalidOperationException("no content under " + ContentPacks.ContentRoot);
            if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
            Directory.CreateDirectory(outDir);
            var opts = BuildAssetBundleOptions.None;   // builds are deterministic: same input = same hash, so browsers keep unchanged packs
            if (!lzma) opts |= BuildAssetBundleOptions.ChunkBasedCompression;   // LZ4
            var manifest = BuildPipeline.BuildAssetBundles(outDir, builds.ToArray(), opts, target);
            if (manifest == null) throw new InvalidOperationException("BuildAssetBundles failed for " + target);

            var index = new ContentIndex();
            var sb = new StringBuilder();
            long total = 0;
            foreach (var b in builds)
            {
                string path = Path.Combine(outDir, b.assetBundleName);
                BuildPipeline.GetCRCForAssetBundle(path, out uint crc);
                long bytes = new FileInfo(path).Length;
                total += bytes;
                string hash = manifest.GetAssetBundleHash(b.assetBundleName).ToString();
                index.Set(new ContentPackEntry { name = b.assetBundleName, hash = hash, crc = crc, bytes = bytes });
                sb.AppendLine("  pack " + b.assetBundleName + ": " + Mb(bytes) + ", " + b.assetNames.Length + " asset(s)");
            }
            File.WriteAllText(Path.Combine(outDir, ContentIndex.FileName), index.Format());
            foreach (var m in Directory.GetFiles(outDir, "*.manifest")) File.Delete(m);
            string top = Path.Combine(outDir, new DirectoryInfo(outDir).Name);   // the manifest bundle itself, not needed at runtime
            if (File.Exists(top)) File.Delete(top);
            sb.Insert(0, "content packs (" + (lzma ? "LZMA" : "LZ4") + ", " + target + "): " + builds.Count + " pack(s), " + Mb(total) + " total\n");
            return sb.ToString().TrimEnd();
        }

        static string Mb(long bytes) => (bytes / (1024.0 * 1024.0)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " MB";

        /// <summary>
        /// Called by WebBuild after the player build: builds the WebGL packs into <c>&lt;output&gt;/Content/WebGL</c> and returns the
        /// text for build-info.txt (per-pack sizes and the initial download files). Never throws: a failure is returned as text
        /// so the player build is not lost.
        /// </summary>
        public static string BuildForWebBuild(string output)
        {
            try
            {
                bool lzma = Environment.GetCommandLineArgs().Any(a => string.Equals(a, LzmaFlag, StringComparison.OrdinalIgnoreCase));
                string text = BuildPacks(BuildTarget.WebGL, Path.Combine(Path.Combine(output, "Content"), FolderFor(BuildTarget.WebGL)), lzma);
                var sb = new StringBuilder(text);
                string build = Path.Combine(output, "Build");
                if (Directory.Exists(build))
                {
                    sb.AppendLine();
                    sb.AppendLine("initial download (Build/):");
                    foreach (var f in Directory.GetFiles(build).OrderBy(x => x, StringComparer.Ordinal))
                        sb.AppendLine("  " + Path.GetFileName(f) + ": " + Mb(new FileInfo(f).Length));
                }
                Debug.Log("[ContentBuild] " + text);
                return sb.ToString();
            }
            catch (Exception e)
            {
                Debug.LogError("[ContentBuild] failed: " + e);
                return "content packs FAILED: " + e.Message;
            }
        }

        /// <summary>
        /// Web download size: crunch-compress every texture under the Content folder (the same recipe WebBuild applies to
        /// Resources). Writes .meta importer settings, so it runs only on the CI runner (WebBuild.OnCiRunner).
        /// </summary>
        public static string CrunchContentForWeb()
        {
            var guids = AssetDatabase.FindAssets("t:Texture2D", new[] { ContentPacks.ContentRoot });
            int changed = 0;
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var guid in guids)
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    if (!(AssetImporter.GetAtPath(path) is TextureImporter ti)) continue;
                    var web = ti.GetPlatformTextureSettings("WebGL");
                    web.overridden = true;
                    ti.mipmapEnabled = false;                       // mipmapped NPOT textures are not block-compressed (see WebBuild)
                    web.maxTextureSize = ti.maxTextureSize;
                    web.format = ti.DoesSourceTextureHaveAlpha() ? TextureImporterFormat.DXT5Crunched : TextureImporterFormat.DXT1Crunched;
                    web.crunchedCompression = true;
                    web.compressionQuality = WebCrunchQuality;
                    ti.SetPlatformTextureSettings(web);
                    ti.SaveAndReimport();
                    changed++;
                }
            }
            finally { AssetDatabase.StopAssetEditing(); }
            string msg = "crunch (content): " + guids.Length + " texture(s) found, " + changed + " changed under " + ContentPacks.ContentRoot;
            Debug.Log("[ContentBuild] " + msg);
            return msg;
        }

        // ---------------------------------------------------------------- standalone builds (Windows PC)

        /// <inheritdoc/>
        public void OnPreprocessBuild(BuildReport report)
        {
            var t = report.summary.platform;
            if (!IsStandalone(t)) return;   // WebGL packs are built by WebBuild next to index.html
            bool existed = Directory.Exists(StreamingRoot);
            string dir = StreamingContent + "/" + FolderFor(t);
            string text = BuildPacks(t, dir, false);
            SessionState.SetBool(CreatedKey, !existed);
            AssetDatabase.Refresh();
            Debug.Log("[ContentBuild] " + text);
        }

        /// <inheritdoc/>
        public void OnPostprocessBuild(BuildReport report)
        {
            if (!IsStandalone(report.summary.platform)) return;
            // The bundles are inside the player now: remove them from the project so the editor does not import them.
            if (Directory.Exists(StreamingContent)) Directory.Delete(StreamingContent, true);
            if (File.Exists(StreamingContent + ".meta")) File.Delete(StreamingContent + ".meta");
            if (SessionState.GetBool(CreatedKey, false) && Directory.Exists(StreamingRoot) && Directory.GetFileSystemEntries(StreamingRoot).Length <= 1)
            {
                Directory.Delete(StreamingRoot, true);
                if (File.Exists(StreamingRoot + ".meta")) File.Delete(StreamingRoot + ".meta");
            }
            AssetDatabase.Refresh();
        }

        // ---------------------------------------------------------------- menu

        /// <summary>Menu: builds the packs of the active build target into build/Content/&lt;platform&gt;.</summary>
        [MenuItem("Chibi Clash/Content/Build Packs (active target)")]
        public static void BuildActiveFromMenu()
        {
            var t = EditorUserBuildSettings.activeBuildTarget;
            Debug.Log("[ContentBuild] " + BuildPacks(t, "build/Content/" + FolderFor(t)));
        }

        /// <summary>Menu: builds LZ4 and LZMA packs into build/Content-measure and logs both totals (for choosing the compression).</summary>
        [MenuItem("Chibi Clash/Content/Measure LZ4 vs LZMA (active target)")]
        public static void MeasureCompression()
        {
            var t = EditorUserBuildSettings.activeBuildTarget;
            string lz4 = BuildPacks(t, "build/Content-measure/lz4", false);
            string lzma = BuildPacks(t, "build/Content-measure/lzma", true);
            Debug.Log("[ContentBuild] compression measurement\n" + lz4 + "\n" + lzma);
        }

        /// <summary>Batch entry point: builds the packs of the active target into -customBuildPath (default build/Content).</summary>
        public static void BuildFromCommandLine()
        {
            var t = EditorUserBuildSettings.activeBuildTarget;
            string outDir = (WebBuild.ArgValue("-customBuildPath") ?? "build/Content") + "/" + FolderFor(t);
            bool ok = false;
            try { Debug.Log("[ContentBuild] " + BuildPacks(t, outDir)); ok = true; }
            catch (Exception e) { Debug.LogError("[ContentBuild] " + e); }
            EditorApplication.Exit(ok ? 0 : 1);
        }
    }
}
