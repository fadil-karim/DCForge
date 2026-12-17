using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    public static partial class ConduitAnalysis
    {
        /// <summary>
        /// Port of conduit_analysis/geometry.py: centrelines and bounding profiles
        /// for conduit arrays. Every numpy expression is written out element by
        /// element in numpy's operation order (see <see cref="Num"/>).
        ///
        /// od_mm was either one float or a dict {col_id: od}; each function taking
        /// it has an overload for both.
        /// </summary>
        public static class Geometry
        {
            /// <summary>norm(v): v / |v|, or v itself when |v| is not above 1e-10.</summary>
            public static double[] Norm(double[] v)
            {
                double n = Num.Norm(v);
                return n > 1e-10 ? Num.Div(v, n) : v;
            }

            /// <summary>_resolve_od(od_mm, col_id, default) for a plain float: float(od_mm).</summary>
            public static double ResolveOd(double odMm, int colId, double @default = 205.0)
            {
                return odMm;
            }

            /// <summary>_resolve_od(od_mm, col_id, default) for a dict: od_mm[col_id], or default when missing.</summary>
            public static double ResolveOd(IDictionary<int, double> odMm, int colId, double @default = 205.0)
            {
                double v;
                if (!odMm.TryGetValue(colId, out v)) return @default;
                return v;
            }

            /// <summary>
            /// compute_collection_ods(all_run_curves, collections, default_od): for each
            /// collection the encasement OD = the largest positive curve OD in it
            /// (default_od when it has none). Returns {col_id: od_mm}.
            /// </summary>
            public static Dictionary<int, double> ComputeCollectionOds(IList<List<Curve>> allRunCurves, IList<List<int>> collections, double defaultOd = 205.0)
            {
                var odByCol = new Dictionary<int, double>();
                for (int colId = 0; colId < collections.Count; colId++)
                {
                    var ods = new List<double>();
                    foreach (int r in collections[colId])
                        foreach (Curve c in allRunCurves[r])
                        {
                            double? od = c.Od;
                            if (od != null && od.Value > 0) ods.Add(od.Value);
                        }
                    odByCol[colId] = ods.Count > 0 ? Num.Max(ods) : defaultOd;
                }
                return odByCol;
            }

            /// <summary>
            /// arc_points_from_3pts(sp, ep, mid, n_pts=20): n_pts + 1 points on the
            /// circle through start, mid and end, from start to end through mid
            /// (a straight line when the three are collinear).
            /// </summary>
            public static List<double[]> ArcPointsFrom3Pts(double[] sp, double[] ep, double[] mid, int nPts = 20)
            {
                sp = ToList(sp);
                ep = ToList(ep);
                mid = ToList(mid);
                if (sp.Length != 3 || mid.Length != 3 || ep.Length != 3)       // ax, ay, az = sp ...
                    throw new ValueError("not enough values to unpack (expected 3)");

                // the plane of the three points
                double[] v1 = Num.Sub(mid, sp);
                double[] v2 = Num.Sub(ep, sp);
                double[] planeN = Num.Cross(v1, v2);
                double pnLen = Num.Norm(planeN);
                if (pnLen < 1e-10) return StraightPoints(sp, ep, nPts);     // collinear
                planeN = Num.Div(planeN, pnLen);

                // to 2D in the plane, solve for the circumcentre
                double[] u = Norm(v1);
                double[] v = Norm(Num.Cross(planeN, u));
                double[] origin = sp;
                Func<double[], double[]> to2d = p =>
                {
                    double[] d = Num.Sub(p, origin);
                    return new[] { Num.Dot(d, u), Num.Dot(d, v) };
                };
                Func<double[], double[]> to3d = p2d => Num.Add(Num.Add(origin, Num.Mul(u, p2d[0])), Num.Mul(v, p2d[1]));

                double[] a2 = to2d(sp);
                double[] b2 = to2d(mid);
                double[] c2 = to2d(ep);

                double D = 2 * (a2[0] * (b2[1] - c2[1]) + b2[0] * (c2[1] - a2[1]) + c2[0] * (a2[1] - b2[1]));
                if (Math.Abs(D) < 1e-12) return StraightPoints(sp, ep, nPts);

                double ux = ((Num.Sq(a2[0]) + Num.Sq(a2[1])) * (b2[1] - c2[1]) +
                             (Num.Sq(b2[0]) + Num.Sq(b2[1])) * (c2[1] - a2[1]) +
                             (Num.Sq(c2[0]) + Num.Sq(c2[1])) * (a2[1] - b2[1])) / D;
                double uy = ((Num.Sq(a2[0]) + Num.Sq(a2[1])) * (c2[0] - b2[0]) +
                             (Num.Sq(b2[0]) + Num.Sq(b2[1])) * (a2[0] - c2[0]) +
                             (Num.Sq(c2[0]) + Num.Sq(c2[1])) * (b2[0] - a2[0])) / D;

                double[] centre = to3d(new[] { ux, uy });
                double r = Num.Norm(Num.Sub(centre, sp));

                // the arc by Rodrigues rotation
                double[] vStart = Norm(Num.Sub(sp, centre));
                double[] vEnd = Norm(Num.Sub(ep, centre));

                double dotVal = Num.Clip(Num.Dot(vStart, vEnd), -1, 1);
                double totalAngle = Math.Acos(dotVal);

                // rotation direction
                double[] cross = Num.Cross(vStart, vEnd);
                if (Num.Dot(cross, planeN) < 0) planeN = Num.Neg(planeN);

                // is mid on the side we turn through?
                double[] vMidCheck = Norm(Num.Sub(mid, centre));
                double midAngle = Math.Acos(Num.Clip(Num.Dot(vStart, vMidCheck), -1, 1));   // unused, as in the Python
                double[] crossMid = Num.Cross(vStart, vMidCheck);
                if (Num.Dot(crossMid, planeN) < 0)
                {
                    // wrong direction - go the long way round
                    totalAngle = 2 * Math.PI - totalAngle;
                    planeN = Num.Neg(planeN);
                }

                var points = new List<double[]>();
                for (int i = 0; i < nPts + 1; i++)
                {
                    double frac = i / (double)nPts;
                    double angle = totalAngle * frac;
                    double cos = Math.Cos(angle), sin = Math.Sin(angle);
                    double[] a = Num.Mul(vStart, cos);
                    double[] b = Num.Mul(Num.Cross(planeN, vStart), sin);
                    double[] c = Num.Mul(Num.Mul(planeN, Num.Dot(planeN, vStart)), 1 - Math.Cos(angle));
                    double[] vRot = Num.Add(Num.Add(a, b), c);
                    points.Add(Num.Add(centre, Num.Mul(vRot, r)));
                }
                return points;
            }

            /// <summary>[sp + (ep - sp) * (i / float(n_pts)) for i in range(n_pts + 1)]</summary>
            private static List<double[]> StraightPoints(double[] sp, double[] ep, int nPts)
            {
                var pts = new List<double[]>();
                for (int i = 0; i < nPts + 1; i++)
                    pts.Add(Num.Add(sp, Num.Mul(Num.Sub(ep, sp), i / (double)nPts)));
                return pts;
            }

            /// <summary>_float(v, default=0.0) of build_run_curves: float(v), the default for a blank or unparseable value.</summary>
            private static double FloatOr(string v, double @default = 0.0)
            {
                if (IsBlank(v)) return @default;
                double d;
                return TryFloatOf(v, out d) ? d : @default;
            }

            /// <summary>_od_of(elem): the element's OD_mm, null when blank or unparseable.</summary>
            private static double? OdOf(Elem elem)
            {
                CsvRow row = elem.Row ?? new CsvRow();
                string val = row.Get("OD_mm", "");
                if (IsBlank(val)) return null;
                double d;
                if (TryFloatOf(val, out d)) return d;
                return null;
            }

            private static double MinDist(double[] p, Elem e)
            {
                return Num.Min(Clustering.Dist(p, e.Sp), Clustering.Dist(p, e.Ep));
            }

            /// <summary>
            /// build_run_curves(chain, elems, n_arc_pts=20): the oriented curves of one
            /// run - a "Line" per pipe (and per fitting without a bend), an "Arc" of
            /// n_arc_pts + 1 points per bent fitting - each joined end to start.
            /// </summary>
            public static List<Curve> BuildRunCurves(IList<int> chain, IList<Elem> elems, int nArcPts = 20)
            {
                var curves = new List<Curve>();

                for (int i = 0; i < chain.Count; i++)
                {
                    Elem elem = elems[chain[i]];
                    int? prevIdx = i > 0 ? chain[i - 1] : (int?)null;
                    int? nextIdx = i < chain.Count - 1 ? chain[i + 1] : (int?)null;
                    double[] sp, ep;

                    if (elem.Type == "Fitting")
                    {
                        double[] fitA = ToList(elem.Sp);
                        double[] fitB = ToList(elem.Ep);
                        CsvRow row = elem.Row;
                        double radius = FloatOr(row.Get("BendRadius_mm"));
                        double angle = FloatOr(row.Get("BendAngle_deg"));

                        // orient the fitting's ends by the chain
                        if (prevIdx != null)
                        {
                            Elem prev = elems[prevIdx.Value];
                            double da = MinDist(fitA, prev);
                            double db = MinDist(fitB, prev);
                            if (db < da) { sp = fitB; ep = fitA; }
                            else { sp = fitA; ep = fitB; }
                        }
                        else if (nextIdx != null)
                        {
                            Elem nxt = elems[nextIdx.Value];
                            double da = MinDist(fitA, nxt);
                            double db = MinDist(fitB, nxt);
                            if (da < db) { sp = fitB; ep = fitA; }
                            else { sp = fitA; ep = fitB; }
                        }
                        else { sp = fitA; ep = fitB; }

                        // the neighbouring pipes' directions
                        double[] prevDir = null, nextDir = null;
                        if (prevIdx != null)
                        {
                            Elem prev = elems[prevIdx.Value];
                            double[] ps = prev.Sp, pe = prev.Ep;
                            if (Num.Norm(Num.Sub(pe, sp)) < Num.Norm(Num.Sub(ps, sp))) prevDir = Num.Sub(pe, ps);
                            else prevDir = Num.Sub(ps, pe);
                        }
                        if (nextIdx != null)
                        {
                            Elem nxt = elems[nextIdx.Value];
                            double[] ps = nxt.Sp, pe = nxt.Ep;
                            if (Num.Norm(Num.Sub(ps, ep)) < Num.Norm(Num.Sub(pe, ep))) nextDir = Num.Sub(pe, ps);
                            else nextDir = Num.Sub(ps, pe);
                        }
                        if (prevDir == null) prevDir = Num.Sub(ep, sp);
                        if (nextDir == null) nextDir = Num.Sub(ep, sp);

                        // the arc, perpendicular to the approach direction
                        prevDir = Norm(ToList(prevDir));
                        nextDir = Norm(ToList(nextDir));
                        double[] planeN = Num.Cross(prevDir, nextDir);
                        double pnLen = Num.Norm(planeN);

                        if (pnLen < 1e-10 || radius < 1.0)
                        {
                            // no bend - a straight line
                            curves.Add(new Curve { Type = "Line", Id = elem.Id, Points = new List<double[]> { sp, ep }, Sp = sp, Ep = ep, Od = OdOf(elem) });
                            continue;
                        }

                        planeN = Num.Div(planeN, pnLen);
                        double[] perp = Norm(Num.Cross(planeN, prevDir));
                        if (Num.Dot(perp, Num.Sub(ep, sp)) < 0) perp = Num.Neg(perp);
                        double[] centre = Num.Add(sp, Num.Mul(perp, radius));
                        double rCheck = Num.Norm(Num.Sub(centre, ep));
                        List<double[]> pts;
                        if (Math.Abs(radius - rCheck) > 50)
                        {
                            // fallback: an arc through a point off the chord's midpoint
                            double[] mid = Num.Add(Num.Div(Num.Add(sp, ep), 2.0), Num.Mul(Num.Mul(perp, radius), 0.1));
                            pts = ArcPointsFrom3Pts(sp, ep, mid, nArcPts);
                        }
                        else
                        {
                            double[] v0 = Norm(Num.Sub(sp, centre));
                            double[] v1 = Norm(Num.Sub(ep, centre));
                            double[] vm = Norm(Num.Add(v0, v1));
                            double[] mid = Num.Add(centre, Num.Mul(vm, radius));
                            pts = ArcPointsFrom3Pts(sp, ep, mid, nArcPts);
                        }

                        curves.Add(new Curve { Type = "Arc", Id = elem.Id, Points = pts, Sp = sp, Ep = ep, Radius = radius, Angle = angle, Od = OdOf(elem) });
                    }
                    else
                    {
                        // a pipe - a straight line
                        sp = ToList(elem.Sp);
                        ep = ToList(elem.Ep);

                        // orient by the chain
                        if (nextIdx != null)
                        {
                            Elem nxt = elems[nextIdx.Value];
                            double dSp = MinDist(sp, nxt);
                            double dEp = MinDist(ep, nxt);
                            if (dSp < dEp) { double[] t = sp; sp = ep; ep = t; }
                        }
                        else if (prevIdx != null)
                        {
                            Elem prev = elems[prevIdx.Value];
                            double dSp = MinDist(sp, prev);
                            double dEp = MinDist(ep, prev);
                            if (dEp < dSp) { double[] t = sp; sp = ep; ep = t; }
                        }

                        curves.Add(new Curve { Type = "Line", Id = elem.Id, Points = new List<double[]> { sp, ep }, Sp = sp, Ep = ep, Od = OdOf(elem) });
                    }
                }

                // orient curve 0 against curve 1
                if (curves.Count >= 2)
                {
                    double[] c0s = curves[0].Points[0], c0e = Last(curves[0].Points);
                    double[] c1s = curves[1].Points[0], c1e = Last(curves[1].Points);
                    var ds = new List<double> { Clustering.Dist(c0e, c1s), Clustering.Dist(c0e, c1e), Clustering.Dist(c0s, c1s), Clustering.Dist(c0s, c1e) };
                    if (ds.IndexOf(Num.Min(ds)) >= 2) curves[0].Points = Reversed(curves[0].Points);
                }

                // connectivity: reverse a curve that runs away from the previous one's end
                for (int i = 1; i < curves.Count; i++)
                {
                    double[] prevEnd = ToList(Last(curves[i - 1].Points));
                    double[] currStart = ToList(curves[i].Points[0]);
                    double[] currEnd = ToList(Last(curves[i].Points));
                    if (Num.Norm(Num.Sub(prevEnd, currEnd)) < Num.Norm(Num.Sub(prevEnd, currStart)))
                        curves[i].Points = Reversed(curves[i].Points);
                }

                return curves;
            }

            private static double[] Last(List<double[]> pts)
            {
                return pts[pts.Count - 1];
            }

            private static List<double[]> Reversed(List<double[]> pts)
            {
                var r = new List<double[]>(pts);
                r.Reverse();
                return r;
            }

            /// <summary>sum(np.linalg.norm(c["points"][-1] - c["points"][0]) for c in curves): a run's length.</summary>
            private static double RunLength(List<Curve> curves)
            {
                return Num.SumSequential(curves.Select(c => Num.Norm(Num.Sub(ToList(Last(c.Points)), ToList(c.Points[0])))));
            }

            /// <summary>compute_average_centreline(all_run_curves, od_mm, cover_mm) with one OD.</summary>
            public static List<AvgSegment> ComputeAverageCentreline(IList<List<Curve>> allRunCurves, double odMm, double coverMm)
            {
                return AverageCentreline(allRunCurves, odMm / 2.0, coverMm);
            }

            /// <summary>
            /// compute_average_centreline(all_run_curves, od_mm, cover_mm) with a
            /// per-collection OD map: the largest non-zero OD (205.0 if none) stands
            /// for all, since this builds one centreline.
            /// </summary>
            public static List<AvgSegment> ComputeAverageCentreline(IList<List<Curve>> allRunCurves, IDictionary<int, double> odMm, double coverMm)
            {
                var vals = odMm.Values.Where(v => v != 0.0).ToList();
                return AverageCentreline(allRunCurves, (vals.Count > 0 ? Num.Max(vals) : 205.0) / 2.0, coverMm);
            }

            /// <summary>
            /// The body of compute_average_centreline: the longest run is the
            /// reference; per segment the starts, mids and ends of all runs are
            /// averaged and the cross-section half sizes measured at the mid.
            /// </summary>
            private static List<AvgSegment> AverageCentreline(IList<List<Curve>> allRunCurves, double halfOd, double coverMm)
            {
                // the longest run
                int refIdx = 0;
                double refLen = 0;
                for (int i = 0; i < allRunCurves.Count; i++)
                {
                    double total = RunLength(allRunCurves[i]);
                    if (total > refLen) { refLen = total; refIdx = i; }
                }
                List<Curve> refCurves = allRunCurves[refIdx];

                var avgSegments = new List<AvgSegment>();
                for (int si = 0; si < refCurves.Count; si++)
                {
                    Curve refCrv = refCurves[si];

                    // start / mid / end of every run at this segment
                    var starts = new List<double[]>();
                    var mids = new List<double[]>();
                    var ends = new List<double[]>();
                    var allMids = new List<double[]>();
                    foreach (List<Curve> curves in allRunCurves)
                    {
                        if (si >= curves.Count) continue;
                        List<double[]> pts = curves[si].Points;
                        starts.Add(ToList(pts[0]));
                        ends.Add(ToList(Last(pts)));
                        int midI = pts.Count / 2;
                        mids.Add(ToList(pts[midI]));
                        allMids.Add(ToList(pts[midI]));
                    }
                    if (starts.Count == 0) continue;

                    double[] avgS = Num.MeanAxis0(starts);
                    double[] avgM = Num.MeanAxis0(mids);
                    double[] avgE = Num.MeanAxis0(ends);

                    // the profile at the mid
                    double[] tangent = Norm(Num.Sub(avgE, avgS));
                    double[] up = { 0.0, 0.0, 1.0 };
                    if (Math.Abs(Num.Dot(tangent, up)) > 0.95) up = new[] { 1.0, 0.0, 0.0 };
                    double[] xax = Norm(Num.Cross(tangent, up));
                    double[] yax = Norm(Num.Cross(xax, tangent));

                    var us = allMids.Select(p => Num.Dot(Num.Sub(p, avgM), xax)).ToList();
                    var vs = allMids.Select(p => Num.Dot(Num.Sub(p, avgM), yax)).ToList();
                    double hw = Num.Max((Num.Max(us) - Num.Min(us)) / 2.0 + halfOd + coverMm, halfOd + coverMm);
                    double hh = Num.Max((Num.Max(vs) - Num.Min(vs)) / 2.0 + halfOd + coverMm, halfOd + coverMm);

                    // the average curve
                    List<double[]> avgPts;
                    string curveType;
                    if (refCrv.Type == "Line")
                    {
                        avgPts = new List<double[]> { avgS, avgE };
                        curveType = "Line";
                    }
                    else
                    {
                        double[] vSm = Num.Sub(avgM, avgS);
                        double[] vSe = Num.Sub(avgE, avgS);
                        double[] cross = Num.Cross(vSm, vSe);
                        if (Num.Norm(cross) < 1e-8)
                        {
                            avgPts = new List<double[]> { avgS, avgE };
                            curveType = "Line";
                        }
                        else
                        {
                            avgPts = ArcPointsFrom3Pts(avgS, avgE, avgM, 20);
                            curveType = "Arc";
                        }
                    }

                    avgSegments.Add(new AvgSegment { Type = curveType, Points = avgPts, Sp = avgS, Ep = avgE, Mid = avgM, HalfW = hw, HalfH = hh });
                }
                return avgSegments;
            }

            /// <summary>_circumcentre_2d(a, b, c): the circumcentre of three points in XY, null when collinear.</summary>
            public static double[] CircumCentre2D(double[] a, double[] b, double[] c)
            {
                double ax = a[0], ay = a[1];
                double bx = b[0], by = b[1];
                double cx = c[0], cy = c[1];
                double D = 2 * (ax * (by - cy) + bx * (cy - ay) + cx * (ay - by));
                if (Math.Abs(D) < 1e-10) return null;
                double ux = ((Num.Sq(ax) + Num.Sq(ay)) * (by - cy) + (Num.Sq(bx) + Num.Sq(by)) * (cy - ay) + (Num.Sq(cx) + Num.Sq(cy)) * (ay - by)) / D;
                double uy = ((Num.Sq(ax) + Num.Sq(ay)) * (cx - bx) + (Num.Sq(bx) + Num.Sq(by)) * (ax - cx) + (Num.Sq(cx) + Num.Sq(cy)) * (bx - ax)) / D;
                return new[] { ux, uy };
            }

            /// <summary>max(run_ids, key=run_length): the longest run of a collection (the first on a tie).</summary>
            private static int RefRun(IList<List<Curve>> allRunCurves, IList<int> runIds)
            {
                return MaxBy(runIds, r => RunLength(allRunCurves[r]));
            }

            private sealed class ArcData
            {
                public List<double[]> Pts;
                public double[] Centre2D;
                public double Radius;
                public double[] Sp;
                public double[] Ep;
                public double[] Mp;
                public double DistFromRef;
            }

            /// <summary>compute_plan_bend_outlines(...) with one OD for every collection.</summary>
            public static List<PlanBendOutline> ComputePlanBendOutlines(IList<List<Curve>> allRunCurves, IList<List<int>> collections, double odMm, double coverMm = 0.0)
            {
                return PlanBendOutlines(allRunCurves, collections, c => ResolveOd(odMm, c), coverMm);
            }

            /// <summary>
            /// compute_plan_bend_outlines(all_run_curves, collections, od_mm, cover_mm=0.0):
            /// for each collection, the 2D outline of every plan bend (an arc whose ends
            /// lie within 5 mm in Z) - an outer arc around the outermost pipe and an inner
            /// arc inside the innermost, each (half OD + cover) off, with their own
            /// centres, angles rounded to 5 degrees, closed by two lines.
            /// </summary>
            public static List<PlanBendOutline> ComputePlanBendOutlines(IList<List<Curve>> allRunCurves, IList<List<int>> collections, IDictionary<int, double> odMm, double coverMm = 0.0)
            {
                return PlanBendOutlines(allRunCurves, collections, c => ResolveOd(odMm, c), coverMm);
            }

            private static List<PlanBendOutline> PlanBendOutlines(IList<List<Curve>> allRunCurves, IList<List<int>> collections, Func<int, double> od, double coverMm)
            {
                var outlines = new List<PlanBendOutline>();

                for (int colId = 0; colId < collections.Count; colId++)
                {
                    List<int> runIds = collections[colId];
                    if (runIds.Count == 0) continue;

                    // per-collection OD: each collection sizes to its own (largest) pipe
                    double halfOd = od(colId) / 2.0;
                    double offset = halfOd + coverMm;

                    List<Curve> refCurves = allRunCurves[RefRun(allRunCurves, runIds)];

                    for (int bendIdx = 0; bendIdx < refCurves.Count; bendIdx++)
                    {
                        Curve refCrv = refCurves[bendIdx];
                        if (refCrv.Type != "Arc") continue;
                        double[] sp0 = ToList(refCrv.Points[0]);
                        double[] ep0 = ToList(Last(refCrv.Points));
                        if (Math.Abs(ep0[2] - sp0[2]) > 5.0) continue;

                        // the arcs of all runs
                        var arcs = new List<List<double[]>>();
                        foreach (int r in runIds)
                        {
                            if (bendIdx < allRunCurves[r].Count)
                            {
                                Curve c = allRunCurves[r][bendIdx];
                                if (c.Type == "Arc") arcs.Add(c.Points);
                            }
                        }
                        if (arcs.Count < 1) continue;

                        // each arc's centre and radius
                        var arcData = new List<ArcData>();
                        foreach (List<double[]> pts in arcs)
                        {
                            double[] p0 = ToList(pts[0]);
                            double[] pm = ToList(pts[pts.Count / 2]);
                            double[] pe = ToList(Last(pts));
                            double[] ctr = CircumCentre2D(p0, pm, pe);
                            if (ctr == null) continue;
                            double r = Math.Sqrt(Num.Sq(pm[0] - ctr[0]) + Num.Sq(pm[1] - ctr[1]));
                            arcData.Add(new ArcData { Pts = pts, Centre2D = ctr, Radius = r, Sp = p0, Ep = pe, Mp = pm });
                        }
                        if (arcData.Count == 0) continue;

                        // reference point: the mean of the arc centres
                        double[] refPt = Num.MeanAxis0(arcData.Select(a => a.Centre2D).ToList());

                        // the distance from it to each arc's mid decides inner and outer
                        foreach (ArcData a in arcData)
                        {
                            double dx = a.Mp[0] - refPt[0];
                            double dy = a.Mp[1] - refPt[1];
                            a.DistFromRef = Math.Sqrt(dx * dx + dy * dy);
                        }

                        ArcData outermost = MaxBy(arcData, a => a.DistFromRef);
                        ArcData innermost = MinBy(arcData, a => a.DistFromRef);

                        // Z from the average
                        double avgZ = Num.Mean(arcData.Select(a => a.Sp[2]).ToList());

                        var (oStartAng, oEndAng, oDelta) = AnglesOf(outermost);
                        var (iStartAng, iEndAng, iDelta) = AnglesOf(innermost);

                        // a bend is at most 90 degrees; if larger we picked the wrong
                        // way: go the short way the OTHER direction
                        if (Math.Abs(Num.Degrees(oDelta)) > 90.5) oDelta = oDelta - Num.CopySign(2 * Math.PI, oDelta);
                        if (Math.Abs(Num.Degrees(iDelta)) > 90.5) iDelta = iDelta - Num.CopySign(2 * Math.PI, iDelta);

                        // both arcs turn the same way; if not, flip the inner to match
                        if (oDelta * iDelta < 0)
                        {
                            iDelta = -iDelta;
                            double t = iStartAng; iStartAng = iEndAng; iEndAng = t;
                            iDelta = -iDelta;   // final: same sign as o_delta (the Python negates twice)
                        }

                        // start angles and deltas rounded to 5 degrees
                        double oStartAngR = RoundAngleDeg(oStartAng);
                        double iStartAngR = RoundAngleDeg(iStartAng);
                        double oDeltaR = RoundAngleDeg(oDelta);
                        double iDeltaR = RoundAngleDeg(iDelta);
                        oStartAng = oStartAngR; oDelta = oDeltaR;
                        iStartAng = iStartAngR; iDelta = iDeltaR;
                        oEndAng = oStartAng + oDelta;
                        iEndAng = iStartAng + iDelta;

                        double outerR = outermost.Radius + offset;
                        double innerR = Num.Max(innermost.Radius - offset, 0.1);

                        // the mean of the pipes' bend radii (Build Connections sets the elbow radius from it)
                        double pipeBendRadiusMm = Num.SumFloats(arcData.Select(a => a.Radius)) / arcData.Count;

                        // pipe envelope Z range: (max centre Z + offset) - (min centre Z - offset)
                        var arcZs = arcData.Select(a => a.Sp[2]).ToList();
                        double topZMm = Num.Max(arcZs) + offset;
                        double bottomZMm = Num.Min(arcZs) - offset;

                        Func<double[], double, double, double[]> ptOn = (c2d, rr, ang) =>
                            new[] { c2d[0] + rr * Math.Cos(ang), c2d[1] + rr * Math.Sin(ang), avgZ };

                        double[] outerStart = ptOn(outermost.Centre2D, outerR, oStartAng);
                        double[] outerEnd = ptOn(outermost.Centre2D, outerR, oEndAng);
                        double[] innerStart = ptOn(innermost.Centre2D, innerR, iStartAng);
                        double[] innerEnd = ptOn(innermost.Centre2D, innerR, iEndAng);

                        // sample the arcs
                        int nPts = 40;
                        var outerArcPts = new List<double[]>();
                        var innerArcPts = new List<double[]>();
                        for (int i = 0; i < nPts + 1; i++)
                        {
                            double frac = i / (double)nPts;
                            double oa = oStartAng + frac * oDelta;
                            double ia = iStartAng + frac * iDelta;
                            outerArcPts.Add(ptOn(outermost.Centre2D, outerR, oa));
                            innerArcPts.Add(ptOn(innermost.Centre2D, innerR, ia));
                        }

                        outlines.Add(new PlanBendOutline
                        {
                            CollectionId = colId,
                            BendIdx = bendIdx,
                            OuterCentre = new[] { outermost.Centre2D[0], outermost.Centre2D[1], avgZ },
                            InnerCentre = new[] { innermost.Centre2D[0], innermost.Centre2D[1], avgZ },
                            OuterRadius = outerR,
                            InnerRadius = innerR,
                            OuterStartAngleDeg = Num.Mod(Num.Degrees(oStartAng), 360),
                            OuterEndAngleDeg = Num.Mod(Num.Degrees(oEndAng), 360),
                            InnerStartAngleDeg = Num.Mod(Num.Degrees(iStartAng), 360),
                            InnerEndAngleDeg = Num.Mod(Num.Degrees(iEndAng), 360),
                            OuterStart = ToList(outerStart),
                            OuterEnd = ToList(outerEnd),
                            InnerStart = ToList(innerStart),
                            InnerEnd = ToList(innerEnd),
                            Line1Start = ToList(outerStart),
                            Line1End = ToList(innerStart),
                            Line2Start = ToList(outerEnd),
                            Line2End = ToList(innerEnd),
                            OuterArcPoints = outerArcPts,
                            InnerArcPoints = innerArcPts,
                            TopZMm = topZMm,
                            BottomZMm = bottomZMm,
                            PipeBendRadiusMm = pipeBendRadiusMm,
                        });
                    }
                }
                return outlines;
            }

            /// <summary>angles_of(arc): (start angle, start + delta, delta), delta brought into [-pi, pi].</summary>
            private static (double, double, double) AnglesOf(ArcData arc)
            {
                double[] c = arc.Centre2D;
                double aStart = Math.Atan2(arc.Sp[1] - c[1], arc.Sp[0] - c[0]);
                double aEnd = Math.Atan2(arc.Ep[1] - c[1], arc.Ep[0] - c[0]);
                double delta = aEnd - aStart;
                while (delta > Math.PI) delta -= 2 * Math.PI;
                while (delta < -Math.PI) delta += 2 * Math.PI;
                return (aStart, aStart + delta, delta);
            }

            /// <summary>round_angle_deg(rad): the angle rounded to the nearest 5 degrees (half to even), in radians.</summary>
            private static double RoundAngleDeg(double rad)
            {
                double deg = Num.Degrees(rad);
                deg = Num.Round(deg / 5.0) * 5.0;
                return Num.Radians(deg);
            }

            /// <summary>The header of outlines_to_csv.</summary>
            public const string PlanBendCsvHeader =
                "Collection,BendIdx,"
                + "OuterCentre_X,OuterCentre_Y,OuterCentre_Z,"
                + "InnerCentre_X,InnerCentre_Y,InnerCentre_Z,"
                + "OuterRadius_mm,InnerRadius_mm,PipeBendRadius_mm,"
                + "OuterStartAngle_deg,OuterEndAngle_deg,"
                + "InnerStartAngle_deg,InnerEndAngle_deg,"
                + "TopZ_mm,BottomZ_mm,ZBase_mm,Height_mm,"
                + "OuterArc_Start_X,OuterArc_Start_Y,OuterArc_Start_Z,"
                + "OuterArc_End_X,OuterArc_End_Y,OuterArc_End_Z,"
                + "InnerArc_Start_X,InnerArc_Start_Y,InnerArc_Start_Z,"
                + "InnerArc_End_X,InnerArc_End_Y,InnerArc_End_Z,"
                + "ConnectLine1_Start_X,ConnectLine1_Start_Y,ConnectLine1_Start_Z,"
                + "ConnectLine1_End_X,ConnectLine1_End_Y,ConnectLine1_End_Z,"
                + "ConnectLine2_Start_X,ConnectLine2_Start_Y,ConnectLine2_Start_Z,"
                + "ConnectLine2_End_X,ConnectLine2_End_Y,ConnectLine2_End_Z";

            /// <summary>outlines_to_csv(outlines, output_path): write the plan bend outlines; returns the row count.</summary>
            public static int OutlinesToCsv(IList<PlanBendOutline> outlines, string outputPath)
            {
                var rows = new List<string>();
                foreach (PlanBendOutline o in outlines)
                {
                    var vals = new List<object> { o.CollectionId + 1, o.BendIdx };
                    AddAll(vals, o.OuterCentre); AddAll(vals, o.InnerCentre);
                    vals.Add(o.OuterRadius); vals.Add(o.InnerRadius); vals.Add(o.PipeBendRadiusMm);
                    vals.Add(o.OuterStartAngleDeg); vals.Add(o.OuterEndAngleDeg);
                    vals.Add(o.InnerStartAngleDeg); vals.Add(o.InnerEndAngleDeg);
                    vals.Add(o.TopZMm); vals.Add(o.BottomZMm); vals.Add(o.BottomZMm); vals.Add(o.TopZMm - o.BottomZMm);
                    AddAll(vals, o.OuterStart); AddAll(vals, o.OuterEnd);
                    AddAll(vals, o.InnerStart); AddAll(vals, o.InnerEnd);
                    AddAll(vals, o.Line1Start); AddAll(vals, o.Line1End);
                    AddAll(vals, o.Line2Start); AddAll(vals, o.Line2End);
                    rows.Add(CsvLine(vals, 2));
                }
                WriteRows(outputPath, PlanBendCsvHeader, rows);
                return rows.Count;
            }

            private static void AddAll(List<object> vals, double[] xs)
            {
                foreach (double x in xs) vals.Add(x);
            }

            /// <summary>open(output_path, "w", encoding="utf-8"): the header and every row, each ended by a newline.</summary>
            private static void WriteRows(string outputPath, string header, List<string> rows)
            {
                var sb = new System.Text.StringBuilder();
                sb.Append(header).Append('\n');
                foreach (string r in rows) sb.Append(r).Append('\n');
                PyFile.Write(outputPath, sb.ToString());
            }

            /// <summary>compute_straight_run_outlines(...) with one OD for every collection.</summary>
            public static List<StraightOutline> ComputeStraightRunOutlines(IList<List<Curve>> allRunCurves, IList<List<int>> collections, double odMm, double coverMm = 0.0, IList<PlanBendOutline> planBendOutlines = null)
            {
                return StraightRunOutlines(allRunCurves, collections, c => ResolveOd(odMm, c), coverMm, planBendOutlines);
            }

            /// <summary>
            /// compute_straight_run_outlines(all_run_curves, collections, od_mm,
            /// cover_mm=0.0, plan_bend_outlines=None): for each collection, a 4-corner
            /// plan outline of every horizontal straight segment (to be extruded
            /// vertically) - a rectangle, or a trapezoid where it meets a plan bend.
            /// Tilted and vertical straights are skipped.
            /// </summary>
            public static List<StraightOutline> ComputeStraightRunOutlines(IList<List<Curve>> allRunCurves, IList<List<int>> collections, IDictionary<int, double> odMm, double coverMm = 0.0, IList<PlanBendOutline> planBendOutlines = null)
            {
                return StraightRunOutlines(allRunCurves, collections, c => ResolveOd(odMm, c), coverMm, planBendOutlines);
            }

            private static List<StraightOutline> StraightRunOutlines(IList<List<Curve>> allRunCurves, IList<List<int>> collections, Func<int, double> od, double coverMm, IList<PlanBendOutline> planBendOutlines)
            {
                var outlines = new List<StraightOutline>();

                var bendLookup = new Dictionary<(int, int), PlanBendOutline>();
                if (planBendOutlines != null && planBendOutlines.Count > 0)
                    foreach (PlanBendOutline o in planBendOutlines) bendLookup[(o.CollectionId, o.BendIdx)] = o;

                for (int colId = 0; colId < collections.Count; colId++)
                {
                    List<int> runIds = collections[colId];
                    if (runIds.Count == 0) continue;

                    double halfOd = od(colId) / 2.0;
                    double expand = halfOd + coverMm;

                    List<Curve> refCurves = allRunCurves[RefRun(allRunCurves, runIds)];

                    for (int segIdx = 0; segIdx < refCurves.Count; segIdx++)
                    {
                        if (refCurves[segIdx].Type != "Line") continue;

                        var segs = LineSegs(allRunCurves, runIds, segIdx);
                        if (segs.Count == 0) continue;

                        double[] avgSp = Num.MeanAxis0(segs.Select(s => s.sp).ToList());
                        double[] avgEp = Num.MeanAxis0(segs.Select(s => s.ep).ToList());

                        // 3D axis, for the tilt check
                        double[] axis3d = Num.Sub(avgEp, avgSp);
                        double length3d = Num.Norm(axis3d);
                        if (length3d < 1e-3) continue;

                        // the plan axis
                        double dx = avgEp[0] - avgSp[0];
                        double dy = avgEp[1] - avgSp[1];
                        double planLen = Math.Sqrt(dx * dx + dy * dy);
                        if (planLen < 1e-3) continue;                     // purely vertical pipe - no plan footprint

                        double[] planAxis = { dx / planLen, dy / planLen };
                        double[] widthAxis = { -planAxis[1], planAxis[0] };   // 90 degrees CCW in XY

                        // the pipes' spread across the width (XY only)
                        var wOffsets = new List<double>();
                        foreach (var s in segs)
                            foreach (double[] p in new[] { s.sp, s.ep })
                            {
                                double[] d = { p[0] - avgSp[0], p[1] - avgSp[1] };
                                wOffsets.Add(Num.Dot(d, widthAxis));
                            }
                        double halfWidth = (Num.Max(wOffsets) - Num.Min(wOffsets)) / 2.0 + expand;
                        double wMid = (Num.Max(wOffsets) + Num.Min(wOffsets)) / 2.0;

                        double[] centreStartXy = { avgSp[0] + wMid * widthAxis[0], avgSp[1] + wMid * widthAxis[1] };
                        double[] centreEndXy = { avgEp[0] + wMid * widthAxis[0], avgEp[1] + wMid * widthAxis[1] };

                        // Z envelope of the pipes: height = delta of centres + OD + 2 * cover
                        var allZTop = new List<double>();
                        var allZBot = new List<double>();
                        foreach (var s in segs)
                            foreach (double[] p in new[] { s.sp, s.ep })
                            {
                                allZTop.Add(p[2] + expand);
                                allZBot.Add(p[2] - expand);
                            }
                        double topZMm = Num.Max(allZTop);
                        double bottomZMm = Num.Min(allZBot);

                        bool isHorizontal = Math.Abs(axis3d[2]) < 0.01 * length3d;
                        if (!isHorizontal) continue;                      // tilted straights are handled elsewhere

                        PlanBendOutline prevBend = Py.Get(bendLookup, (colId, segIdx - 1));
                        PlanBendOutline nextBend = Py.Get(bendLookup, (colId, segIdx + 1));

                        // bend_xy_corners: (plus side, minus side) from the bend's connecting line
                        Func<PlanBendOutline, bool, double[], (double[], double[])> bendXyCorners = (bend, atStartOfBend, centreRefXy) =>
                        {
                            double[] pOuter, pInner;
                            if (atStartOfBend)
                            {
                                pOuter = new[] { bend.OuterStart[0], bend.OuterStart[1] };
                                pInner = new[] { bend.InnerStart[0], bend.InnerStart[1] };
                            }
                            else
                            {
                                pOuter = new[] { bend.OuterEnd[0], bend.OuterEnd[1] };
                                pInner = new[] { bend.InnerEnd[0], bend.InnerEnd[1] };
                            }
                            double dOuter = Num.Dot(Num.Sub(pOuter, centreRefXy), widthAxis);
                            double dInner = Num.Dot(Num.Sub(pInner, centreRefXy), widthAxis);
                            if (dOuter > dInner) return (pOuter, pInner);
                            return (pInner, pOuter);
                        };

                        // start corners in XY
                        double[] sPlusXy, sMinusXy;
                        if (prevBend != null) (sPlusXy, sMinusXy) = bendXyCorners(prevBend, false, centreStartXy);
                        else
                        {
                            sPlusXy = Num.Add(centreStartXy, Num.Mul(widthAxis, halfWidth));
                            sMinusXy = Num.Sub(centreStartXy, Num.Mul(widthAxis, halfWidth));
                        }

                        // end corners in XY
                        double[] ePlusXy, eMinusXy;
                        if (nextBend != null) (ePlusXy, eMinusXy) = bendXyCorners(nextBend, true, centreEndXy);
                        else
                        {
                            ePlusXy = Num.Add(centreEndXy, Num.Mul(widthAxis, halfWidth));
                            eMinusXy = Num.Sub(centreEndXy, Num.Mul(widthAxis, halfWidth));
                        }

                        // CCW seen from above: start_plus -> start_minus -> end_minus -> end_plus
                        double refZ = bottomZMm;
                        double[] c1 = { sPlusXy[0], sPlusXy[1], refZ };
                        double[] c2 = { sMinusXy[0], sMinusXy[1], refZ };
                        double[] c3 = { eMinusXy[0], eMinusXy[1], refZ };
                        double[] c4 = { ePlusXy[0], ePlusXy[1], refZ };

                        // duct parameters for Build Ducts: end-face midpoints at mid-height
                        double zMid = (topZMm + bottomZMm) / 2.0;
                        double[] ductStart = { (c1[0] + c2[0]) / 2.0, (c1[1] + c2[1]) / 2.0, zMid };
                        double[] ductEnd = { (c3[0] + c4[0]) / 2.0, (c3[1] + c4[1]) / 2.0, zMid };

                        outlines.Add(new StraightOutline
                        {
                            CollectionId = colId,
                            SegmentIdx = segIdx,
                            Corner1 = c1, Corner2 = c2, Corner3 = c3, Corner4 = c4,
                            TopZMm = topZMm,
                            BottomZMm = bottomZMm,
                            CentreStart = new[] { avgSp[0], avgSp[1], avgSp[2] },
                            CentreEnd = new[] { avgEp[0], avgEp[1], avgEp[2] },
                            HalfWidthMm = halfWidth,
                            IsHorizontal = isHorizontal,
                            DuctStart = ductStart,
                            DuctEnd = ductEnd,
                            DuctWidthMm = halfWidth * 2.0,
                            DuctHeightMm = topZMm - bottomZMm,
                        });
                    }
                }
                return outlines;
            }

            /// <summary>The "Line" curves at seg_idx of the collection's runs: segs = [{"sp": ..., "ep": ...}].</summary>
            private static List<(double[] sp, double[] ep)> LineSegs(IList<List<Curve>> allRunCurves, IList<int> runIds, int segIdx)
            {
                var segs = new List<(double[] sp, double[] ep)>();
                foreach (int r in runIds)
                {
                    if (segIdx < allRunCurves[r].Count)
                    {
                        Curve c = allRunCurves[r][segIdx];
                        if (c.Type == "Line") segs.Add((ToList(c.Points[0]), ToList(Last(c.Points))));
                    }
                }
                return segs;
            }

            /// <summary>compute_sloped_straight_outlines(...) with one OD for every collection.</summary>
            public static List<SlopedOutline> ComputeSlopedStraightOutlines(IList<List<Curve>> allRunCurves, IList<List<int>> collections, double odMm, double coverMm = 0.0)
            {
                return SlopedStraightOutlines(allRunCurves, collections, c => ResolveOd(odMm, c), coverMm);
            }

            /// <summary>
            /// compute_sloped_straight_outlines(all_run_curves, collections, od_mm,
            /// cover_mm=0.0): for each collection, a tilted prism around every sloped
            /// straight segment (neither horizontal nor vertical): a rectangle across
            /// the pipe axis (width horizontal, height tilting with the pipe), 4
            /// corners at each end.
            /// </summary>
            public static List<SlopedOutline> ComputeSlopedStraightOutlines(IList<List<Curve>> allRunCurves, IList<List<int>> collections, IDictionary<int, double> odMm, double coverMm = 0.0)
            {
                return SlopedStraightOutlines(allRunCurves, collections, c => ResolveOd(odMm, c), coverMm);
            }

            private static List<SlopedOutline> SlopedStraightOutlines(IList<List<Curve>> allRunCurves, IList<List<int>> collections, Func<int, double> od, double coverMm)
            {
                var outlines = new List<SlopedOutline>();

                for (int colId = 0; colId < collections.Count; colId++)
                {
                    List<int> runIds = collections[colId];
                    if (runIds.Count == 0) continue;

                    double halfOd = od(colId) / 2.0;
                    double expand = halfOd + coverMm;

                    List<Curve> refCurves = allRunCurves[RefRun(allRunCurves, runIds)];

                    for (int segIdx = 0; segIdx < refCurves.Count; segIdx++)
                    {
                        if (refCurves[segIdx].Type != "Line") continue;

                        var segs = LineSegs(allRunCurves, runIds, segIdx);
                        if (segs.Count == 0) continue;

                        double[] avgSp = Num.MeanAxis0(segs.Select(s => s.sp).ToList());
                        double[] avgEp = Num.MeanAxis0(segs.Select(s => s.ep).ToList());

                        double[] axisVec = Num.Sub(avgEp, avgSp);
                        double lengthMm = Num.Norm(axisVec);
                        if (lengthMm < 1e-3) continue;
                        double[] axis = Num.Div(axisVec, lengthMm);

                        // horizontal ones are compute_straight_run_outlines' job
                        if (Math.Abs(axis[2]) < 0.01 * 1.0) continue;

                        // pure verticals are risers, not sloped segments
                        if (Math.Abs(axis[2]) > 0.99) continue;

                        // width axis: the horizontal perpendicular
                        double[] horiz = { axis[0], axis[1], 0.0 };
                        double hLen = Num.Norm(horiz);
                        double[] widthAxis;
                        if (hLen > 0.01)
                        {
                            double[] horizUnit = Num.Div(horiz, hLen);
                            widthAxis = new[] { -horizUnit[1], horizUnit[0], 0.0 };
                        }
                        else widthAxis = new[] { 1.0, 0.0, 0.0 };           // near-vertical: any horizontal

                        // height axis: perpendicular to both, pointing up
                        double[] heightAxis = Num.Cross(axis, widthAxis);
                        double hn = Num.Norm(heightAxis);
                        if (hn < 1e-6) heightAxis = new[] { 0.0, 0.0, 1.0 };
                        else heightAxis = Num.Div(heightAxis, hn);
                        if (heightAxis[2] < 0) heightAxis = Num.Neg(heightAxis);

                        // the pipes' spread across width and height (perpendicular plane)
                        var wOffsets = new List<double>();
                        var hOffsets = new List<double>();
                        foreach (var s in segs)
                            foreach (double[] p in new[] { s.sp, s.ep })
                            {
                                double[] delta = Num.Sub(p, avgSp);
                                double[] deltaPerp = Num.Sub(delta, Num.Mul(axis, Num.Dot(delta, axis)));
                                wOffsets.Add(Num.Dot(deltaPerp, widthAxis));
                                hOffsets.Add(Num.Dot(deltaPerp, heightAxis));
                            }

                        double halfWidth = (Num.Max(wOffsets) - Num.Min(wOffsets)) / 2.0 + expand;
                        double halfHeight = (Num.Max(hOffsets) - Num.Min(hOffsets)) / 2.0 + expand;
                        double wMid = (Num.Max(wOffsets) + Num.Min(wOffsets)) / 2.0;
                        double hMid = (Num.Max(hOffsets) + Num.Min(hOffsets)) / 2.0;

                        // centre on the group's middle in the perpendicular plane
                        double[] centreShift = Num.Add(Num.Mul(widthAxis, wMid), Num.Mul(heightAxis, hMid));
                        double[] centreStart = Num.Add(avgSp, centreShift);
                        double[] centreEnd = Num.Add(avgEp, centreShift);

                        // order: -w-h, +w-h, +w+h, -w+h (CCW seen from outside the start face)
                        var o = new SlopedOutline
                        {
                            CollectionId = colId,
                            SegmentIdx = segIdx,
                            CentreStart = ToList(centreStart),
                            CentreEnd = ToList(centreEnd),
                            LengthMm = lengthMm,
                            Axis = ToList(axis),
                            WidthAxis = ToList(widthAxis),
                            HeightAxis = ToList(heightAxis),
                            HalfWidthMm = halfWidth,
                            HalfHeightMm = halfHeight,
                        };
                        SetCorners(o, centreStart, centreEnd, widthAxis, heightAxis, halfWidth, halfHeight);
                        outlines.Add(o);
                    }
                }
                return outlines;
            }

            /// <summary>corner(centre, sign_w, sign_h) = centre + sign_w * hw * width_axis + sign_h * hh * height_axis, for all 8 corners.</summary>
            private static void SetCorners(SlopedOutline o, double[] centreStart, double[] centreEnd, double[] widthAxis, double[] heightAxis, double hw, double hh)
            {
                Func<double[], int, int, double[]> corner = (centre, signW, signH) =>
                    Num.Add(Num.Add(centre, Num.Mul(widthAxis, signW * hw)), Num.Mul(heightAxis, signH * hh));
                o.StartCorner1 = corner(centreStart, -1, -1);
                o.StartCorner2 = corner(centreStart, +1, -1);
                o.StartCorner3 = corner(centreStart, +1, +1);
                o.StartCorner4 = corner(centreStart, -1, +1);
                o.EndCorner1 = corner(centreEnd, -1, -1);
                o.EndCorner2 = corner(centreEnd, +1, -1);
                o.EndCorner3 = corner(centreEnd, +1, +1);
                o.EndCorner4 = corner(centreEnd, -1, +1);
            }

            /// <summary>The header of sloped_straight_outlines_to_csv.</summary>
            public const string SlopedCsvHeader =
                "Collection,SegmentIdx,"
                + "CentreStart_X,CentreStart_Y,CentreStart_Z,"
                + "CentreEnd_X,CentreEnd_Y,CentreEnd_Z,"
                + "Length_mm,Axis_X,Axis_Y,Axis_Z,"
                + "WidthAxis_X,WidthAxis_Y,WidthAxis_Z,"
                + "HeightAxis_X,HeightAxis_Y,HeightAxis_Z,"
                + "HalfWidth_mm,HalfHeight_mm,"
                + "StartC1_X,StartC1_Y,StartC1_Z,"
                + "StartC2_X,StartC2_Y,StartC2_Z,"
                + "StartC3_X,StartC3_Y,StartC3_Z,"
                + "StartC4_X,StartC4_Y,StartC4_Z,"
                + "EndC1_X,EndC1_Y,EndC1_Z,"
                + "EndC2_X,EndC2_Y,EndC2_Z,"
                + "EndC3_X,EndC3_Y,EndC3_Z,"
                + "EndC4_X,EndC4_Y,EndC4_Z";

            /// <summary>sloped_straight_outlines_to_csv(outlines, output_path): write the tilted prisms; returns the row count.</summary>
            public static int SlopedStraightOutlinesToCsv(IList<SlopedOutline> outlines, string outputPath)
            {
                var rows = new List<string>();
                foreach (SlopedOutline o in outlines)
                {
                    var vals = new List<object> { o.CollectionId + 1, o.SegmentIdx };
                    AddAll(vals, o.CentreStart); AddAll(vals, o.CentreEnd);
                    vals.Add(o.LengthMm); AddAll(vals, o.Axis);
                    AddAll(vals, o.WidthAxis); AddAll(vals, o.HeightAxis);
                    vals.Add(o.HalfWidthMm); vals.Add(o.HalfHeightMm);
                    AddAll(vals, o.StartCorner1); AddAll(vals, o.StartCorner2);
                    AddAll(vals, o.StartCorner3); AddAll(vals, o.StartCorner4);
                    AddAll(vals, o.EndCorner1); AddAll(vals, o.EndCorner2);
                    AddAll(vals, o.EndCorner3); AddAll(vals, o.EndCorner4);
                    rows.Add(CsvLine(vals, 4));
                }
                WriteRows(outputPath, SlopedCsvHeader, rows);
                return rows.Count;
            }

            /// <summary>
            /// unify_sloped_collection_dims(plan_bend_outlines, straight_outlines,
            /// sloped_outlines): each sloped straight takes the largest half width and
            /// half height of the nearest horizontal straight on either side in its
            /// collection (its own when there is none), and its 8 corners are rebuilt.
            /// Changes sloped_outlines in place.
            /// </summary>
            public static void UnifySlopedCollectionDims(IList<PlanBendOutline> planBendOutlines, IList<StraightOutline> straightOutlines, IList<SlopedOutline> slopedOutlines)
            {
                // horizontal straights by (col_id, seg_idx)
                var hstraightLookup = new Dictionary<(int, int), StraightOutline>();
                foreach (StraightOutline s in straightOutlines) hstraightLookup[(s.CollectionId, s.SegmentIdx)] = s;

                // per-collection max seg_idx (caps the walks)
                var maxSegByCol = new Dictionary<int, int>();
                foreach (StraightOutline s in straightOutlines)
                    maxSegByCol[s.CollectionId] = Math.Max(Py.Get(maxSegByCol, s.CollectionId, 0), s.SegmentIdx);
                foreach (PlanBendOutline o in planBendOutlines)
                    maxSegByCol[o.CollectionId] = Math.Max(Py.Get(maxSegByCol, o.CollectionId, 0), o.BendIdx);

                // nearest_hstraight: walk outward from seg (excluding it), the first horizontal straight found
                Func<int, int, int, StraightOutline> nearestHstraight = (cid, seg, direction) =>
                {
                    int step = direction > 0 ? 1 : -1;
                    int limit = Py.Get(maxSegByCol, cid, 100);
                    int k = seg + step;
                    while (0 <= k && k <= limit + 2)                     // +2 for a safety margin
                    {
                        StraightOutline found = Py.Get(hstraightLookup, (cid, k));
                        if (found != null) return found;
                        k += step;
                    }
                    return null;
                };

                foreach (SlopedOutline s in slopedOutlines)
                {
                    int cid = s.CollectionId;
                    int seg = s.SegmentIdx;

                    var adj = new List<StraightOutline>();
                    StraightOutline prevS = nearestHstraight(cid, seg, -1);
                    StraightOutline nextS = nearestHstraight(cid, seg, +1);
                    if (prevS != null) adj.Add(prevS);
                    if (nextS != null) adj.Add(nextS);

                    double newHw, newHh;
                    if (adj.Count > 0)
                    {
                        newHw = Num.Max(adj.Select(a => a.HalfWidthMm).ToList());
                        newHh = Num.Max(adj.Select(a => a.TopZMm - a.BottomZMm).ToList()) / 2.0;
                    }
                    else
                    {
                        newHw = s.HalfWidthMm;
                        newHh = s.HalfHeightMm;
                    }

                    s.HalfWidthMm = newHw;
                    s.HalfHeightMm = newHh;

                    // rebuild the 8 corners from the new dims
                    SetCorners(s, ToList(s.CentreStart), ToList(s.CentreEnd), ToList(s.WidthAxis), ToList(s.HeightAxis), newHw, newHh);
                }
            }

            /// <summary>
            /// unify_collection_z_ranges(plan_bend_outlines, straight_outlines): a
            /// straight next to a plan bend (either side) takes max TopZ / min BottomZ
            /// of those bends, with its corner Z, duct Z and duct height to match.
            /// Changes the straights in place; returns (straight ranges, plan bend
            /// ranges) as {(col, seg): (bottom_z, top_z)}.
            /// </summary>
            public static (Dictionary<(int, int), (double, double)> straightRanges, Dictionary<(int, int), (double, double)> planBendRanges)
                UnifyCollectionZRanges(IList<PlanBendOutline> planBendOutlines, IList<StraightOutline> straightOutlines)
            {
                var bendLookup = new Dictionary<(int, int), PlanBendOutline>();
                foreach (PlanBendOutline o in planBendOutlines) bendLookup[(o.CollectionId, o.BendIdx)] = o;

                foreach (StraightOutline s in straightOutlines)
                {
                    int cid = s.CollectionId;
                    int seg = s.SegmentIdx;
                    var adjBends = new List<PlanBendOutline>();
                    PlanBendOutline pb = Py.Get(bendLookup, (cid, seg - 1));
                    PlanBendOutline nb = Py.Get(bendLookup, (cid, seg + 1));
                    if (pb != null) adjBends.Add(pb);
                    if (nb != null) adjBends.Add(nb);
                    if (adjBends.Count > 0)
                    {
                        s.TopZMm = Num.Max(adjBends.Select(b => b.TopZMm).ToList());
                        s.BottomZMm = Num.Min(adjBends.Select(b => b.BottomZMm).ToList());
                        foreach (double[] c in new[] { s.Corner1, s.Corner2, s.Corner3, s.Corner4 }) c[2] = s.BottomZMm;
                        // keep the duct's z-mid and height with the unified envelope
                        if (s.DuctStart != null && s.DuctEnd != null)
                        {
                            double zMid = (s.TopZMm + s.BottomZMm) / 2.0;
                            s.DuctStart[2] = zMid;
                            s.DuctEnd[2] = zMid;
                            s.DuctHeightMm = s.TopZMm - s.BottomZMm;
                        }
                    }
                }

                var sRanges = new Dictionary<(int, int), (double, double)>();
                foreach (StraightOutline s in straightOutlines) sRanges[(s.CollectionId, s.SegmentIdx)] = (s.BottomZMm, s.TopZMm);
                var pbRanges = new Dictionary<(int, int), (double, double)>();
                foreach (PlanBendOutline o in planBendOutlines) pbRanges[(o.CollectionId, o.BendIdx)] = (o.BottomZMm, o.TopZMm);
                return (sRanges, pbRanges);
            }

            /// <summary>The header of straight_outlines_to_csv.</summary>
            public const string StraightCsvHeader =
                "Collection,SegmentIdx,"
                + "TopZ_mm,BottomZ_mm,ZBase_mm,Height_mm,"
                + "Corner1_X,Corner1_Y,Corner1_Z,"
                + "Corner2_X,Corner2_Y,Corner2_Z,"
                + "Corner3_X,Corner3_Y,Corner3_Z,"
                + "Corner4_X,Corner4_Y,Corner4_Z,"
                + "CentreStart_X,CentreStart_Y,CentreStart_Z,"
                + "CentreEnd_X,CentreEnd_Y,CentreEnd_Z,"
                + "HalfWidth_mm,IsHorizontal,"
                + "DuctStart_X,DuctStart_Y,DuctStart_Z,"
                + "DuctEnd_X,DuctEnd_Y,DuctEnd_Z,"
                + "DuctWidth_mm,DuctHeight_mm";

            /// <summary>
            /// straight_outlines_to_csv(outlines, output_path): write the straight
            /// outlines (4 plan corners, TopZ/BottomZ, Build Ducts parameters); returns
            /// the row count.
            /// </summary>
            public static int StraightOutlinesToCsv(IList<StraightOutline> outlines, string outputPath)
            {
                var rows = new List<string>();
                foreach (StraightOutline o in outlines)
                {
                    var vals = new List<object> { o.CollectionId + 1, o.SegmentIdx };
                    vals.Add(o.TopZMm); vals.Add(o.BottomZMm); vals.Add(o.BottomZMm); vals.Add(o.TopZMm - o.BottomZMm);
                    AddAll(vals, o.Corner1); AddAll(vals, o.Corner2); AddAll(vals, o.Corner3); AddAll(vals, o.Corner4);
                    AddAll(vals, o.CentreStart); AddAll(vals, o.CentreEnd);
                    vals.Add(o.HalfWidthMm); vals.Add(o.IsHorizontal ? 1 : 0);
                    AddAll(vals, o.DuctStart); AddAll(vals, o.DuctEnd);
                    vals.Add(o.DuctWidthMm); vals.Add(o.DuctHeightMm);
                    rows.Add(CsvLine(vals, 4));
                }
                WriteRows(outputPath, StraightCsvHeader, rows);
                return rows.Count;
            }
        }
    }
}
