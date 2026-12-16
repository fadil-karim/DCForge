using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using DCForge.Core;
using DCForge.Lib;

namespace DCForge.Commands
{
    // 1. Geometry helpers (all take the section view they work in)
    public sealed partial class DimensionSectionCommand
    {
        // (name, Reference) of one named reference plane of the chamber
        internal struct NamedPlane : IEquatable<NamedPlane>
        {
            public string Name;
            public Reference Ref;

            public NamedPlane(string name, Reference r)
            {
                Name = name;
                Ref = r;
            }

            // tuple equality: same name and the same Reference object
            public bool Equals(NamedPlane other)
            {
                return Name == other.Name && Equals(Ref, other.Ref);
            }

            public override bool Equals(object obj)
            {
                return obj is NamedPlane && Equals((NamedPlane)obj);
            }

            public override int GetHashCode()
            {
                return (Name ?? "").GetHashCode();
            }
        }

        // Categories treated as "ducts" (round MEP elements).
        private static readonly long[] DUCT_CATS =
        {
            RevitUtil.CatValue(BuiltInCategory.OST_PipeCurves),
            RevitUtil.CatValue(BuiltInCategory.OST_Conduit),
            RevitUtil.CatValue(BuiltInCategory.OST_DuctCurves),
        };

        private static long CatByKey(string key)
        {
            switch (key)
            {
                case "pipe": return RevitUtil.CatValue(BuiltInCategory.OST_PipeCurves);
                case "conduit": return RevitUtil.CatValue(BuiltInCategory.OST_Conduit);
                case "duct": return RevitUtil.CatValue(BuiltInCategory.OST_DuctCurves);
            }
            throw new KeyError(Py.Repr(key));       // CAT_BY_KEY[c]
        }

        private static (double x, double y, double z) T(XYZ p)
        {
            return (p.X, p.Y, p.Z);
        }

        private static XYZ P((double x, double y, double z) t)
        {
            return new XYZ(t.x, t.y, t.z);
        }

        private static long? CatInt(Element elem)
        {
            if (elem == null || elem.Category == null) return null;
            return RevitUtil.IdValue(elem.Category.Id);
        }

        /// <summary>_name(el): the element's name, '?' when it has none.</summary>
        internal static string ElemName(Element el)
        {
            try
            {
                string n = el.Name;
                if (!string.IsNullOrEmpty(n)) return n;
            }
            catch (Exception)
            {
            }
            try
            {
                // Element.Name.GetValue(el) or "?"
                string n = ((Element)el).Name;
                return string.IsNullOrEmpty(n) ? "?" : n;
            }
            catch (Exception)
            {
                return "?";
            }
        }

        private static (XYZ p0, XYZ p1) PipeEndpoints(Element elem)
        {
            var loc = elem.Location as LocationCurve;
            if (loc != null && loc.Curve != null)
            {
                Curve c = loc.Curve;
                return (c.GetEndPoint(0), c.GetEndPoint(1));
            }
            return (null, null);
        }

        // Where the pipe centreline crosses the section's cut plane - the point
        // that shows as the duct circle. Pipes run perpendicular to the section,
        // so their 3D midpoint can be far from the cut plane.
        private static XYZ SectionCrossPoint(Element elem, XYZ planeOrigin, XYZ planeNormal)
        {
            var ends = PipeEndpoints(elem);
            if (ends.p0 == null || ends.p1 == null) return null;
            return P(DimensionSectionLogic.SectionCrossPoint(T(ends.p0), T(ends.p1), T(planeOrigin), T(planeNormal)));
        }

        // getattr(obj, "Reference", None) for a geometry object
        private static Reference RefOf(GeometryObject obj)
        {
            var c = obj as Curve;
            if (c != null) return c.Reference;
            var pt = obj as Point;
            if (pt != null) return pt.Reference;
            return null;
        }

