using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Logic = DCAccelerate.Lib.CreateSectionsLogic;
using Vec3 = (double x, double y, double z);

namespace DCAccelerate.Commands
{
    // 3b. Pipework geometry (host model + loaded links) and the per-side
    // section frame / box / cut count.
    public sealed partial class CreateSectionsCommand
    {
        /// <summary>The pipework counters of the report (the Python tally dict).</summary>
        private sealed class MepTally
        {
            public int Runs;
            public int Fittings;
            public int NoConn;
            public int Excluded;
        }

        /// <summary>One side's crop frame (the dict _side_frame returns).</summary>
        private sealed class SideFrame
        {
            public XYZ Origin;
            public XYZ Right;
            public XYZ Up;
            public XYZ Look;
            public double HalfW;
            public double HalfH;
            public double Depth;
        }

        /// <summary>
        /// _radius_ft(el): half the largest cross-section dimension readable
        /// on the run; 0 when none.
        /// </summary>
        private static double RadiusFt(Element el)
        {
            double best = 0.0;
            foreach (string name in Logic.RADIUS_PARAMS)
            {
                BuiltInParameter bip;
                if (!Enum.TryParse(name, out bip)) continue;    // getattr(BuiltInParameter, name, None)
                try
                {
                    Parameter p = el.get_Parameter(bip);
                    if (p != null && p.HasValue)
                    {
                        double v = p.AsDouble();
                        if (v > best) best = v;
                    }
                }
                catch (Exception)
                {
                    continue;
                }
            }
            return best * 0.5;
        }

        /// <summary>_run_points(el, tf): centreline points of a run in WORLD feet (tf = link transform or null).</summary>
        private static List<Vec3> RunPoints(Element el, Transform tf)
        {
            var lc = el.Location as LocationCurve;
            Curve crv = lc != null ? lc.Curve : null;
            if (crv == null) return null;
            List<XYZ> pts;
            try
            {
                if (crv is Line)
                    pts = new List<XYZ> { crv.GetEndPoint(0), crv.GetEndPoint(1) };
                else
                    pts = crv.Tessellate().ToList();
            }
            catch (Exception)
            {
                return null;
            }
            if (tf != null) pts = pts.Select(p => tf.OfPoint(p)).ToList();
            return pts.Select(T).ToList();
        }

        /// <summary>
        /// _connector_points(el, tf): connector origins of a fitting /
        /// accessory in WORLD feet, plus the largest connector radius;
        /// (null, 0) when it has no connectors.
        /// </summary>
        private static (List<Vec3> pts, double radius) ConnectorPoints(Element el, Transform tf)
        {
            ConnectorManager cm;
            try
            {
                MEPModel mm = ((FamilyInstance)el).MEPModel;   // el.MEPModel raised for anything else
                cm = mm != null ? mm.ConnectorManager : null;
            }
            catch (Exception)
            {
                cm = null;
            }
            if (cm == null) return (null, 0.0);
            var conns = new List<Connector>();
            try
            {
                foreach (Connector c in cm.Connectors) conns.Add(c);
            }
            catch (Exception)
            {
                return (null, 0.0);
            }
            var pts = new List<Vec3>();
            double radius = 0.0;
            foreach (Connector c in conns)
            {
                XYZ o;
                try
                {
                    o = c.Origin;
                }
                catch (Exception)
                {
                    continue;
                }
                if (o == null) continue;
                if (tf != null) o = tf.OfPoint(o);
                pts.Add(T(o));
                double r = 0.0;
                try
                {
                    r = c.Radius;
                }
                catch (Exception)
                {
                    r = 0.0;
                }
                if (r == 0.0)
                {
                    try
                    {
                        r = Math.Max(c.Width, c.Height) * 0.5;
                    }
                    catch (Exception)
                    {
                        r = 0.0;
                    }
                }
                if (r != 0.0 && r > radius) radius = r;
            }
            return (pts, radius);
        }

        /// <summary>
        /// _is_excluded(el, skip_ids): the chambers themselves, and anything
        /// nested in them, are never pipework - whatever category their family uses.
        /// </summary>
        private static bool IsExcluded(Element el, HashSet<long> skipIds)
        {
            if (skipIds.Count == 0) return false;
            try
            {
                if (skipIds.Contains(RevitUtil.IdValue(el.Id))) return true;
            }
            catch (Exception) { }
            try
            {
                Element sup = ((FamilyInstance)el).SuperComponent;   // el.SuperComponent raised for anything else
                if (sup != null && skipIds.Contains(RevitUtil.IdValue(sup.Id))) return true;
            }
            catch (Exception) { }
            return false;
        }

