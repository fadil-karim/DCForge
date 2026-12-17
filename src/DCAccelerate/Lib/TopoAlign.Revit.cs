using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    // Revit half of lib/pymep_topo_align.py (the numbers live in src/DCAccelerate.Core/Lib/TopoAlign.cs)
    public static partial class TopoAlign
    {
        private static void Say(Action<string> log, string m)
        {
            if (log != null) log(m);
        }

        /// <summary>True for the element kinds Align to Topo can project onto.</summary>
        public static bool IsSurfaceElement(Element el)
        {
            if (el == null) return false;
            if (el is Floor) return true;
            if (el is TopographySurface) return true;
#if REVIT2024_OR_GREATER
            if (el is Toposolid) return true;       // pre-2024 Revit has no Toposolid class
#endif
            return false;
        }

        /// <summary>
        /// (label, symbol id, count) for every placed family type whose
        /// instances can take a level offset, sorted by label. The picker
        /// adds the count to the label: 'Family : Type   (N placed)'.
        /// </summary>
        public static List<(string label, ElementId symbolId, int count)> ListLeveledFamilyTypes(Document doc)
        {
            var order = new List<long>();       // the type keys as they are first met
            var groups = new Dictionary<long, (string label, ElementId symbolId, int count)>();
            foreach (Element e in new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)))
            {
                try
                {
                    var inst = (FamilyInstance)e;
                    if (!(inst.Location is LocationPoint)) continue;
                    FamilySymbol sym = inst.Symbol;
                    long key = RevitUtil.IdValue(sym.Id);
                    if (!groups.ContainsKey(key))
                    {
                        groups[key] = (TypeLabel(sym.Family.Name, RevitUtil.SafeName(sym)), sym.Id, 0);
                        order.Add(key);
                    }
                    (string label, ElementId symbolId, int count) g = groups[key];
                    groups[key] = (g.label, g.symbolId, g.count + 1);
                }
                catch (Exception)
                {
                    continue;
                }
            }
            // IronPython walked its dict in hash order here; the rows are then sorted by
            // label anyway, so the order only showed between two labels that differ in
            // case alone - those now keep the order the model lists them in.
            var @out = new List<(string label, ElementId symbolId, int count)>();
            foreach (long key in order) @out.Add(groups[key]);
            SortTypes(@out);
            return @out;
        }

        /// <summary>
        /// A non-template 3D view for the ReferenceIntersector (the default
        /// {3D} view preferred).
        /// </summary>
        private static View3D Get3dView(Document doc)
        {
            View3D fallback = null;
            foreach (Element e in new FilteredElementCollector(doc).OfClass(typeof(View3D)))
            {
                try
                {
                    var v = (View3D)e;
                    if (v.IsTemplate || v.IsPerspective) continue;
                    if (v.Name.StartsWith("{3D", StringComparison.Ordinal)) return v;
                    if (fallback == null) fallback = v;
                }
                catch (Exception)
                {
                    continue;
                }
            }
            return fallback;
        }

        /// <summary>
        /// Z (internal ft) of the topmost target surface at plan point
        /// (x, y), or null when the vertical ray misses every target.
        /// </summary>
        private static double? TopZ(Document doc, double targetsBboxTop, ReferenceIntersector intersector, double x, double y)
        {
            var origin = new XYZ(x, y, targetsBboxTop);
            ReferenceWithContext hit = intersector.FindNearest(origin, new XYZ(0, 0, -1));
            if (hit == null) return null;
            try
            {
                return hit.GetReference().GlobalPoint.Z;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Set each instance's level offset so it sits on the surfaces' top.
        ///
        /// symbolIds:  FamilySymbol ElementIds (chosen types).
        /// surfaceIds: target ElementIds (Toposolid / Topo / Floor).
        /// Returns (adjusted, missed, skipped, unchanged):
        ///   adjusted  - offset written,
        ///   missed    - instance XY not above any chosen surface,
        ///   skipped   - no location point / host level / writable offset param,
        ///   unchanged - already within 0.5 mm of the surface.
        /// </summary>
        public static (int adjusted, int missed, int skipped, int unchanged) AlignInstancesToSurfaces(
            Document doc, IEnumerable<ElementId> symbolIds, IEnumerable<ElementId> surfaceIds, Action<string> log = null)
        {
            var symKeys = new HashSet<long>();
            foreach (ElementId s in symbolIds) symKeys.Add(RevitUtil.IdValue(s));

            var instances = new List<FamilyInstance>();
            foreach (Element e in new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)))
            {
                try
                {
                    var inst = (FamilyInstance)e;
                    if (symKeys.Contains(RevitUtil.IdValue(inst.Symbol.Id))) instances.Add(inst);
                }
                catch (Exception)
                {
                    continue;
                }
            }
            if (instances.Count == 0) throw new ValueError("No placed instances of the chosen types.");

            View3D view3d = Get3dView(doc);
            if (view3d == null)
                throw new ValueError(
                    "No non-template 3D view in this model - open/create the " +
                    "default {3D} view once and re-run (the surface projection " +
                    "needs it).");

            var idList = new List<ElementId>();
            double? top = null;
            foreach (ElementId sid in surfaceIds)
            {
                idList.Add(sid);
                try
                {
                    BoundingBoxXYZ bb = doc.GetElement(sid).get_BoundingBox(null);
                    if (bb != null) top = HigherTop(top, bb.Max.Z);
                }
                catch (Exception) { }
            }
            double rayTop = RayTop(top);        // well above every target

            var intersector = new ReferenceIntersector(idList, FindReferenceTarget.Face, view3d);

            int adjusted = 0;
            int missed = 0;
            int skipped = 0;
            int unchanged = 0;

            using (var t = new Transaction(doc, "Align to Topo"))
            {
                t.Start();
                foreach (FamilyInstance inst in instances)
                {
                    using (var sub = new SubTransaction(doc))
                    {
                        try
                        {
                            var loc = inst.Location as LocationPoint;
                            if (loc == null)
                            {
                                skipped += 1;
                                continue;
                            }
                            XYZ p = loc.Point;

                            Element level = null;
                            if (inst.LevelId != null && inst.LevelId != ElementId.InvalidElementId)
                                level = doc.GetElement(inst.LevelId);
                            if (level == null)
                            {
                                Parameter lp = inst.get_Parameter(BuiltInParameter.FAMILY_LEVEL_PARAM);
                                if (lp != null) level = doc.GetElement(lp.AsElementId());
                            }
                            if (level == null)
                            {
                                skipped += 1;
                                continue;
                            }

                            double? z = TopZ(doc, rayTop, intersector, p.X, p.Y);
                            if (z == null)
                            {
                                missed += 1;
                                continue;
                            }

                            double offset = LevelOffset(z.Value, ((Level)level).Elevation);
                            Parameter op = null;
                            foreach (BuiltInParameter bip in new[] { BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM,
                                                                     BuiltInParameter.INSTANCE_ELEVATION_PARAM })
                            {
                                Parameter cand = inst.get_Parameter(bip);
                                if (cand != null && !cand.IsReadOnly)
                                {
                                    op = cand;
                                    break;
                                }
                            }
                            if (op == null)
                            {
                                skipped += 1;
                                continue;
                            }

                            if (WithinTol(op.AsDouble(), offset))
                            {
                                unchanged += 1;
                                continue;
                            }

                            sub.Start();
                            op.Set(offset);
                            sub.Commit();
                            adjusted += 1;
                        }
                        catch (Exception)
                        {
                            try { sub.RollBack(); }
                            catch (Exception) { }
                            skipped += 1;
                        }
                    }
                }
                t.Commit();
            }

            Say(log, Py.Fmt("Adjusted **{}**, already on surface {}, no surface under " +
                            "XY {}, skipped {}.", adjusted, unchanged, missed,
                            skipped));
            return (adjusted, missed, skipped, unchanged);
        }

        /// <summary>
        /// Move every slab-shape sub-element point of <paramref name="floor"/>
        /// so it sits on the chosen surfaces' TOP at that plan position
        /// (vertical ray from above, nearest hit wins). Any previous shape
        /// edits are reset first, so each point gets exactly one move from
        /// the flat plane - which makes the ModifySubElement offset
        /// unambiguous. Points whose vertical ray misses every surface stay
        /// on the flat plane and are reported.
        ///
        /// Returns (moved, missed, total points).
        /// </summary>
        public static (int moved, int missed, int total) DrapeFloorToSurfaces(
            Document doc, Floor floor, IEnumerable<ElementId> surfaceIds, Action<string> log = null)
        {
            View3D view3d = Get3dView(doc);
            if (view3d == null)
                throw new RuntimeError(
                    "No usable (non-template) 3D view for the projection - open " +
                    "the default {3D} view once and re-run.");

            var idList = new List<ElementId>();
            double? top = null;
            foreach (ElementId sid in surfaceIds)
            {
                idList.Add(sid);
                try
                {
                    BoundingBoxXYZ bb = doc.GetElement(sid).get_BoundingBox(null);
                    if (bb != null) top = HigherTop(top, bb.Max.Z);
                }
                catch (Exception) { }
            }
            if (top == null)
                throw new RuntimeError("Could not read a bounding box off the picked " +
                                       "surface - is it hidden or empty?");
            double shootFrom = ShootFrom(top.Value);
            var intersector = new ReferenceIntersector(idList, FindReferenceTarget.Face,
                                                       view3d);

            // Revit 2024+ has GetSlabShapeEditor(); older builds the property.
            SlabShapeEditor editor = null;
#if REVIT2024_OR_GREATER
            try
            {
                editor = floor.GetSlabShapeEditor();
            }
            catch (Exception)
            {
                editor = null;
            }
#endif
#if !REVIT2026_OR_GREATER
            if (editor == null)
            {
                try
                {
#pragma warning disable CS0618      // the property is obsolete from Revit 2024 and gone in 2026
                    editor = floor.SlabShapeEditor;
#pragma warning restore CS0618
                }
                catch (Exception)
                {
                    editor = null;
                }
            }
#endif
            if (editor == null)
                throw new RuntimeError(
                    "This floor exposes no slab shape editor (sloped-by-arrow " +
                    "and some in-place floors cannot be shape edited).");

            int moved = 0;
            int missed = 0;
            int total = 0;
            using (var t = new Transaction(doc, "Drape floor to topo"))
            {
                t.Start();
                try
                {
                    // ResetSlabShape FIRST: it clears prior edits AND disables shape
                    // editing (wiping the vertices), so Enable() must come AFTER it -
                    // the other way round reads back zero points.
                    try
                    {
                        editor.ResetSlabShape();
                    }
                    catch (Exception) { }       // never shape-edited yet - nothing to reset
                    try
                    {
                        if (!editor.IsEnabled) editor.Enable();
                    }
                    catch (Exception) { }
                    try
                    {
                        doc.Regenerate();
                    }
                    catch (Exception) { }

                    var verts = new List<SlabShapeVertex>();
                    foreach (SlabShapeVertex v in editor.SlabShapeVertices) verts.Add(v);
                    if (verts.Count == 0)
                    {
                        // some builds surface the vertices only after another
                        // enable + regenerate round
                        try
                        {
                            editor.Enable();
                            doc.Regenerate();
                        }
                        catch (Exception) { }
                        verts = new List<SlabShapeVertex>();
                        foreach (SlabShapeVertex v in editor.SlabShapeVertices) verts.Add(v);
                    }
                    total = verts.Count;
                    if (total == 0)
                        throw new RuntimeError(
                            "The floor has no slab-shape points even after enabling " +
                            "shape editing. Floors sloped by a SLOPE ARROW (and some " +
                            "in-place / curved floors) cannot be shape edited - " +
                            "remove the slope arrow and re-run.");

                    // read every target FIRST, then modify - keeps the ray casting
                    // independent of the floor deforming under the loop
                    var plan = new List<(SlabShapeVertex v, XYZ p, double? z)>();
                    foreach (SlabShapeVertex v in verts)
                    {
                        XYZ p = v.Position;
                        plan.Add((v, p, TopZ(doc, shootFrom, intersector,
                                             p.X, p.Y)));
                    }
                    foreach ((SlabShapeVertex v, XYZ p, double? z) in plan)
                    {
                        if (z == null)
                        {
                            missed += 1;
                            continue;
                        }
                        try
                        {
                            editor.ModifySubElement(v, z.Value - p.Z);
                            moved += 1;
                        }
                        catch (Exception)
                        {
                            missed += 1;
                        }
                    }
                    t.Commit();
                }
                catch (Exception)
                {
                    t.RollBack();
                    throw;
                }
            }
            Say(log, Py.Fmt("Slab shape: **{}** point(s) moved onto the surface, {} " +
                            "missed (no surface below/above that XY), {} total.",
                            moved, missed, total));
            return (moved, missed, total);
        }
    }
}