        // Multi-strategy reference extraction (proven in Pipe End Elev).
        private static Reference GetCentrelineRef(Element elem, View v)
        {
            var strategies = new (bool includeNonVis, View optsView)[]
            {
                (true, null), (true, v), (false, null), (false, v),
            };
            foreach (var s in strategies)
            {
                var opts = new Options();
                opts.ComputeReferences = true;
                opts.IncludeNonVisibleObjects = s.includeNonVis;
                if (s.optsView != null)
                {
                    try
                    {
                        opts.View = s.optsView;
                    }
                    catch (Exception)
                    {
                    }
                }
                GeometryElement geom;
                try
                {
                    geom = elem.get_Geometry(opts);
                }
                catch (Exception)
                {
                    continue;
                }
                if (geom == null) continue;
                foreach (GeometryObject obj in geom)
                {
                    if (obj is Curve)
                    {
                        Reference r = RefOf(obj);
                        if (r != null) return r;
                    }
                }
                foreach (GeometryObject obj in geom)
                {
                    var gi = obj as GeometryInstance;
                    if (gi == null) continue;
                    GeometryElement instGeom;
                    try
                    {
                        instGeom = gi.GetInstanceGeometry();
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                    if (instGeom == null) continue;
                    foreach (GeometryObject inner in instGeom)
                    {
                        if (inner is Curve)
                        {
                            Reference r = RefOf(inner);
                            if (r != null) return r;
                        }
                    }
                }
                foreach (GeometryObject obj in geom)
                {
                    if (obj == null) continue;
                    Reference r = RefOf(obj);
                    if (r != null) return r;
                }
            }
            return null;
        }

        // The single largest non-duct family instance in the view, or null.
        private FamilyInstance FindChamber(View v)
        {
            FamilyInstance best = null;
            double bestSpan = 0.0;
            foreach (Element el in new FilteredElementCollector(Doc, v.Id).OfClass(typeof(FamilyInstance)))
            {
                long? cat = CatInt(el);
                if (cat != null && DUCT_CATS.Contains(cat.Value)) continue;
                BoundingBoxXYZ bb;
                try
                {
                    bb = el.get_BoundingBox(v);
                }
                catch (Exception)
                {
                    bb = null;
                }
                if (bb == null) continue;
                double span = Math.Pow(Math.Pow(bb.Max.X - bb.Min.X, 2) + Math.Pow(bb.Max.Y - bb.Min.Y, 2) +
                                       Math.Pow(bb.Max.Z - bb.Min.Z, 2), 0.5);
                if (span > bestSpan)
                {
                    best = (FamilyInstance)el;
                    bestSpan = span;
                }
            }
            return best;
        }

        // Point against the element's MODEL bounding box plus a margin. True
        // when there is no element / box to test against.
        private static bool InsideModelBb(Element el, XYZ pt, double marginFt)
        {
            if (el == null) return true;
            BoundingBoxXYZ mbb;
            try
            {
                mbb = el.get_BoundingBox(null);
            }
            catch (Exception)
            {
                mbb = null;
            }
            if (mbb == null) return true;
            return DimensionSectionLogic.InsideBox(T(mbb.Min), T(mbb.Max), T(pt), marginFt);
        }

        // {number: (name, Reference)} of the family instance's reference planes
        // named <axis><number>. Named planes are reported by the instance as
        // strong or weak references.
        private static Dictionary<long, NamedPlane> NamedPlanes(FamilyInstance inst, string axis)
        {
            var found = new Dictionary<long, NamedPlane>();
            foreach (FamilyInstanceReferenceType rt in new[]
                     {
                         FamilyInstanceReferenceType.StrongReference, FamilyInstanceReferenceType.WeakReference,
                     })
            {
                IList<Reference> refs;
                try
                {
                    refs = inst.GetReferences(rt);
                }
                catch (Exception)
                {
                    continue;
                }
                foreach (Reference r in refs)
                {
                    string nm;
                    try
                    {
                        nm = inst.GetReferenceName(r);
                    }
                    catch (Exception)
                    {
                        nm = null;
                    }
                    long? n = ChamberSections.PlaneNumber(nm, axis);
                    if (n == null || found.ContainsKey(n.Value)) continue;
                    Reference byName;
                    try
                    {
                        byName = inst.GetReferenceByName(nm);
                    }
                    catch (Exception)
                    {
                        byName = null;
                    }
                    if (byName != null) found[n.Value] = new NamedPlane(nm, byName);
                }
            }
            return found;
        }

        // (min_r, max_r, min_u, max_u) of what the view shows of the element:
        // its view-specific bounding box when Revit gives one, else its model
        // box. null when neither can be read.
        private static (double minR, double maxR, double minU, double maxU)? VisibleExtent(
            View v, Element el, Func<XYZ, double> alongRight, Func<XYZ, double> alongUp)
        {
            BoundingBoxXYZ bb;
            try
            {
                bb = el.get_BoundingBox(v);
            }
            catch (Exception)
            {
                bb = null;
            }
            if (bb != null)
            {
                try
                {
                    Transform tf = bb.Transform;
                    var pts = DimensionSectionLogic.BoxCorners(T(bb.Min), T(bb.Max))
                        .Select(c => tf.OfPoint(P(c))).ToList();
                    return DimensionSectionLogic.Extent(pts.Select(T), c => alongRight(P(c)), c => alongUp(P(c)));
                }
                catch (Exception)
                {
                }
            }
            return BboxFrame(el, alongRight, alongUp);
        }

        // (min_r, max_r, min_u, max_u) of an element's model box in the frame.
        private static (double minR, double maxR, double minU, double maxU)? BboxFrame(
            Element el, Func<XYZ, double> alongRight, Func<XYZ, double> alongUp)
        {
            BoundingBoxXYZ bb;
            try
            {
                bb = el.get_BoundingBox(null);
            }
            catch (Exception)
            {
                bb = null;
            }
            if (bb == null) return null;
            return DimensionSectionLogic.Extent(DimensionSectionLogic.BoxCorners(T(bb.Min), T(bb.Max)),
                                                c => alongRight(P(c)), c => alongUp(P(c)));
        }

        // A function (r, u) -> model XYZ on the section plane through the
        // chamber's centre, or null when the chamber has no box.
        private static Func<double, double, XYZ> FrameAt(Element chamber, Func<XYZ, double> alongRight,
                                                         Func<XYZ, double> alongUp, XYZ right, XYZ up)
        {
            XYZ anchor;
            try
            {
                BoundingBoxXYZ cbb = chamber.get_BoundingBox(null);
                anchor = new XYZ((cbb.Min.X + cbb.Max.X) * 0.5,
                                 (cbb.Min.Y + cbb.Max.Y) * 0.5,
                                 (cbb.Min.Z + cbb.Max.Z) * 0.5);
            }
            catch (Exception)
            {
                return null;
            }
            double aR = alongRight(anchor);
            double aU = alongUp(anchor);
            var a = T(anchor);
            var rt = T(right);
            var ut = T(up);
            return (r, u) => P(DimensionSectionLogic.At(a, rt, ut, aR, aU, r, u));
        }

        // (normal, origin) of a family reference plane, read through a
        // throwaway sketch plane hosted on it. null when Revit will not host
        // one on that reference.
        private (XYZ normal, XYZ origin)? PlaneGeometry(Reference r)
        {
            SketchPlane sp = null;
            try
            {
                sp = SketchPlane.Create(Doc, r);
                Plane pl = sp.GetPlane();
                return (pl.Normal, pl.Origin);
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                if (sp != null)
                {
                    try
                    {
                        Doc.Delete(sp.Id);
                    }
                    catch (Exception)
                    {
                    }
                }
            }
        }

        // (min_r, max_r, min_u, max_u, how_across, how_up): the chamber's
        // extent from its outermost named reference planes - x or y planes
        // across the view, z planes up it. Each plane's position comes from
        // its geometry (a throwaway sketch plane on it); a direction that
        // gives no planes that way is tried with a throwaway dimension
        // through them, read back after a regenerate; failing both it keeps
        // the box extent. how_* is 'planes', 'probe' or 'box'.
        private (double minR, double maxR, double minU, double maxU, string howR, string howU) PlaneExtent(
            View v, FamilyInstance chamber, Func<XYZ, double> alongRight, Func<XYZ, double> alongUp,
            XYZ right, XYZ up, Func<double, double, XYZ> at, (double minR, double maxR, double minU, double maxU) box)
        {
            var across = new List<double>();
            var upward = new List<double>();
            foreach (string axis in new[] { "x", "y", "z" })
            {
                foreach (NamedPlane np in NamedPlanes(chamber, axis).Values)
                {
                    var geo = PlaneGeometry(np.Ref);
                    if (geo == null) continue;
                    XYZ normal = geo.Value.normal, origin = geo.Value.origin;
                    try
                    {
                        if (Math.Abs(normal.DotProduct(right)) > 0.99) across.Add(alongRight(origin));
                        else if (Math.Abs(normal.DotProduct(up)) > 0.99) upward.Add(alongUp(origin));
                    }
                    catch (Exception)
                    {
                    }
                }
            }
            var e = DimensionSectionLogic.ExtentFromPlanes(box, across, upward);
            double minR = e.minR, maxR = e.maxR, minU = e.minU, maxU = e.maxU;
            string howR = e.howR, howU = e.howU;
            if (howR == "planes" && howU == "planes") return (minR, maxR, minU, maxU, howR, howU);

            (double lo, double hi)? Probe(string[] axes, Line line, Func<XYZ, double> along)
            {
                foreach (string axis in axes)
                {
                    Dictionary<long, NamedPlane> found = NamedPlanes(chamber, axis);
                    if (found.Count < 2) continue;
                    List<NamedPlane> planes = Py.Sorted(found.Keys).Select(n => found[n]).ToList();
                    foreach (List<NamedPlane> cand in new[]
                             {
                                 planes, new List<NamedPlane> { planes[0], planes[planes.Count - 1] },
                             })
                    {
                        Dimension d;
                        try
                        {
                            var arr = new ReferenceArray();
                            foreach (NamedPlane np in cand) arr.Append(np.Ref);
                            d = Doc.Create.NewDimension(v, line, arr);
                        }
                        catch (Exception)
                        {
                            d = null;
                        }
                        if (d == null) continue;
                        try
                        {
                            Doc.Regenerate();
                        }
                        catch (Exception)
                        {
                        }
                        List<double> pos = RefPositions(d, along);
                        try
                        {
                            Doc.Delete(d.Id);
                        }
                        catch (Exception)
                        {
                        }
                        if (pos.Count >= 2) return (pos.Min(), pos.Max());
                    }
                }
                return null;
            }

            Line hLine, vLine;
            try
            {
                hLine = Line.CreateBound(at(minR - 1.0, minU - 1.0), at(maxR + 1.0, minU - 1.0));
                vLine = Line.CreateBound(at(maxR + 1.0, minU - 1.0), at(maxR + 1.0, maxU + 1.0));
            }
            catch (Exception)
            {
                return (minR, maxR, minU, maxU, howR, howU);
            }
            if (howR != "planes")
            {
                var h = Probe(new[] { "x", "y" }, hLine, alongRight);
                if (h != null)
                {
                    minR = h.Value.lo;
                    maxR = h.Value.hi;
                    howR = "probe";
                }
            }
            if (howU != "planes")
            {
                var u = Probe(new[] { "z" }, vLine, alongUp);
                if (u != null)
                {
                    minU = u.Value.lo;
                    maxU = u.Value.hi;
                    howU = "probe";
                }
            }
            return (minR, maxR, minU, maxU, howR, howU);
        }

        private static int ViewScale(View v)
        {
            try
            {
                int s = v.Scale;
                return s != 0 ? s : 1;
            }
            catch (Exception)
            {
                return 1;
            }
        }

        // Where a dimension's references sit along an axis, read back from its
        // own segments (geometric order). [] when it cannot be read.
        private static List<double> RefPositions(Dimension d, Func<XYZ, double> along)
        {
            try
            {
                var crv = (Line)d.Curve;
                XYZ dv = crv.Direction;
                var lineDir = (dv.X, dv.Y, dv.Z);
                var origins = new List<(double x, double y, double z)>();
                var values = new List<double?>();
                if (d.NumberOfSegments > 1)
                {
                    foreach (DimensionSegment seg in d.Segments)
                    {
                        XYZ o = seg.Origin;
                        origins.Add((o.X, o.Y, o.Z));
                        values.Add(seg.Value);
                    }
                }
                else
                {
                    XYZ o = d.Origin;
                    origins.Add((o.X, o.Y, o.Z));
                    values.Add(d.Value);
                }
                // pyMEP hands along_right / along_up (which read pt.X) the 3-tuples
                // here: an AttributeError the except below swallows, so this always
                // returns [] - kept, so 'inside the outline' and the probe never act.
                Func<(double x, double y, double z), double> alongTuple = t =>
                {
                    throw new MissingMemberException("'tuple' object has no attribute 'X'");
                };
                return ChamberSections.PositionsFromSegments(origins, values, lineDir, alongTuple);
            }
            catch (Exception)
            {
                return new List<double>();
            }
        }
    }
}
