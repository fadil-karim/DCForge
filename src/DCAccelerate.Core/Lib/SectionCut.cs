using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using Frame = ((double x, double y, double z) origin, (double x, double y, double z) right, (double x, double y, double z) up, (double x, double y, double z) look);
using Vec3 = (double x, double y, double z);

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Section-cut maths (port of lib/pymep_section_cut.py) - PURE (no Revit)
    /// so the test suite covers it: does a section plane, bounded by its crop
    /// width and height, actually CUT any pipework?
    ///
    /// Create Chamber Sections builds one section per chamber side. A side
    /// whose plane no pipe / conduit / duct crosses shows nothing but the
    /// empty vault wall, so it is dropped and the surviving sides are
    /// lettered A, B, C... in order. The test is the section's own crop
    /// frame:
    ///
    ///   frame = (origin, right, up, look)   three-tuples in world feet
    ///   local x = along `right` (across the view), local y = along `up`,
    ///   local z = along `look` (positive = beyond the plane, into the view)
    ///
    /// A run is cut when its centreline crosses the plane (local z = 0)
    /// inside the crop rectangle |x| &lt;= half_w, |y| &lt;= half_h. The run's
    /// radius widens both the plane band and the rectangle so a pipe ending
    /// ON the plane, or grazing the crop edge, still counts as cut (keeping
    /// a section is the safe side of a marginal call).
    ///
    /// A point is a (double x, double y, double z) tuple, a frame a tuple of
    /// four of them: (origin, right, up, look).
    /// </summary>
    public static class SectionCut
    {
        public const double EPS = 1e-9;

        public static readonly string[] SIDE_LETTERS = { "A", "B", "C", "D" };

        private static Vec3 Sub(Vec3 a, Vec3 b)
        {
            return (a.x - b.x, a.y - b.y, a.z - b.z);
        }

        private static double Dot(Vec3 a, Vec3 b)
        {
            return a.x * b.x + a.y * b.y + a.z * b.z;
        }

        /// <summary>World point -> (x, y, z) in the section's crop frame.</summary>
        public static (double x, double y, double z) ToLocal(Frame frame, Vec3 p)
        {
            Vec3 d = Sub(p, frame.origin);
            return (Dot(d, frame.right), Dot(d, frame.up), Dot(d, frame.look));
        }

        private static bool InRect(double x, double y, double halfW, double halfH, double grow = 0.0)
        {
            return (Math.Abs(x) <= halfW + grow + EPS) && (Math.Abs(y) <= halfH + grow + EPS);
        }

        // 2-D segment vs axis-aligned rectangle (Liang-Barsky clip).
        private static bool SegHitsRect(double x0, double y0, double x1, double y1, double halfW, double halfH,
                                        double grow = 0.0)
        {
            double w = halfW + grow;
            double h = halfH + grow;
            double dx = x1 - x0;
            double dy = y1 - y0;
            double t0 = 0.0, t1 = 1.0;
            var edges = new[] { (p: -dx, q: x0 + w), (p: dx, q: w - x0), (p: -dy, q: y0 + h), (p: dy, q: h - y0) };
            foreach (var edge in edges)
            {
                double p = edge.p, q = edge.q;
                if (Math.Abs(p) < EPS)
                {
                    if (q < -EPS) return false;
                    continue;
                }
                double r = q / p;
                if (p < 0)
                {
                    if (r > t1) return false;
                    if (r > t0) t0 = r;
                }
                else
                {
                    if (r < t0) return false;
                    if (r < t1) t1 = r;
                }
            }
            return t0 <= t1 + EPS;
        }

        /// <summary>True when the run p0-p1 (world feet) is cut by the framed section.</summary>
        public static bool SegmentCut(Frame frame, Vec3 p0, Vec3 p1, double halfW, double halfH, double? radius = 0.0)
        {
            double rad = Math.Max(radius ?? 0.0, 0.0);
            Vec3 l0 = ToLocal(frame, p0);
            Vec3 l1 = ToLocal(frame, p1);
            double x0 = l0.x, y0 = l0.y, z0 = l0.z;
            double x1 = l1.x, y1 = l1.y, z1 = l1.z;
            double tol = rad + EPS;
            if (z0 > tol && z1 > tol) return false;          // wholly beyond the plane
            if (z0 < -tol && z1 < -tol) return false;        // wholly behind the plane
            double dz = z1 - z0;
            if (Math.Abs(dz) < EPS || (Math.Abs(z0) <= tol && Math.Abs(z1) <= tol))
            {
                // Lying in the plane band: cut wherever it overlaps the crop.
                return SegHitsRect(x0, y0, x1, y1, halfW, halfH, rad);
            }
            double t = z0 / (z0 - z1);
            if (t < 0.0) t = 0.0;
            else if (t > 1.0) t = 1.0;
            double x = x0 + (x1 - x0) * t;
            double y = y0 + (y1 - y0) * t;
            return InRect(x, y, halfW, halfH, rad);
        }

        /// <summary>SegmentCut over consecutive points (flex runs, tessellated arcs).</summary>
        public static bool PolylineCut(Frame frame, IEnumerable<Vec3> pts, double halfW, double halfH,
                                       double? radius = 0.0)
        {
            List<Vec3> list = pts == null ? new List<Vec3>() : pts.ToList();
            for (int i = 0; i < list.Count - 1; i++)
                if (SegmentCut(frame, list[i], list[i + 1], halfW, halfH, radius)) return true;
            return false;
        }

        /// <summary>
        /// Conservative test for a fitting's world AABB: true when the box
        /// straddles the plane and its footprint on the plane overlaps the
        /// crop rectangle (an over-estimate for boxes not aligned to the
        /// frame, which errs toward keeping the section).
        /// </summary>
        public static bool BoxCut(Frame frame, Vec3 bmin, Vec3 bmax, double halfW, double halfH)
        {
            bool first = true;
            double loZ = 0.0, hiZ = 0.0, loX = 0.0, hiX = 0.0, loY = 0.0, hiY = 0.0;
            foreach (double x in new[] { bmin.x, bmax.x })
            {
                foreach (double y in new[] { bmin.y, bmax.y })
                {
                    foreach (double z in new[] { bmin.z, bmax.z })
                    {
                        Vec3 l = ToLocal(frame, (x, y, z));
                        if (first || l.z < loZ) loZ = l.z;
                        if (first || l.z > hiZ) hiZ = l.z;
                        if (first || l.x < loX) loX = l.x;
                        if (first || l.x > hiX) hiX = l.x;
                        if (first || l.y < loY) loY = l.y;
                        if (first || l.y > hiY) hiY = l.y;
                        first = false;
                    }
                }
            }
            if (loZ > EPS || hiZ < -EPS) return false;
            if (hiX < -halfW - EPS || loX > halfW + EPS) return false;
            if (hiY < -halfH - EPS || loY > halfH + EPS) return false;
            return true;
        }

        /// <summary>
        /// Decide which sides to build and what to call them.
        ///
        /// cutCounts: pipework hits per side, in side order (null counts as
        /// 0). Returns (sides, allKept) where sides is a list of
        /// (side_index, local_letter, final_letter) for the sides to create,
        /// lettered A, B, C... in side order. When NO side cuts anything there
        /// is nothing to choose between, so every side is kept under its own
        /// letter and allKept is true.
        /// </summary>
        public static (List<(int sideIndex, string localLetter, string finalLetter)> sides, bool allKept) PlanSides(
            IEnumerable<int?> cutCounts, IList<string> letters = null)
        {
            letters = letters ?? SIDE_LETTERS;
            List<int> counts = cutCounts.Select(c => c ?? 0).ToList();
            var kept = new List<int>();
            for (int i = 0; i < counts.Count; i++)
                if (counts[i] > 0) kept.Add(i);
            var sides = new List<(int sideIndex, string localLetter, string finalLetter)>();
            if (kept.Count == 0)
            {
                for (int i = 0; i < counts.Count; i++) sides.Add((i, letters[i], letters[i]));
                return (sides, true);
            }
            for (int n = 0; n < kept.Count; n++)
            {
                int i = kept[n];
                sides.Add((i, letters[i], letters[n]));
            }
            return (sides, false);
        }

        /// <summary>PlanSides for plain counts.</summary>
        public static (List<(int sideIndex, string localLetter, string finalLetter)> sides, bool allKept) PlanSides(
            IEnumerable<int> cutCounts, IList<string> letters = null)
        {
            return PlanSides(cutCounts.Select(c => (int?)c), letters);
        }

        /// <summary>
        /// Final letters any chamber in <paramref name="plans"/> (lists from
        /// PlanSides) will use - what the per-side section-type prompt has to
        /// ask for.
        /// </summary>
        public static List<string> LettersNeeded(
            IEnumerable<IReadOnlyCollection<(int sideIndex, string localLetter, string finalLetter)>> plans,
            IList<string> letters = null)
        {
            letters = letters ?? SIDE_LETTERS;
            int most = 0;
            foreach (var sides in plans)
                if (sides.Count > most) most = sides.Count;
            return Py.Slice(letters, null, most);
        }

        /// <summary>
        /// The runs a fitting stands for: every pair of its connector points
        /// (an elbow gives one, a tee three, a cross six). A single point
        /// comes back as a zero-length run so a cap sitting on the plane still
        /// counts. Fittings are judged this way rather than by bounding box,
        /// because a chamber whose family happens to be a fitting category has
        /// a footprint that would otherwise 'cut' every side of its own
        /// sections.
        /// </summary>
        public static List<(T a, T b)> PairSegments<T>(IEnumerable<T> points)
        {
            List<T> pts = points == null ? new List<T>() : points.ToList();
            var res = new List<(T a, T b)>();
            if (pts.Count == 0) return res;
            if (pts.Count == 1)
            {
                res.Add((pts[0], pts[0]));
                return res;
            }
            for (int i = 0; i < pts.Count - 1; i++)
                for (int j = i + 1; j < pts.Count; j++)
                    res.Add((pts[i], pts[j]));
            return res;
        }
    }
}
