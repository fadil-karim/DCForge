using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using L = DCAccelerate.Lib.ChamberPlansLogic;

namespace DCAccelerate.Commands
{
    // Chamber Plans: the element helpers (script section "Helpers").
    public sealed partial class ChamberPlansCommand
    {
        // The chamber's INSTANCE "Mark": the built-in one first, then any
        // instance parameter literally named Mark. Blank -> null (never an Id).
        internal static string GetMark(Element inst)
        {
            Parameter p = null;
            try { p = inst.get_Parameter(BuiltInParameter.ALL_MODEL_MARK); }
            catch (Exception) { p = null; }
            if (p == null)
            {
                try { p = inst.LookupParameter("Mark"); }
                catch (Exception) { p = null; }
            }
            if (p == null) return null;
            for (int i = 0; i < 2; i++)
            {
                string v;
                try { v = i == 0 ? p.AsString() : p.AsValueString(); }
                catch (Exception) { v = null; }
                if (!string.IsNullOrEmpty(v) && Py.Strip(v).Length > 0) return Py.Strip(v);
            }
            return null;
        }

        internal static string ElemName(Element elem)
        {
            // e.Name and Element.Name.GetValue(e) are the same property in C#
            try
            {
                string n = elem.Name;
                if (!string.IsNullOrEmpty(n)) return n;
            }
            catch (Exception) { }
            foreach (BuiltInParameter bip in new[] { BuiltInParameter.ALL_MODEL_TYPE_NAME,
                                                     BuiltInParameter.SYMBOL_NAME_PARAM })
            {
                try
                {
                    Parameter p = elem.get_Parameter(bip);
                    if (p != null)
                    {
                        string v = p.AsString();
                        if (!string.IsNullOrEmpty(v)) return v;
                    }
                }
                catch (Exception) { }
            }
            return "?";
        }

        private static string TypeLabel(Element sym)
        {
            string fam;
            try { fam = ((FamilySymbol)sym).Family.Name; }
            catch (Exception) { fam = "?"; }
            return Py.Fmt("{0} : {1}", fam, ElemName(sym));
        }

        private static XYZ LocPoint(Element el)
        {
            try
            {
                var loc = el.Location as LocationPoint;
                return loc != null ? loc.Point : null;
            }
            catch (Exception) { return null; }     // hasattr() swallows a failing getter
        }

        private static (XYZ pt, double angle)? ChamberPose(Element inst)
        {
            var loc = inst.Location as LocationPoint;
            XYZ pt = LocPoint(inst);
            if (loc == null || pt == null) return null;
            double ang;
            try { ang = loc.Rotation; }
            catch (Exception) { ang = 0.0; }
            return (pt, ang);
        }

        private XYZ WorldCentre(Element inst)
        {
            BoundingBoxXYZ bb;
            try { bb = inst.get_BoundingBox(_view); }
            catch (Exception) { bb = null; }
            if (bb == null)
            {
                try { bb = inst.get_BoundingBox(null); }
                catch (Exception) { bb = null; }
            }
            if (bb == null)
            {
                XYZ p = LocPoint(inst);
                if (p != null) return new XYZ(p.X, p.Y, p.Z);
                return null;
            }
            return new XYZ((bb.Min.X + bb.Max.X) * 0.5,
                           (bb.Min.Y + bb.Max.Y) * 0.5,
                           (bb.Min.Z + bb.Max.Z) * 0.5);
        }

        private static (double, double, double, double)? PlanBox(BoundingBoxXYZ bb)
        {
            if (bb == null) return null;
            return (bb.Min.X, bb.Min.Y, bb.Max.X, bb.Max.Y);
        }

        // Half-size of the chamber footprint along its LOCAL X and Y, from its
        // world bounding box projected into the chamber frame (a slight
        // over-estimate for a rotated chamber). ~0.5 m each when unreadable.
        private (double, double) ChamberPlanHalfspan(Element inst, double angle)
        {
            BoundingBoxXYZ bb;
            try { bb = inst.get_BoundingBox(null); }
            catch (Exception) { bb = null; }
            XYZ centre = WorldCentre(inst);
            return L.ChamberPlanHalfspan(PlanBox(bb), centre == null ? ((double, double)?)null : (centre.X, centre.Y),
                                         angle);
        }

        // A LENGTH parameter by name - instance first, then its type. Null when
        // absent, not a length, or not positive.
        private double? ParamLenFt(Element inst, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var holders = new List<Element> { inst };
            try { holders.Add(Doc.GetElement(inst.GetTypeId())); }
            catch (Exception) { }
            foreach (Element holder in holders)
            {
                if (holder == null) continue;
                Parameter p;
                try { p = holder.LookupParameter(name); }
                catch (Exception) { p = null; }
                if (p == null) continue;
                double v;
                try
                {
                    if (p.StorageType != StorageType.Double || !p.HasValue) continue;
                    v = p.AsDouble();
                }
                catch (Exception) { continue; }
                if (v > 0) return v;
            }
            return null;
        }

