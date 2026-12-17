using System;
using System.Collections.Generic;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pure half of Topography > Drape Floor (port of the helpers of
    /// 03_Topography.panel/02_DrapeFloor.pushbutton/script.py that need no
    /// Revit): the sampling maths here, the slab-shape editing logic in
    /// DrapeFloorLogic.Editor.cs. DrapeFloorCommand calls both.
    /// </summary>
    public static partial class DrapeFloorLogic
    {
        // ~50 mm inward retry when the slab rejects a boundary point (curved
        // edges are approximated by straight segments in shape editing, so a
        // point ON the true arc can sit just outside)
        public const double NUDGE_FT = 50.0 / 304.8;

        /// <summary>Python's float ** 2 (which raises when the result leaves the float range).</summary>
        public static double Sq(double d)
        {
            double r = Math.Pow(d, 2);
            if (double.IsInfinity(r) && !double.IsInfinity(d))
                throw new OverflowException("math range error");
            return r;
        }

        /// <summary>
        /// Walk a tessellated polyline, keeping the first point and every
        /// point at least <paramref name="spacing"/> along from the last kept
        /// one (plus the final point). pts are (x, y, z) tuples; pure,
        /// unit-tested.
        /// </summary>
        public static List<(double x, double y, double z)> ResamplePoly(IList<(double x, double y, double z)> pts, double spacing)
        {
            var kept = new List<(double x, double y, double z)>();
            if (pts == null || pts.Count == 0)
                return kept;
            kept.Add(pts[0]);
            double run = 0.0;
            for (int i = 1; i < pts.Count; i++)
            {
                (double x, double y, double z) a = pts[i - 1], b = pts[i];
                run += Math.Sqrt(Sq(b.x - a.x) + Sq(b.y - a.y) + Sq(b.z - a.z));
                if (run >= spacing || i == pts.Count - 1)
                {
                    kept.Add(b);
                    run = 0.0;
                }
            }
            return kept;
        }

        /// <summary>
        /// max(1, int(math.ceil(length / spacing))) - how many steps a sampled
        /// edge or a grid axis gets; the caller then walks range(n + 1).
        /// </summary>
        public static int Steps(double length, double spacing)
        {
            // the Python raises on each of these (float division by zero, int() of
            // inf / nan, range() of more items than an int holds) - never wrap round
            // to a quiet 1-step result
            if (spacing == 0.0)
                throw new DivideByZeroException("Attempted to divide by zero.");
            double c = Math.Ceiling(length / spacing);
            if (double.IsNaN(c))
                throw new ValueError("cannot convert float NaN to integer");
            if (double.IsInfinity(c))
                throw new OverflowException("cannot convert float infinity to integer");
            if (c >= 2147483647.0)
                throw new OverflowException("too many items in the range");
            return Math.Max(1, (int)c);
        }

        // the 8 compass directions NudgeInward tries, in this order
        private static readonly int[][] COMPASS =
        {
            new[] { 1, 0 }, new[] { -1, 0 }, new[] { 0, 1 }, new[] { 0, -1 },
            new[] { 1, 1 }, new[] { 1, -1 }, new[] { -1, 1 }, new[] { -1, -1 },
        };

        /// <summary>
        /// A point ~50 mm from <paramref name="p"/> that lies INSIDE the loops -
        /// the retry position when the slab rejects a boundary point. Tries
        /// the 8 compass directions; null when none lands inside (a
        /// needle-thin corner).
        /// </summary>
        public static (double X, double Y, double Z)? NudgeInward((double X, double Y, double Z) p,
            IEnumerable<IList<(double x, double y)>> polys, double step = NUDGE_FT)
        {
            foreach (int[] d in COMPASS)
            {
                double qx = p.X + d[0] * step;
                double qy = p.Y + d[1] * step;
                if (PointInPolys(qx, qy, polys))
                    return (qx, qy, p.Z);
            }
            return null;
        }

        /// <summary>
        /// Even-odd test across all loops, so hole loops toggle back
        /// out.
        /// </summary>
        public static bool PointInPolys(double x, double y, IEnumerable<IList<(double x, double y)>> polys)
        {
            bool inside = false;
            foreach (IList<(double x, double y)> poly in polys)
            {
                int j = poly.Count - 1;
                for (int i = 0; i < poly.Count; i++)
                {
                    double xi = poly[i].x, yi = poly[i].y;
                    double xj = poly[j].x, yj = poly[j].y;
                    if (((yi > y) != (yj > y)) &&
                            (x < (xj - xi) * (y - yi) / (yj - yi) + xi))
                        inside = !inside;
                    j = i;
                }
            }
            return inside;
        }

        /// <summary>
        /// The plan positions of grid_points: a grid over the floor's bounding
        /// box (min / max corners) at the X / Y spacings, kept where it falls
        /// inside the loops. The command reads the bounding box and turns each
        /// (x, y) into a point at Z 0.
        /// </summary>
        public static List<(double x, double y)> GridPoints(double minX, double minY, double maxX, double maxY,
            IEnumerable<IList<(double x, double y)>> polys, double spacingX, double spacingY)
        {
            int nx = Steps(maxX - minX, spacingX);
            int ny = Steps(maxY - minY, spacingY);
            var pts = new List<(double x, double y)>();
            for (int i = 0; i <= nx; i++)
            {
                double x = minX + (maxX - minX) * i / nx;
                for (int j = 0; j <= ny; j++)
                {
                    double y = minY + (maxY - minY) * j / ny;
                    if (PointInPolys(x, y, polys))
                        pts.Add((x, y));
                }
            }
            return pts;
        }
    }
}
