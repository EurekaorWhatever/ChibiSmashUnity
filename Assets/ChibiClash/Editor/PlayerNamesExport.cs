using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace ChibiClash.EditorTools
{
    /// <summary>
    /// Writes every player name in use (the server's one name list, Cloud Save "chibi-names-XX") to ONE file:
    /// <c>&lt;project&gt;/PlayerNames/player-names.csv</c> (columns: name, claimed_at_utc; no player ids). The folder is
    /// git-ignored: it is player data. Editor-only, in Play Mode (the game's Unity sign-in is used).
    /// </summary>
    /// <remarks>
    /// The server only answers player ids listed in EXPORT_PLAYER_IDS in Chibi_Clash.js. The first time, this menu
    /// offers to add this editor's player id there and deploy the script (Chibi Clash > Deploy Name Server); run the
    /// export again once the deploy log says "deployed=1 of 1".
    /// </remarks>
    public static class PlayerNamesExport
    {
        /// <summary>Folder (under the project) that holds the exported file.</summary>
        public const string Folder = "PlayerNames";
        /// <summary>The exported file name.</summary>
        public const string FileName = "player-names.csv";
        const int Shards = 256;   // SHARDS in Chibi_Clash.js; never changes

        [Serializable] class Entry { public string name; public double claimedAt; }
        [Serializable] class Reply { public string status; public string reason; public string playerId; public Entry[] names; }

        [MenuItem("Chibi Clash/Export Player Names (CSV)", true)]
        static bool CanExport() => Application.isPlaying;

        /// <summary>Download all names (256 server calls) and write the CSV; the file is shown when done.</summary>
        [MenuItem("Chibi Clash/Export Player Names (CSV)")]
        public static async void Export()
        {
            var registry = new Netcode.ChibiNameRegistry();
            var all = new List<Entry>();
            try
            {
                for (int s = 0; s < Shards; s++)
                {
                    if (EditorUtility.DisplayCancelableProgressBar("Export player names", "Reading names " + (s + 1) + " / " + Shards, (s + 1f) / Shards))
                    { Debug.Log("[PlayerNamesExport] cancelled"); return; }
                    string json = await registry.CallRawAsync("export", s.ToString());
                    if (json == null) { Debug.LogWarning("[PlayerNamesExport] could not sign in to Unity (check the internet)."); return; }
                    var r = JsonUtility.FromJson<Reply>(json);
                    if (r == null || r.status != "ok")
                    {
                        EditorUtility.ClearProgressBar();
                        if (r != null && !string.IsNullOrEmpty(r.playerId)) OfferAccess(r.playerId);
                        else Debug.LogWarning("[PlayerNamesExport] server refused: " + json +
                                              " (deploy the name server first: Chibi Clash > Deploy Name Server)");
                        return;
                    }
                    if (r.names != null) all.AddRange(r.names);
                }
            }
            catch (Exception e) { Debug.LogWarning("[PlayerNamesExport] failed: " + e.Message); return; }
            finally { EditorUtility.ClearProgressBar(); }

            all.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
            string path = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", Folder, FileName);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, ToCsv(all), new UTF8Encoding(true));   // BOM: Excel opens Thai and other scripts correctly
            Debug.Log("[PlayerNamesExport] " + all.Count + " name(s) written to " + path);
            EditorUtility.RevealInFinder(path);
        }

        /// <summary>The CSV text: header, then one row per name (UTC time of the claim).</summary>
        public static string ToCsv(IEnumerable<(string name, double claimedAtMs)> rows)
        {
            var sb = new StringBuilder("name,claimed_at_utc\n");
            foreach (var (name, ms) in rows)
            {
                string when = ms > 0 ? DateTimeOffset.FromUnixTimeMilliseconds((long)ms).UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) : "";
                sb.Append(Csv(name)).Append(',').Append(when).Append('\n');
            }
            return sb.ToString();
        }

        static string ToCsv(List<Entry> all)
        {
            var rows = new List<(string, double)>(all.Count);
            foreach (var e in all) rows.Add((e.name, e.claimedAt));
            return ToCsv(rows);
        }

        /// <summary>One CSV field: quoted when needed; a leading = + - @ is prefixed with ' (no spreadsheet formulas).</summary>
        public static string Csv(string v)
        {
            v = v ?? "";
            if (v.Length > 0 && "=+-@".IndexOf(v[0]) >= 0) v = "'" + v;
            return v.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        }

        /// <summary>First run: add this editor's player id to EXPORT_PLAYER_IDS in the script and deploy it.</summary>
        static void OfferAccess(string playerId)
        {
            if (!Regex.IsMatch(playerId, "^[A-Za-z0-9_-]{1,100}$")) return;
            if (!EditorUtility.DisplayDialog("Export player names",
                    "The name server does not know this computer yet.\n\nAllow this editor (player id " + playerId +
                    ") to export the name list? This adds the id to Chibi_Clash.js and deploys it.", "Allow and deploy", "Cancel"))
                return;
            string file = CloudCodeDeploy.ScriptPath;
            string text = File.ReadAllText(file);
            const string marker = "const EXPORT_PLAYER_IDS = [";
            int i = text.IndexOf(marker, StringComparison.Ordinal);
            if (i < 0) { Debug.LogWarning("[PlayerNamesExport] EXPORT_PLAYER_IDS not found in " + file); return; }
            if (text.IndexOf("\"" + playerId + "\"", StringComparison.Ordinal) < 0)
            {
                int at = i + marker.Length;
                bool empty = text[at] == ']';
                text = text.Insert(at, "\"" + playerId + "\"" + (empty ? "" : ", "));
                File.WriteAllText(file, text, new UTF8Encoding(false));
                AssetDatabase.ImportAsset(file);
            }
            CloudCodeDeploy.DeployNames();
            Debug.Log("[PlayerNamesExport] access added; when the deploy log says deployed=1 of 1, run Export Player Names again.");
        }
    }
}