        // World centre of a scope box from its bounding box (model coords).
        private static XYZ ScopeboxCentre(Element sb)
        {
            BoundingBoxXYZ bb;
            try { bb = sb.get_BoundingBox(null); }
            catch (Exception) { bb = null; }
            if (bb == null) return null;
            return new XYZ((bb.Min.X + bb.Max.X) * 0.5,
                           (bb.Min.Y + bb.Max.Y) * 0.5,
                           (bb.Min.Z + bb.Max.Z) * 0.5);
        }

        // The seed box's own plan rotation folded to (-45, 45] degrees, read
        // from its edge lines; null when the geometry can't be read. Which of
        // its edges is 'up' cannot be told from geometry, so a seed drawn
        // upright is assumed and only this residual skew is taken out.
        private static double? ScopeboxPlanAngle(Element sb)
        {
            GeometryElement geo;
            try { geo = sb.get_Geometry(new Options()); }
            catch (Exception) { return null; }
            if (geo == null) return null;
            try
            {
                foreach (GeometryObject g in geo)
                {
                    XYZ p0, p1;
                    try
                    {
                        var c = (Curve)g;
                        p0 = c.GetEndPoint(0);
                        p1 = c.GetEndPoint(1);
                    }
                    catch (Exception) { continue; }
                    double? a = L.EdgePlanAngle(p1.X - p0.X, p1.Y - p0.Y, p1.Z - p0.Z);
                    if (a == null) continue;
                    return a;
                }
            }
            catch (Exception) { return null; }
            return null;
        }

        // (bottom, top) Z of an element's model bounding box, or (null, null).
        private static (double? bottom, double? top) ZRange(Element el)
        {
            BoundingBoxXYZ bb;
            try { bb = el.get_BoundingBox(null); }
            catch (Exception) { bb = null; }
            if (bb == null) return (null, null);
            return (bb.Min.Z, bb.Max.Z);
        }

        // Absolute Z of the plan's cut plane (view range), or null.
        private double? CutPlaneZ(View v)
        {
            try
            {
                PlanViewRange vr = ((ViewPlan)v).GetViewRange();
                double off = vr.GetOffset(PlanViewPlane.CutPlane);
                Level lvl;
                try { lvl = Doc.GetElement(vr.GetLevelId(PlanViewPlane.CutPlane)) as Level; }
                catch (Exception) { lvl = null; }
                if (lvl == null) lvl = v.GenLevel;
                if (lvl == null) return null;
                return lvl.ProjectElevation + off;
            }
            catch (Exception) { return null; }
        }

        // Vertical move for a box of `height` whose bottom is at `bottomNow`,
        // and a note. (0, note) when the cut plane is unknown.
        private (double dz, string note) Drop(double? bottomNow, double? height, double? chamberBottom)
        {
            return L.Drop(_cutZ, bottomNow, height, chamberBottom);
        }

        // Rotation from Project North to True North (radians, anticlockwise).
        private double TrueNorthAngle()
        {
            try { return Doc.ActiveProjectLocation.GetProjectPosition(XYZ.Zero).Angle; }
            catch (Exception) { return 0.0; }
        }

        // True when the plan is set to True North (Orientation parameter).
        private static bool PlanTrueNorth(View v)
        {
            try
            {
                Parameter p = v.get_Parameter(BuiltInParameter.PLAN_VIEW_NORTH);
                return p != null && p.AsInteger() == 1;
            }
            catch (Exception) { return false; }
        }

        // True when the scope box's plan footprint (its world AABB, so a
        // rotated box is judged generously) contains the point. Null when the
        // box has no readable bounding box.
        private static bool? BoxOverPoint(Element sb, XYZ pt)
        {
            BoundingBoxXYZ bb;
            try { bb = sb.get_BoundingBox(null); }
            catch (Exception) { bb = null; }
            return L.BoxOverPoint(PlanBox(bb), pt == null ? ((double, double)?)null : (pt.X, pt.Y));
        }

        private static bool ValidId(ElementId eid)
        {
            return eid != null && eid != ElementId.InvalidElementId;
        }

        // What sort of plan the active view is. Callouts, dependents and
        // assembly views cannot carry a scope box - nor can their duplicates.
        private static string SourceKind(View v)
        {
            try { if (v.IsCallout) return "callout"; }
            catch (Exception) { }
            try
            {
                Parameter p = v.get_Parameter(BuiltInParameter.SECTION_PARENT_VIEW_NAME);
                if (p != null && Py.Strip(p.AsString() ?? "").Length > 0) return "callout";
            }
            catch (Exception) { }
            try { if (ValidId(v.GetPrimaryViewId())) return "dependent view"; }
            catch (Exception) { }
            try { if (v.IsAssemblyView) return "assembly view"; }
            catch (Exception) { }
            return "plain plan";
        }

