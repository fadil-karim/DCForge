using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;

using P3 = (double x, double y, double z);

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Merge runs of collinear pipes into single pipes (port of
    /// pymep_merge_pipes.py).
    ///
    /// The selected pipes are grouped into CHAINS - pipes lying on the same
    /// infinite line (parallel directions AND coaxial within tolerance; the
    /// gaps where couplings sit don't matter). Each chain becomes ONE new pipe
    /// spanning the chain's two extreme endpoints - the EXACT endpoint XYZs of
    /// the outermost segments, never re-projected or rounded - and the original
    /// pipes are deleted, together with the fittings that lived entirely
    /// INSIDE the chain (the couplings between consecutive segments). Fittings
    /// that connect the run to the outside (elbows, tees) are kept and
    /// reconnected to the new pipe, whose end lands on the same coordinates.
    ///
    /// The new pipe takes its type, system type, pipe segment (the material +
    /// schedule, which drives Material/Schedule/Roughness), level, Mark and
    /// comments from the chain's LONGEST pipe; the diameter is the chain's
    /// (largest, when mixed - reported, never silent). The workset is KEPT when
    /// every merged pipe shares one; when they differ the new pipe lands on the
    /// ACTIVE workset and the user is told.
    ///
    /// Pure geometry/decision functions here (unit-tested by
    /// MergePipesTests); Revit API access in MergePipes.Revit.cs.
    /// </summary>
    public static partial class MergePipes
    {
        /// <summary>One pipe row: {"id", "p0", "p1", "dia_ft", "len_ft"}.</summary>
        public sealed class Row
        {
            public long Id { get; set; }
            public P3 P0 { get; set; }
            public P3 P1 { get; set; }
            public double DiaFt { get; set; }
            public double LenFt { get; set; }

            public Row() { }

            public Row(long id, P3 p0, P3 p1, double diaFt, double lenFt)
            {
                Id = id;
                P0 = p0;
                P1 = p1;
                DiaFt = diaFt;
                LenFt = lenFt;
            }
        }

        // ---------------------------------------------------------------------------
        // pure geometry + decisions (unit-tested without Revit)
        // ---------------------------------------------------------------------------

        // Python's two-argument min / max: the FIRST argument wins a tie (and any comparison with NaN)
        private static double Min2(double a, double b) { return b < a ? b : a; }
        private static double Max2(double a, double b) { return b > a ? b : a; }

        public static P3 Sub(P3 a, P3 b)
        {
            return (a.x - b.x, a.y - b.y, a.z - b.z);
        }

        public static double Dot(P3 a, P3 b)
        {
            return a.x * b.x + a.y * b.y + a.z * b.z;
        }

        public static P3 Cross(P3 a, P3 b)
        {
            return (a.y * b.z - a.z * b.y,
                    a.z * b.x - a.x * b.z,
                    a.x * b.y - a.y * b.x);
        }

        public static double Len(P3 a)
        {
            return Math.Sqrt(Dot(a, a));
        }

        public static P3 Unit(P3 a)
        {
            double n = Len(a);
            if (n < 1e-12)
                return (0.0, 0.0, 0.0);
            return (a.x / n, a.y / n, a.z / n);
        }

        /// <summary>
        /// Perpendicular distance of <paramref name="point"/> from the infinite
        /// line through <paramref name="origin"/> along unit <paramref name="direction"/>.
        /// </summary>
        public static double LineDist(P3 point, P3 origin, P3 direction)
        {
            P3 w = Sub(point, origin);
            return Len(Cross(w, direction));
        }

        /// <summary>
        /// Group pipe rows into chains that line up end-to-end - ANGLE IGNORED.
        ///
        /// Two pipes chain when they sit on a common line: the offset is
        /// measured at the endpoint where they MEET (the nearer end of each to
        /// the other's line), so however sharply the run turns from one pipe to
        /// the next, they still join - the resulting pipe spans the run's two
        /// extreme ends. The allowance is max(off_tol_ft, off_scale * bore)
        /// (~40 mm, or one pipe diameter, whichever is larger).
        ///
        /// Direction is NOT checked, so a run may turn any amount and still be
        /// one chain. What still stays apart: pipes that run PARALLEL and OFFSET
        /// to the side, or otherwise don't touch a common line - both their ends
        /// sit off the other's line, beyond the offset allowance. Returns
        /// (chains, singles): chains of 2+ rows, and rows that pair with
        /// nothing (left untouched by the caller).
        /// </summary>
        public static (List<List<Row>> chains, List<Row> singles) GroupCollinear(
            IList<Row> rows, double offTolFt = 0.13, double offScale = 1.0)
        {
            int n = rows.Count;
            var dirs = rows.Select(r => Unit(Sub(r.P1, r.P0))).ToList();

            bool Coaxial(int i, int j)
            {
                double tol = Max2(offTolFt,
                                  offScale * Max2(rows[i].DiaFt, rows[j].DiaFt));
                // offset of j from i's line, taken at j's NEARER end (where the
                // two pipes meet - it aligns however the run turns there)
                P3 oi = rows[i].P0;
                double offJ = Min2(LineDist(rows[j].P0, oi, dirs[i]),
                                   LineDist(rows[j].P1, oi, dirs[i]));
                // symmetric: also i's nearer end vs j's line, so which pipe is
                // taken as the axis never changes the verdict
                P3 oj = rows[j].P0;
                double offI = Min2(LineDist(rows[i].P0, oj, dirs[j]),
                                   LineDist(rows[i].P1, oj, dirs[j]));
                return Min2(offJ, offI) <= tol;
            }

            var parent = Enumerable.Range(0, n).ToList();

            int Find(int x)
            {
                while (parent[x] != x)
                {
                    parent[x] = parent[parent[x]];
                    x = parent[x];
                }
                return x;
            }

            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    if (Coaxial(i, j))
                    {
                        int pi = Find(i), pj = Find(j);
                        if (pi != pj)
                            parent[pj] = pi;
                    }
                }
            }

            var buckets = new Dictionary<int, List<Row>>();
            var inserts = new List<int>();
            for (int i = 0; i < n; i++)
            {
                int root = Find(i);
                inserts.Add(root);
                if (!buckets.TryGetValue(root, out List<Row> members))
                {
                    members = new List<Row>();
                    buckets[root] = members;
                }
                members.Add(rows[i]);
            }
            var chains = new List<List<Row>>();
            var singles = new List<Row>();
            // buckets.values() in IronPython 2.7's dict order (hash-slot order, not insertion order)
            foreach (int key in LinesToPipes.IpyDictOrder(inserts))
            {
                List<Row> members = buckets[key];
                if (members.Count >= 2)
                    chains.Add(members);
                else
                    singles.Add(members[0]);
            }
            return (chains, singles);
        }

        /// <summary>Python's tuple a &lt;= b: the first unequal item decides.</summary>
        private static bool TupleLe(P3 a, P3 b)
        {
            double[] x = { a.x, a.y, a.z };
            double[] y = { b.x, b.y, b.z };
            for (int k = 0; k < 3; k++)
            {
                if (x[k] == y[k]) continue;
                return x[k] <= y[k];
            }
            return true;
        }

        /// <summary>
        /// The chain's two end points - the EXACT input tuples of the endpoint
        /// pair that are FARTHEST apart. Distance-based (not projected onto any
        /// axis), so a run that changes direction still yields the pipe between
        /// its true ends. Returned lexicographically ordered so the result is
        /// deterministic; a pipe is undirected, so the order is cosmetic.
        /// </summary>
        public static (P3 a, P3 b) ChainExtremes(IList<Row> chain)
        {
            var pts = new List<P3>();
            foreach (Row r in chain)
            {
                pts.Add(r.P0);
                pts.Add(r.P1);
            }
            bool found = false;
            double bestDd = 0.0;
            P3 bestA = default(P3), bestB = default(P3);
            for (int i = 0; i < pts.Count; i++)
            {
                for (int j = i + 1; j < pts.Count; j++)
                {
                    P3 d = Sub(pts[i], pts[j]);
                    double dd = Dot(d, d);
                    if (!found || dd > bestDd)
                    {
                        found = true;
                        bestDd = dd;
                        bestA = pts[i];
                        bestB = pts[j];
                    }
                }
            }
            if (!found)
                // best[1] on None: a chain always has 2+ rows, so never reached in use
                throw new InvalidOperationException("'NoneType' object is unsubscriptable");
            P3 a = bestA, b = bestB;
            return TupleLe(a, b) ? (a, b) : (b, a);
        }

        /// <summary>
        /// Gaps along the run larger than <paramref name="minGapFt"/> (couplings
        /// are shorter) - reported so an accidental merge across a genuine break
        /// is a conscious choice, not a surprise. Returns [(gap_ft, at_ft), ...]
        /// with at_ft measured from the run's low end.
        /// </summary>
        public static List<(double gapFt, double atFt)> ChainGaps(IList<Row> chain, double minGapFt = 0.35)
        {
            Row longest = Py.MaxBy(chain, r => r.LenFt);
            P3 axis = Unit(Sub(longest.P1, longest.P0));
            P3 o = longest.P0;
            var spans = new List<(double a, double b)>();
            foreach (Row r in chain)
            {
                double a0 = Dot(Sub(r.P0, o), axis);
                double b0 = Dot(Sub(r.P1, o), axis);
                spans.Add((Min2(a0, b0), Max2(a0, b0)));
            }
            Py.Sort(spans, s => s);
            double @base = spans[0].a;
            var gaps = new List<(double gapFt, double atFt)>();
            double reach = spans[0].b;
            for (int k = 1; k < spans.Count; k++)
            {
                double a = spans[k].a, b = spans[k].b;
                if (a - reach > minGapFt)
                    gaps.Add((a - reach, reach - @base));
                if (b > reach)
                    reach = b;
            }
            return gaps;
        }

        /// <summary>
        /// Re-grade the merged pipe at 1:slope_n, pinning one end's level:
        /// <paramref name="keep"/> names the end whose Z stays EXACTLY as it is -
        /// "top" (the currently higher end) or "bottom" (the lower; also the
        /// tie-winner). The other end's Z becomes pinned_z -/+ plan_run / n. XY
        /// never moves on either end, and the pinned end keeps its exact input
        /// tuple. Returns (e0', e1') in the same order. slope_n None/0 -&gt;
        /// unchanged. Pure.
        /// </summary>
        public static (P3 e0, P3 e1) RegradeExtremes(P3 e0, P3 e1, double? slopeN, string keep = "bottom")
        {
            if (!slopeN.HasValue || slopeN.Value == 0.0 || slopeN.Value <= 0)
                return (e0, e1);
            double n = slopeN.Value;
            double run = Math.Sqrt(Math.Pow(e1.x - e0.x, 2) + Math.Pow(e1.y - e0.y, 2));
            double fall = run / n;
            bool e0IsBottom = e0.z <= e1.z;
            bool pinFirst = keep == "bottom" ? e0IsBottom : !e0IsBottom;
            if (pinFirst)
            {
                double z0 = e0.z + (keep == "bottom" ? fall : -fall);
                return (e0, (e1.x, e1.y, z0));
            }
            double z = e1.z + (keep == "bottom" ? fall : -fall);
            return ((e0.x, e0.y, z), e1);
        }

        /// <summary>
        /// Which workset the merged pipe gets: (workset_id, mixed). Every merged
        /// pipe on the SAME workset -&gt; keep it (that id, False). Different
        /// worksets -&gt; (None, True): the new pipe lands on the ACTIVE workset and
        /// the caller must tell the user. No workset info at all (not
        /// workshared) -&gt; (None, False). Pure.
        /// </summary>
        public static (long? wsId, bool mixed) WorksetDecision(IEnumerable<long?> wsIds)
        {
            var ids = wsIds.Where(w => w.HasValue).Select(w => w.Value).ToList();
            if (ids.Count == 0)
                return (null, false);
            if (new HashSet<long>(ids).Count == 1)
                return (ids[0], false);
            return (null, true);
        }

        /// <summary>
        /// Which fittings die with the chain: <paramref name="fittingLinks"/>
        /// maps fitting id -&gt; list of connected pipe ids (iterated in the
        /// dict's own order - the caller lays it out in IronPython's); a fitting
        /// is INTERNAL (deletable) when it touches 2+ chain pipes and nothing
        /// outside the chain. Everything else (elbow/tee to the outside world)
        /// survives. Returns (internal_ids, boundary_ids).
        /// </summary>
        public static (List<long> internalIds, List<long> boundaryIds) ClassifyFittings(
            IEnumerable<KeyValuePair<long, List<long>>> fittingLinks, IEnumerable<long> chainIds)
        {
            var chain = new HashSet<long>(chainIds);
            var internalIds = new List<long>();
            var boundary = new List<long>();
            foreach (var kv in fittingLinks)
            {
                var inside = kv.Value.Where(p => chain.Contains(p)).ToList();
                var outside = kv.Value.Where(p => !chain.Contains(p)).ToList();
                if (inside.Count >= 2 && outside.Count == 0)
                    internalIds.Add(kv.Key);
                else if (inside.Count > 0)
                    boundary.Add(kv.Key);
            }
            return (internalIds, boundary);
        }

        /// <summary>
        /// The keys of a dict filled with <paramref name="inserts"/> (in that
        /// order, repeats overwrite), in the order IronPython 2.7 iterates it.
        /// Element id numbers are Python ints hashed by value; an id outside
        /// the 32-bit range (never seen in practice) keeps insertion order.
        /// </summary>
        public static List<long> IpyKeyOrder(IList<long> inserts)
        {
            if (inserts.All(k => k >= int.MinValue && k <= int.MaxValue))
                return LinesToPipes.IpyDictOrder(inserts.Select(k => (int)k)).Select(k => (long)k).ToList();
            var seen = new HashSet<long>();
            return inserts.Where(k => seen.Add(k)).ToList();
        }

        // ---------------------------------------------------------------------------
        // donor parameters - written against small interfaces so the tests can
        // drive them with stubs (the Revit half adapts the real Parameter)
        // ---------------------------------------------------------------------------

        /// <summary>connector-to-endpoint match tolerance (~3 mm)</summary>
        public const double CONN_TOL_FT = 0.01;

        /// <summary>
        /// instance parameters carried from the chain's donor pipe to the merged
        /// pipe. RBS_PIPE_SEGMENT_PARAM comes FIRST: the pipe segment (material +
        /// schedule, e.g. 'Plastic - Schedule 40') drives Material, Schedule/Type
        /// and Roughness, and setting it can snap the diameter - so the segment
        /// lands before the diameter is set.
        /// </summary>
        public static readonly string[] DONOR_BIPS =
        {
            "RBS_PIPE_SEGMENT_PARAM", "ALL_MODEL_MARK",
            "ALL_MODEL_INSTANCE_COMMENTS",
        };

        /// <summary>The Parameter members ReadParam / WriteParam use.</summary>
        public interface IParam
        {
            bool HasValue { get; }
            bool IsReadOnly { get; }
            /// <summary>str(p.StorageType): "String", "ElementId", "Integer", "Double" or "None".</summary>
            string StorageType { get; }
            double AsDouble();
            int AsInteger();
            string AsString();
            /// <summary>The ElementId, opaque here.</summary>
            object AsElementId();
            /// <summary>p.Set(value) - the overload picked by the value's type (may throw).</summary>
            void Set(object value);
        }

        /// <summary>el.get_Parameter(bip): the parameter, or null (may throw).</summary>
        public interface IParamHost
        {
            IParam GetParameter(object bip);
        }

        /// <summary>The parameter's value, or null when unset/unreadable.</summary>
        public static object ReadParam(IParamHost el, object bip)
        {
            try
            {
                IParam p = el.GetParameter(bip);
                if (p == null || !p.HasValue)
                    return null;
                string st = p.StorageType;
                if (st == "String")
                    return p.AsString() ?? "";      // AsString() or "" ("" stays "")
                else if (st == "ElementId")
                    return p.AsElementId();
                else if (st == "Integer")
                    return p.AsInteger();
                else if (st == "Double")
                    return p.AsDouble();
            }
            catch (Exception) { }
            return null;
        }

        public static void WriteParam(IParamHost el, object bip, object value)
        {
            try
            {
                IParam p = el.GetParameter(bip);
                if (p != null && !p.IsReadOnly && value != null)
                    p.Set(value);
            }
            catch (Exception) { }
        }
    }
}