        private static IList<Element> CategoryElements(Document srcDoc, string name, out bool ok)
        {
            ok = false;
            BuiltInCategory bic;
            if (!Enum.TryParse(name, out bic)) return null;     // getattr(BuiltInCategory, name, None)
            try
            {
                IList<Element> els = new FilteredElementCollector(srcDoc).OfCategory(bic)
                    .WhereElementIsNotElementType().ToElements();
                ok = true;
                return els;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>_collect_mep(src_doc, tf, runs, skip_ids, tally)</summary>
        private static void CollectMep(Document srcDoc, Transform tf, List<(List<Vec3> pts, double radius)> runs,
                                       HashSet<long> skipIds, MepTally tally)
        {
            foreach (string name in Logic.RUN_CATS)
            {
                bool ok;
                IList<Element> els = CategoryElements(srcDoc, name, out ok);
                if (!ok) continue;
                foreach (Element el in els)
                {
                    if (IsExcluded(el, skipIds))
                    {
                        tally.Excluded += 1;
                        continue;
                    }
                    List<Vec3> pts = RunPoints(el, tf);
                    if (pts != null && pts.Count >= 2)
                    {
                        runs.Add((pts, RadiusFt(el)));
                        tally.Runs += 1;
                    }
                }
            }
            foreach (string name in Logic.FITTING_CATS)
            {
                bool ok;
                IList<Element> els = CategoryElements(srcDoc, name, out ok);
                if (!ok) continue;
                foreach (Element el in els)
                {
                    if (IsExcluded(el, skipIds))
                    {
                        tally.Excluded += 1;
                        continue;
                    }
                    var cp = ConnectorPoints(el, tf);
                    if (cp.pts == null || cp.pts.Count == 0)
                    {
                        tally.NoConn += 1;
                        continue;
                    }
                    foreach (var seg in SectionCut.PairSegments(cp.pts))
                        runs.Add((new List<Vec3> { seg.a, seg.b }, cp.radius));
                    tally.Fittings += 1;
                }
            }
        }

        /// <summary>
        /// _mep_geometry(skip_ids): pipework runs (centreline points + radius)
        /// in world feet from the host model and every LOADED link; fittings
        /// contribute the runs between their connectors. Returns (runs, tally,
        /// links that contributed).
        /// </summary>
        private (List<(List<Vec3> pts, double radius)> runs, MepTally tally, int linked) MepGeometry(
            HashSet<long> skipIds)
        {
            var runs = new List<(List<Vec3> pts, double radius)>();
            var tally = new MepTally();
            CollectMep(Doc, null, runs, skipIds, tally);
            int linked = 0;
            List<RevitLinkInstance> linkInsts;
            try
            {
                linkInsts = new FilteredElementCollector(Doc).OfClass(typeof(RevitLinkInstance))
                    .Cast<RevitLinkInstance>().ToList();
            }
            catch (Exception)
            {
                linkInsts = new List<RevitLinkInstance>();
            }
            foreach (RevitLinkInstance li in linkInsts)
            {
                Document ldoc;
                try
                {
                    ldoc = li.GetLinkDocument();
                }
                catch (Exception)
                {
                    ldoc = null;
                }
                if (ldoc == null) continue;
                Transform tf;
                try
                {
                    tf = li.GetTotalTransform();
                }
                catch (Exception)
                {
                    continue;
                }
                int before = runs.Count;
                CollectMep(ldoc, tf, runs, new HashSet<long>(), tally);
                if (runs.Count > before) linked += 1;
            }
            return (runs, tally, linked);
        }

        /// <summary>
        /// _side_frame(side_idx, centre, angle, plane_ft, half_w, half_h, depth):
        /// the crop frame of one side's section, shared by the cut test and
        /// the section box so both see the same cut.
        /// </summary>
        private static SideFrame MakeSideFrame(int sideIdx, XYZ centre, double angle, double planeFt, double halfW,
                                               double halfH, double depth)
        {
            var o = Logic.SideOutward(sideIdx, angle);
            XYZ outDir = new XYZ(o.x, o.y, 0.0).Normalize();

            // Section plane origin: out from the chamber centre.
            var secOrigin = new XYZ(centre.X + outDir.X * planeFt,
                                    centre.Y + outDir.Y * planeFt,
                                    centre.Z);

            // Look direction = back toward the centre.
            XYZ look = outDir.Negate();
            var up = new XYZ(0.0, 0.0, 1.0);
            // Right = up x look (consistent perpendicular; CreateSection recomputes
            // right internally, but a clean orthonormal frame keeps the box square).
            XYZ right = up.CrossProduct(look).Normalize();

            return new SideFrame
            {
                Origin = secOrigin, Right = right, Up = up, Look = look,
                HalfW = halfW, HalfH = halfH, Depth = depth,
            };
        }

        /// <summary>_section_box(frame)</summary>
        private static BoundingBoxXYZ SectionBox(SideFrame frame)
        {
            Transform t = Transform.Identity;
            t.Origin = frame.Origin;
            t.BasisX = frame.Right;
            t.BasisY = frame.Up;
            t.BasisZ = frame.Look;

            // Local box: X = width (across), Y = height (world Z), Z = depth (look).
            // Far clip = the frame's depth, measured from the plane inward
            // (CreateSection sets far clip = Max.Z - Min.Z, and Min.Z is 0 here).
            var box = new BoundingBoxXYZ();
            box.Transform = t;
            box.Min = new XYZ(-frame.HalfW, -frame.HalfH, 0.0);
            box.Max = new XYZ(frame.HalfW, frame.HalfH, frame.Depth);
            return box;
        }

        /// <summary>_count_cuts(frame, runs): how many pipework runs this side's section plane cuts.</summary>
        private static int CountCuts(SideFrame frame, List<(List<Vec3> pts, double radius)> runs)
        {
            var scFrame = (T(frame.Origin), T(frame.Right), T(frame.Up), T(frame.Look));
            return Logic.CountCuts(scFrame, frame.HalfW, frame.HalfH, runs);
        }
    }
}
