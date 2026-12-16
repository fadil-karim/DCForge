using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using DCForge.Core;

namespace DCForge.Lib
{
    /// <summary>
    /// Annotate - pure logic (port of lib/pymep_annotate.py): how a
    /// selection of parallel runs is grouped into BANKS, how a bank's
    /// arrangement becomes '2x2', and how the label's parts are ordered
    /// onto one or more lines.
    ///
    /// The Annotate button labels PIPES, CONDUITS or DUCTS (one kind at a
    /// time, never a mixture). Each bank - a set of parallel runs
    /// travelling together - gets ONE label built from up to four parts in
    /// the order the dialog sets:
    ///
    ///     PREFIX        free text, e.g. 'HV'
    ///     COMBINATION   the bank's arrangement ACROSS x UP, e.g. '2x2'
    ///     DIAMETER      '150' (or '100/150' when a bank is mixed)
    ///     SLOPE         '1:150' - pipes only, off by default
    ///
    /// each with its own SUFFIX written straight after it (the diameter's
    /// defaults to the diameter symbol, so a bank reads '150' + symbol),
    /// and an optional line break after any part.
    /// </summary>
    public static class Annotate
    {
        // ---------------------------------------------------------------- items
        public const string ITEM_NONE = "";
        public const string ITEM_PREFIX = "prefix";
        public const string ITEM_COMBO = "combination";
        public const string ITEM_DIA = "diameter";
        public const string ITEM_SLOPE = "slope";

        public static readonly string[] ITEMS = { ITEM_PREFIX, ITEM_COMBO, ITEM_DIA, ITEM_SLOPE };

        public static readonly (string key, string label)[] ITEM_LABELS =
        {
            (ITEM_PREFIX, "Prefix"),
            (ITEM_COMBO, "Combination (2x2)"),
            (ITEM_DIA, "Diameter (150)"),
            (ITEM_SLOPE, "Slope (1:150) - pipes only"),
            (ITEM_NONE, "(none)"),
        };

        public const int SLOTS = 4;
        public static readonly string[] DEFAULT_ORDER = { ITEM_PREFIX, ITEM_COMBO, ITEM_DIA, ITEM_NONE };
        public static readonly bool[] DEFAULT_BREAKS = { false, false, false };

        // what follows each part, straight after it with no space - the
        // diameter reads '150' + the diameter symbol the way a drawing
        // writes it, and any of them can be changed (' mm', 'no.', 'dia')
        // in the dialog
        public static readonly Dictionary<string, string> DEFAULT_SUFFIXES = new Dictionary<string, string>
        {
            { ITEM_PREFIX, "" },
            { ITEM_COMBO, "" },
            { ITEM_DIA, DIAMETER_SYMBOL },
            { ITEM_SLOPE, "" },
        };

        /// <summary>The diameter symbol, U+00D8 (written as a char code so no tool can mangle it).</summary>
        private const string DIAMETER_SYMBOL = "\xD8";

        public const string SETTINGS_PREFIX = "annotate_prefix";
        public const string SETTINGS_TEXT_TYPE = "annotate_text_type";
        public const string SETTINGS_ORDER = "annotate_order";
        public const string SETTINGS_BREAKS = "annotate_breaks";
        public const string SETTINGS_BANK_GAP = "annotate_bank_gap_mm";
        public const string SETTINGS_SUFFIXES = "annotate_suffixes";
        public const string SETTINGS_COMBO_SWAP = "annotate_combo_swap";

        // two runs belong to one bank when the CLEAR gap between their
        // surfaces is no more than this, in mm - a plain distance the dialog
        // shows and the user can change, because no multiple of the diameter
        // suits both 50 mm conduits at 210 mm centres and a metre-wide
        // pipe trench
        public const double DEFAULT_BANK_GAP_MM = 600.0;

        // runs further off parallel than this are different banks
        public const double BANK_ANGLE_TOL_DEG = 5.0;

        // ------------------------------------------------------------ data shapes

        /// <summary>
        /// The dict annotate_settings() returns - 'prefix', 'text_type',
        /// 'order', 'breaks', 'gap', 'suffixes' and 'swap'. The dialog hands
        /// its result back in the same shape.
        /// </summary>
        public sealed class Options
        {
            public string Prefix { get; set; }
            public string TextType { get; set; }
            public List<string> Order { get; set; }
            public List<bool> Breaks { get; set; }
            public double Gap { get; set; }
            public Dictionary<string, string> Suffixes { get; set; }
            public bool Swap { get; set; }
        }

