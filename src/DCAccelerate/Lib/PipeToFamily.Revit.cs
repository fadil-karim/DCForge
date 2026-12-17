using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    // Revit half of lib/pymep_pipe_to_family.py (the pure geometry and the
    // picker list shaping live in src/DCAccelerate.Core/Lib/PipeToFamily.cs).
    public static partial class PipeToFamily
    {
        /// <summary>
        /// What the button can put a family on top of, in selection order:
        /// anything drawn as a line (pipe, conduit, duct, cable tray) and
        /// any placed family.
        /// </summary>
        public static List<Element> SelectedHosts(Document doc, UIDocument uidoc)
        {
            var output = new List<Element>();
            foreach (ElementId eid in uidoc.Selection.GetElementIds())
            {
                Element el = doc.GetElement(eid);
                if (el is MEPCurve || el is FamilyInstance)
                    output.Add(el);
            }
            return output;
        }

        /// <summary>
        /// A line element's two endpoints as (x, y, z) tuples, or null when
        /// it is not curve-driven (a placed family, say).
        /// </summary>
        public static ((double X, double Y, double Z) a, (double X, double Y, double Z) b)? CurveEnds(Element el)
        {
            try
            {
                var lc = el.Location as LocationCurve;
                if (lc == null) return null;           // el.Location.Curve raised
                Curve crv = lc.Curve;
                XYZ a = crv.GetEndPoint(0), b = crv.GetEndPoint(1);
                return ((a.X, a.Y, a.Z), (b.X, b.Y, b.Z));
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// The point a family should land on, or null when the element gives
        /// up neither a curve nor a box: the higher end of a line element,
        /// or a placed family's own XY at the top of its box.
        /// </summary>
        public static (double X, double Y, double Z)? ElementTop(Element el)
        {
            var ends = CurveEnds(el);
            if (ends != null)
                return TopPoint(ends.Value.a, ends.Value.b);

            BoundingBoxXYZ bb = null;
            try
            {
                bb = el.get_BoundingBox(null);
            }
            catch (Exception)
            {
            }
            XYZ pt = null;
            try
            {
                var lp = el.Location as LocationPoint;
                if (lp != null) pt = lp.Point;
            }
            catch (Exception)
            {
            }
            if (bb == null)
                return pt != null ? (pt.X, pt.Y, pt.Z) : ((double, double, double)?)null;
            double x = pt != null ? pt.X : (bb.Min.X + bb.Max.X) / 2.0;
            double y = pt != null ? pt.Y : (bb.Min.Y + bb.Max.Y) / 2.0;
            return BoxTop(x, y, bb.Min.Z, bb.Max.Z);
        }

        /// <summary>The element's own level id, else the model's first level; null when the model has none.</summary>
        public static ElementId HostLevelId(Document doc, Element el)
        {
            var getters = new Func<ElementId>[]
            {
                // el.ReferenceLevel.Id (an MEPCurve's level; anything else raised)
                () => ((MEPCurve)el).ReferenceLevel.Id,
                () => el.get_Parameter(BuiltInParameter.RBS_START_LEVEL_PARAM).AsElementId(),
                () => el.LevelId,
            };
            foreach (Func<ElementId> getter in getters)
            {
                try
                {
                    ElementId lid = getter();
                    if (lid != null && lid != ElementId.InvalidElementId)
                        return lid;
                }
                catch (Exception)
                {
                    continue;
                }
            }
            foreach (Element lvl in new FilteredElementCollector(doc).OfClass(typeof(Level)))
                return lvl.Id;
            return null;
        }

        /// <summary>
        /// One row per loaded, placeable family type, sorted by category,
        /// family, type. Label is 'Category : Family : Type'; Id the
        /// FamilySymbol's ElementId.
        /// </summary>
        public static List<SymbolRow> SymbolRows(Document doc)
        {
            var rows = new List<SymbolRow>();
            foreach (Element el in new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)))
            {
                var sym = (FamilySymbol)el;
                string cat, fam = "?";
                try
                {
                    Category c = sym.Category;
                    if (c == null)
                        continue;          // system types with no category
                    // only model families can be placed in the model
                    if (c.CategoryType != CategoryType.Model)
                        continue;
                    cat = c.Name;
                }
                catch (Exception)
                {
                    continue;
                }
                try
                {
                    fam = RevitUtil.SafeName(sym.Family);
                }
                catch (Exception)
                {
                }
                string typ = RevitUtil.SafeName(sym);
                rows.Add(new SymbolRow(cat, fam, typ, sym.Id));
            }
            Py.Sort(rows, RowSortKey);
            return rows;
        }

        /// <summary>A family symbol must be active before it can be placed.</summary>
        private static void Activate(Document doc, FamilySymbol sym)
        {
            if (!sym.IsActive)
            {
                sym.Activate();
                doc.Regenerate();
            }
        }

        /// <summary>What PlaceAtTops did (the Python's result dict).</summary>
        public sealed class PlaceResult
        {
            public int Placed;
            public int Deleted;
            public int Failed;
            public List<FamilyInstance> Instances;
        }

        /// <summary>
        /// Place <paramref name="symbolId"/> on top of every element in
        /// <paramref name="hosts"/> - pipes, conduits and placed families
        /// alike - in ONE transaction, optionally deleting those elements
        /// afterwards. Throws with the transaction rolled back - the model
        /// is left untouched.
        /// </summary>
        public static PlaceResult PlaceAtTops(Document doc, IList<Element> hosts, ElementId symbolId,
                                              bool deleteHosts = false, Action<string> log = null)
        {
            void Say(string m)
            {
                if (log != null) log(m);
            }

            var sym = doc.GetElement(symbolId) as FamilySymbol;
            if (sym == null)
                throw new ValueError("That family type is no longer in the model.");

            var placed = new List<FamilyInstance>();
            int failed = 0;
            var toDelete = new List<ElementId>();

            using (var t = new Transaction(doc, Brand.Text("Place family at pipe tops")))
            {
                t.Start();
                try
                {
                    Activate(doc, sym);
                    foreach (Element host in hosts)
                    {
                        string name = RevitUtil.SafeName(host);
                        (double X, double Y, double Z)? top = ElementTop(host);
                        if (top == null)
                        {
                            failed += 1;
                            Say(Py.Fmt("  ! {}: no geometry to sit on - skipped", name));
                            continue;
                        }
                        double tx = top.Value.X, ty = top.Value.Y, tz = top.Value.Z;
                        ElementId lvlId = HostLevelId(doc, host);
                        if (lvlId == null)
                        {
                            failed += 1;
                            Say(Py.Fmt("  ! {}: the model has no level to place on", name));
                            continue;
                        }
                        var lvl = doc.GetElement(lvlId) as Level;
                        FamilyInstance inst;
                        try
                        {
                            inst = doc.Create.NewFamilyInstance(new XYZ(tx, ty, tz), sym, lvl, StructuralType.NonStructural);
                        }
                        catch (Exception ex)
                        {
                            // one awkward family/host must not lose the whole run
                            failed += 1;
                            Say(Py.Fmt("  ! {}: {} would not place here ({})", name, RevitUtil.SafeName(sym), ex.Message));
                            continue;
                        }
                        // NewFamilyInstance drops level-based families at their
                        // level, not at the point - nudge it onto the host's top.
                        doc.Regenerate();
                        try
                        {
                            XYZ loc = ((LocationPoint)inst.Location).Point;
                            double dz = tz - loc.Z;
                            if (Math.Abs(dz) > MOVE_TOL_FT)
                                ElementTransformUtils.MoveElement(doc, inst.Id, new XYZ(0, 0, dz));
                        }
                        catch (Exception)
                        {
                        }
                        placed.Add(inst);
                        Say(Py.Fmt("- {} -> **{}** on its top", name, RevitUtil.SafeName(sym)));
                        if (deleteHosts)
                            toDelete.Add(host.Id);
                    }

                    foreach (ElementId eid in toDelete)
                        doc.Delete(eid);
                    t.Commit();
                }
                catch (Exception)
                {
                    if (t.HasStarted() && !t.HasEnded())
                        t.RollBack();
                    throw;
                }
            }

            return new PlaceResult
            {
                Placed = placed.Count,
                Deleted = toDelete.Count,
                Failed = failed,
                Instances = placed,
            };
        }
    }
}
