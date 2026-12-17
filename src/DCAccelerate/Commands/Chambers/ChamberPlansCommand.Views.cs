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
    // Chamber Plans: the plan-view makers (script section 4) - a duplicate of
    // the active plan, or a fresh plan on its level. Both get the box applied
    // (or the crop set) and CHECKED; the caller tries the other when one
    // cannot take it.
    public sealed partial class ChamberPlansCommand
    {
        private (View nv, string err) DuplicatePlan()
        {
            View nv;
            try
            {
                ElementId newId = _view.Duplicate(ViewDuplicateOption.Duplicate);
                nv = Doc.GetElement(newId) as View;
            }
            catch (Exception ex)
            {
                return (null, Py.Fmt("duplicate failed: {0}", ex.Message));
            }
            if (nv == null) return (null, "duplicate returned nothing");
            return (nv, "");
        }

        private (View nv, string err) FreshPlan()
        {
            if (_view.ViewType == ViewType.AreaPlan) return (null, "area plans cannot be created fresh");
            if (SrcLevel == null) return (null, "the active view has no level to create a plan on");
            var candidates = new List<ElementId>();
            ViewFamily? fam = null;
            try
            {
                var own = (ViewFamilyType)Doc.GetElement(_view.GetTypeId());
                fam = own.ViewFamily;
                candidates.Add(own.Id);
            }
            catch (Exception) { }
            if (fam != null)
            {
                foreach (ElementId vid in Py.Get(_planVftByFamily, fam.Value, new List<ElementId>()))
                    if (!candidates.Contains(vid)) candidates.Add(vid);
            }
            // A detail callout has no plan family type of its own: fall back to
            // any Floor Plan type so a plan can still be made on the level.
            foreach (ElementId vid in Py.Get(_planVftByFamily, ViewFamily.FloorPlan, new List<ElementId>()))
                if (!candidates.Contains(vid)) candidates.Add(vid);
            string last = "no plan view family type found";
            foreach (ElementId vid in candidates)
            {
                ViewPlan nv;
                try { nv = ViewPlan.Create(Doc, vid, SrcLevel.Id); }
                catch (Exception ex)
                {
                    last = Py.Fmt("ViewPlan.Create failed: {0}", ex.Message);
                    continue;
                }
                if (nv == null) continue;
                // The plan's look: the chosen template, or the active plan's own
                // template, else its scale and detail level.
                try
                {
                    ElementId tid = null;
                    if (_tmplMode == "named") tid = _tmplId;
                    else if (_tmplMode == "active") tid = _view.ViewTemplateId;
                    if (ValidId(tid))
                    {
                        nv.ViewTemplateId = tid;
                    }
                    else
                    {
                        try { nv.Scale = _view.Scale; }
                        catch (Exception) { }
                        try { nv.DetailLevel = _view.DetailLevel; }
                        catch (Exception) { }
                    }
                }
                catch (Exception) { }
                // Same north (Project / True) as the active plan, unless locked.
                try
                {
                    Parameter srcP = _view.get_Parameter(BuiltInParameter.PLAN_VIEW_NORTH);
                    Parameter dstP = nv.get_Parameter(BuiltInParameter.PLAN_VIEW_NORTH);
                    if (srcP != null && dstP != null && !dstP.IsReadOnly) dstP.Set(srcP.AsInteger());
                }
                catch (Exception) { }
                return (nv, "");
            }
            return (null, last);
        }

        private void DeleteQuietly(Element el, string name = null)
        {
            try { Doc.Delete(el.Id); }
            catch (Exception) { }
            if (!string.IsNullOrEmpty(name)) ViewNames.Remove(name);
        }

        // Take any inherited scope box off a view (a crop can't be set while
        // one is applied). Returns an error text, or null.
        private static string ClearScopeBox(View v)
        {
            Parameter p = ScopeParam(v);
            if (p == null) return null;
            try
            {
                ElementId eid = p.AsElementId();
                if (!ValidId(eid)) return null;
                if (p.IsReadOnly) return "the inherited scope box is locked on this view";
                p.Set(ElementId.InvalidElementId);
            }
            catch (Exception ex)
            {
                return Py.Fmt("could not take the inherited scope box off: {0}", ex.Message);
            }
            return null;
        }

        // The view's crop region element, found as the one element that appears
        // when the crop is shown. (Revit exposes no direct handle to it.)
        private ElementId CropElementId(View v)
        {
            try
            {
                bool was = v.CropBoxVisible;
                v.CropBoxVisible = false;
                Doc.Regenerate();
                var before = new HashSet<long>(new FilteredElementCollector(Doc, v.Id).ToElementIds()
                                                   .Select(RevitUtil.IdValue));
                v.CropBoxVisible = true;
                Doc.Regenerate();
                var after = new HashSet<long>(new FilteredElementCollector(Doc, v.Id).ToElementIds()
                                                  .Select(RevitUtil.IdValue));
                v.CropBoxVisible = was;
                after.ExceptWith(before);
                if (after.Count == 1) return RevitUtil.MakeId(after.First());
            }
            catch (Exception) { }
            return null;
        }

        // Crop the plan to half_a x half_b about the chamber centre, its X axis
        // turned to phi (a turned crop region turns the plan view with it).
        // For a plan view Revit ignores the transform on an assigned crop box
        // and reads its extents in the view's OWN frame, so: 1) set the extents
        // in that frame around the chamber, then 2) rotate the crop region
        // element about the chamber by the difference between phi and the
        // frame's current X direction. Returns an error text, or null.
        private string SetCrop(View v, XYZ centre, double phi, double halfA, double halfB)
        {
            Transform frame;
            double z0, z1;
            try
            {
                v.CropBoxActive = true;
                BoundingBoxXYZ old = v.CropBox;
                frame = old.Transform;
                z0 = old.Min.Z;
                z1 = old.Max.Z;
            }
            catch (Exception ex)
            {
                return Py.Fmt("could not read the crop: {0}", ex.Message);
            }
            XYZ c;
            try { c = frame.Inverse.OfPoint(centre); }
            catch (Exception ex) { return Py.Fmt("could not place the crop: {0}", ex.Message); }
            var box = new BoundingBoxXYZ();
            box.Transform = frame;
            box.Min = new XYZ(c.X - halfA, c.Y - halfB, z0);
            box.Max = new XYZ(c.X + halfA, c.Y + halfB, z1);
            try
            {
                v.CropBox = box;
                v.CropBoxVisible = true;
            }
            catch (Exception ex)
            {
                return Py.Fmt("Revit refused the crop: {0}", ex.Message);
            }
            try
            {
                BoundingBoxXYZ got = v.CropBox;
                double gw = got.Max.X - got.Min.X;
                double gh = got.Max.Y - got.Min.Y;
                string bad = L.CropMismatch(gw, gh, halfA, halfB);
                if (bad != null) return bad;
            }
            catch (Exception) { }
            // 2) turn the crop region so its X axis lies at phi.
            double turn;
            try
            {
                XYZ bx = frame.BasisX;
                turn = L.CropTurn(phi, bx.X, bx.Y);
            }
            catch (Exception)
            {
                turn = L.CropTurn(phi, 1.0, 0.0);      // current = 0.0 (atan2(0, 1))
            }
            if (Math.Abs(turn) > 1.0e-6)
            {
                ElementId cropId = CropElementId(v);
                if (cropId == null)
                    return "crop set but not turned - the crop region element " +
                           "could not be found";
                try
                {
                    Line axis = Line.CreateBound(new XYZ(centre.X, centre.Y, centre.Z),
                                                 new XYZ(centre.X, centre.Y, centre.Z + 1.0));
                    ElementTransformUtils.RotateElement(Doc, cropId, axis, turn);
                }
                catch (Exception ex)
                {
                    return Py.Fmt("crop set but not turned: {0}", ex.Message);
                }
            }
            return null;
        }

        private List<(string label, Func<(View nv, string err)> maker)> Makers()
        {
            var methods = new List<(string label, Func<(View nv, string err)> maker)>
            {
                ("fresh plan", FreshPlan), ("duplicate", DuplicatePlan),
            };
            if (!_preferFresh) methods.Reverse();
            return methods;
        }

        // A duplicate inherits the active plan's template; swap it for the
        // chosen one, or take it off, as asked.
        private void DuplicateTemplate(View nv, string name)
        {
            try
            {
                if (_tmplMode == "named") nv.ViewTemplateId = _tmplId;
                else if (_tmplMode == "none") nv.ViewTemplateId = ElementId.InvalidElementId;
            }
            catch (Exception ex)
            {
                _templateNotes.Add((name, Py.Fmt("{0}", ex.Message)));
            }
        }

        // (view, how, phi in degrees, reasons): a named plan view cropped
        // exactly around the chamber, or null with every attempt's reason.
        // half_x / half_y are in the chamber's own frame; the crop turns with
        // the chamber face nearest 'up' on top, swapping the halves when that
        // is a quarter turn away.
        private (View nv, string how, double phiDeg, string reasons) MakePlanCrop(
            string name, XYZ centre, double angle, double halfX, double halfY)
        {
            var (phi, halfA, halfB) = L.CropFrame(angle, _upRef, halfX, halfY);
            var tried = new List<string>();
            foreach (var (label, maker) in Makers())
            {
                var (nv, err) = maker();
                if (nv == null)
                {
                    tried.Add(Py.Fmt("{0}: {1}", label, err));
                    continue;
                }
                try
                {
                    nv.Name = name;
                    ViewNames.Add(name);
                }
                catch (Exception ex)
                {
                    DeleteQuietly(nv);
                    tried.Add(Py.Fmt("{0}: rename failed ({1})", label, ex.Message));
                    continue;
                }
                if (label == "duplicate") DuplicateTemplate(nv, name);
                string why = ClearScopeBox(nv) ?? SetCrop(nv, centre, phi, halfA, halfB);
                if (why == null)
                {
                    string how = label;
                    if (label == "fresh plan" && SrcLevel != null)
                        how = Py.Fmt("fresh plan on '{0}'", ElemName(SrcLevel));
                    return (nv, how, Py.Degrees(phi), null);
                }
                DeleteQuietly(nv, name);
                tried.Add(Py.Fmt("{0}: {1}", label, why));
            }
            return (null, "", 0.0, string.Join("; ", tried));
        }

        // (view, how, reasons): a named plan view with the scope box on it, or
        // null with every attempt's reason.
        private (View nv, string how, string reasons) MakePlan(string name, Element sb)
        {
            var tried = new List<string>();
            foreach (var (label, maker) in Makers())
            {
                var (nv, err) = maker();
                if (nv == null)
                {
                    tried.Add(Py.Fmt("{0}: {1}", label, err));
                    continue;
                }
                try
                {
                    nv.Name = name;
                    ViewNames.Add(name);
                }
                catch (Exception ex)
                {
                    DeleteQuietly(nv);
                    tried.Add(Py.Fmt("{0}: rename failed ({1})", label, ex.Message));
                    continue;
                }
                if (label == "duplicate") DuplicateTemplate(nv, name);
                var (ok, note) = ApplyScopeBox(nv, sb);
                if (ok)
                {
                    try
                    {
                        nv.CropBoxActive = true;
                        nv.CropBoxVisible = true;
                    }
                    catch (Exception) { }
                    string how = label;
                    if (label == "fresh plan" && SrcLevel != null)
                        how = Py.Fmt("fresh plan on '{0}'", ElemName(SrcLevel));
                    if (!string.IsNullOrEmpty(note)) how += ", " + note;
                    return (nv, how, "");
                }
                DeleteQuietly(nv, name);
                tried.Add(Py.Fmt("{0}: {1}", label, note));
            }
            return (null, "", string.Join("; ", tried));
        }
    }
}
