using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DCAccelerate.Core;

using P2 = (double x, double y);

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Lines to Pipes - turn a filtered set of model lines into a graded
    /// pipe network. (Port of lib/pymep_lines_to_pipes.py.)
    ///
    /// The user draws the layout in plan as model lines, filters them by
    /// line style and workset, gives a pipe type, size, gradient 1:n and the
    /// invert level at the outfall, then picks the outfall point on one of
    /// the lines. Every line becomes a pipe falling toward that outfall at
    /// the gradient; where one line crosses or ends on another, the branch
    /// is placed at the through run's level and teed in; where two lines
    /// meet end to end they are elbowed.
    ///
    /// Real drawings are messy, and the network builder deals with the mess
    /// it has actually been shown:
    /// - laterals are drawn CROSSING their main, overshooting by up to a
    ///   couple of metres - a terminal stub shorter than <c>overshoot</c> on
    ///   the far side of a junction is treated as overshoot and dropped;
    /// - the same run drawn twice (two colinear overlapping lines) - the
    ///   shorter duplicate is dropped;
    /// - a line touching nothing cannot be graded from the outfall - it is
    ///   reported and skipped, never guessed at.
    ///
    /// All the geometry in this half works on plain (x, y) tuples in ANY
    /// consistent unit (the tests feed it millimetres). The invert
    /// convention matches the rest of the add-in: <c>invertM</c> is the TRUE
    /// invert - pipe centreline = invert + dia/2. The Revit half lives in
    /// src/DCAccelerate/Lib/LinesToPipes.Revit.cs.
    ///
    /// The Python passed dicts around; here they are small classes with the
    /// same fields (a dict key "host_line" is the property HostLine). Runs
    /// and segments are reference types: the Python matched them by id().
    /// </summary>
    public static partial class LinesToPipes
    {
        public const double MM_PER_FT = 304.8;
        public const string LINES_REGISTRY = "lines_network.json";
        public const double JOIN_TOL_MM = 50.0;        // how close counts as touching
        public const double OVERSHOOT_MM = 2000.0;     // terminal stub past a junction = drawing overshoot
        public const double MIN_RUN_MM = 160.0;        // runs shorter than this cannot be built
        public const double DEPTH_EPS_MM = 1.0;        // grade-linearity check along a through run
        public const double SOURCE_SNAP_MM = 2000.0;   // an Invert Level marker farther than this
                                                       // from every line node pins NOTHING (it was
                                                       // snapping across the site onto whichever
                                                       // node happened to be nearest)

        public const string INVERT_MARKER_PARAM = "Invert Level";

        // ---------------------------------------------------------------------------
        // the shapes the Python kept in dicts / tuples
        // ---------------------------------------------------------------------------

        /// <summary>A network segment: the Python tuple (n0, n1, line_index, length).</summary>
        public sealed class Seg
        {
            public int N0 { get; }
            public int N1 { get; }
            public int Line { get; }
            public double Length { get; }

            public Seg(int n0, int n1, int line, double length)
            {
                N0 = n0; N1 = n1; Line = line; Length = length;
            }

            public void Deconstruct(out int n0, out int n1, out int line, out double length)
            {
                n0 = N0; n1 = N1; line = Line; length = Length;
            }
        }

        /// <summary>What build_network returns.</summary>
        public sealed class Network
        {
            /// <summary>"nodes": [(x, y), ...]</summary>
            public List<P2> Nodes { get; set; }
            /// <summary>"line_nodes": {line_index: [(t, node_index), ...] sorted by t}</summary>
            public Dictionary<int, List<(double t, int node)>> LineNodes { get; set; }
            /// <summary>"segs": [(node_a, node_b, line_index, length), ...] (solve drops loop segments from it)</summary>
            public List<Seg> Segs { get; set; }
            /// <summary>"dup_dropped": [(line_index, kept_line_index), ...]</summary>
            public List<(int line, int kept)> DupDropped { get; set; }
            /// <summary>"tail_dropped": [(line_index, length), ...] overshoot stubs removed</summary>
            public List<(int line, double length)> TailDropped { get; set; }
        }

        /// <summary>A buildable run: {"line", "nodes", "a", "b"} (a = shallowest end).</summary>
        public sealed class Run
        {
            public int Line { get; set; }
            public List<int> Nodes { get; set; }
            public int A { get; set; }
            public int B { get; set; }
        }

        /// <summary>{"host_line", "branch_line", "node"}</summary>
        public sealed class Tee
        {
            public int HostLine { get; set; }
            public int BranchLine { get; set; }
            public int Node { get; set; }
        }

        /// <summary>{"la", "lb", "node"}</summary>
        public sealed class Elbow
        {
            public int La { get; set; }
            public int Lb { get; set; }
            public int Node { get; set; }
        }

        /// <summary>{"node", "runs"}: a 3-way merge, the straight-through pair first.</summary>
        public sealed class Join
        {
            public int Node { get; set; }
            public List<Run> Runs { get; set; }
        }

        /// <summary>What plan_runs returns: {"runs", "tees", "elbows", "joins", "notes"}.</summary>
        public sealed class RunPlan
        {
            public List<Run> Runs { get; set; }
            public List<Tee> Tees { get; set; }
            public List<Elbow> Elbows { get; set; }
            public List<Join> Joins { get; set; }
            public List<string> Notes { get; set; }
        }

        /// <summary>
        /// What solve returns: {"outfall_node", "nodes", "depths", "runs",
        /// "tees", "elbows", "joins", "skipped", "source_nodes"}.
        /// </summary>
        public sealed class Solution
        {
            /// <summary>null when the network has no nodes at all.</summary>
            public int? OutfallNode { get; set; }
            public List<P2> Nodes { get; set; }
            public Dictionary<int, double> Depths { get; set; }
            public List<Run> Runs { get; set; }
            public List<Tee> Tees { get; set; }
            public List<Elbow> Elbows { get; set; }
            public List<Join> Joins { get; set; }
            public List<string> Skipped { get; set; }
            public List<int> SourceNodes { get; set; }
        }

        // ---------------------------------------------------------------------------
        // IronPython 2.7 dict order. Its dicts are NOT insertion-ordered: an
        // int-keyed dict iterates in hash-table slot order (open addressing,
        // linear probing, 7 buckets to start - 12 for a literal such as
        // {root: ...} - grown to int(len / 0.7) * 3 when 70% full). The notes
        // this module writes and the run order that picks a host come out of
        // such iterations, so the dicts here are kept in that order.
        // ---------------------------------------------------------------------------

        /// <summary>
        /// The order an IronPython 2.7 dict iterates its int keys in, after the
        /// keys were inserted in <paramref name="inserts"/> order (repeats are
        /// overwrites and keep their slot) into an empty dict - or, with
        /// <paramref name="initialSize"/> 12, into a one-item dict literal. A
        /// copy (dict(d), a comprehension, dict(generator)) is a fresh dict
        /// filled in the source's iteration order.
        /// </summary>
        public static List<int> IpyDictOrder(IEnumerable<int> inserts, int? initialSize = null)
        {
            int?[] buckets = initialSize.HasValue ? new int?[initialSize.Value] : null;
            int count = 0;

            bool AddWorker(int?[] bs, int key)
            {
                int hc = key & 0x7FFFFFFF;
                int start = hc % bs.Length;
                int i = start;
                do
                {
                    if (!bs[i].HasValue)
                    {
                        bs[i] = key;
                        return true;
                    }
                    if (bs[i].Value == key)
                        return false;
                    i++;
                    if (i == bs.Length) i = 0;
                }
                while (i != start);
                throw new InvalidOperationException("dict table full");
            }

            foreach (int k in inserts)
            {
                if (buckets == null) buckets = new int?[7];
                if (AddWorker(buckets, k))
                {
                    count++;
                    if ((double)count >= (double)buckets.Length * 0.7)
                    {
                        int newSize = (int)((double)buckets.Length / 0.7) * 3;
                        if (buckets.Length < newSize)
                        {
                            var grown = new int?[newSize];
                            foreach (int? b in buckets)
                                if (b.HasValue) AddWorker(grown, b.Value);
                            buckets = grown;
                        }
                    }
                }
            }
            var order = new List<int>();
            if (buckets != null)
                foreach (int? b in buckets)
                    if (b.HasValue) order.Add(b.Value);
            return order;
        }

        /// <summary>
        /// The same entries re-laid in IronPython iteration order, for a dict
        /// whose C# insertion order is the Python's insertion order.
        /// </summary>
        public static Dictionary<int, TV> IpyOrdered<TV>(IDictionary<int, TV> d, int? initialSize = null)
        {
            var res = new Dictionary<int, TV>();
            foreach (int k in IpyDictOrder(d.Keys, initialSize))
                res[k] = d[k];
            return res;
        }

        // Python's two-argument min / max: the FIRST argument wins a tie (and any comparison with NaN)
        private static double Min2(double a, double b) { return b < a ? b : a; }
        private static double Max2(double a, double b) { return b > a ? b : a; }

        // ---------------------------------------------------------------------------
        // pure geometry (unit-tested without Revit)
        // ---------------------------------------------------------------------------

        /// <summary>
        /// The stored Lines-to-Pipes build record, or {} when there is none
        /// (or it is unreadable).
        /// </summary>
        public static JObj LoadLinesRecord(string @base)
        {
            try
            {
                object data = Json.Load(Path.Combine(@base, LINES_REGISTRY));
                if (data is JObj obj) return obj;
            }
            catch (Exception) { }
            return new JObj();
        }

        public static void SaveLinesRecord(string @base, JObj record)
        {
            if (!Directory.Exists(@base))
                Directory.CreateDirectory(@base);
            Json.Dump(record, Path.Combine(@base, LINES_REGISTRY), indent: 2, sortKeys: true);
        }

        // re.search(r"1\s*[-:]\s*(\d+(?:\.\d+)?)\s*$", name): IronPython's re runs on
        // the .NET engine, so \d and \s are the Unicode classes here too
        private static readonly Regex StyleSlopeRx = new Regex(
            @"1\s*[-:]\s*(\d+(?:\.\d+)?)\s*$",
            RegexOptions.CultureInvariant);

        /// <summary>
        /// The slope a line style NAME carries: 'Pipe 1-80' -> 80.0 (a run at
        /// 1:80, a boxed double); anything containing 'custom'
        /// (case-insensitive) -> the string "custom" (the user is asked per
        /// line); no trailing '1-&lt;n&gt;' -> null (the dialog's default
        /// gradient applies).
        /// </summary>
        public static object ParseStyleSlope(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;
            if (Py.In("custom", name.ToLowerInvariant()))
                return "custom";
            Match m = StyleSlopeRx.Match(name);
            if (m.Success)
            {
                try
                {
                    double v = Py.Float(m.Groups[1].Value);
                    return v > 0 ? (object)v : null;
                }
                catch (Exception)
                {
                    return null;
                }
            }
            return null;
        }

        /// <summary>
        /// A per-line slope dict whatever the caller gave: a number means
        /// every line at that 1:n.
        /// </summary>
        public static Dictionary<int, double> NormalizeSlopes<TLine>(IList<TLine> lines, double slopes)
        {
            double n = slopes;
            var out_ = new Dictionary<int, double>();
            for (int i = 0; i < lines.Count; i++) out_[i] = n;
            return IpyOrdered(out_);
        }

        /// <summary>
        /// A dict is taken as line-index -> n (missing indices get 1.0, i.e.
        /// rise == distance).
        /// </summary>
        public static Dictionary<int, double> NormalizeSlopes<TLine>(IList<TLine> lines, IDictionary<int, double> slopes)
        {
            var out_ = new Dictionary<int, double>();
            for (int i = 0; i < lines.Count; i++)
            {
                double v;
                out_[i] = slopes.TryGetValue(i, out v) ? v : 1.0;
            }
            return IpyOrdered(out_);
        }

        /// <summary>
        /// Scale + offset that fits the lines' bounding box into a canvas of
        /// width x height with <paramref name="pad"/> clear on every side, Y
        /// flipped so north is up. Returns (scale, ox, oy); canvas position of
        /// a model point is (x * scale + ox, -y * scale + oy).
        /// </summary>
        public static (double scale, double ox, double oy) FitPlan(IList<(P2 a, P2 b)> lines, double width, double height,
                                                                   double pad = 16.0)
        {
            var xs = new List<double>();
            var ys = new List<double>();
            foreach (var l in lines)
            {
                xs.Add(l.a.x); xs.Add(l.b.x);
                ys.Add(l.a.y); ys.Add(l.b.y);
            }
            if (xs.Count == 0)
                return (1.0, pad, pad);
            double minX = PyMin(xs), maxX = PyMax(xs), minY = PyMin(ys), maxY = PyMax(ys);
            double bw = maxX - minX;
            if (bw == 0.0) bw = 1.0;                       // max(xs) - min(xs) or 1.0
            double bh = maxY - minY;
            if (bh == 0.0) bh = 1.0;
            double scale = Min2((width - 2 * pad) / bw, (height - 2 * pad) / bh);
            double ox = pad - minX * scale + ((width - 2 * pad) - bw * scale) / 2.0;
            double oy = height - pad + minY * scale -
                ((height - 2 * pad) - bh * scale) / 2.0;
            return (scale, ox, oy);
        }

        // min(seq) / max(seq): the first winner, like Python
        private static double PyMin(List<double> xs)
        {
            double best = xs[0];
            for (int i = 1; i < xs.Count; i++) if (xs[i] < best) best = xs[i];
            return best;
        }

        private static double PyMax(List<double> xs)
        {
            double best = xs[0];
            for (int i = 1; i < xs.Count; i++) if (xs[i] > best) best = xs[i];
            return best;
        }

        /// <summary>
        /// Which network segment a node belongs to. <paramref name="segs"/> is
        /// [(key, (ax, ay), (bx, by)), ...]; <paramref name="dirXys"/> the
        /// node's direction candidates in priority order (facing pair first).
        /// The first direction whose ray meets any segment wins, nearest hit
        /// first; with no hit at all the plan-nearest segment is returned
        /// instead. Returns (key, "under" | "aimed" | "nearest") or
        /// (default, null) when there are no segments.
        /// <paramref name="rayFn"/> / <paramref name="distFn"/> are
        /// ConnectFixtures.RayHitsMain and ConnectFixtures.PlanDistToSegment
        /// (injected so this stays pure and testable).
        ///
        /// <paramref name="under"/> (same unit as the coordinates): a segment
        /// passing WITHIN that distance of the node wins outright as "under" -
        /// the node sits ON a run and the drop goes straight down into it.
        /// Without this, an arrow PARALLEL to the pipe below sails over it (a
        /// parallel ray cannot hit) and catches the next pipe along, drawing a
        /// duplicate run on top of the main.
        ///
        /// <paramref name="fallback"/> = false disables the plan-nearest last
        /// resort: a node whose arrow ray hits nothing returns (default,
        /// "miss") instead of grabbing whatever pipe happens to be closest.
        /// Blind-nearest is how nodes with a mis-rotated arrow all chain into
        /// the same stray branch and build a star of criss-crossing runs -
        /// callers that model real pipe (Connect Inflow) skip the node and
        /// report it instead.
        /// </summary>
        public static (TKey key, string how) AimPick<TKey>(
            P2 oXy, IEnumerable<P2> dirXys, IList<(TKey key, P2 a, P2 b)> segs,
            Func<P2, P2, P2, P2, (double x, double y, double t)?> rayFn,
            Func<P2, P2, P2, double> distFn, double? under = null, bool fallback = true)
        {
            // "key is not None": a null key counts as nothing found, as in the Python
            if (under.HasValue)
            {
                TKey uBest = default(TKey);
                double? uD = null;
                foreach (var s in segs)
                {
                    double d = distFn(oXy, s.a, s.b);
                    if (!uD.HasValue || d < uD.Value)
                    {
                        uBest = s.key; uD = d;
                    }
                }
                if (uD.HasValue && uBest != null && uD.Value <= under.Value)
                    return (uBest, "under");
            }
            foreach (P2 d in dirXys)
            {
                TKey best = default(TKey);
                bool any = false;
                double bestS = 0.0;
                foreach (var s in segs)
                {
                    var hit = rayFn(oXy, d, s.a, s.b);
                    if (!hit.HasValue)
                        continue;
                    double sd = Py.Hypot(hit.Value.x - oXy.x, hit.Value.y - oXy.y);
                    if (!any || best == null || sd < bestS)
                    {
                        best = s.key; bestS = sd; any = true;
                    }
                }
                if (any && best != null)
                    return (best, "aimed");
            }
            if (!fallback)
                return segs.Count > 0 ? (default(TKey), "miss") : (default(TKey), (string)null);
            TKey best2 = default(TKey);
            bool any2 = false;
            double bestD = 0.0;
            foreach (var s in segs)
            {
                double d = distFn(oXy, s.a, s.b);
                if (!any2 || best2 == null || d < bestD)
                {
                    best2 = s.key; bestD = d; any2 = true;
                }
            }
            return (any2 && best2 != null) ? (best2, "nearest") : (default(TKey), (string)null);
        }

        /// <summary>_dist: plan distance a-b.</summary>
        public static double Dist(P2 a, P2 b)
        {
            return Py.Hypot(b.x - a.x, b.y - a.y);
        }

        /// <summary>_lerp: the point at t along a-b.</summary>
        public static P2 Lerp(P2 a, P2 b, double t)
        {
            return (a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t);
        }

        /// <summary>(distance, t) from point p to segment a-b.</summary>
        public static (double dist, double t) SegPointT(P2 p, P2 a, P2 b)
        {
            double dx = b.x - a.x, dy = b.y - a.y;
            double L2 = dx * dx + dy * dy;
            if (L2 <= 0)
                return (Dist(p, a), 0.0);
            double t = ((p.x - a.x) * dx + (p.y - a.y) * dy) / L2;
            t = Max2(0.0, Min2(1.0, t));
            P2 c = (a.x + t * dx, a.y + t * dy);
            return (Dist(p, c), t);
        }

        /// <summary>
        /// Proper 2D intersection of segments a-b and c-d: (t_ab, t_cd, (x, y))
        /// with both t in [0, 1], or null when parallel or not crossing.
        /// </summary>
        public static (double t, double u, P2 p)? Intersect(P2 a, P2 b, P2 c, P2 d)
        {
            P2 r = (b.x - a.x, b.y - a.y);
            P2 s = (d.x - c.x, d.y - c.y);
            double den = r.x * s.y - r.y * s.x;
            if (Math.Abs(den) < 1e-12)
                return null;
            P2 qp = (c.x - a.x, c.y - a.y);
            double t = (qp.x * s.y - qp.y * s.x) / den;
            double u = (qp.x * r.y - qp.y * r.x) / den;
            if (-1e-9 <= t && t <= 1 + 1e-9 && -1e-9 <= u && u <= 1 + 1e-9)
            {
                t = Max2(0.0, Min2(1.0, t));
                u = Max2(0.0, Min2(1.0, u));
                return (t, u, Lerp(a, b, t));
            }
            return null;
        }

        /// <summary>
        /// Colinear overlapping pairs (the same run drawn twice): keep the
        /// longer, drop the shorter. Returns (kept_indices, dropped) with
        /// dropped = [(index, kept_index)].
        /// </summary>
        public static (List<int> kept, List<(int index, int kept)> dropped) DropDuplicates(
            IList<(P2 a, P2 b)> lines, double tol = JOIN_TOL_MM)
        {
            var dropped = new Dictionary<int, int>();
            int n = lines.Count;
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++)
                {
                    if (i == j || dropped.ContainsKey(i) || dropped.ContainsKey(j))
                        continue;
                    P2 a = lines[i].a, b = lines[i].b;
                    P2 c = lines[j].a, d = lines[j].b;
                    double li = Dist(a, b), lj = Dist(c, d);
                    if (li > lj || (li == lj && i < j))
                        continue;          // only consider dropping the shorter
                    double da = SegPointT(a, c, d).dist;
                    double db = SegPointT(b, c, d).dist;
                    if (da <= tol && db <= tol)
                        dropped[i] = j;    // i lies along j entirely
                }
            }
            var kept = new List<int>();
            for (int i = 0; i < n; i++)
                if (!dropped.ContainsKey(i)) kept.Add(i);
            var items = dropped.Select(kv => (kv.Key, kv.Value)).ToList();
            Py.Sort(items);
            return (kept, items);
        }

        /// <summary>
        /// The junction graph of a set of 2-point lines. Lines dropped as
        /// duplicates get no nodes and no segs.
        /// </summary>
        public static Network BuildNetwork(IList<(P2 a, P2 b)> lines, double joinTol = JOIN_TOL_MM,
                                           double overshoot = OVERSHOOT_MM)
        {
            var dd_ = DropDuplicates(lines, joinTol);
            List<int> kept = dd_.kept;
            var dups = dd_.dropped;

            var nodes = new List<P2>();

            int NodeAt(P2 p)
            {
                for (int i = 0; i < nodes.Count; i++)
                {
                    if (Dist(p, nodes[i]) <= joinTol)
                        return i;
                }
                nodes.Add((p.x, p.y));
                return nodes.Count - 1;
            }

            var lineNodesT = new Dictionary<int, Dictionary<double, int>>();
            foreach (int li in kept)
            {
                P2 a = lines[li].a, b = lines[li].b;
                var m = new Dictionary<double, int>();
                m[0.0] = NodeAt(a);
                m[1.0] = NodeAt(b);
                lineNodesT[li] = m;
            }

            // ends touching another line's interior, and proper crossings
            foreach (int li in kept)
            {
                P2 a = lines[li].a, b = lines[li].b;
                foreach (int lj in kept)
                {
                    if (li == lj)
                        continue;
                    P2 c = lines[lj].a, d = lines[lj].b;
                    var hit = Intersect(a, b, c, d);
                    if (!hit.HasValue)
                    {
                        // not crossing - but an END of li may still sit on lj
                        foreach (var (tEnd, p) in new[] { (0.0, a), (1.0, b) })
                        {
                            var su = SegPointT(p, c, d);
                            if (su.dist <= joinTol)
                            {
                                int ni = lineNodesT[li][tEnd];
                                lineNodesT[lj][su.t] = ni;
                            }
                        }
                        continue;
                    }
                    var h = hit.Value;
                    int ni2 = NodeAt(h.p);
                    lineNodesT[li][h.t] = ni2;
                    lineNodesT[lj][h.u] = ni2;
                }
            }

            // collapse t-keys that mapped to the same node (end snaps)
            var lineNodes = new Dictionary<int, List<(double t, int node)>>();
            foreach (int li in kept)
            {
                var seen = new List<(double t, int node)>();
                var seenNodes = new HashSet<int>();
                foreach (double t in Py.Sorted(lineNodesT[li].Keys))
                {
                    int n = lineNodesT[li][t];
                    if (seenNodes.Contains(n))
                        lineNodesT[li].Remove(t);
                    else
                    {
                        seen.Add((t, n));
                        seenNodes.Add(n);
                    }
                }
                Py.Sort(seen);
                lineNodes[li] = seen;
            }

            // segments between consecutive nodes; drop overshoot tails - a
            // TERMINAL segment (nothing else meets its outer end) shorter than
            // overshoot on a line that has at least one real junction
            var incident = new Dictionary<int, int>();
            foreach (int li in kept)
            {
                foreach (var tn in lineNodes[li])
                    incident[tn.node] = Py.Get(incident, tn.node, 0) + 1;
            }

            var segs = new List<Seg>();
            var tails = new List<(int line, double length)>();
            foreach (int li in kept)
            {
                var seq = lineNodes[li];
                for (int k = 0; k < seq.Count - 1; k++)
                {
                    int n0 = seq[k].node, n1 = seq[k + 1].node;
                    double length = Dist(nodes[n0], nodes[n1]);
                    int? terminalOut = null;
                    if (seq.Count > 2)
                    {
                        if (k == 0 && Py.Get(incident, n0, 0) == 1)
                            terminalOut = n0;
                        else if (k == seq.Count - 2 && Py.Get(incident, n1, 0) == 1)
                            terminalOut = n1;
                    }
                    if (terminalOut.HasValue && length < overshoot)
                    {
                        tails.Add((li, length));
                        continue;
                    }
                    segs.Add(new Seg(n0, n1, li, length));
                }
            }

            // line_nodes was filled in kept order and handed back as a copy,
            // dict(line_nodes): iterated in IronPython order
            var lineNodesOut = new Dictionary<int, List<(double t, int node)>>();
            foreach (int li in IpyDictOrder(IpyDictOrder(kept)))
                lineNodesOut[li] = lineNodes[li];

            return new Network
            {
                Nodes = nodes,
                LineNodes = lineNodesOut,
                Segs = segs,
                DupDropped = dups,
                TailDropped = tails,
            };
        }

        /// <summary>The network node closest to a picked point (null when there are no nodes).</summary>
        public static int? NearestNode(Network net, P2 p)
        {
            int? best = null;
            double bestD = 0.0;
            for (int i = 0; i < net.Nodes.Count; i++)
            {
                double d = Dist(p, net.Nodes[i]);
                if (!best.HasValue || d < bestD)
                {
                    best = i; bestD = d;
                }
            }
            return best;
        }

        private static double SlopeOf(IDictionary<int, double> slopes, int li)
        {
            if (slopes == null) return 1.0;
            double v;
            return slopes.TryGetValue(li, out v) ? v : 1.0;
        }

        /// <summary>
        /// The RISE of every reachable node above the outfall (Dijkstra over
        /// the segments, each weighted length / its line's 1:n slope). With
        /// <paramref name="slopes"/> null every line is 1:1, so the result is
        /// plain network distance. {node_index: rise}.
        ///
        /// <paramref name="init"/> ({node: starting_value}) seeds SEVERAL
        /// sources at their own levels - used when Invert Level marker
        /// families pin absolute levels at more than one node.
        ///
        /// <paramref name="descend"/> flips the seeds from low points to HIGH
        /// points: levels FALL away from every source by length/slope instead
        /// of rising, and where two sources reach the same node the higher
        /// feed wins.
        /// </summary>
        public static Dictionary<int, double> AssignDepths(Network net, int? outfall, IDictionary<int, double> slopes = null,
                                                           IDictionary<int, double> init = null, bool descend = false)
        {
            int? initialSize;
            var dist = AssignDepthsSeq(net, outfall, slopes, init, descend, out initialSize);
            return IpyOrdered(dist, initialSize);
        }

        // AssignDepths with the result in the Python's INSERTION order (its
        // IronPython iteration order is IpyDictOrder(keys, initialSize)) -
        // Solve keeps inserting into it
        private static Dictionary<int, double> AssignDepthsSeq(Network net, int? outfall, IDictionary<int, double> slopes,
                                                               IDictionary<int, double> init, bool descend,
                                                               out int? initialSize)
        {
            var adj = new Dictionary<int, List<(int m, double w)>>();
            foreach (Seg s in net.Segs)
            {
                double nSlope = SlopeOf(slopes, s.Line);
                double w = s.Length / nSlope;
                Py.SetDefault(adj, s.N0, new List<(int m, double w)>()).Add((s.N1, w));
                Py.SetDefault(adj, s.N1, new List<(int m, double w)>()).Add((s.N0, w));
            }
            Dictionary<int, double> dist;
            List<(double d, int n)> todo;
            bool seeded = init != null && init.Count > 0;
            if (seeded)
            {
                // init iterates in the order given; the negated copy is a fresh
                // dict, and dist = dict(init) a fresh copy of that
                var seeds = new Dictionary<int, double>();
                foreach (var kv in init)
                    seeds[kv.Key] = descend ? -kv.Value : kv.Value;
                if (descend) seeds = IpyOrdered(seeds);
                dist = new Dictionary<int, double>();
                foreach (var kv in seeds) dist[kv.Key] = kv.Value;
                todo = seeds.Select(kv => (kv.Value, kv.Key)).ToList();
                initialSize = null;
            }
            else
            {
                dist = new Dictionary<int, double>();
                todo = new List<(double d, int n)>();
                initialSize = 12;      // the literal {outfall: 0.0}
                // the Python seeds {None: 0.0} when there is no outfall node (an
                // empty network); a None key cannot be stored here and reaches nothing
                if (outfall.HasValue)
                {
                    dist[outfall.Value] = 0.0;
                    todo.Add((0.0, outfall.Value));
                }
            }
            while (todo.Count > 0)
            {
                Py.Sort(todo);
                var (d, n) = todo[0];
                todo.RemoveAt(0);
                if (d > Py.Get(dist, n, 1e30))
                    continue;
                List<(int m, double w)> nb;
                if (!adj.TryGetValue(n, out nb))
                    continue;
                foreach (var (m, w) in nb)
                {
                    double nd = d + w;
                    if (nd < Py.Get(dist, m, 1e30) - 1e-9)
                    {
                        dist[m] = nd;
                        todo.Add((nd, m));
                    }
                }
            }
            if (seeded && descend)
            {
                // a fresh dict filled in dist's iteration order
                var neg = new Dictionary<int, double>();
                foreach (var kv in IpyOrdered(dist, initialSize)) neg[kv.Key] = -kv.Value;
                dist = neg;
                initialSize = null;
            }
            return dist;
        }

        /// <summary>
        /// Orient the network as a TREE rooted at the outfall: BFS from
        /// <paramref name="root"/> gives every reachable node its parent (the
        /// next node on the way down to the outfall) and the edge weight
        /// length/slope. Segments that would close a loop are returned
        /// separately - a looped grid cannot carry one well-defined flow
        /// direction.
        ///
        /// Returns (parent, order, loops) where parent = {node: (parent_node
        /// or null, weight_to_parent)}, order = nodes in BFS sequence (root
        /// first - parents always precede children), loops = [seg, ...].
        /// A null root (an empty network) gives empty results: the Python's
        /// {None: (None, 0.0)} / [None] reach no node either.
        /// </summary>
        public static (Dictionary<int, (int? parent, double w)> parent, List<int> order, List<Seg> loops) OrientTree(
            Network net, int? root, IDictionary<int, double> slopes = null)
        {
            var adj = new Dictionary<int, List<(int m, double w, Seg s)>>();
            foreach (Seg s in net.Segs)
            {
                double nSlope = SlopeOf(slopes, s.Line);
                double w = s.Length / nSlope;
                Py.SetDefault(adj, s.N0, new List<(int m, double w, Seg s)>()).Add((s.N1, w, s));
                Py.SetDefault(adj, s.N1, new List<(int m, double w, Seg s)>()).Add((s.N0, w, s));
            }
            var parent = new Dictionary<int, (int? parent, double w)>();
            var order = new List<int>();
            if (root.HasValue)
            {
                parent[root.Value] = (null, 0.0);
                order.Add(root.Value);
            }
            int k = 0;
            while (k < order.Count)
            {
                int n = order[k];
                k += 1;
                List<(int m, double w, Seg s)> nb;
                if (!adj.TryGetValue(n, out nb)) continue;
                foreach (var e in nb)
                {
                    if (!parent.ContainsKey(e.m))
                    {
                        parent[e.m] = (n, e.w);
                        order.Add(e.m);
                    }
                }
            }
            var loops = new List<Seg>();
            foreach (Seg s in net.Segs)
            {
                int n0 = s.N0, n1 = s.N1;
                if (parent.ContainsKey(n0) && parent.ContainsKey(n1))
                {
                    if (parent[n0].parent != n1 && parent[n1].parent != n0)
                        loops.Add(s);
                }
            }
            // parent started as the literal {root: (None, 0.0)}
            return (IpyOrdered(parent, 12), order, loops);
        }

        /// <summary>
        /// Levels for a network fed by Invert Level HEAD nodes, flowing to ONE
        /// outfall (<paramref name="root"/> - the picked low end, which needs
        /// no node).
        ///
        /// Water falls from every head toward the root at each line's own
        /// grade. Where two feeds MERGE the lower one governs and the run
        /// continues falling from it (the higher feed arrives steeper - it
        /// still drains). A branch with NO head above it is an upstream inlet:
        /// it RISES away from the main at its grade, so it falls INTO the
        /// network. Heads pin their level exactly; a feed arriving BELOW a
        /// pinned head is reported.
        ///
        /// Returns (z, loops, notes): {node: level}, loop-closing segments
        /// (left out - no defined direction), human-readable notes. z is empty
        /// when no head reaches the root's part of the network.
        /// </summary>
        public static (Dictionary<int, double> z, List<Seg> loops, List<string> notes) AssignLevelsHeads(
            Network net, int? root, IDictionary<int, double> heads, IDictionary<int, double> slopes = null)
        {
            var res = AssignLevelsHeadsSeq(net, root, heads, slopes);
            return (IpyOrdered(res.z), res.loops, res.notes);
        }

        // AssignLevelsHeads with z in the Python's INSERTION order (a plain {}:
        // its iteration order is IpyDictOrder(keys)) - Solve keeps inserting into it
        private static (Dictionary<int, double> z, List<Seg> loops, List<string> notes) AssignLevelsHeadsSeq(
            Network net, int? root, IDictionary<int, double> heads, IDictionary<int, double> slopes)
        {
            var ot = OrientTree(net, root, slopes);
            var parent = ot.parent;
            var order = ot.order;
            var loops = ot.loops;
            // a comprehension over heads (iterated in the order given): a fresh dict
            var heads2 = new Dictionary<int, double>();
            foreach (var kv in heads)
                if (parent.ContainsKey(kv.Key)) heads2[kv.Key] = kv.Value;
            heads2 = IpyOrdered(heads2);
            var notes = new List<string>();
            if (heads2.Count == 0)
                return (new Dictionary<int, double>(), loops, notes);
            // feed(N) = the lowest level any head above N delivers AT N,
            // falling at grade all the way down - children before parents in
            // reversed BFS order
            var feed = new Dictionary<int, double>();
            var kids = new Dictionary<int, List<(int c, double w)>>();
            for (int i = 1; i < order.Count; i++)
            {
                int n = order[i];
                var pw = parent[n];
                Py.SetDefault(kids, pw.parent.Value, new List<(int c, double w)>()).Add((n, pw.w));
            }
            for (int i = order.Count - 1; i >= 0; i--)
            {
                int n = order[i];
                var cands = new List<double>();
                List<(int c, double w)> ks;
                if (kids.TryGetValue(n, out ks))
                {
                    foreach (var (c, w) in ks)
                    {
                        if (feed.ContainsKey(c))
                            cands.Add(feed[c] - w);
                    }
                }
                if (heads2.ContainsKey(n))
                {
                    foreach (double v in cands)
                    {
                        if (v < heads2[n] - DEPTH_EPS_MM)
                            notes.Add(Py.Fmt(
                                "a feed arrives {:.0f} below the Invert Level " +
                                "node pinned at node {} - check the node " +
                                "levels", heads2[n] - v, n));
                    }
                    feed[n] = heads2[n];
                }
                else if (cands.Count > 0)
                {
                    feed[n] = PyMin(cands);
                }
            }
            var z = new Dictionary<int, double>();
            foreach (int n in order)
            {
                if (feed.ContainsKey(n))
                    z[n] = feed[n];
                else
                {
                    var pw = parent[n];
                    if (!pw.parent.HasValue || !z.ContainsKey(pw.parent.Value))
                        continue;
                    z[n] = z[pw.parent.Value] + pw.w;        // headless branch rises upstream
                }
            }
            // a pinned head sitting ABOVE where its line's grade meets the
            // network connects STEEPER than the grade (the junction is fixed by
            // the lower feed) - silent, this reads as 'one pipe has the wrong
            // ratio', so say it
            foreach (int n in heads2.Keys)
            {
                (int? parent, double w) pw;
                if (!parent.TryGetValue(n, out pw))
                    continue;
                if (!pw.parent.HasValue || !z.ContainsKey(pw.parent.Value) || !z.ContainsKey(n))
                    continue;
                double extra = (z[n] - z[pw.parent.Value]) - pw.w;
                if (extra > DEPTH_EPS_MM)
                {
                    P2 xy = net.Nodes[n];
                    notes.Add(Py.Fmt(
                        "the Invert Level node at ({:.0f}, {:.0f}) is pinned " +
                        "{:.0f} ABOVE its line's grade from the network - the " +
                        "run up to it connects STEEPER than the line's slope " +
                        "(check the node's level if that's not meant)",
                        xy.x, xy.y, extra));
                }
            }
            return (z, loops, notes);
        }

        /// <summary>
        /// Chop every line into buildable RUNS and classify the joints.
        ///
        /// A run is a maximal stretch of consecutive segments of one line all
        /// reachable from the outfall, with the rise changing by exactly the
        /// segment length over the line's slope (grade continuity - anything
        /// else means a loop fed the line from both sides, and that piece is
        /// left out with a note). <paramref name="steeperOk"/> also accepts
        /// MORE fall than the grade - head-fed solving drops a merge's higher
        /// feed onto the lower one, which makes that one stretch steeper,
        /// never flatter.
        /// </summary>
        public static RunPlan PlanRuns(Network net, IDictionary<int, double> depths, IDictionary<int, double> slopes = null,
                                       bool steeperOk = false)
        {
            var notes = new List<string>();
            var runs = new List<(int line, List<(int n0, int n1)> pairs)>();
            foreach (var kv in net.LineNodes)
            {
                int li = kv.Key;
                var seq = kv.Value;
                double nSlope = SlopeOf(slopes, li);
                var chain = new List<(int n0, int n1)>();
                for (int k = 0; k < seq.Count - 1; k++)
                {
                    int n0 = seq[k].node, n1 = seq[k + 1].node;
                    double length = Dist(net.Nodes[n0], net.Nodes[n1]);
                    double rise = length / nSlope;
                    bool both = depths.ContainsKey(n0) && depths.ContainsKey(n1);
                    double? fall = both ? Math.Abs(depths[n1] - depths[n0]) : (double?)null;
                    // exact grade; with steeperOk also MORE fall than the
                    // grade (a merge's higher feed drops onto the lower one -
                    // it still drains), never less
                    bool ok = fall.HasValue && (
                        Math.Abs(fall.Value - rise) <= DEPTH_EPS_MM ||
                        (steeperOk && fall.Value >= rise - DEPTH_EPS_MM));
                    bool present = net.Segs.Any(s => s.N0 == n0 && s.N1 == n1 && s.Line == li);
                    if (ok && present)
                        chain.Add((n0, n1));
                    else
                    {
                        if (chain.Count > 0)
                        {
                            runs.Add((li, new List<(int n0, int n1)>(chain)));
                            chain = new List<(int n0, int n1)>();
                        }
                        if (present && both)
                            notes.Add(Py.Fmt("line {}: fed from both ends between " +
                                             "two junctions - that piece is left " +
                                             "for hand-modelling", li));
                    }
                }
                if (chain.Count > 0)
                    runs.Add((li, new List<(int n0, int n1)>(chain)));
            }

            // merge monotone chains into node lists, orient shallow -> deep
            // (the Python also counted the parts per line in a by_line dict it never read)
            var outRuns = new List<Run>();
            foreach (var r in runs)
            {
                var ns = new List<int> { r.pairs[0].n0 };
                foreach (var pr in r.pairs)
                    ns.Add(pr.n1);
                if (depths[ns[0]] > depths[ns[ns.Count - 1]])
                    ns.Reverse();
                // monotone check: split where direction of fall flips (a line
                // entered at its middle rises both ways - two separate runs)
                var parts = new List<List<int>>();
                var cur = new List<int> { ns[0] };
                bool? rising = null;
                for (int k = 0; k < ns.Count - 1; k++)
                {
                    bool up = depths[ns[k + 1]] > depths[ns[k]];
                    if (!rising.HasValue || up == rising.Value)
                    {
                        rising = up;
                        cur.Add(ns[k + 1]);
                    }
                    else
                    {
                        parts.Add(cur);
                        cur = new List<int> { ns[k], ns[k + 1] };
                        rising = up;
                    }
                }
                parts.Add(cur);
                foreach (var p in parts)
                {
                    if (depths[p[0]] > depths[p[p.Count - 1]])
                        p.Reverse();
                    outRuns.Add(new Run { Line = r.line, Nodes = p, A = p[0], B = p[p.Count - 1] });
                }
            }

            // joints: what meets at every node
            var runEnds = new Dictionary<int, List<int>>();      // node -> [run_index, ...]
            var runThrough = new Dictionary<int, List<int>>();   // node -> [run_index, ...]
            for (int ri = 0; ri < outRuns.Count; ri++)
            {
                var rn = outRuns[ri].Nodes;
                foreach (int n in new[] { rn[0], rn[rn.Count - 1] })
                    Py.SetDefault(runEnds, n, new List<int>()).Add(ri);
                for (int k = 1; k < rn.Count - 1; k++)
                    Py.SetDefault(runThrough, rn[k], new List<int>()).Add(ri);
            }

            var tees = new List<Tee>();
            var elbows = new List<Elbow>();
            var joins = new List<Join>();
            var allNodes = new HashSet<int>(runEnds.Keys);
            allNodes.UnionWith(runThrough.Keys);
            foreach (int n in Py.Sorted(allNodes))
            {
                List<int> through = Py.Get(runThrough, n, new List<int>());
                List<int> ends = Py.Get(runEnds, n, new List<int>());
                if (through.Count > 0)
                {
                    Run host = outRuns[through[0]];
                    if (through.Count > 1)
                        notes.Add(Py.Fmt("node {}: two runs cross straight through " +
                                         "each other - only '{}' was kept as the " +
                                         "host", n, host.Line));
                    if (ends.Count > 0)
                    {
                        tees.Add(new Tee { HostLine = host.Line, BranchLine = outRuns[ends[0]].Line, Node = n });
                        for (int e = 1; e < ends.Count; e++)
                            notes.Add(Py.Fmt("node {}: a second branch (line {}) " +
                                             "meets the same point - left " +
                                             "unconnected", n, outRuns[ends[e]].Line));
                    }
                }
                else if (ends.Count == 2)
                {
                    Run ra = outRuns[ends[0]], rb = outRuns[ends[1]];
                    if (!ReferenceEquals(ra, rb))
                        elbows.Add(new Elbow { La = ra.Line, Lb = rb.Line, Node = n });
                }
                else if (ends.Count >= 3)
                {
                    // a MERGE point: three run ENDS meet (two feeds + the
                    // continuation - two heads joining the outfall run). A tee
                    // fitting joins all three; the most OPPOSITE pair carries
                    // straight through, the third is the branch.
                    P2 DirFrom(int ri)
                    {
                        var seq = outRuns[ri].Nodes;
                        int nx = seq[0] == n ? seq[1] : seq[seq.Count - 2];
                        P2 aa = net.Nodes[n];
                        P2 bb = net.Nodes[nx];
                        double dx = bb.x - aa.x, dy = bb.y - aa.y;
                        double ln = Math.Pow(dx * dx + dy * dy, 0.5);
                        if (ln == 0.0) ln = 1.0;
                        return (dx / ln, dy / ln);
                    }
                    var three = ends.GetRange(0, 3);
                    (int i, int j) bestPair = (0, 1);
                    double bestDot = 2.0;
                    for (int i2 = 0; i2 < 3; i2++)
                    {
                        for (int j2 = i2 + 1; j2 < 3; j2++)
                        {
                            P2 d1 = DirFrom(three[i2]);
                            P2 d2 = DirFrom(three[j2]);
                            double dot = d1.x * d2.x + d1.y * d2.y;
                            if (dot < bestDot)
                            {
                                bestDot = dot;
                                bestPair = (i2, j2);
                            }
                        }
                    }
                    int k3 = Enumerable.Range(0, 3).First(x => x != bestPair.i && x != bestPair.j);
                    joins.Add(new Join
                    {
                        Node = n,
                        Runs = new List<Run> { outRuns[three[bestPair.i]], outRuns[three[bestPair.j]], outRuns[three[k3]] },
                    });
                    for (int e = 3; e < ends.Count; e++)
                        notes.Add(Py.Fmt("node {}: more than three runs end here - " +
                                         "line {} left unconnected", n, outRuns[ends[e]].Line));
                }
            }

            return new RunPlan { Runs = outRuns, Tees = tees, Elbows = elbows, Joins = joins, Notes = notes };
        }

        /// <summary>
        /// The full plan: lines (+ the picked outfall point) in, buildable
        /// geometry out, every line at the one 1:n <paramref name="slopes"/>.
        /// See the dictionary overload.
        /// </summary>
        public static Solution Solve(IList<(P2 a, P2 b)> lines, P2 pick, double slopes, double joinTol = JOIN_TOL_MM,
                                     double overshoot = OVERSHOOT_MM, double minRun = MIN_RUN_MM,
                                     IList<(P2 xy, double z)> sources = null)
        {
            return SolveNormalized(lines, pick, NormalizeSlopes(lines, slopes), joinTol, overshoot, minRun, sources);
        }

        /// <summary>
        /// The full plan: lines (+ the picked outfall point) in, buildable
        /// geometry out. All coordinates in the input unit.
        /// <paramref name="slopes"/> is a {line_index: n} dict - every line is
        /// graded at ITS OWN slope (missing lines 1:1), and Depths holds each
        /// node's RISE above the outfall (unit as the coordinates).
        ///
        /// <paramref name="sources"/> ([((x, y), z), ...], same units)
        /// overrides the pick: each source pins its nearest network node at
        /// the ABSOLUTE level z (an Invert Level marker family). Markers are
        /// HEADS - the network FALLS from every one of them toward the OUTFALL
        /// at <paramref name="pick"/> (the low end, which needs no node):
        /// merges continue from the LOWER feed, branches with no head above
        /// them RISE off the mains so they drain into the network, and
        /// loop-closing segments are left out. Depths then holds absolute
        /// levels - build with invert 0. Markers on islands the pick cannot
        /// reach keep the simple rule: the network falls away from the marker.
        ///
        /// Each run carries A / B node indices (A = shallow), and Skipped is a
        /// list of human-readable sentences covering everything that is NOT
        /// built.
        /// </summary>
        public static Solution Solve(IList<(P2 a, P2 b)> lines, P2 pick, IDictionary<int, double> slopes,
                                     double joinTol = JOIN_TOL_MM, double overshoot = OVERSHOOT_MM,
                                     double minRun = MIN_RUN_MM, IList<(P2 xy, double z)> sources = null)
        {
            return SolveNormalized(lines, pick, NormalizeSlopes(lines, slopes), joinTol, overshoot, minRun, sources);
        }

        private static Solution SolveNormalized(IList<(P2 a, P2 b)> lines, P2 pick, Dictionary<int, double> slopes,
                                                double joinTol, double overshoot, double minRun,
                                                IList<(P2 xy, double z)> sources)
        {
            Network net = BuildNetwork(lines, joinTol, overshoot);
            var skipped = new List<string>();
            foreach (var (li, kept) in net.DupDropped)
                skipped.Add(Py.Fmt("line {} lies along line {} - drawn twice, the " +
                                   "shorter copy is dropped", li, kept));
            foreach (var (li, length) in net.TailDropped)
                skipped.Add(Py.Fmt("line {}: {:.0f} long stub past its junction " +
                                   "looks like drawing overshoot - dropped", li, length));

            var sourceNodes = new List<int>();
            bool steeper = false;
            int? out_;
            Dictionary<int, double> depths;      // in the Python's insertion order until the end
            int? depthsSize;
            if (sources != null && sources.Count > 0)
            {
                var heads = new Dictionary<int, double>();
                foreach (var src in sources)
                {
                    double sx = src.xy.x, sy = src.xy.y, z = src.z;
                    int? n = NearestNode(net, (sx, sy));
                    if (!n.HasValue)
                        continue;
                    P2 nxy = net.Nodes[n.Value];
                    double off = Py.Hypot(nxy.x - sx, nxy.y - sy);
                    if (off > SOURCE_SNAP_MM)
                    {
                        skipped.Add(Py.Fmt(
                            "the Invert Level node at ({:.0f}, {:.0f}) is " +
                            "{:.1f} m from the nearest line end - IGNORED " +
                            "(move it onto the line end it should pin)",
                            sx, sy, off / 1000.0));
                        continue;
                    }
                    if (!heads.ContainsKey(n.Value) || z > heads[n.Value])
                        heads[n.Value] = z;
                }
                sourceNodes = Py.Sorted(heads.Keys);
                heads = IpyOrdered(heads);              // iterated from here on
                out_ = NearestNode(net, pick);
                var lh = AssignLevelsHeadsSeq(net, out_, heads, slopes);
                depths = lh.z;
                skipped.AddRange(lh.notes);
                foreach (Seg s in lh.loops)
                    skipped.Add(Py.Fmt("line {}: a segment closes a LOOP - flow " +
                                       "has no single direction there, left for " +
                                       "hand-modelling", s.Line));
                if (lh.loops.Count > 0)
                {
                    var drop = new HashSet<Seg>(lh.loops);
                    net.Segs = net.Segs.Where(s => !drop.Contains(s)).ToList();
                }
                // markers on islands the outfall pick cannot reach: the
                // network still falls away from each of them
                var left = new Dictionary<int, double>();
                foreach (var kv in heads)
                    if (!depths.ContainsKey(kv.Key)) left[kv.Key] = kv.Value;
                if (left.Count > 0)
                {
                    var isl = AssignDepths(net, null, slopes, init: IpyOrdered(left), descend: true);
                    foreach (var kv in isl)
                        if (!depths.ContainsKey(kv.Key)) depths[kv.Key] = kv.Value;
                }
                steeper = true;
                depthsSize = null;
            }
            else
            {
                out_ = NearestNode(net, pick);
                depths = AssignDepthsSeq(net, out_, slopes, null, false, out depthsSize);
            }

            var reachableLines = new HashSet<int>();
            foreach (Seg s in net.Segs)
            {
                if (depths.ContainsKey(s.N0) && depths.ContainsKey(s.N1))
                    reachableLines.Add(s.Line);
            }
            foreach (var kv in net.LineNodes)
            {
                if (kv.Value.Count > 0 && !reachableLines.Contains(kv.Key))
                    skipped.Add(Py.Fmt("line {} touches nothing on the way to the " +
                                       "outfall - not piped", kv.Key));
            }

            RunPlan plan = PlanRuns(net, depths, slopes, steeperOk: steeper);
            var runs = new List<Run>();
            foreach (Run r in plan.Runs)
            {
                double length = 0;
                for (int k = 0; k < r.Nodes.Count - 1; k++)
                    length += Dist(net.Nodes[r.Nodes[k]], net.Nodes[r.Nodes[k + 1]]);
                if (length < minRun)
                {
                    skipped.Add(Py.Fmt("line {}: a {:.0f} long piece is too short " +
                                       "to build - skipped", r.Line, length));
                    continue;
                }
                runs.Add(r);
            }
            skipped.AddRange(plan.Notes);

            var keptIds = new HashSet<Run>(runs);
            var tees = new List<Tee>(plan.Tees);
            var elbows = new List<Elbow>(plan.Elbows);
            var joins = plan.Joins.Where(j => j.Runs.All(r => keptIds.Contains(r))).ToList();
            return new Solution
            {
                OutfallNode = out_,
                Nodes = net.Nodes,
                Depths = IpyOrdered(depths, depthsSize),
                Runs = runs,
                Tees = tees,
                Elbows = elbows,
                Joins = joins,
                Skipped = skipped,
                SourceNodes = sourceNodes,
            };
        }

        /// <summary>
        /// Invert level (metres) of a node <paramref name="riseMm"/> above the
        /// outfall, whose invert is <paramref name="invertM"/>. The slope is
        /// already inside the rise - Solve accumulates length/n per line.
        /// </summary>
        public static double NodeZM(double riseMm, double invertM)
        {
            return invertM + riseMm / 1000.0;
        }

        // ---------------------------------------------------------------------------
        // the marker's invert resolution, written against small interfaces so
        // the tests can drive it with fakes (the Revit half adapts the real
        // Document / Element / Level / Parameter)
        // ---------------------------------------------------------------------------

        /// <summary>The parameter members MarkerZFt reads.</summary>
        public interface IMarkerParam
        {
            bool HasValue { get; }
            /// <summary>str(param.StorageType): "Double" for a number.</summary>
            string StorageType { get; }
            double AsDouble();
        }

        /// <summary>The level members MarkerZFt reads (either may throw).</summary>
        public interface IMarkerLevel
        {
            double ProjectElevation { get; }
            double Elevation { get; }
        }

        /// <summary>The marker element members MarkerZFt reads.</summary>
        public interface IMarkerElement
        {
            /// <summary>el.LevelId - opaque, handed back to IMarkerDoc.GetElement.</summary>
            object LevelId { get; }
            /// <summary>el.LookupParameter(name): null when there is none.</summary>
            IMarkerParam LookupParameter(string name);
        }

        /// <summary>doc.GetElement(level_id): the level, or null (may throw).</summary>
        public interface IMarkerDoc
        {
            IMarkerLevel GetElement(object id);
        }

        private static bool IsDouble(IMarkerParam prm)
        {
            return prm != null && prm.HasValue && prm.StorageType == "Double";
        }

        /// <summary>
        /// A marker's invert elevation in feet.
        ///
        /// First choice: the family's own 'Invert Level' parameter - the user
        /// types the invert straight into the marker and the family can sit
        /// flat on its level (a zero value means not filled in and falls
        /// through). Fallback: the Level's PROJECT elevation (the number the
        /// level displays - NOT its distance from Revit's internal origin)
        /// plus 'Elevation from Level'. The location point Z is the last
        /// resort.
        /// </summary>
        public static double MarkerZFt(IMarkerDoc doc, IMarkerElement el, double locZFt, double? datumZFt = null)
        {
            try
            {
                IMarkerParam prm = el.LookupParameter(INVERT_MARKER_PARAM);
                if (IsDouble(prm))
                {
                    double v = prm.AsDouble();
                    if (Math.Abs(v) > 1e-9)
                    {
                        // the typed invert is measured ABOVE THE DATUM - the
                        // work plane the lines are drawn on when known (the
                        // authoritative base), else the marker's own level.
                        // Pipe elevations display relative to that same level,
                        // so the displayed invert reads the typed number.
                        double bse;
                        if (datumZFt.HasValue)
                            bse = datumZFt.Value;
                        else
                        {
                            bse = 0.0;
                            try
                            {
                                IMarkerLevel lvl = doc.GetElement(el.LevelId);
                                if (lvl != null)
                                    bse = lvl.Elevation;
                            }
                            catch (Exception) { }
                        }
                        return bse + v;
                    }
                }
            }
            catch (Exception) { }
            double? lvlElev = null;
            try
            {
                IMarkerLevel lvl = doc.GetElement(el.LevelId);
                if (lvl != null)
                {
                    try
                    {
                        lvlElev = lvl.ProjectElevation;
                    }
                    catch (Exception)
                    {
                        lvlElev = lvl.Elevation;
                    }
                }
            }
            catch (Exception) { }
            double? offset = null;
            foreach (string name in new[] { "Elevation from Level", "Offset from Host", "Offset", "Elevation" })
            {
                try
                {
                    IMarkerParam prm = el.LookupParameter(name);
                    if (IsDouble(prm))
                    {
                        offset = prm.AsDouble();
                        break;
                    }
                }
                catch (Exception)
                {
                    continue;
                }
            }
            if (lvlElev.HasValue && offset.HasValue)
                return lvlElev.Value + offset.Value;
            return locZFt;
        }
    }
}
