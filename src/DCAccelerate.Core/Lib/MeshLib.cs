using System;
using System.Collections.Generic;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Mesh maths - PURE (no Revit types) so the test suite covers it: the
    /// vertical line-through-triangles lookup behind Drape Floor's geometry
    /// fallback (port of lib/pymep_mesh.py).
    ///
    /// ReferenceIntersector can come back empty even when the terrain is
    /// plainly there (linked toposolids, view state, API regressions), so
    /// the draper falls back to reading the terrain's OWN triangles and
    /// answering 'what is the ground Z under (x, y)?' with plain barycentric
    /// maths - no view involved at all.
    /// </summary>
    public static class MeshLib
    {
        public const double EPS = 1e-9;

        // a point this close outside an edge still counts as inside, so floor
        // boundaries that coincide with terrain edges don't fall through the
        // crack between two triangles
        public const double EDGE_TOL = 1e-7;

        /// <summary>
        /// The triangle's surface Z over plan point (x, y), or null when
        /// the point is outside its plan footprint (or the triangle is a
        /// plan-degenerate sliver - a vertical face).
        /// </summary>
        public static double? TriZAt(
            ((double x, double y, double z) p1, (double x, double y, double z) p2, (double x, double y, double z) p3) tri,
            double x, double y)
        {
            double x1 = tri.p1.x, y1 = tri.p1.y, z1 = tri.p1.z;
            double x2 = tri.p2.x, y2 = tri.p2.y, z2 = tri.p2.z;
            double x3 = tri.p3.x, y3 = tri.p3.y, z3 = tri.p3.z;
            double d = (y2 - y3) * (x1 - x3) + (x3 - x2) * (y1 - y3);
            if (Math.Abs(d) < EPS)
                return null;
            double a = ((y2 - y3) * (x - x3) + (x3 - x2) * (y - y3)) / d;
            double b = ((y3 - y1) * (x - x3) + (x1 - x3) * (y - y3)) / d;
            double c = 1.0 - a - b;
            if (a < -EDGE_TOL || b < -EDGE_TOL || c < -EDGE_TOL)
                return null;
            return a * z1 + b * z2 + c * z3;
        }

        /// <summary>
        /// The TOPMOST (default) or LOWEST surface Z under plan point
        /// (x, y) across all triangles; null when nothing lies under it.
        /// tris are ((x,y,z), (x,y,z), (x,y,z)) tuples.
        /// </summary>
        public static double? SurfaceZ(
            IEnumerable<((double x, double y, double z) p1, (double x, double y, double z) p2, (double x, double y, double z) p3)> tris,
            double x, double y, bool lowest = false)
        {
            double? best = null;
            foreach (var tri in tris)
            {
                double? z = TriZAt(tri, x, y);
                if (z == null)
                    continue;
                if (best == null || (lowest ? z.Value < best.Value : z.Value > best.Value))
                    best = z;
            }
            return best;
        }
    }
}
