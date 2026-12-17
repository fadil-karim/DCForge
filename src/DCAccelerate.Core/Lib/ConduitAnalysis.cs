using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Port of pyMEP's conduit_analysis package (the conduit run analysis
    /// engine behind Electrical > Encasement). In pyMEP it ran in an external
    /// CPython 3 with numpy; here it is plain C#, with CPython 3 / numpy number
    /// semantics reproduced by <see cref="Num"/> (NOT the IronPython 2.7 that
    /// <see cref="Py"/> reproduces).
    ///
    /// One nested class per Python module: <see cref="Parser"/>,
    /// <see cref="Loader"/>, <see cref="Clustering"/>, <see cref="Geometry"/>,
    /// <see cref="Visualization"/>, <see cref="PlanView"/>; run_analysis.py is
    /// <see cref="Run"/> (file ConduitAnalysis.Run.cs).
    ///
    /// The Python passed plain dicts around; they are small classes here, one
    /// field per dict key (snake_case keys PascalCased).
    /// </summary>
    public static partial class ConduitAnalysis
    {
        // =================================================================
        // the dicts of the Python, as classes
        // =================================================================

        /// <summary>
        /// One csv.DictReader row of parse_csv: the column values by header name
        /// (a short row leaves its missing columns null, like DictReader's restval),
        /// the fields beyond the header (DictReader's restkey None list, or null),
        /// and the parsed "_sp" / "_ep" points.
        /// </summary>
        public sealed class CsvRow
        {
            public readonly Dictionary<string, string> Fields = new Dictionary<string, string>(StringComparer.Ordinal);
            public List<string> Rest;
            public double[] Sp;
            public double[] Ep;

            /// <summary>row.get(key, dflt).</summary>
            public string Get(string key, string dflt = null)
            {
                string v;
                return Fields.TryGetValue(key, out v) ? v : dflt;
            }

            /// <summary>row[key]: a KeyError when the column does not exist.</summary>
            public string this[string key]
            {
                get
                {
                    string v;
                    if (!Fields.TryGetValue(key, out v)) throw new KeyError(Num.ReprStr(key));
                    return v;
                }
            }
        }

        /// <summary>An element dict of clustering.build_elements: id, type ("Pipe" / "Fitting"), sp, ep, row.</summary>
        public sealed class Elem
        {
            public string Id;
            public string Type;
            public double[] Sp;
            public double[] Ep;
            public CsvRow Row;
        }

        /// <summary>
        /// A curve dict of geometry.build_run_curves: type ("Line" / "Arc"), id,
        /// points, sp, ep, od - and radius / angle for an "Arc" (null otherwise).
        /// </summary>
        public sealed class Curve
        {
            public string Type;
            public string Id;
            public List<double[]> Points;
            public double[] Sp;
            public double[] Ep;
            public double? Radius;
            public double? Angle;
            public double? Od;
        }

        /// <summary>A segment dict of geometry.compute_average_centreline.</summary>
        public sealed class AvgSegment
        {
            public string Type;
            public List<double[]> Points;
            public double[] Sp;
            public double[] Ep;
            public double[] Mid;
            public double HalfW;
            public double HalfH;
        }

        /// <summary>An outline dict of geometry.compute_plan_bend_outlines.</summary>
        public sealed class PlanBendOutline
        {
            public int CollectionId;
            public int BendIdx;
            public double[] OuterCentre;
            public double[] InnerCentre;
            public double OuterRadius;
            public double InnerRadius;
            public double OuterStartAngleDeg;
            public double OuterEndAngleDeg;
            public double InnerStartAngleDeg;
            public double InnerEndAngleDeg;
            public double[] OuterStart;
            public double[] OuterEnd;
            public double[] InnerStart;
            public double[] InnerEnd;
            public double[] Line1Start;
            public double[] Line1End;
            public double[] Line2Start;
            public double[] Line2End;
            public List<double[]> OuterArcPoints;
            public List<double[]> InnerArcPoints;
            public double TopZMm;
            public double BottomZMm;
            public double PipeBendRadiusMm;
        }

        /// <summary>An outline dict of geometry.compute_straight_run_outlines.</summary>
        public sealed class StraightOutline
        {
            public int CollectionId;
            public int SegmentIdx;
            public double[] Corner1;
            public double[] Corner2;
            public double[] Corner3;
            public double[] Corner4;
            public double TopZMm;
            public double BottomZMm;
            public double[] CentreStart;
            public double[] CentreEnd;
            public double HalfWidthMm;
            public bool IsHorizontal;
            /// <summary>"duct_start" (null = the key is absent).</summary>
            public double[] DuctStart;
            /// <summary>"duct_end" (null = the key is absent).</summary>
            public double[] DuctEnd;
            public double DuctWidthMm;
            public double DuctHeightMm;
        }

        /// <summary>An outline dict of geometry.compute_sloped_straight_outlines.</summary>
        public sealed class SlopedOutline
        {
            public int CollectionId;
            public int SegmentIdx;
            public double[] CentreStart;
            public double[] CentreEnd;
            public double LengthMm;
            public double[] Axis;
            public double[] WidthAxis;
            public double[] HeightAxis;
            public double HalfWidthMm;
            public double HalfHeightMm;
            public double[] StartCorner1;
            public double[] StartCorner2;
            public double[] StartCorner3;
            public double[] StartCorner4;
            public double[] EndCorner1;
            public double[] EndCorner2;
            public double[] EndCorner3;
            public double[] EndCorner4;
        }

        // =================================================================
        // a CPython 3 set of small ints
        // =================================================================

        /// <summary>
        /// A Python 3 set() of non-negative ints, iterated in the order CPython
        /// iterates it (hash table slot order, not insertion order: {63, 64}
        /// iterates 64 first). The clustering walks its adjacency sets in that
        /// order, and the order decides which chain end a run starts from.
        /// Reproduces setobject.c (set_add_entry, set_table_resize,
        /// set_insert_clean) for hash(i) == i and additions only.
        /// </summary>
        public sealed class PySet : IEnumerable<int>
        {
            private const int LINEAR_PROBES = 9;
            private const int PERTURB_SHIFT = 5;
            private const int MINSIZE = 8;

            private long[] _table = new long[MINSIZE];      // key + 1; 0 = empty slot
            private long _mask = MINSIZE - 1;
            private long _fill;
            private long _used;

            public PySet() { }

            /// <summary>set(items): the items added in order.</summary>
            public PySet(IEnumerable<int> items)
            {
                foreach (int x in items) Add(x);
            }

            public int Count { get { return (int)_used; } }

            /// <summary>key in s.</summary>
            public bool Contains(int key)
            {
                if (key < 0) throw new ArgumentOutOfRangeException(nameof(key));
                ulong perturb = (ulong)key;
                ulong i = (ulong)key & (ulong)_mask;
                while (true)
                {
                    long e = (long)i;
                    int probes = (i + LINEAR_PROBES <= (ulong)_mask) ? LINEAR_PROBES : 0;
                    do
                    {
                        if (_table[e] == 0) return false;
                        if (_table[e] == key + 1L) return true;
                        e++;
                    } while (probes-- > 0);
                    perturb >>= PERTURB_SHIFT;
                    i = (i * 5 + 1 + perturb) & (ulong)_mask;
                }
            }

            /// <summary>s.add(key).</summary>
            public void Add(int key)
            {
                if (key < 0) throw new ArgumentOutOfRangeException(nameof(key));
                ulong perturb = (ulong)key;
                ulong i = (ulong)key & (ulong)_mask;
                long slot;
                while (true)
                {
                    long e = (long)i;
                    int probes = (i + LINEAR_PROBES <= (ulong)_mask) ? LINEAR_PROBES : 0;
                    bool found = false;
                    do
                    {
                        if (_table[e] == 0) { found = true; break; }
                        if (_table[e] == key + 1L) return;      // already there
                        e++;
                    } while (probes-- > 0);
                    if (found) { slot = e; break; }
                    perturb >>= PERTURB_SHIFT;
                    i = (i * 5 + 1 + perturb) & (ulong)_mask;
                }
                _table[slot] = key + 1L;
                _fill++;
                _used++;
                if (_fill * 5 < _mask * 3) return;
                Resize(_used > 50000 ? _used * 2 : _used * 4);
            }

            private void Resize(long minused)
            {
                long newsize = MINSIZE;
                while (newsize <= minused) newsize <<= 1;
                long[] old = _table;
                _table = new long[newsize];
                _mask = newsize - 1;
                for (int k = 0; k < old.Length; k++)
                {
                    if (old[k] == 0) continue;
                    long key = old[k] - 1;
                    ulong perturb = (ulong)key;
                    ulong i = (ulong)key & (ulong)_mask;
                    while (true)
                    {
                        long e = (long)i;
                        if (_table[e] == 0) { _table[e] = old[k]; break; }
                        bool placed = false;
                        if (i + LINEAR_PROBES <= (ulong)_mask)
                        {
                            for (int j = 0; j < LINEAR_PROBES; j++)
                            {
                                e++;
                                if (_table[e] == 0) { _table[e] = old[k]; placed = true; break; }
                            }
                        }
                        if (placed) break;
                        perturb >>= PERTURB_SHIFT;
                        i = (i * 5 + 1 + perturb) & (ulong)_mask;
                    }
                }
                _fill = _used;
            }

            public IEnumerator<int> GetEnumerator()
            {
                long[] t = _table;
                for (int k = 0; k < t.Length; k++)
                    if (t[k] != 0) yield return (int)(t[k] - 1);
            }

            IEnumerator IEnumerable.GetEnumerator() { return GetEnumerator(); }
        }

        // =================================================================
        // small CPython helpers shared by the modules
        // =================================================================

        /// <summary>x in (None, "", " ").</summary>
        internal static bool IsBlank(string v)
        {
            return v == null || v.Length == 0 || v == " ";
        }

        /// <summary>
        /// float(v) for a value read from the CSV: a ValueError for text that is
        /// not a number, and for None the TypeError of float(None) (raised as an
        /// InvalidCastException - DCAccelerate.Core has no TypeError class).
        /// </summary>
        internal static double FloatOf(string v)
        {
            if (v == null) throw new InvalidCastException("float() argument must be a string or a real number, not 'NoneType'");
            return Num.ParseFloat(v);
        }

        /// <summary>
        /// float(v) inside "try: ... except (ValueError, TypeError)": false where
        /// Python raised one of them.
        /// </summary>
        internal static bool TryFloatOf(string v, out double value)
        {
            value = 0.0;
            if (v == null) return false;
            return Num.TryParseFloat(v, out value);
        }

        /// <summary>max(items, key=f): the first item whose key is greater than every earlier one (Python compares with &gt;).</summary>
        internal static T MaxBy<T>(IEnumerable<T> items, Func<T, double> key)
        {
            bool first = true;
            T best = default(T);
            double bestKey = 0.0;
            foreach (T x in items)
            {
                double k = key(x);
                if (first) { best = x; bestKey = k; first = false; continue; }
                if (k > bestKey) { best = x; bestKey = k; }
            }
            if (first) throw new ValueError("max() iterable argument is empty");
            return best;
        }

        /// <summary>min(items, key=f): the first item whose key is less than every earlier one (Python compares with &lt;).</summary>
        internal static T MinBy<T>(IEnumerable<T> items, Func<T, double> key)
        {
            bool first = true;
            T best = default(T);
            double bestKey = 0.0;
            foreach (T x in items)
            {
                double k = key(x);
                if (first) { best = x; bestKey = k; first = false; continue; }
                if (k < bestKey) { best = x; bestKey = k; }
            }
            if (first) throw new ValueError("min() iterable argument is empty");
            return best;
        }

        /// <summary>arr.tolist() / list(seq): a fresh copy.</summary>
        internal static double[] ToList(double[] a)
        {
            return (double[])a.Clone();
        }

        /// <summary>",".join(fmt.format(v) if isinstance(v, float) else str(v) for v in vals) of the *_to_csv writers.</summary>
        internal static string CsvLine(IEnumerable<object> vals, int decimals)
        {
            var sb = new StringBuilder();
            bool first = true;
            foreach (object v in vals)
            {
                if (!first) sb.Append(',');
                first = false;
                if (v is double) sb.Append(Num.Fixed((double)v, decimals));
                else sb.Append(Num.Str(v));
            }
            return sb.ToString();
        }

        // =================================================================
        // json.dumps of CPython 3 (default arguments)
        // =================================================================

        /// <summary>
        /// json.dumps(value) with Python 3's defaults: ", " and ": " separators,
        /// ensure_ascii, floats as repr() ("NaN" / "Infinity" for the specials).
        /// Objects are <see cref="JObj"/> (insertion-ordered), arrays any IEnumerable.
        /// </summary>
        public static string JsonDumps(object value)
        {
            var sb = new StringBuilder();
            JsonWrite(sb, value);
            return sb.ToString();
        }

        private static void JsonWrite(StringBuilder sb, object v)
        {
            if (v == null) { sb.Append("null"); return; }
            var s = v as string;
            if (s != null) { JsonString(sb, s); return; }
            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
            if (v is int) { sb.Append(((int)v).ToString(Py.Inv)); return; }
            if (v is long) { sb.Append(((long)v).ToString(Py.Inv)); return; }
            if (v is double)
            {
                double d = (double)v;
                if (double.IsNaN(d)) sb.Append("NaN");
                else if (double.IsPositiveInfinity(d)) sb.Append("Infinity");
                else if (double.IsNegativeInfinity(d)) sb.Append("-Infinity");
                else sb.Append(Num.Repr(d));
                return;
            }
            var obj = v as IEnumerable<KeyValuePair<string, object>>;
            if (obj != null)
            {
                bool any = false;
                sb.Append('{');
                foreach (var kv in obj)
                {
                    if (any) sb.Append(", ");
                    any = true;
                    JsonString(sb, kv.Key);
                    sb.Append(": ");
                    JsonWrite(sb, kv.Value);
                }
                sb.Append('}');
                return;
            }
            var en = v as IEnumerable;
            if (en != null)
            {
                bool any = false;
                sb.Append('[');
                foreach (object x in en)
                {
                    if (any) sb.Append(", ");
                    any = true;
                    JsonWrite(sb, x);
                }
                sb.Append(']');
                return;
            }
            throw new InvalidCastException("Object of type " + v.GetType().Name + " is not JSON serializable");
        }

        private static void JsonString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < 0x20 || c > 0x7E) sb.Append("\\u").Append(((int)c).ToString("x4", Py.Inv));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