        /// <summary>
        /// A run item as the Annotate button builds them (all mm): 'size'
        /// (the text the label prints), 'dir' (normalised XY), 'mid'
        /// (x, y, z), 'ends' ((x, y, z), (x, y, z)), 'dia' and 'slope'.
        /// </summary>
        public sealed class RunItem
        {
            public string Size { get; set; }
            public (double x, double y) Dir { get; set; }
            public (double x, double y, double z) Mid { get; set; }
            public ((double x, double y, double z) a, (double x, double y, double z) b) Ends { get; set; }
            public double Dia { get; set; }
            public double Slope { get; set; }
        }

        /// <summary>
        /// Python's TypeError for the one place this module can raise it:
        /// list() of a stored value that is not a sequence. (DCForge.Core
        /// has ValueError / KeyError / RuntimeError but no TypeError.)
        /// </summary>
        public sealed class TypeError : Exception
        {
            public TypeError(string message) : base(message) { }
        }

        // ------------------------------------------------------- Python built-ins

        /// <summary>list(o) for a value read from the settings: a list's items, a string's characters, a dict's keys.</summary>
        private static List<object> PyList(object o)
        {
            var s = o as string;
            if (s != null) return s.Select(c => (object)c.ToString()).ToList();
            var sd = o as IDictionary<string, object>;
            if (sd != null) return sd.Keys.Cast<object>().ToList();
            var d = o as IDictionary;
            if (d != null) return d.Keys.Cast<object>().ToList();
            var en = o as IEnumerable;
            if (en != null) return en.Cast<object>().ToList();
            // IronPython 2.7: "TypeError: int is not iterable"
            throw new TypeError(PyTypeName(o) + " is not iterable");
        }

        private static string PyTypeName(object o)
        {
            if (o is bool) return "bool";
            if (o is double || o is float) return "float";
            if (o is int) return "int";
            if (o is long) return ((long)o >= int.MinValue && (long)o <= int.MaxValue) ? "int" : "long";
            return o.GetType().Name;
        }

        /// <summary>str(v or "")</summary>
        private static string StrOrEmpty(object v)
        {
            return Py.Truthy(v) ? Py.Str(v) : "";
        }

        /// <summary>isinstance(stored, dict) and key in stored - the value comes back through <paramref name="value"/>.</summary>
        private static bool DictGet(object stored, string key, out object value)
        {
            value = null;
            var sd = stored as IDictionary<string, object>;
            if (sd != null) return sd.TryGetValue(key, out value);
            var d = stored as IDictionary;
            if (d != null)
            {
                if (!d.Contains(key)) return false;
                value = d[key];
                return true;
            }
            return false;
        }

        /// <summary>min(x, y) with two arguments, as IronPython 2.7 answers it: y unless x is strictly smaller.</summary>
        private static double Min2(double x, double y) { return x < y ? x : y; }

        /// <summary>max(x, y) with two arguments, as IronPython 2.7 answers it: y unless x is strictly larger.</summary>
        private static double Max2(double x, double y) { return x > y ? x : y; }

        /// <summary>
        /// math.degrees() exactly as IronPython 2.7 computes it - radians
        /// divided by (pi / 180). Py.Degrees multiplies by 180 and divides by
        /// pi, which lands one ulp away for some angles.
        /// </summary>
        private static double Degrees(double radians) { return radians / (Math.PI / 180.0); }

        // ------------------------------------------------------------- settings

