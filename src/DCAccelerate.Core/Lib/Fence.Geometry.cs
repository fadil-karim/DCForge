using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>Fence: the station / polyline geometry (port of the geometry and network-maths parts of pymep_fence.py).</summary>
    public static partial class Fence
    {
        // =================================================================
        // geometry
        // =================================================================

        /// <summary>3D length of a tessellated polyline [(x, y, z), ...].</summary>
        public static double PolyLength(IList<(double X, double Y, double Z)> poly)
        {
            double total = 0.0;
            for (int i = 1; i < poly.Count; i++) total += Seg3(poly[i - 1], poly[i]);
            return total;
        }

        public static bool IsClosed(IList<(double X, double Y, double Z)> poly, double tol = 1e-6)
        {
            if (poly.Count < 3) return false;
            return Seg3(poly[0], poly[poly.Count - 1]) <= tol;
        }

        /// <summary>
        /// Distances along the line where instances go (0 = line start),
        /// sorted.
        ///
        /// justify 'start': the spacing counts from the start; 'end': from
        /// the far end; 'centre': the pattern is centred, so the leftover
        /// splits evenly between both ends. <paramref name="endpoints"/> true
        /// forces an instance at 0 and at length, false removes them. Spacing
        /// missing or not positive -> endpoints only. <paramref name="closed"/>
        /// (a loop): the two ends are the same point, so the station at
        /// length is dropped whenever one sits at 0.
        /// </summary>
        public static List<double> Stations(double? length, double? spacing, string justify = JUSTIFY_START,
                                            bool endpoints = true, bool closed = false, double tol = 1e-6)
        {
            if (length == null || length.Value <= tol)
                return endpoints ? new List<double> { 0.0 } : new List<double>();
            double len = length.Value;
            var marks = new List<double>();
            if (spacing != null && spacing.Value != 0.0 && spacing.Value > tol)
            {
                double sp = spacing.Value;
                long n = IntOf((len + tol) / sp);    // full steps that fit
                if (justify == JUSTIFY_END)
                {
                    for (long k = 0; k <= n; k++) marks.Add(len - k * sp);
                }
                else if (justify == JUSTIFY_CENTRE)
                {
                    double first = (len - n * sp) / 2.0;
                    for (long k = 0; k <= n; k++) marks.Add(first + k * sp);
                }
                else
                {
                    for (long k = 0; k <= n; k++) marks.Add(k * sp);
                }
            }
            var outList = new List<double>();
            double eps = Math.Max(tol, 1e-9 * len);

            void Add(double d)
            {
                foreach (double q in outList)
                {
                    if (Math.Abs(q - d) <= eps) return;
                }
                outList.Add(d);
            }

            if (endpoints) Add(0.0);
            foreach (double d0 in Py.Sorted(marks))
            {
                if (d0 < -eps || d0 > len + eps) continue;
                double d = Math.Min(Math.Max(d0, 0.0), len);
                if (!endpoints && (d <= eps || d >= len - eps)) continue;
                Add(d);
            }
            if (endpoints) Add(len);
            if (closed)
            {
                bool has0 = outList.Any(d => Math.Abs(d) <= eps);
                if (has0) outList = outList.Where(d => Math.Abs(d - len) > eps).ToList();
            }
            return Py.Sorted(outList);
        }

        private static (double X, double Y) SegDir((double X, double Y, double Z) a, (double X, double Y, double Z) b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double h = Math.Pow(dx * dx + dy * dy, 0.5);
            if (h <= 1e-12) return (1.0, 0.0);
            return (dx / h, dy / h);
        }

        /// <summary>
        /// (point, tangent) at <paramref name="dist"/> along the polyline -
        /// the point is an (x, y, z) tuple, the tangent the containing
        /// segment's unit plan direction. Clamped to the ends; a degenerate
        /// polyline gets tangent (1, 0). The point is null for an empty
        /// polyline.
        /// </summary>
        public static ((double X, double Y, double Z)? Point, (double X, double Y) Tangent) PointAt(
            IList<(double X, double Y, double Z)> poly, double dist)
        {
            if (poly == null || poly.Count == 0) return (null, (1.0, 0.0));
            if (poly.Count == 1) return (poly[0], (1.0, 0.0));
            if (dist <= 0.0) return (poly[0], SegDir(poly[0], poly[1]));
            double run = 0.0;
            for (int i = 1; i < poly.Count; i++)
            {
                var a = poly[i - 1];
                var b = poly[i];
                double d = Seg3(a, b);
                if (d <= 1e-12) continue;
                if (run + d >= dist)
                {
                    double t = (dist - run) / d;
                    return ((a.X + (b.X - a.X) * t,
                             a.Y + (b.Y - a.Y) * t,
                             a.Z + (b.Z - a.Z) * t), SegDir(a, b));
                }
                run += d;
            }
            return (poly[poly.Count - 1], SegDir(poly[poly.Count - 2], poly[poly.Count - 1]));
        }

        // =================================================================
        // fence NETWORK - lines grouped by shared endpoints, posts packed so
        // their circles TOUCH (tangent), corner posts by priority
        // =================================================================

        /// <summary>
        /// 2D intersection of segments a1-a2 / b1-b2 as (t, u) params in
        /// [0, 1], or null (parallel / out of range). Endpoint touches count.
        /// </summary>
        public static (double T, double U)? SegIntersect((double X, double Y) a1, (double X, double Y) a2,
                                                        (double X, double Y) b1, (double X, double Y) b2)
        {
            double x1 = a1.X, y1 = a1.Y;
            double x2 = a2.X, y2 = a2.Y;
            double x3 = b1.X, y3 = b1.Y;
            double x4 = b2.X, y4 = b2.Y;
            double d1x = x2 - x1, d1y = y2 - y1;
            double d2x = x4 - x3, d2y = y4 - y3;
            double den = d1x * d2y - d1y * d2x;
            double scale = Math.Max(Math.Max(Math.Max(Math.Abs(d1x), Math.Abs(d1y)),
                                             Math.Max(Math.Abs(d2x), Math.Abs(d2y))), 1e-12);
            if (Math.Abs(den) <= 1e-12 * scale * scale) return null;
            double t = ((x3 - x1) * d2y - (y3 - y1) * d2x) / den;
            double u = ((x3 - x1) * d1y - (y3 - y1) * d1x) / den;
            const double e = 1e-9;
            if (-e <= t && t <= 1 + e && -e <= u && u <= 1 + e)
                return (Math.Min(Math.Max(t, 0.0), 1.0), Math.Min(Math.Max(u, 0.0), 1.0));
            return null;
        }

        /// <summary>SegIntersect on 3D points (plan only - Z is ignored), as the polyline helpers call it.</summary>
        public static (double T, double U)? SegIntersect((double X, double Y, double Z) a1, (double X, double Y, double Z) a2,
                                                        (double X, double Y, double Z) b1, (double X, double Y, double Z) b2)
        {
            return SegIntersect((a1.X, a1.Y), (a2.X, a2.Y), (b1.X, b1.Y), (b2.X, b2.Y));
        }

        private static double Seg3((double X, double Y, double Z) a, (double X, double Y, double Z) b)
        {
            return Math.Pow(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2) + Math.Pow(b.Z - a.Z, 2), 0.5);
        }

        /// <summary>
        /// Plan CROSSINGS between two polylines as [(dist_a, dist_b, x, y)] -
        /// arc-length stations along each. Near-duplicate hits (shared
        /// vertices of consecutive segments) are merged.
        /// </summary>
        public static List<(double DistA, double DistB, double X, double Y)> PolyIntersections(
            IList<(double X, double Y, double Z)> pa, IList<(double X, double Y, double Z)> pb)
        {
            var outList = new List<(double DistA, double DistB, double X, double Y)>();
            double da = 0.0;
            for (int i = 1; i < pa.Count; i++)
            {
                var a1 = pa[i - 1];
                var a2 = pa[i];
                double la = Seg3(a1, a2);
                if (la <= 1e-12) continue;
                double db = 0.0;
                for (int j = 1; j < pb.Count; j++)
                {
                    var b1 = pb[j - 1];
                    var b2 = pb[j];
                    double lb = Seg3(b1, b2);
                    if (lb <= 1e-12) continue;
                    var hit = SegIntersect(a1, a2, b1, b2);
                    if (hit != null)
                    {
                        double t = hit.Value.T, u = hit.Value.U;
                        double sa = da + la * t, sb = db + lb * u;
                        bool dup = false;
                        foreach (var q in outList)
                        {
                            if (Math.Abs(q.DistA - sa) <= 1e-6 && Math.Abs(q.DistB - sb) <= 1e-6)
                            {
                                dup = true;
                                break;
                            }
                        }
                        if (!dup)
                        {
                            outList.Add((sa, sb,
                                         a1.X + (a2.X - a1.X) * t,
                                         a1.Y + (a2.Y - a1.Y) * t));
                        }
                    }
                    db += lb;
                }
                da += la;
            }
            return outList;
        }

        /// <summary>
        /// The polyline's closest point to (x, y) in plan: (dist_along,
        /// dist_away, px, py) - or null for a degenerate polyline.
        /// </summary>
        public static (double Along, double Away, double Px, double Py)? ProjectToPoly(
            IList<(double X, double Y, double Z)> poly, double x, double y)
        {
            (double Along, double Away, double Px, double Py)? best = null;
            double run = 0.0;
            for (int i = 1; i < poly.Count; i++)
            {
                var a = poly[i - 1];
                var b = poly[i];
                double seg = Seg3(a, b);
                double dx = b.X - a.X, dy = b.Y - a.Y;
                double l2 = dx * dx + dy * dy;
                if (l2 <= 1e-12)
                {
                    run += seg;
                    continue;
                }
                double t = ((x - a.X) * dx + (y - a.Y) * dy) / l2;
                t = Math.Min(Math.Max(t, 0.0), 1.0);
                double px = a.X + dx * t, py = a.Y + dy * t;
                double away = Math.Pow(Math.Pow(x - px, 2) + Math.Pow(y - py, 2), 0.5);
                if (best == null || away < best.Value.Away) best = (run + seg * t, away, px, py);
                run += seg;
            }
            return best;
        }

        /// <summary>
        /// Panel placements along one run, from the SORTED post stations:
        /// [(centre, width)] per bay between consecutive posts. Bays shorter
        /// than <paramref name="minLen"/> (touching double posts) get no
        /// panel, and neither does any bay whose centre falls in a
        /// <paramref name="skip"/> span (lo, hi) - the corner-post-to-DOUBLE-post
        /// gap is foundation clearance, not a fence bay.
        /// </summary>
        public static List<(double Centre, double Width)> PanelBays(IList<double> stations, double minLen, double tol = 1e-6,
                                                                    IList<(double Lo, double Hi)> skip = null)
        {
            var outList = new List<(double Centre, double Width)>();
            for (int i = 1; i < stations.Count; i++)
            {
                double w = stations[i] - stations[i - 1];
                if (w < minLen - tol) continue;
                double mid = (stations[i] + stations[i - 1]) / 2.0;
                if ((skip ?? new List<(double Lo, double Hi)>()).Any(s => s.Lo - tol <= mid && mid <= s.Hi + tol)) continue;
                outList.Add((mid, w));
            }
            return outList;
        }

        /// <summary>
        /// Plan-view bounding box (min_x, min_y, max_x, max_y) over one or
        /// more polylines - null when there are no points.
        /// </summary>
        public static (double MinX, double MinY, double MaxX, double MaxY)? Bbox2d(
            IEnumerable<IList<(double X, double Y, double Z)>> polys)
        {
            var xs = new List<double>();
            var ys = new List<double>();
            foreach (var poly in polys ?? Enumerable.Empty<IList<(double X, double Y, double Z)>>())
            {
                foreach (var p in poly ?? new List<(double X, double Y, double Z)>())
                {
                    xs.Add(p.X);
                    ys.Add(p.Y);
                }
            }
            if (xs.Count == 0) return null;
            return (xs.Min(), ys.Min(), xs.Max(), ys.Max());
        }

        /// <summary>
        /// True when two (min_x, min_y, max_x, max_y) boxes overlap in plan,
        /// either grown by <paramref name="margin"/> - the relevance test AUTO
        /// terrain uses to match topos to the fence lines.
        /// </summary>
        public static bool BoxesOverlap2d((double MinX, double MinY, double MaxX, double MaxY)? a,
                                          (double MinX, double MinY, double MaxX, double MaxY)? b, double margin = 0.0)
        {
            if (a == null || b == null) return false;
            var p = a.Value;
            var q = b.Value;
            return !(p.MaxX + margin < q.MinX || q.MaxX + margin < p.MinX ||
                     p.MaxY + margin < q.MinY || q.MaxY + margin < p.MinY);
        }

        /// <summary>
        /// True when two polylines MEET in plan: they cross, or either one's
        /// endpoint lies within <paramref name="tol"/> of the other - the test
        /// that lets a newly drawn line JOIN an existing fence network.
        /// </summary>
        public static bool PolysTouch(IList<(double X, double Y, double Z)> pa, IList<(double X, double Y, double Z)> pb, double tol)
        {
            if (PolyIntersections(pa, pb).Count > 0) return true;
            foreach (var pair in new[] { (One: pa, Other: pb), (One: pb, Other: pa) })
            {
                if (pair.One.Count < 1 || pair.Other.Count < 2) continue;
                foreach (var pt in new[] { pair.One[0], pair.One[pair.One.Count - 1] })
                {
                    var pr = ProjectToPoly(pair.Other, pt.X, pt.Y);
                    if (pr != null && pr.Value.Away <= tol) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Group endpoint coordinates into NODES: [(x, y)] -> (centers,
        /// index_per_point). Points within <paramref name="tol"/> of a node
        /// join it (the node keeps its first point's position - fence corner
        /// clicks are either snapped or not, chains of near-misses do not
        /// occur).
        /// </summary>
        public static (List<(double X, double Y)> Centers, List<int> Index) ClusterNodes(
            IEnumerable<(double X, double Y)> points, double tol)
        {
            var centers = new List<(double X, double Y)>();
            var idx = new List<int>();
            foreach (var p in points)
            {
                int found = -1;
                for (int i = 0; i < centers.Count; i++)
                {
                    var c = centers[i];
                    if (Math.Pow(Math.Pow(p.X - c.X, 2) + Math.Pow(p.Y - c.Y, 2), 0.5) <= tol)
                    {
                        found = i;
                        break;
                    }
                }
                if (found < 0)
                {
                    centers.Add((p.X, p.Y));
                    found = centers.Count - 1;
                }
                idx.Add(found);
            }
            return (centers, idx);
        }

        /// <summary>
        /// In-between post centers for one stretch, measured from its start.
        ///
        /// The stretch from the <paramref name="anchor"/> - the corner itself
        /// (0) or the corner's DOUBLE post on this line - to the far corner
        /// SPLITS into full spacings plus ONE shorter EXTRA bay at the far
        /// end: a bay NEVER exceeds the spacing. When the extra would put the
        /// last post inside the far corner's foundation clearance
        /// (<paramref name="clearEnd"/>), that post SHIFTS back to sit exactly
        /// at the clearance and the bay before it shortens instead - still
        /// never above the spacing. Only a clearance bigger than the spacing
        /// itself leaves the final gap to the geometry.
        /// </summary>
        public static List<double> EdgeStations(double? length, double? spacing, double? anchor = 0.0,
                                                double? clearEnd = null, double tol = 1e-6)
        {
            if (spacing == null || spacing.Value == 0.0 || spacing.Value <= tol || length == null || length.Value <= tol)
                return new List<double>();
            double len = length.Value, sp = spacing.Value;
            double a = anchor ?? 0.0;            // anchor or 0.0
            double run = len - a;
            if (run <= tol) return new List<double>();
            long n = IntOf((run + tol) / sp);
            double extra = run - n * sp;
            if (extra <= tol)
            {
                // the split lands ON the far corner - its own post stands there already
                n -= 1;
                extra = sp;
            }
            var outList = new List<double>();
            for (long k = 1; k <= n; k++) outList.Add(a + k * sp);
            double c = clearEnd ?? 0.0;
            if (outList.Count > 0 && extra + tol < c)
            {
                // the last post would CLASH with the corner foundation:
                // shift it back to the clearance (drop it when no room)
                double moved = len - c;
                double prev = outList.Count > 1 ? outList[outList.Count - 2] : a;
                if (moved > prev + tol) outList[outList.Count - 1] = moved;
                else outList.RemoveAt(outList.Count - 1);
            }
            return outList;
        }
    }
}
