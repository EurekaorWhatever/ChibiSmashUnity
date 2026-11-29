using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace ChibiClash.EditorTools
{
    /// <summary>
    /// WebGL post-build step for the HTML first-launch screens (docs/web-onboarding.md). Runs after the other build steps
    /// and only for WebGL. It writes &lt;output&gt;/TemplateData/onboarding-strings.js with the text those screens need in
    /// all 16 languages plus the language list (code, English name, native name), read from Resources/Loc. It also
    /// shrinks the copied onboarding.js / onboarding.css (comments and spaces only) so the first visit downloads less.
    /// </summary>
    /// <example><code>string js = WebOnboardingBuild.BuildStringsJs(WebOnboardingBuild.LocDir);   // what the step writes</code></example>
    public sealed class WebOnboardingBuild : IPostprocessBuildWithReport
    {
        /// <summary>Resources/Loc of the project (languages.json and one table per language).</summary>
        public const string LocDir = "Assets/ChibiClash/Resources/Loc";

        /// <summary>The Loc keys the HTML screens show (onboarding.js has the English text as a fallback).</summary>
        public static readonly string[] Keys =
        {
            "onboarding.welcome", "age.title", "age.body", "age.error", "age.pad_hint", "common.next",
            "lang.backdrop", "lang.title", "lang.subtitle", "lang.search_hint", "lang.no_match",
            "common.retry", "web.getting_ready",
        };

        /// <summary>After ContentBuild (-100) and every default-order step.</summary>
        public int callbackOrder => 1000;

        /// <summary>WebGL only: write the strings file and shrink the onboarding script and style sheet.</summary>
        public void OnPostprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.WebGL) return;
            try
            {
                string dir = Path.Combine(report.summary.outputPath, "TemplateData");
                Directory.CreateDirectory(dir);
                string js = BuildStringsJs(LocDir);
                File.WriteAllText(Path.Combine(dir, "onboarding-strings.js"), js, new UTF8Encoding(false));
                long before = 0, after = 0;
                Shrink(Path.Combine(dir, "onboarding.js"), MinifyJs, ref before, ref after);
                Shrink(Path.Combine(dir, "onboarding.css"), MinifyCss, ref before, ref after);
                Debug.Log("[WebOnboarding] onboarding-strings.js " + Encoding.UTF8.GetByteCount(js) + " B; onboarding js+css " + before + " -> " + after + " B");
            }
            catch (System.Exception e)
            {
                // The page falls back to English and the full files: never fail the build for it.
                Debug.LogWarning("[WebOnboarding] post-build step failed: " + e.Message);
            }
        }

        static void Shrink(string path, System.Func<string, string> minify, ref long before, ref long after)
        {
            if (!File.Exists(path)) return;
            string src = File.ReadAllText(path, Encoding.UTF8), min = minify(src);
            before += Encoding.UTF8.GetByteCount(src);
            after += Encoding.UTF8.GetByteCount(min);
            File.WriteAllText(path, min, new UTF8Encoding(false));
        }

        /// <summary>
        /// The strings file: <c>window.ChibiOnboardingStrings = {"languages":[{"code","name","native"}...],"text":{"en":{...},...}};</c>
        /// Each table holds only <see cref="Keys"/> it has; missing keys fall back to English in the page.
        /// </summary>
        public static string BuildStringsJs(string locDir)
        {
            var langs = Loc.ParseLanguages(File.ReadAllText(Path.Combine(locDir, "languages.json")));
            var sb = new StringBuilder("window.ChibiOnboardingStrings={\"languages\":[");
            for (int i = 0; i < langs.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("{\"code\":").Append(Json(langs[i].code)).Append(",\"name\":").Append(Json(langs[i].name))
                  .Append(",\"native\":").Append(Json(langs[i].native)).Append('}');
            }
            sb.Append("],\"text\":{");
            bool firstTable = true;
            foreach (var l in langs)
            {
                string file = Path.Combine(locDir, l.code + ".json");
                if (!File.Exists(file)) continue;
                Dictionary<string, string> table = Loc.Parse(File.ReadAllText(file));
                if (!firstTable) sb.Append(',');
                firstTable = false;
                sb.Append(Json(l.code)).Append(":{");
                bool firstKey = true;
                foreach (var k in Keys)
                {
                    if (!table.TryGetValue(k, out var v)) continue;
                    if (!firstKey) sb.Append(',');
                    firstKey = false;
                    sb.Append(Json(k)).Append(':').Append(Json(v));
                }
                sb.Append('}');
            }
            sb.Append("}};\n");
            return sb.ToString();
        }

        /// <summary>JSON string literal, safe inside a script (no "&lt;/script", no raw line separators).</summary>
        public static string Json(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s ?? "")
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '<': sb.Append("\\u003c"); break;
                    default:
                        if (c < ' ' || c == (char)0x2028 || c == (char)0x2029) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }

        static readonly Regex TrailingComment = new Regex(@"([;{},)])\s{2,}//.*$");

        /// <summary>
        /// Shrink onboarding.js: drop comment lines, block comments that start a line, trailing "  // ..." comments,
        /// indentation, and spaces next to punctuation outside string literals. Newlines stay (no ASI change).
        /// </summary>
        public static string MinifyJs(string src)
        {
            var lines = new List<string>();
            bool block = false;
            foreach (var raw in src.Replace("\r\n", "\n").Split('\n'))
            {
                string t = raw.Trim();
                if (block) { if (t.Contains("*/")) block = false; continue; }
                if (t.StartsWith("/*")) { if (!t.Contains("*/")) block = true; continue; }
                if (t.Length == 0 || t.StartsWith("//")) continue;
                lines.Add(TrailingComment.Replace(t, "$1"));
            }
            return Squeeze(string.Join("\n", lines), "=+-*/<>!?:;,{}()[]&|") + "\n";
        }

        /// <summary>Shrink onboarding.css: drop comments, indentation, empty lines and spaces next to { } ; : , &gt;.</summary>
        public static string MinifyCss(string src)
        {
            string s = Regex.Replace(src.Replace("\r\n", "\n"), @"/\*.*?\*/", "", RegexOptions.Singleline);
            var lines = new List<string>();
            foreach (var raw in s.Split('\n')) { string t = raw.Trim(); if (t.Length > 0) lines.Add(t); }
            return Squeeze(string.Join("\n", lines), "{};:,>") + "\n";
        }

        /// <summary>Collapse runs of spaces outside '...' / "..." literals; drop them next to punctuation or a line end.</summary>
        static string Squeeze(string s, string punct)
        {
            var o = new StringBuilder(s.Length);
            char quote = '\0';
            int i = 0, n = s.Length;
            while (i < n)
            {
                char c = s[i];
                if (quote != '\0')
                {
                    o.Append(c);
                    if (c == '\\' && i + 1 < n) { o.Append(s[i + 1]); i += 2; continue; }
                    if (c == quote) quote = '\0';
                    i++;
                    continue;
                }
                if (c == '\'' || c == '"') { quote = c; o.Append(c); i++; continue; }
                if (c == ' ')
                {
                    int j = i;
                    while (j < n && s[j] == ' ') j++;
                    char prev = o.Length > 0 ? o[o.Length - 1] : '\n', next = j < n ? s[j] : '\n';
                    if (punct.IndexOf(prev) < 0 && punct.IndexOf(next) < 0 && prev != '\n' && next != '\n') o.Append(' ');
                    i = j;
                    continue;
                }
                o.Append(c);
                i++;
            }
            return o.ToString();
        }
    }
}