        /// <summary>
        /// The dialog's remembered values - 'prefix', 'text_type', 'order',
        /// 'breaks', 'gap' and 'suffixes' - with anything unrecognised
        /// repaired.
        /// </summary>
        public static Options AnnotateSettings(IDictionary<string, object> settings)
        {
            string prefix = StrOrEmpty(Py.Get(settings, SETTINGS_PREFIX));
            string ttype = StrOrEmpty(Py.Get(settings, SETTINGS_TEXT_TYPE));
            object rawOrder = Py.Get(settings, SETTINGS_ORDER);
            List<object> order = Py.Truthy(rawOrder) ? PyList(rawOrder) : DEFAULT_ORDER.Cast<object>().ToList();
            var clean = new List<string>();
            var seen = new HashSet<string>();
            foreach (object item in order)
            {
                string key = StrOrEmpty(item);
                if (Array.IndexOf(ITEMS, key) < 0 || seen.Contains(key))
                    key = ITEM_NONE;          // unknown or repeated -> empty slot
                if (key.Length > 0)
                    seen.Add(key);
                clean.Add(key);
            }
            for (int i = 0; i < SLOTS; i++) clean.Add(ITEM_NONE);
            clean = clean.GetRange(0, SLOTS);
            if (!clean.Any(k => k.Length > 0))
                clean = new List<string>(DEFAULT_ORDER);
            object rawBreaks = Py.Get(settings, SETTINGS_BREAKS);
            List<object> breakItems = Py.Truthy(rawBreaks) ? PyList(rawBreaks) : DEFAULT_BREAKS.Cast<object>().ToList();
            List<bool> breaks = breakItems.Select(b => Py.Truthy(b)).ToList();
            for (int i = 0; i < SLOTS - 1; i++) breaks.Add(false);
            breaks = breaks.GetRange(0, SLOTS - 1);
            // never float(None): IronPython raises SystemError for it, not
            // TypeError, and that crash killed the whole button on any first
            // run (the key only exists after one successful save)
            double gap = DEFAULT_BANK_GAP_MM;
            object raw = Py.Get(settings, SETTINGS_BANK_GAP);
            if (raw != null)
            {
                double g;
                if (Py.TryFloat(raw, out g))      // try: g = float(raw) ... except Exception: pass
                {
                    if (g >= 0)
                        gap = g;
                }
            }
            var suffixes = new Dictionary<string, string>(DEFAULT_SUFFIXES);
            object stored = Py.Get(settings, SETTINGS_SUFFIXES);
            foreach (string key in ITEMS)
            {
                object value;
                if (DictGet(stored, key, out value))
                    suffixes[key] = Py.Fmt("{}", new object[] { Py.Truthy(value) ? value : "" });
            }
            return new Options
            {
                Prefix = prefix,
                TextType = ttype,
                Order = clean,
                Breaks = breaks,
                Gap = gap,
                Suffixes = suffixes,
                Swap = Py.Truthy(Py.Get(settings, SETTINGS_COMBO_SWAP, false)),
            };
        }

