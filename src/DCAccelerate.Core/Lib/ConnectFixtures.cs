using System;
using System.Collections.Generic;
using DCAccelerate.Core;

using P2 = (double x, double y);
using P3 = (double x, double y, double z);

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Connect plumbing fixtures into a main pipe: a vertical downpipe from
    /// each fixture's outlet connector, an elbow, a sloped branch falling at
    /// 1:n toward the main, and a TEE JUNCTION where it meets it - the main is
    /// split at the branch point and the two halves + branch joined with a tee
    /// (takeoff only as a reported fallback). The main itself can be re-graded
    /// at its own 1:n first, keeping its low end where it is.
    /// (Port of lib/pymep_connect_fixtures.py.)
    ///
    /// Geometry per fixture (plan-projected onto the main's centreline):
    ///
    ///     fixture outlet -> downpipe -> elbow -> sloped branch (1:n) -> tee
    ///                                                                   in main
    ///
    /// Upstream invert: by default it stays WHERE THE MODEL CURRENTLY PUTS IT -
    /// the branch end meets the main's centreline as it lies today and the
    /// elbow level derives back up the slope. Typing an absolute invert in the
    /// dialog fixes the elbow level instead (branch centreline = invert + D/2)
    /// and the far end derives down the slope; the takeoff still connects it to
    /// the main.
    ///
    /// The branch takes the MAIN's pipe type, system type and reference level,
    /// so everything reads as one system. The diameter comes from the dialog
    /// (defaulting to the fixture outlet size) and is snapped to the main
    /// type's routing sizes.
    ///
    /// This half is the pure geometry and the picker's row helpers; the Revit
    /// half lives in src/DCAccelerate/Lib/ConnectFixtures.Revit.cs. Points are
    /// (x, y, z) tuples in internal feet.
    /// </summary>
    public static partial class ConnectFixtures
    {
        public static readonly double MIN_LEN_FT = RevitUtil.Mm2Ft(50.0);

        public const string DROP_PIPE_PARAM = "Drop Pipe";

        public static readonly List<string> DIA_PARAM_NAMES =
            new List<string> { "DIA", "Diameter", "Nominal Diameter", "dia", "D" };

        // the picker's sentinel for 'take the size off the outlet connector'
        public const string CONNECTOR_DIA = "(outlet connector size)";

        // Python's two-argument min / max: the FIRST argument wins a tie (and any comparison with NaN)
        private static double Min2(double a, double b) { return b < a ? b : a; }
        private static double Max2(double a, double b) { return b > a ? b : a; }

        /// <summary>
        /// The main's current gradient as the n of 1:n (plan run per unit of
        /// fall), or null when it is level (or vertical). Pure.
        /// </summary>
        public static double? MainGradient(P3 a, P3 b)
        {
            double dx = b.x - a.x, dy = b.y - a.y;
            double run = Math.Sqrt(dx * dx + dy * dy);
            double fall = Math.Abs(b.z - a.z);
            if (run < 1e-9 || fall < 1e-9) return null;
            return run / fall;
        }

        /// <summary>
        /// Re-grade the main at 1:slope_n, pinning ONE end's level:
        /// <paramref name="keep"/> = "low" keeps the LOWER end where it is and
        /// the higher end becomes low_z + plan_run / n; "high" keeps the UPPER
        /// end and the lower becomes high_z - plan_run / n. Ends level -> the
        /// second end is treated as the low one. Returns (a2, b2), the pinned
        /// end the exact input tuple. Pure.
        /// </summary>
        public static (P3 a, P3 b) RegradeMainEnds(P3 a, P3 b, double? slopeN, string keep = "low")
        {
            if (!slopeN.HasValue || slopeN.Value == 0.0 || slopeN.Value <= 0) return (a, b);
            double dx = b.x - a.x, dy = b.y - a.y;
            double run = Math.Sqrt(dx * dx + dy * dy);
            double fall = run / slopeN.Value;
            bool aLow = a.z < b.z;
            bool pinA = (aLow && keep == "low") || (!aLow && keep == "high");
            if (pinA) return (a, (b.x, b.y, a.z + (keep == "low" ? fall : -fall)));
            return ((a.x, a.y, b.z + (keep == "low" ? fall : -fall)), b);
        }

        /// <summary>
        /// Plan (XY) distance from point <paramref name="p"/> to the segment
        /// a-b. Pure - used to pick WHICH main segment a fixture ties into once
        /// tees have split the original main.
        /// </summary>
        public static double PlanDistToSegment(P2 p, P2 a, P2 b)
        {
            double dx = b.x - a.x, dy = b.y - a.y;
            double dd = dx * dx + dy * dy;
            double t;
            if (dd < 1e-12) t = 0.0;
            else
            {
                t = ((p.x - a.x) * dx + (p.y - a.y) * dy) / dd;
                t = Max2(0.0, Min2(1.0, t));
            }
            double mx = a.x + t * dx, my = a.y + t * dy;
            return Math.Sqrt(Math.Pow(p.x - mx, 2) + Math.Pow(p.y - my, 2));
        }

        /// <summary>The same with (x, y, z) points: only the plan coordinates are read.</summary>
        public static double PlanDistToSegment(P3 p, P3 a, P3 b)
        {
            return PlanDistToSegment((p.x, p.y), (a.x, a.y), (b.x, b.y));
        }

        // ---------------------------------------------------------------------------
        // pure geometry (unit-tested without Revit)
        // ---------------------------------------------------------------------------

        /// <summary>
        /// Where a plan RAY from the outlet along <paramref name="direction"/>
        /// (the node's facing) meets the main's plan line: (mx, my, t) with t
        /// the main's 0..1 parameter (a small overshoot clamps onto the run).
        /// null when the ray is parallel, points away, or misses the run - the
        /// caller falls back to the plan-nearest point. Pure.
        /// </summary>
        public static (double x, double y, double t)? RayHitsMain(P2 outlet, P2 direction, P2 mainA, P2 mainB)
        {
            double ox = outlet.x, oy = outlet.y;
            double ax = mainA.x, ay = mainA.y;
            double dx = mainB.x - ax, dy = mainB.y - ay;
            double ex = direction.x, ey = direction.y;
            double el = Math.Sqrt(ex * ex + ey * ey);
            if (el < 1e-9) return null;
            ex = ex / el; ey = ey / el;
            double det = dx * ey - ex * dy;
            if (Math.Abs(det) < 1e-9) return null;      // parallel to the main
            double rx = ox - ax, ry = oy - ay;
            double s = (rx * dy - ry * dx) / det;        // distance along the ray
            double t = (rx * ey - ry * ex) / det;        // parameter along the main
            if (s < MIN_LEN_FT) return null;             // behind / on top of the node
            if (t < -0.05 || t > 1.05) return null;      // misses the run
            t = Max2(0.0, Min2(1.0, t));
            return (ax + t * dx, ay + t * dy, t);
        }

        /// <summary>The same with (x, y, z) points: only the plan coordinates are read.</summary>
        public static (double x, double y, double t)? RayHitsMain(P3 outlet, P2 direction, P3 mainA, P3 mainB)
        {
            return RayHitsMain((outlet.x, outlet.y), direction, (mainA.x, mainA.y), (mainB.x, mainB.y));
        }

        /// <summary>Where a branch runs - what BranchPoints returns. All coordinates internal feet.</summary>
        public sealed class BranchGeometry
        {
            /// <summary>The centreline polyline, outlet first, end last.</summary>
            public List<P3> Points { get; set; }
            /// <summary>Plan corner where the squared stub starts (null when the approach is already square).</summary>
            public P2? Stub { get; set; }
            /// <summary>The corner next to the vertical piece.</summary>
            public P3 Bend { get; set; }
            /// <summary>The branch end at the main.</summary>
            public P3 End { get; set; }
            /// <summary>Plan length of the graded run (incl. the stub).</summary>
            public double RunXyFt { get; set; }
            /// <summary>The vertical piece's length (&lt;= 0 = none).</summary>
            public double DropFt { get; set; }
            /// <summary>"drop_first" | "drop_last".</summary>
            public string Mode { get; set; }
            /// <summary>True when the facing ray set the end point.</summary>
            public bool Aimed { get; set; }
            /// <summary>The resulting upstream invert (centreline - D/2) in metres, for reporting and dialog defaults.</summary>
            public double UpstreamInvertM { get; set; }
        }

        /// <summary>
        /// Where the branch runs, all coordinates internal feet.
        ///
        /// outlet / mainA / mainB: (x, y, z) tuples - the fixture outlet and
        /// the main pipe's centreline endpoints. slopeN: the 1:n ratio (fall =
        /// run / n; 0 or null = level). diaFt: branch diameter.
        ///
        /// <paramref name="direction"/> (plan vector, e.g. the node's
        /// FacingOrientation) aims the branch: it meets the main where the
        /// facing RAY crosses it, falling back to the plan-nearest point when
        /// the ray misses.
        ///
        /// <paramref name="dropPipe"/> picks the geometry (the family's 'Drop
        /// Pipe' yes/no):
        ///   true  - DROP FIRST (classic): vertical drop under the outlet,
        ///           then the graded run to the main;
        ///   false - GRADE FIRST: the run falls at 1:n straight from the
        ///           outlet, then a vertical DROP down onto the main.
        ///
        /// invertM (drop-first only) fixes the upstream INVERT (metres,
        /// absolute): elbow centreline = invert + D/2, the end derives DOWN
        /// the slope. null keeps the branch end ON the main's centreline as
        /// it lies. Grade-first starts AT the outlet, so invertM is ignored.
        ///
        /// An OBLIQUE aim gets its last bit SQUARED: standard tee fittings
        /// only place at ~90 degrees, so when the facing ray meets the main
        /// more than ~10 degrees off perpendicular, the run elbows just short
        /// of it into a short plan-perpendicular STUB (max of 2 diameters and
        /// 300 mm) and the tee lands square.
        /// </summary>
        public static BranchGeometry BranchPoints(P3 outlet, P3 mainA, P3 mainB, double? slopeN, double diaFt,
                                                  double? invertM = null, P2? direction = null,
                                                  bool dropPipe = true)
        {
            double ox = outlet.x, oy = outlet.y, oz = outlet.z;
            double ax = mainA.x, ay = mainA.y, az = mainA.z;
            double bx = mainB.x, by = mainB.y, bz = mainB.z;

            (double x, double y, double t)? hit = null;
            if (direction != null) hit = RayHitsMain(outlet, direction.Value, mainA, mainB);
            double mx, my, t;
            if (hit != null)
            {
                mx = hit.Value.x; my = hit.Value.y; t = hit.Value.t;
            }
            else
            {
                double dx = bx - ax, dy = by - ay;
                double dd = dx * dx + dy * dy;
                if (dd < 1e-12) t = 0.0;
                else
                {
                    t = ((ox - ax) * dx + (oy - ay) * dy) / dd;
                    t = Max2(0.0, Min2(1.0, t));
                }
                mx = ax + t * dx;
                my = ay + t * dy;
            }

            // keep the junction OFF the main's ends: a tee cannot SPLIT a pipe
            // at its endpoint (BreakCurve fails and the branch degrades to a
            // takeoff/elbow instead of a T-junction), so a branch point landing
            // within a fitting's worth of either end is nudged inward
            double planLen = Py.Hypot(bx - ax, by - ay);
            double tm = 0.0;
            if (planLen > 1e-9)
            {
                double mFt = Min2(Max2(2.0 * diaFt, 300.0 / 304.8), 0.45 * planLen);
                tm = mFt / planLen;
                if (t < tm || t > 1.0 - tm)
                {
                    t = Max2(tm, Min2(1.0 - tm, t));
                    mx = ax + t * (bx - ax);
                    my = ay + t * (by - ay);
                }
            }

            // oblique approach? square the last bit so the tee can place
            P2? stub = null;
            if (hit != null)
            {
                double vx = bx - ax, vy = by - ay;
                double vl = Math.Sqrt(vx * vx + vy * vy);
                double ux = mx - ox, uy = my - oy;
                double ul = Math.Sqrt(ux * ux + uy * uy);
                if (vl > 1e-9 && ul > 1e-9)
                {
                    vx = vx / vl; vy = vy / vl;
                    ux = ux / ul; uy = uy / ul;
                    double dot = Math.Abs(ux * vx + uy * vy);
                    if (dot > 0.17)                       // > ~10 deg off square
                    {
                        double sinT = Math.Sqrt(Max2(1.0 - dot * dot, 1e-6));
                        double perp = Max2(2.0 * diaFt, 300.0 / 304.8);
                        double s = perp / sinT;
                        if (ul > s + MIN_LEN_FT)
                        {
                            double px = mx - ux * s, py = my - uy * s;
                            // perpendicular foot of the stub corner on the main
                            double t2 = ((px - ax) * (bx - ax) + (py - ay) * (by - ay))
                                / Max2(Math.Pow(bx - ax, 2) + Math.Pow(by - ay, 2), 1e-12);
                            t2 = Max2(tm, Min2(1.0 - tm, t2));
                            mx = ax + t2 * (bx - ax);
                            my = ay + t2 * (by - ay);
                            t = t2;
                            stub = (px, py);
                        }
                    }
                }
            }
            double mz = az + t * (bz - az);          // main centreline Z at that point

            double lRun, lStub;
            if (stub != null)
            {
                double sx = stub.Value.x, sy = stub.Value.y;
                lRun = Math.Sqrt(Math.Pow(sx - ox, 2) + Math.Pow(sy - oy, 2));
                lStub = Math.Sqrt(Math.Pow(mx - sx, 2) + Math.Pow(my - sy, 2));
            }
            else
            {
                lRun = Math.Sqrt(Math.Pow(ox - mx, 2) + Math.Pow(oy - my, 2));
                lStub = 0.0;
            }
            double run = lRun + lStub;
            bool sloped = slopeN.HasValue && slopeN.Value != 0.0;
            double fall = (sloped && slopeN.Value > 0) ? (run / slopeN.Value) : 0.0;

            // the graded plan points with z falling from zStart
            Func<double, List<P3>> graded = zStart =>
            {
                var pts = new List<P3>();
                if (stub != null)
                {
                    // any non-zero slope divides here, a negative one too (the fall above takes positive ones only)
                    double zP = zStart - (sloped ? lRun / slopeN.Value : 0.0);
                    pts.Add((stub.Value.x, stub.Value.y, zP));
                }
                return pts;
            };

            double bendZ;
            var points = new List<P3>();
            if (!dropPipe)
            {
                // grade from the outlet, then drop onto the main
                bendZ = oz - fall;
                points.Add((ox, oy, oz));
                points.AddRange(graded(oz));
                points.Add((mx, my, bendZ));
                points.Add((mx, my, mz));
                return new BranchGeometry
                {
                    Points = points,
                    Stub = stub,
                    Bend = (mx, my, bendZ),
                    End = (mx, my, mz),
                    RunXyFt = run,
                    DropFt = bendZ - mz,
                    Mode = "drop_last",
                    Aimed = hit != null,
                    UpstreamInvertM = (oz - diaFt / 2.0) * 304.8 / 1000.0,
                };
            }

            double endZ;
            if (invertM == null)
            {
                endZ = mz;
                bendZ = mz + fall;
            }
            else
            {
                bendZ = invertM.Value * 1000.0 / 304.8 + diaFt / 2.0;
                endZ = bendZ - fall;
            }

            points.Add((ox, oy, oz));
            points.Add((ox, oy, bendZ));
            points.AddRange(graded(bendZ));
            points.Add((mx, my, endZ));
            return new BranchGeometry
            {
                Points = points,
                Stub = stub,
                Bend = (ox, oy, bendZ),
                End = (mx, my, endZ),
                RunXyFt = run,
                DropFt = oz - bendZ,
                Mode = "drop_first",
                Aimed = hit != null,
                UpstreamInvertM = (bendZ - diaFt / 2.0) * 304.8 / 1000.0,
            };
        }

        // ---------------------------------------------------------------------------
        // a node's rotation (read through a small interface so it is testable without Revit)
        // ---------------------------------------------------------------------------

        /// <summary>
        /// The two plan axes a placed node exposes. A getter returns null - or
        /// throws - when the instance has no such axis; both mean "not there".
        /// </summary>
        public interface INodeAxes
        {
            /// <summary>The (X, Y) of the instance's FacingOrientation.</summary>
            P2? FacingOrientation { get; }
            /// <summary>The (X, Y) of the instance's HandOrientation.</summary>
            P2? HandOrientation { get; }
        }

        /// <summary>Plain node axes (for tests, and for callers that already hold the two vectors).</summary>
        public sealed class NodeAxes : INodeAxes
        {
            public NodeAxes(P2? facingOrientation, P2? handOrientation)
            {
                FacingOrientation = facingOrientation;
                HandOrientation = handOrientation;
            }

            public P2? FacingOrientation { get; private set; }
            public P2? HandOrientation { get; private set; }
        }

        /// <summary>
        /// The node's plan facing direction - its ROTATION aims the branch.
        /// null when the instance has no usable facing.
        /// </summary>
        public static P2? NodeDirection(INodeAxes inst)
        {
            try
            {
                P2 v = inst.FacingOrientation.Value;
                if (Math.Abs(v.x) + Math.Abs(v.y) > 1e-6) return v;
            }
            catch (Exception) { }
            return null;
        }

        /// <summary>
        /// Candidate plan directions from the node's ROTATION, in priority
        /// order: the FACING pair (facing, then its opposite), then the HAND
        /// pair. Families draw their direction wire along different local
        /// axes, so the caller tries each and keeps the FIRST whose ray meets
        /// the main. Within a pair only ONE direction can hit forward (they
        /// point apart), so pair order is what matters: a long main can be hit
        /// by both pairs 90 degrees apart - the facing pair, the axis families
        /// draw their wire on, must win.
        /// </summary>
        public static List<P2> NodeDirections(INodeAxes inst)
        {
            var res = new List<P2>();
            for (int k = 0; k < 2; k++)
            {
                try
                {
                    P2 d = (k == 0 ? inst.FacingOrientation : inst.HandOrientation).Value;
                    if (Math.Abs(d.x) + Math.Abs(d.y) > 1e-6)
                    {
                        res.Add(d);
                        res.Add((-d.x, -d.y));
                    }
                }
                catch (Exception) { continue; }
            }
            return res;
        }

        /// <summary>
        /// THE single direction the node's drawn ARROW points: these node
        /// families draw their direction wire along the OPPOSITE of the API
        /// FacingOrientation, so the aim ray is -facing (falling back to
        /// -hand only when the family exposes no facing at all). The hand
        /// axis is NOT tried any more: an arrow-ray miss slid onto the -hand
        /// ray and built runs 90 degrees off the arrow - 2 to 49 m sideways
        /// in the HEL18 IFC. Against one known main the full pairs stay the
        /// right tool (there they only choose the tee point).
        /// </summary>
        public static List<P2> NodeAimDirections(INodeAxes inst)
        {
            List<P2> dirs = NodeDirections(inst);
            return dirs.Count >= 2 ? new List<P2> { dirs[1] } : dirs;
        }

        /// <summary>
        /// The rotation + Drop Pipe signature Update Nodes watches: turning
        /// the node or toggling the family's 'Drop Pipe' yes/no changes it,
        /// and the branch gets rebuilt. JSON-stable (rounded floats / null /
        /// bool).
        /// </summary>
        public static JArr NodePose(INodeAxes inst, bool dropPipe)
        {
            var sig = new JArr();
            for (int k = 0; k < 2; k++)
            {
                try
                {
                    P2 v = (k == 0 ? inst.FacingOrientation : inst.HandOrientation).Value;
                    sig.Add(Py.Round(v.x, 4));
                    sig.Add(Py.Round(v.y, 4));
                }
                catch (Exception)
                {
                    sig.Add(null);
                    sig.Add(null);
                }
            }
            sig.Add(dropPipe);
            return sig;
        }

        // ---------------------------------------------------------------------------
        // the category > family > type picker's rows
        // ---------------------------------------------------------------------------

        /// <summary>
        /// One placed node TYPE of the category > family > type picker. The
        /// Revit half hands out NodeRow, which adds the placed instances.
        /// </summary>
        public class NodeTypeRow
        {
            public string Cat { get; set; }
            public string Fam { get; set; }
            public string Type { get; set; }
            /// <summary>'Category : Family : Type'.</summary>
            public string Label { get; set; }
        }

        // --- pure helpers over those rows (unit-tested without Revit) ----------

        /// <summary>Sorted category names present.</summary>
        public static List<string> NodeCategories(IEnumerable<NodeTypeRow> rows)
        {
            var seen = new HashSet<string>();
            var names = new List<string>();
            foreach (NodeTypeRow r in rows)
                if (seen.Add(r.Cat)) names.Add(r.Cat);
            return Py.Sorted(names, s => s.ToLowerInvariant());
        }

        /// <summary>Sorted family names inside one category.</summary>
        public static List<string> NodeFamilies(IEnumerable<NodeTypeRow> rows, string cat)
        {
            var seen = new HashSet<string>();
            var names = new List<string>();
            foreach (NodeTypeRow r in rows)
                if (r.Cat == cat && seen.Add(r.Fam)) names.Add(r.Fam);
            return Py.Sorted(names, s => s.ToLowerInvariant());
        }

        /// <summary>The rows of one category+family, in type order.</summary>
        public static List<T> NodeTypesIn<T>(IEnumerable<T> rows, string cat, string fam) where T : NodeTypeRow
        {
            var res = new List<T>();
            foreach (T r in rows)
                if (r.Cat == cat && r.Fam == fam) res.Add(r);
            return res;
        }

        /// <summary>
        /// Rows whose 'Category : Family : Type' contains EVERY whitespace-
        /// separated word of <paramref name="query"/> (case-insensitive).
        /// Empty query -> [] so the caller can fall back to the cascade.
        /// </summary>
        public static List<T> SearchNodeRows<T>(IEnumerable<T> rows, string query) where T : NodeTypeRow
        {
            List<string> words = Py.Split((query ?? "").ToLowerInvariant());
            var res = new List<T>();
            if (words.Count == 0) return res;
            foreach (T r in rows)
            {
                string hay = r.Label.ToLowerInvariant();
                bool all = true;
                foreach (string w in words)
                    if (!Py.In(w, hay)) { all = false; break; }
                if (all) res.Add(r);
            }
            return res;
        }
    }
}
