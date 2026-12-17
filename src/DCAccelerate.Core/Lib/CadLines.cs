using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Copy CAD Lines - the pure part (no Revit): the layer list, the line
    /// style choice, flattening points onto the target plane and the report
    /// (port of lib/pymep_cad_lines.py).
    ///
    /// The Revit side (Commands/CADCoordination/CopyCADLinesCommand.cs)
    /// reads the curves of a linked or imported CAD instance with their layer
    /// names, shows the dialog and makes the detail or model lines.
    /// </summary>
    public static class CadLines
    {
        public const string SETTINGS_LAYERS = "cad_lines_layers";
        public const string SETTINGS_STYLE = "cad_lines_style";
        public const string SETTINGS_MODE = "cad_lines_mode";            // "detail" or "model"
        public const string SETTINGS_LEVEL = "cad_lines_level";
        public const string NO_LAYER = "(no layer)";

        // line styles Revit lists under Lines that cannot be given to a detail or
        // model line (sketch and boundary styles of other tools)
        public static readonly string[] NOT_DRAWABLE =
        {
            "<Sketch>", "<Area Boundary>", "<Room Separation>", "<Space Separation>",
            "<Beam Systems>", "<Insulation Batting Lines>", "<Path of Travel Lines>",
            "<Zone Boundary>", "<MEP Space Separation>",
        };

        public static readonly string[] DEFAULT_STYLES = { "<Thin Lines>", "Thin Lines", "Lines", "<Lines>" };

        /// <summary>One layer of the dialog's list (the Python row dict: name, count, pick).</summary>
        public sealed class LayerRow
        {
            public string Name { get; set; }
            public int Count { get; set; }
            public bool Pick { get; set; }
        }

        /// <summary>The name the way layers and styles are compared and sorted: case aside.</summary>
        public static string Key(object name)
        {
            return Py.Fmt("{0}", name).ToLowerInvariant();
        }

        /// <summary>Python's "for t in ticked": a mapping gives its keys (a string its characters).</summary>
        private static IEnumerable Each(IEnumerable seq)
        {
            if (seq == null) return new object[0];
            var sd = seq as IDictionary<string, object>;
            if (sd != null) return sd.Keys;
            var d = seq as IDictionary;
            if (d != null) return d.Keys;
            return seq;
        }

        /// <summary>
        /// The layers as rows, by name (case aside); the layers in
        /// <paramref name="ticked"/> start ticked.
        /// </summary>
        public static List<LayerRow> LayerRows(IEnumerable<KeyValuePair<string, int>> counts, IEnumerable ticked = null)
        {
            var want = new HashSet<string>(StringComparer.Ordinal);
            foreach (object t in Each(ticked)) want.Add(Key(t));
            var rows = new List<LayerRow>();
            foreach (KeyValuePair<string, int> kv in Py.Sorted(counts, c => Key(c.Key)))
                rows.Add(new LayerRow { Name = kv.Key, Count = kv.Value, Pick = want.Contains(Key(kv.Key)) });
            return rows;
        }

        /// <summary>True when every word of text is in name (case aside).</summary>
        public static bool Matches(string name, string text)
        {
            List<string> words = Py.Split(Key(string.IsNullOrEmpty(text) ? "" : text));
            string n = Key(name);
            foreach (string w in words)
            {
                if (w.Length == 0) continue;
                if (!Py.In(w, n)) return false;
            }
            return true;
        }

        /// <summary>
        /// A DataView RowFilter keeping the rows whose Layer holds every word
        /// of text - "" for no filter. Quotes are doubled and the LIKE
        /// wildcards bracketed so any layer name can be searched for.
        /// </summary>
        public static string RowFilter(string text)
        {
            var parts = new List<string>();
            foreach (string word in Py.Split(string.IsNullOrEmpty(text) ? "" : text))
            {
                string w = word.Replace("'", "''");
                var sb = new StringBuilder(w.Length + 8);
                foreach (char ch in w)
                {
                    if ("[]*%".IndexOf(ch) >= 0) sb.Append('[').Append(ch).Append(']');
                    else sb.Append(ch);
                }
                parts.Add(Py.Fmt("Layer LIKE '%{0}%'", sb.ToString()));
            }
            return string.Join(" AND ", parts);
        }

        /// <summary>
        /// The line style names a detail or model line can take, sorted with
        /// the &lt;...&gt; system styles first.
        /// </summary>
        public static List<string> UsableStyles(IEnumerable<string> names)
        {
            // set(names): each name once (here in the order first met - a Python set has none)
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var kept = new List<string>();
            foreach (string n in names)
            {
                if (!seen.Add(n)) continue;
                if (Array.IndexOf(NOT_DRAWABLE, n) < 0) kept.Add(n);
            }
            return Py.Sorted(kept, n => (Py.StartsWith(n, "<") ? 0 : 1, Key(n)));
        }

        /// <summary>
        /// The style to offer: the one used last time when it is still
        /// there, else thin lines, else the first (null when there is none).
        /// </summary>
        public static string DefaultStyle(IList<string> names, string remembered = null)
        {
            if (!string.IsNullOrEmpty(remembered) && names.Contains(remembered)) return remembered;
            foreach (string n in DEFAULT_STYLES)
            {
                if (names.Contains(n)) return n;
            }
            return names.Count > 0 ? names[0] : null;
        }

        /// <summary>True when the heights all agree (a curve drawn flat).</summary>
        public static bool IsFlat(IEnumerable<double> zs, double tol = 1e-6)
        {
            // max(zs) - min(zs), each found the way Python finds it (first winner kept)
            bool any = false;
            double hi = 0.0, lo = 0.0;
            foreach (double z in zs)
            {
                if (!any) { hi = z; lo = z; any = true; continue; }
                if (z > hi) hi = z;
                if (z < lo) lo = z;
            }
            return !any || hi - lo <= tol;
        }

        /// <summary>
        /// Consecutive pairs of (x, y, z) points as line ends on the plane at
        /// height z, skipping any shorter than minLen (in plan).
        /// </summary>
        public static List<((double X, double Y, double Z) A, (double X, double Y, double Z) B)> Segments(
            IEnumerable<(double X, double Y, double Z)> points, double z, double minLen)
        {
            var res = new List<((double X, double Y, double Z) A, (double X, double Y, double Z) B)>();
            (double X, double Y, double Z)? prev = null;
            foreach ((double X, double Y, double Z) p in points)
            {
                (double X, double Y, double Z) q = (p.X, p.Y, z);
                if (prev != null && Py.Hypot(q.X - prev.Value.X, q.Y - prev.Value.Y) >= minLen)
                {
                    res.Add((prev.Value, q));
                    prev = q;
                }
                else if (prev == null)
                {
                    prev = q;
                }
            }
            return res;
        }

        /// <summary>Lines on the ticked layers.</summary>
        public static int Total(IEnumerable<LayerRow> rows)
        {
            int n = 0;
            foreach (LayerRow r in rows)
            {
                if (r.Pick) n += r.Count;
            }
            return n;
        }

        /// <summary>
        /// [layer, made, failed, too short] for every layer that had a line,
        /// by name; and the totals row last.
        /// </summary>
        public static List<object[]> ReportRows(IDictionary<string, int> made, IDictionary<string, int> failed,
                                                IDictionary<string, int> shortLines)
        {
            // set(made) | set(failed) | set(short), in the order first met
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var names = new List<string>();
            foreach (IDictionary<string, int> d in new[] { made, failed, shortLines })
            {
                foreach (string n in d.Keys)
                {
                    if (seen.Add(n)) names.Add(n);
                }
            }
            var rows = new List<object[]>();
            foreach (string n in Py.Sorted(names, x => Key(x)))
                rows.Add(new object[] { n, Py.Get(made, n, 0), Py.Get(failed, n, 0), Py.Get(shortLines, n, 0) });
            rows.Add(new object[] { "Total", Sum(made), Sum(failed), Sum(shortLines) });
            return rows;
        }

        private static int Sum(IDictionary<string, int> d)
        {
            int n = 0;
            foreach (int v in d.Values) n += v;
            return n;
        }
    }
}