        /// <summary>
        /// The label text: every non-empty part in <paramref name="order"/>,
        /// each with its SUFFIX appended (no space - '150' + the symbol reads
        /// as one word), joined by a space or - where
        /// <paramref name="breaks"/> says so - a line break. A part that
        /// resolves to nothing is skipped WITHOUT leaving its separator or
        /// its suffix behind, so an empty prefix never opens the label with a
        /// blank line.
        /// </summary>
        public static string Compose(IDictionary<string, string> values, IList<string> order, IList<bool> breaks,
                                     IDictionary<string, string> suffixes = null)
        {
            var parts = new List<(string text, bool brk)>();
            for (int i = 0; i < order.Count; i++)
            {
                string key = order[i];
                string text = !string.IsNullOrEmpty(key) ? Py.Strip(Py.Get(values, key) ?? "") : "";
                if (text.Length == 0)
                    continue;
                // suffixes = suffixes or {}
                string suffix = suffixes != null ? (Py.Get(suffixes, key, "") ?? "") : "";
                text = Py.Fmt("{}{}", text, suffix);
                bool brk = i < breaks.Count ? breaks[i] : false;
                parts.Add((text, brk));
            }
            var sb = new StringBuilder();
            for (int i = 0; i < parts.Count; i++)
            {
                sb.Append(parts[i].text);
                if (i < parts.Count - 1)
                    sb.Append(parts[i].brk ? "\n" : " ");
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------ geometry

        /// <summary>
        /// A sign-normalised unit XY direction (dx >= 0, or dx == 0 and
        /// dy >= 0), so a run drawn backwards matches its neighbour. null
        /// when the run has no XY length.
        /// </summary>
        public static (double x, double y)? NormaliseDir(double dx, double dy)
        {
            double mag = Math.Sqrt(dx * dx + dy * dy);
            if (mag < 1e-12)
                return null;
            if (dx < 0 || (dx == 0.0 && dy < 0))
            {
                dx = -dx;
                dy = -dy;
            }
            return (dx / mag, dy / mag);
        }

        /// <summary>
        /// True when two normalised directions run the same way within
        /// <paramref name="tolDeg"/> (opposite directions count as parallel).
        /// </summary>
        public static bool Parallel((double x, double y) a, (double x, double y) b, double tolDeg = BANK_ANGLE_TOL_DEG)
        {
            double cross = Math.Abs(a.x * b.y - a.y * b.x);
            double dot = Math.Abs(a.x * b.x + a.y * b.y);
            return Degrees(Math.Atan2(cross, dot)) <= tolDeg;
        }

        /// <summary>How far two 1D spans overlap; negative is the gap between them.</summary>
        public static double Overlap(double a0, double a1, double b0, double b1)
        {
            if (a0 > a1)
            {
                double t = a0;
                a0 = a1;
                a1 = t;
            }
            if (b0 > b1)
            {
                double t = b0;
                b0 = b1;
                b1 = t;
            }
            return Min2(a1, b1) - Max2(a0, b0);
        }

        /// <summary>
        /// Do runs <paramref name="a"/> and <paramref name="b"/> travel
        /// together? Each has 'dir' (normalised XY), 'mid' (x, y, z in mm),
        /// 'ends' ((x,y,z), (x,y,z) in mm) and 'dia' (mm).
        ///
        /// Three tests: the runs must be PARALLEL, the CLEAR gap between
        /// their surfaces across the section must be no more than
        /// <paramref name="gapMm"/>, and they must OVERLAP along the run
        /// (within the same gap) - otherwise two conduits in different
        /// trenches a hundred metres apart would count as one bank just
        /// because they line up.
        /// </summary>
        public static bool SameBank(RunItem a, RunItem b, double gapMm = DEFAULT_BANK_GAP_MM,
                                    double tolDeg = BANK_ANGLE_TOL_DEG)
        {
            if (!Parallel(a.Dir, b.Dir, tolDeg))
                return false;
            double ux = a.Dir.x, uy = a.Dir.y;
            double px = -uy, py = ux;                      // horizontal perpendicular
            double dx = b.Mid.x - a.Mid.x;
            double dy = b.Mid.y - a.Mid.y;
            double across = dx * px + dy * py;
            double up = b.Mid.z - a.Mid.z;
            double reach = gapMm;
            double clear = Math.Sqrt(across * across + up * up) -
                (a.Dia + b.Dia) / 2.0;
            if (clear > reach)
                return false;
            // along the run, measured in a's frame
            double Along((double x, double y, double z) e)
            {
                return (e.x - a.Mid.x) * ux +
                       (e.y - a.Mid.y) * uy;
            }
            double a0 = Along(a.Ends.a), a1 = Along(a.Ends.b);
            double b0 = Along(b.Ends.a), b1 = Along(b.Ends.b);
            return Overlap(a0, a1, b0, b1) >= -reach;
        }

        /// <summary>
        /// Group <paramref name="count"/> items with a pairwise
        /// <paramref name="isSame"/>(i, j) test, merging transitively so a
        /// row of four chains into one bank. Returns lists of indices, each
        /// sorted, in first-seen order.
        /// </summary>
        public static List<List<int>> Cluster(int count, Func<int, int, bool> isSame)
        {
            if (count < 0) count = 0;             // range(count) is empty then
            var parent = new int[count];
            for (int i = 0; i < count; i++) parent[i] = i;

            int Find(int i)
            {
                while (parent[i] != i)
                {
                    parent[i] = parent[parent[i]];
                    i = parent[i];
                }
                return i;
            }

            for (int i = 0; i < count; i++)
            {
                for (int j = i + 1; j < count; j++)
                {
                    if (Find(i) != Find(j) && isSame(i, j))
                    {
                        int root = Find(i);       // Python evaluates the right-hand side first
                        parent[Find(j)] = root;
                    }
                }
            }
            var groups = new Dictionary<int, List<int>>();
            var order = new List<int>();
            for (int i = 0; i < count; i++)
            {
                int root = Find(i);
                if (!groups.ContainsKey(root))
                {
                    groups[root] = new List<int>();
                    order.Add(root);
                }
                groups[root].Add(i);
            }
            return order.Select(r => groups[r]).ToList();
        }

        /// <summary>
        /// Sorted values grouped into runs no more than
        /// <paramref name="tol"/> apart - the columns (or rows) of a bank.
        /// Returns a list of groups, each a list of the ORIGINAL indices.
        /// </summary>
        public static List<List<int>> Group1d(IList<double> values, double tol)
        {
            List<int> idx = Py.Sorted(Enumerable.Range(0, values.Count), i => values[i]);
            var groups = new List<List<int>>();
            foreach (int i in idx)
            {
                if (groups.Count > 0 && (values[i] - values[Py.At(Py.At(groups, -1), -1)]) <= tol)
                    Py.At(groups, -1).Add(i);
                else
                    groups.Add(new List<int> { i });
            }
            return groups;
        }

        /// <summary>
        /// (across count, up count, exact, distinct) for a bank whose
        /// members sit at <paramref name="cells"/> = [(across mm, up mm), ...].
        ///
        /// Members sharing a cell (a run split into several segments) count
        /// ONCE. 'exact' is false when the members do not fill the grid - an
        /// L of three conduits is not '2x2'.
        /// </summary>
        public static (int cols, int rows, bool exact, int distinct) Arrangement(
            IList<(double across, double up)> cells, double tol)
        {
            if (cells == null || cells.Count == 0)
                return (0, 0, false, 0);
            var colOf = new Dictionary<int, int>();
            var rowOf = new Dictionary<int, int>();
            List<List<int>> colGroups = Group1d(cells.Select(c => c.across).ToList(), tol);
            for (int gi = 0; gi < colGroups.Count; gi++)
                foreach (int i in colGroups[gi])
                    colOf[i] = gi;
            List<List<int>> rowGroups = Group1d(cells.Select(c => c.up).ToList(), tol);
            for (int gi = 0; gi < rowGroups.Count; gi++)
                foreach (int i in rowGroups[gi])
                    rowOf[i] = gi;
            int cols = new HashSet<int>(colOf.Values).Count;
            int rows = new HashSet<int>(rowOf.Values).Count;
            var pairs = new HashSet<(int, int)>();
            for (int i = 0; i < cells.Count; i++)
                pairs.Add((colOf[i], rowOf[i]));
            int distinct = pairs.Count;
            return (cols, rows, cols * rows == distinct, distinct);
        }

        /// <summary>
        /// The COMBINATION part: 'across x up' for a filled grid - or
        /// 'up x across' with <paramref name="swap"/>, for offices that write
        /// a row of four as 1x4 rather than 4x1 - else a plain count so a
        /// ragged bank is never described as a rectangle it is not.
        /// </summary>
        public static string ComboText(IList<(double across, double up)> cells, double tol, bool swap = false)
        {
            (int cols, int rows, bool exact, int distinct) = Arrangement(cells, tol);
            if (distinct == 0)
                return "";
            if (exact)
            {
                int a = swap ? rows : cols;
                int b = swap ? cols : rows;
                return Py.Fmt("{}x{}", a, b);
            }
            return Py.Fmt("{} no.", distinct);
        }

        /// <summary>
        /// The DIAMETER part as a bare number - '150', or every distinct
        /// size when a bank is mixed ('100/150'). The unit or symbol comes
        /// from the part's SUFFIX, so a drawing can read '150' + symbol or
        /// '150 mm' without touching this.
        /// </summary>
        public static string DiaText(IEnumerable<double> dias)
        {
            var seen = new HashSet<int>();
            foreach (double d in dias)
                if (d != 0.0)                                 // "if d"
                    seen.Add(Py.RoundInt(d));
            List<int> vals = Py.Sorted(seen);
            if (vals.Count == 0)
                return "";
            return string.Join("/", vals.Select(v => Py.Str(v)));
        }

        private static readonly Regex SizeNumberRe = new Regex(@"^\s*(\d+)", RegexOptions.CultureInvariant);
        private static readonly BigInteger UNNUMBERED = BigInteger.Pow(10, 9);

        /// <summary>
        /// Sort sizes smallest-first by their leading number ('250' before
        /// '300', '400x250' by its 400), anything unnumbered last.
        /// </summary>
        public static (BigInteger number, string text) SizeKey(string t)
        {
            Match m = SizeNumberRe.Match(t);
            if (!m.Success)
                return (UNNUMBERED, t);
            BigInteger n = BigInteger.Zero;               // int(m.group(1)) - a Python int never overflows
            foreach (char c in m.Groups[1].Value)
                n = n * 10 + (int)char.GetNumericValue(c);
            return (n, t);
        }

        /// <summary>
        /// The SIZE part from per-run size TEXTS - '150', '100/150' when a
        /// bank is mixed, '400x250' for a rectangular duct. Distinct values
        /// joined smallest-first; empties drop out.
        /// </summary>
        public static string SizesText(IEnumerable<string> texts)
        {
            var distinct = new List<string>();
            var seen = new HashSet<string>();
            foreach (string t in texts)
                if (!string.IsNullOrEmpty(t) && seen.Add(t))
                    distinct.Add(t);
            return string.Join("/", Py.Sorted(distinct, SizeKey));
        }

        /// <summary>The SLOPE part as Revit shows it: '1:150', or '1:0' level.</summary>
        public static string SlopeText(double? slope)
        {
            double s = Math.Abs(slope ?? 0.0);                // abs(slope or 0.0)
            if (s <= 1e-9)
                return "1:0";
            return Py.Fmt("1:{}", Py.RoundInt(1.0 / s));
        }
    }
}
