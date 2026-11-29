using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace ChibiClash.EditorTools
{
    /// <summary>
    /// Load-time player settings of the web build (docs/web-loading-perf.md). <see cref="Apply"/> sets them for one WebGL
    /// build and <see cref="Restore"/> puts every old value back afterwards, so the editor, ProjectSettings.asset and the
    /// Windows build keep their own settings. Every change is written to build-info.txt as "name: old -> new".
    /// Editor-only, used by <see cref="WebBuild"/>.
    /// </summary>
    /// <remarks>
    /// The values are the lead's decisions of 2026-11-28: the first visit must open as fast as possible on a slow line
    /// (~0.94 MB/s, 2.2 s to the first byte), while runtime speed and quality stay the same.
    /// </remarks>
    public sealed class WebBuildPerf
    {
        /// <summary>
        /// Brotli, unpacked by the loader itself (<see cref="DecompressionFallback"/>), because GitHub Pages cannot be
        /// told to send Content-Encoding for pre-compressed files. Brotli is the smallest download. The measured
        /// alternative (Disabled: Pages then gzips on the fly and the browser unpacks natively) is described in
        /// docs/web-loading-perf.md; switching is this constant plus <see cref="DecompressionFallback"/> = false.
        /// </summary>
        public const WebGLCompressionFormat Compression = WebGLCompressionFormat.Brotli;

        /// <summary>The loader unpacks the build files in JavaScript (Pages sends no Content-Encoding for them).</summary>
        public const bool DecompressionFallback = true;

        /// <summary>
        /// Medium: package and game assemblies are stripped too (the default, Minimal, copied every package assembly
        /// whole). Assets/link.xml keeps the code that is only reached by reflection or from content packs.
        /// </summary>
        public const ManagedStrippingLevel Stripping = ManagedStrippingLevel.Medium;

        /// <summary>IL2CPP keeps generating code for speed: rollback netcode re-simulates frames, so runtime speed matters.</summary>
        public const Il2CppCodeGeneration CodeGeneration = Il2CppCodeGeneration.OptimizeSpeed;

        /// <summary>
        /// Emscripten optimisation of the wasm (UnityEditor.WebGL.WasmCodeOptimization): fastest code, with link-time
        /// optimisation. DiskSizeLTO (smallest) was tried first (8.5 MB wasm); the user then asked for super smooth play
        /// with no quality loss (2026-11-29), so runtime speed wins over ~1-2 MB of download.
        /// </summary>
        public const string CodeOptimization = "RuntimeSpeedLTO";

        /// <summary>The branded loading page in <see cref="TemplateFolder"/>.</summary>
        public const string Template = "PROJECT:ChibiClash";

        /// <summary>Folder of the web page template (index.html and TemplateData/).</summary>
        public const string TemplateFolder = "Assets/WebGLTemplates/ChibiClash";

        readonly List<KeyValuePair<string, Action>> undo = new List<KeyValuePair<string, Action>>();
        readonly StringBuilder log;

        WebBuildPerf(StringBuilder log) { this.log = log; }

        /// <summary>
        /// Switch the web settings on and note "old -> new" in <paramref name="info"/>. A setting this editor does not
        /// have is noted and skipped, never fatal. Always call <see cref="Restore"/> afterwards (finally block).
        /// </summary>
        public static WebBuildPerf Apply(StringBuilder info)
        {
            var p = new WebBuildPerf(info ?? new StringBuilder());
            p.log.AppendLine("web settings (old -> new, restored after the build):");
            p.Set("compression", () => PlayerSettings.WebGL.compressionFormat, v => PlayerSettings.WebGL.compressionFormat = v, Compression);
            p.Set("decompressionFallback", () => PlayerSettings.WebGL.decompressionFallback, v => PlayerSettings.WebGL.decompressionFallback = v, DecompressionFallback);
            // Hashed file names let the page cache the build files as "immutable" (no request at all on a repeat visit).
            p.Set("nameFilesAsHashes", () => PlayerSettings.WebGL.nameFilesAsHashes, v => PlayerSettings.WebGL.nameFilesAsHashes = v, true);
            p.Set("dataCaching", () => PlayerSettings.WebGL.dataCaching, v => PlayerSettings.WebGL.dataCaching = v, true);
            p.SetWasm2023(true);
            p.Set("managedStripping", () => PlayerSettings.GetManagedStrippingLevel(NamedBuildTarget.WebGL),
                v => PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.WebGL, v), Stripping);
            p.Set("il2cppCodeGeneration", () => PlayerSettings.GetIl2CppCodeGeneration(NamedBuildTarget.WebGL),
                v => PlayerSettings.SetIl2CppCodeGeneration(NamedBuildTarget.WebGL, v), CodeGeneration);
            p.SetCodeOptimization(CodeOptimization);
            // Unity's splash screen: its logo texture was 2.67 MB of the base download (2026-11-29 build report) and it
            // holds the first frame for ~2 s. Unity 6 lets every plan turn it off; the page shows our own splash instead.
            p.Set("splashScreen", () => PlayerSettings.SplashScreen.show, v => PlayerSettings.SplashScreen.show = v, false);
            // show=false alone still shipped the 2.67 MB logo texture (2026-11-29 build 46269583657): turn the logo off too.
            p.Set("splashUnityLogo", () => PlayerSettings.SplashScreen.showUnityLogo, v => PlayerSettings.SplashScreen.showUnityLogo = v, false);
            if (File.Exists(Path.Combine(TemplateFolder, "index.html")))
                p.Set("template", () => PlayerSettings.WebGL.template, v => PlayerSettings.WebGL.template = v, Template);
            else
                p.Note("template: " + TemplateFolder + "/index.html missing, kept " + PlayerSettings.WebGL.template);
            return p;
        }

        /// <summary>Put every changed setting back, newest first. Never throws: a failed restore is logged as an error.</summary>
        public void Restore()
        {
            for (int i = undo.Count - 1; i >= 0; i--)
            {
                try { undo[i].Value(); }
                catch (Exception e) { Debug.LogError("[WebBuild] could not restore " + undo[i].Key + ": " + Inner(e).Message); }
            }
            undo.Clear();
        }

        /// <summary>
        /// Wasm 2023 (native wasm exceptions, SIMD, bulk memory): smaller and faster code. Needs a 2023+ browser; the
        /// page checks for it and asks older browsers to update. PlayerSettings.WebGL.wasm2023 is read by reflection,
        /// with the serialized "webWasm2023" player setting as a fallback.
        /// </summary>
        void SetWasm2023(bool on)
        {
            var prop = typeof(PlayerSettings.WebGL).GetProperty("wasm2023", BindingFlags.Public | BindingFlags.Static);
            if (prop != null && prop.CanWrite && prop.PropertyType == typeof(bool))
            {
                Set("wasm2023", () => (bool)prop.GetValue(null), v => prop.SetValue(null, v), on);
                return;
            }
            var asset = Unsupported.GetSerializedAssetInterfaceSingleton("PlayerSettings");
            var so = asset != null ? new SerializedObject(asset) : null;
            if (so == null || so.FindProperty("webWasm2023") == null)
            {
                Note("wasm2023: setting not found in this editor, left as is");
                return;
            }
            Set("wasm2023 (serialized)", () => { so.Update(); return so.FindProperty("webWasm2023").boolValue; },
                v => { so.FindProperty("webWasm2023").boolValue = v; so.ApplyModifiedPropertiesWithoutUndo(); }, on);
        }

        /// <summary>
        /// WebGL "Code Optimization" (UnityEditor.WebGL.UserBuildSettings.codeOptimization), by reflection because that
        /// type lives in the WebGL module, which an editor without WebGL support does not load. Fallback: the platform
        /// setting string the module stores ("disksizelto").
        /// </summary>
        void SetCodeOptimization(string value)
        {
            Type type = null;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try { type = a.GetType("UnityEditor.WebGL.UserBuildSettings", false); }
                catch (Exception) { type = null; }
                if (type != null) break;
            }
            var prop = type != null ? type.GetProperty("codeOptimization", BindingFlags.Public | BindingFlags.Static) : null;
            if (prop != null && prop.CanWrite && prop.PropertyType.IsEnum && Enum.GetNames(prop.PropertyType).Contains(value))
            {
                object target = Enum.Parse(prop.PropertyType, value);
                Set("codeOptimization", () => prop.GetValue(null), v => prop.SetValue(null, v), target);
                return;
            }
            Set("codeOptimization (platform setting)", () => EditorUserBuildSettings.GetPlatformSettings("WebGL", "CodeOptimization"),
                v => EditorUserBuildSettings.SetPlatformSettings("WebGL", "CodeOptimization", v), value.ToLowerInvariant());
        }

        void Set<T>(string name, Func<T> get, Action<T> set, T value)
        {
            T old;
            try
            {
                old = get();
                set(value);
            }
            catch (Exception e)
            {
                Note(name + ": not changed (" + Inner(e).GetType().Name + ": " + Inner(e).Message + ")");
                return;
            }
            undo.Add(new KeyValuePair<string, Action>(name, () => set(old)));
            Note(name + ": " + old + " -> " + value + (Equals(old, value) ? " (unchanged)" : ""));
        }

        void Note(string line)
        {
            log.AppendLine("  " + line);
            Debug.Log("[WebBuild] " + line);
        }

        static Exception Inner(Exception e) => e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;

        /// <summary>
        /// Public build facts for build-info.txt (the file is published next to index.html): every file in Build/ with
        /// its size, the engine modules the build kept and why, and the 25 largest assets in the build. Paths outside
        /// the project are reduced to a file name (<see cref="PublicPath"/>); the command line is never written.
        /// </summary>
        public static string Report(BuildReport report, string output)
        {
            var sb = new StringBuilder();
            string build = Path.Combine(output, "Build");
            sb.AppendLine("files in Build/ (as served):");
            long total = 0;
            if (Directory.Exists(build))
            {
                foreach (var f in new DirectoryInfo(build).GetFiles().OrderByDescending(f => f.Length))
                {
                    total += f.Length;
                    sb.AppendLine("  " + Mb(f.Length) + "  " + f.Name);
                }
            }
            sb.AppendLine("  " + Mb(total) + "  total");
            if (report == null) return sb.ToString();

            var stripping = report.strippingInfo;
            if (stripping != null)
            {
                var modules = stripping.includedModules.OrderBy(m => m, StringComparer.Ordinal).ToList();
                sb.AppendLine("engine modules kept (" + modules.Count + "), first reasons:");
                foreach (var m in modules)
                {
                    var why = stripping.GetReasonsForIncluding(m).Take(4).ToList();
                    sb.AppendLine("  " + m + (why.Count > 0 ? ": " + string.Join(", ", why) : ""));
                }
            }

            var largest = report.packedAssets
                .SelectMany(p => p.contents)
                .OrderByDescending(c => c.packedSize)
                .Take(25)
                .ToList();
            sb.AppendLine("largest assets in the build (" + largest.Count + "):");
            foreach (var c in largest)
                sb.AppendLine("  " + Mb((long)c.packedSize) + "  " + (c.type != null ? c.type.Name : "?") + "  " + PublicPath(c.sourceAssetPath));
            return sb.ToString();
        }

        /// <summary>
        /// A project path as-is ("Assets/...", "Packages/...", "Resources/unity_builtin_extra"), anything that could
        /// name a folder on the build machine as "(outside the project) file.ext", and an empty path as "(built-in)".
        /// </summary>
        public static string PublicPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return "(built-in)";
            string p = path.Replace('\\', '/');
            bool outside = p.StartsWith("/", StringComparison.Ordinal) || p.Contains(":") || p.Contains("..") || p.StartsWith("~", StringComparison.Ordinal);
            if (!outside) return p;
            int slash = p.LastIndexOf('/');
            return "(outside the project) " + (slash >= 0 ? p.Substring(slash + 1) : p);
        }

        static string Mb(long bytes) => (bytes / (1024.0 * 1024.0)).ToString("0.00", CultureInfo.InvariantCulture) + " MB";
    }
}
