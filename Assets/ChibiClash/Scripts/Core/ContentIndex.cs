using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ChibiClash
{
    /// <summary>One pack of the content index: the bundle file name is the pack name.</summary>
    public struct ContentPackEntry
    {
        /// <summary>Pack (and bundle file) name, e.g. "anim_kaia".</summary>
        public string name;
        /// <summary>AssetBundleManifest hash (32 hex chars): the browser cache key together with the URL.</summary>
        public string hash;
        /// <summary>Bundle CRC from the build (0 = not checked).</summary>
        public uint crc;
        /// <summary>Bundle file size in bytes (progress weights, build-info.txt).</summary>
        public long bytes;
    }

    /// <summary>
    /// The text index written next to the bundles by <c>ContentBuild</c> (<c>index.txt</c>) and read by
    /// <see cref="ContentPacks"/>: one line per pack, "pack &lt;name&gt; &lt;hash&gt; &lt;crc&gt; &lt;bytes&gt;". Pure C#, no Unity types.
    /// </summary>
    public sealed class ContentIndex
    {
        /// <summary>File name of the index inside the platform folder.</summary>
        public const string FileName = "index.txt";
        const string Header = "chibi-content-index 1";

        readonly Dictionary<string, ContentPackEntry> _packs = new Dictionary<string, ContentPackEntry>(StringComparer.OrdinalIgnoreCase);

        /// <summary>All packs, in file order is not kept: use <see cref="TryGet"/>.</summary>
        public IEnumerable<ContentPackEntry> Packs => _packs.Values;

        /// <summary>Number of packs.</summary>
        public int Count => _packs.Count;

        /// <summary>Adds or replaces a pack row.</summary>
        public void Set(ContentPackEntry e) { if (!string.IsNullOrEmpty(e.name)) _packs[e.name] = e; }

        /// <summary>The row of <paramref name="pack"/>, false when the pack is not in the index.</summary>
        public bool TryGet(string pack, out ContentPackEntry e) => _packs.TryGetValue(pack ?? "", out e);

        /// <summary>
        /// Parses index text; null or malformed lines are skipped (a half-written index yields fewer packs, never an
        /// exception). Lines starting with '#' are comments.
        /// </summary>
        public static ContentIndex Parse(string text)
        {
            var ix = new ContentIndex();
            if (string.IsNullOrEmpty(text)) return ix;
            foreach (var raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                var p = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length < 5 || p[0] != "pack") continue;
                if (!uint.TryParse(p[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint crc)) continue;
                if (!long.TryParse(p[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out long bytes)) continue;
                ix.Set(new ContentPackEntry { name = p[1], hash = p[2], crc = crc, bytes = bytes });
            }
            return ix;
        }

        /// <summary>Index text for <see cref="Parse"/>, packs sorted by name (stable diffs).</summary>
        public string Format()
        {
            var names = new List<string>(_packs.Keys);
            names.Sort(StringComparer.OrdinalIgnoreCase);
            var sb = new StringBuilder();
            sb.Append("# ").Append(Header).Append('\n');
            foreach (var n in names)
            {
                var e = _packs[n];
                sb.Append("pack ").Append(e.name).Append(' ').Append(e.hash).Append(' ')
                  .Append(e.crc.ToString(CultureInfo.InvariantCulture)).Append(' ')
                  .Append(e.bytes.ToString(CultureInfo.InvariantCulture)).Append('\n');
            }
            return sb.ToString();
        }
    }
}