        // Why a view might not take a scope box, for the report.
        private string DiagView(View v)
        {
            var bits = new List<string> { SourceKind(v) };
            try
            {
                ElementId tid = v.ViewTemplateId;
                if (ValidId(tid)) bits.Add(Py.Fmt("template '{0}'", ElemName(Doc.GetElement(tid))));
            }
            catch (Exception) { }
            try
            {
                Parameter p = v.get_Parameter(BuiltInParameter.VIEWER_VOLUME_OF_INTEREST_CROP);
                if (p != null)
                {
                    ElementId eid = p.AsElementId();
                    if (ValidId(eid))
                        bits.Add(Py.Fmt("scope box '{0}' already on it", ElemName(Doc.GetElement(eid))));
                }
            }
            catch (Exception) { }
            try { bits.Add(Py.Fmt("crop {0}", v.CropBoxActive ? "on" : "off")); }
            catch (Exception) { }
            return string.Join(", ", bits);
        }

        private static Parameter ScopeParam(View v)
        {
            try { return v.get_Parameter(BuiltInParameter.VIEWER_VOLUME_OF_INTEREST_CROP); }
            catch (Exception) { return null; }
        }

        // One attempt. Null on success, else a short reason. "read-only" is
        // special-cased by the caller.
        private static string TrySetBox(View v, Element sb)
        {
            Parameter p = ScopeParam(v);
            if (p == null) return "the view has no Scope Box parameter";
            if (p.IsReadOnly) return "read-only";
            bool done;
            try { done = p.Set(sb.Id); }
            catch (Exception ex) { return Py.Fmt("Revit refused the scope box: {0}", ex.Message); }
            if (!done)
                return "Revit refused the scope box - it is probably not visible in " +
                       "this plan (its vertical extent misses the view's level / " +
                       "cut plane)";
            try
            {
                ElementId got = p.AsElementId();
                if (!ValidId(got) || RevitUtil.IdValue(got) != RevitUtil.IdValue(sb.Id))
                    return "the view did not keep the scope box";
            }
            catch (Exception) { }
            return null;
        }

        // Attach the scope box to the view and CHECK it took. Returns (ok, note)
        // - the note says which extra step was needed, or why it failed.
        // Revit's Set returns False (no exception) when a box can't be applied,
        // and reports the parameter read-only on views that can't carry one.
        private (bool ok, string note) ApplyScopeBox(View v, Element sb)
        {
            string why = TrySetBox(v, sb);
            if (why == null) return (true, "");
            if (why == "read-only")
            {
                try { Doc.Regenerate(); }
                catch (Exception) { }
                why = TrySetBox(v, sb);
                if (why == null) return (true, "after regenerate");
            }
            if (why == "read-only")
            {
                // A view template can lock parameters: detach, set, re-attach.
                ElementId tid;
                try { tid = v.ViewTemplateId; }
                catch (Exception) { tid = null; }
                if (ValidId(tid))
                {
                    string why2;
                    try
                    {
                        v.ViewTemplateId = ElementId.InvalidElementId;
                        why2 = TrySetBox(v, sb);
                    }
                    catch (Exception ex)
                    {
                        why2 = Py.Fmt("detaching the template failed: {0}", ex.Message);
                    }
                    try { v.ViewTemplateId = tid; }
                    catch (Exception) { }
                    if (why2 == null)
                    {
                        Parameter p = ScopeParam(v);
                        ElementId got;
                        try { got = p != null ? p.AsElementId() : null; }
                        catch (Exception) { got = null; }
                        if (ValidId(got) && RevitUtil.IdValue(got) == RevitUtil.IdValue(sb.Id))
                            return (true, "template detached and re-applied");
                        why = "the view template resets the scope box";
                    }
                    else
                    {
                        why = why2;
                    }
                }
            }
            if (why == "read-only")
                why = Py.Fmt("the Scope Box parameter is read-only on this view ({0})", DiagView(v));
            return (false, why);
        }

        // Move an element onto a workset. Returns an error text, or null.
        private static string SetWorkset(Element el, WorksetId wsId)
        {
            if (wsId == null) return null;
            try
            {
                Parameter p = el.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM);
                if (p == null || p.IsReadOnly) return "workset parameter not editable";
                p.Set((int)RevitUtil.IdValue(wsId));
            }
            catch (Exception ex)
            {
                return Py.Fmt("workset not set: {0}", ex.Message);
            }
            return null;
        }

        private List<FamilyInstance> SelectedFamilyInstances()
        {
            var outList = new List<FamilyInstance>();
            ICollection<ElementId> ids;
            try { ids = UiDoc.Selection.GetElementIds(); }
            catch (Exception) { ids = new List<ElementId>(); }
            foreach (ElementId eid in ids)
            {
                var el = Doc.GetElement(eid) as FamilyInstance;
                if (el == null) continue;
                if (LocPoint(el) != null) outList.Add(el);
            }
            return outList;
        }
    }
}
