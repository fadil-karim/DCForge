using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI.Selection;
using DCForge.Core;
using DCForge.Framework;
using DCForge.Lib;
using DCForge.UI;
using MovableElement = DCForge.UI.MoveCoordsWindow.MovableElement;

namespace DCForge.Commands
{
    /// <summary>
    /// Site > Move to Coordinates (port of
    /// 13_Site.panel/03_MoveToCoordinates.pushbutton/script.py) - move the
    /// selected elements to typed x, y coordinates: families, filled
    /// regions, annotations, pipes, anything Revit lets move.
    ///
    /// Each element is measured at a reference point - the location point
    /// of a family instance, the start of a curve-located element, else the
    /// centre of its bounding box - and that point is what lands on the
    /// typed coordinates. One typed line moves the whole selection together,
    /// the highlighted element landing on it; one line per element pairs
    /// them in list order; lines starting with a Mark move the element with
    /// that Mark. An optional z is the new offset above the element's level;
    /// without it the height stays. View-specific elements (regions,
    /// annotations, detail items) move only in x, y.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class MoveToCoordinatesCommand : DcfCommand
    {
        private const double FT_TO_M = 0.3048;

        private static readonly BuiltInParameter[] LEVEL_PARAMS =
        {
            BuiltInParameter.FAMILY_LEVEL_PARAM, BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM,
            BuiltInParameter.SCHEDULE_LEVEL_PARAM, BuiltInParameter.RBS_START_LEVEL_PARAM,
        };

        protected override void Run()
        {
            Output output = Script.GetOutput();
            Document doc = Doc;

            // ---------------------------------------------------------------
            // 1. The elements and where they are
            // ---------------------------------------------------------------
            var selected = new List<Element>();
            try
            {
                selected = UiDoc.Selection.GetElementIds().Select(i => doc.GetElement(i))
                    .Where(e => e != null).ToList();
            }
            catch (Exception)
            {
                selected = new List<Element>();
            }
            if (selected.Count == 0)
            {
                try
                {
                    IList<Reference> refs = UiDoc.Selection.PickObjects(
                        ObjectType.Element, "Pick the elements to move, then Finish");
                    selected = refs.Select(r => doc.GetElement(r.ElementId)).Where(e => e != null).ToList();
                }
                catch (Exception)
                {
                    throw Script.Exit();
                }
            }
            if (selected.Count == 0)
                throw Script.Exit();

            var position = new PlaceCoords.Position();
            var notes = new List<string>();
            try
            {
                ProjectPosition pos = doc.ActiveProjectLocation.GetProjectPosition(XYZ.Zero);
                position.East = pos.EastWest;
                position.North = pos.NorthSouth;
                position.Elev = pos.Elevation;
                position.Angle = pos.Angle;
            }
            catch (Exception)
            {
                notes.Add("The project position could not be read - shared coordinates " +
                          "equal internal ones here.");
            }
            try
            {
                BasePoint bp = BasePoint.GetProjectBasePoint(doc);          // 2020.2+
                position.PbpX = bp.Position.X;
                position.PbpY = bp.Position.Y;
                position.PbpZ = bp.Position.Z;
            }
            catch (Exception)
            {
                notes.Add("The project base point's position cannot be read in this " +
                          "Revit - treated as the internal origin.");
            }

            var elements = new List<MovableElement>();
            var skipped = new List<Element>();
            foreach (Element el in selected)
            {
                var (pname, p) = Reference(el);
                if (p == null)
                {
                    skipped.Add(el);
                    continue;
                }
                bool flat;
                try
                {
                    flat = el.ViewSpecific;
                }
                catch (Exception)
                {
                    flat = false;
                }
                elements.Add(new MovableElement
                {
                    Id = RevitUtil.IdValue(el.Id), Name = Mark(el), Label = Label(el),
                    Point = pname, X = p.X, Y = p.Y, Z = p.Z,
                    LevelZ = flat ? null : LevelZ(el), Flat = flat,
                    Pinned = el.Pinned,
                });
            }
            if (elements.Count == 0)
            {
                Forms.Alert("None of the selected elements has a position to move from.",
                            exitscript: true);
                throw Script.Exit();
            }
            Py.Sort(elements, e => (e.Name == "" ? 1 : 0, e.Name.ToLowerInvariant(), e.Id));
            JObj settings = Config.LoadSettings();

            // ---------------------------------------------------------------
            // 2. The dialog
            // ---------------------------------------------------------------
            var win = new MoveCoordsWindow(elements, skipped.Count, notes, position, settings);
            win.ShowDialog();
            if (win.Result == null)
                throw Script.Exit();
            MoveCoordsWindow.MoveResult res = win.Result;
            PlaceCoords.MovePlan plan = res.Plan;
            try
            {
                settings[MoveCoordsWindow.S_SYSTEM] = res.System;
                settings[MoveCoordsWindow.S_UNITS] = res.Units;
                Config.SaveSettings(settings);
            }
            catch (Exception) { }

            // ---------------------------------------------------------------
            // 3. Move - one transaction
            // ---------------------------------------------------------------
            var done = new List<(PlaceCoords.Move m, string note)>();
            var failed = new List<(PlaceCoords.Move m, string why)>();
            var t = new Transaction(doc, Brand.Text(Py.Fmt("pyMEP: Move {0} element(s) to coordinates",
                                                           plan.Moves.Count)));
            RevitUtil.Quiet(t);
            t.Start();
            try
            {
                foreach (PlaceCoords.Move m in plan.Moves)
                {
                    try
                    {
                        Element el = doc.GetElement(RevitUtil.MakeId(m.Id));
                        if (el == null)
                        {
                            failed.Add((m, "element not found"));
                            continue;
                        }
                        if (el.Pinned)
                        {
                            if (res.Unpin)
                            {
                                el.Pinned = false;
                            }
                            else
                            {
                                failed.Add((m, "pinned - tick 'unpin pinned elements' or unpin it first"));
                                continue;
                            }
                        }
                        if (m.Dist < 1e-9)
                        {
                            done.Add((m, "already there"));
                            continue;
                        }
                        ElementTransformUtils.MoveElement(doc, el.Id, new XYZ(m.Dx, m.Dy, m.Dz));
                        done.Add((m, ""));
                    }
                    catch (Exception ex)
                    {
                        failed.Add((m, Py.Fmt("{0}", ex.Message)));
                    }
                }
                t.Commit();
            }
            catch (Exception ex)
            {
                t.RollBack();
                Forms.Alert(Py.Fmt("Failed, nothing moved:\n\n{0}", ex.Message), exitscript: true);
                throw Script.Exit();
            }

            // ---------------------------------------------------------------
            // 4. Report
            // ---------------------------------------------------------------
            try
            {
                var ids = new List<ElementId>();
                foreach (var d in done)
                    ids.Add(RevitUtil.MakeId(d.m.Id));
                if (ids.Count > 0)
                    UiDoc.Selection.SetElementIds(ids);
            }
            catch (Exception) { }

            output.PrintMd("### Move to Coordinates");
            output.PrintMd(Py.Fmt("**Moved:** {0}  |  **Failed:** {1}  |  **Left alone:** {2}  |  **Pairing:** {3}",
                                  done.Count, failed.Count, plan.Stay.Count, plan.Mode));
            if (done.Count > 0)
            {
                output.PrintTable(
                    done.Select(d => new object[]
                    {
                        output.Linkify(RevitUtil.MakeId(d.m.Id)), d.m.Name, d.m.Label,
                        Py.Fmt("{0:.3f}, {1:.3f}, {2:.3f}", d.m.From.x * FT_TO_M, d.m.From.y * FT_TO_M,
                               d.m.From.z * FT_TO_M),
                        Py.Fmt("{0:.3f}, {1:.3f}, {2:.3f}", d.m.To.x * FT_TO_M, d.m.To.y * FT_TO_M,
                               d.m.To.z * FT_TO_M),
                        Py.Fmt("{0:.3f}", d.m.Dist * FT_TO_M), d.note,
                    }).ToList(),
                    new[] { "Element", "Mark", "What", "From (internal m)", "To (internal m)", "Distance (m)", "Note" },
                    title: Py.Fmt("Moved ({0})", done.Count));
            }
            if (failed.Count > 0)
            {
                output.PrintTable(
                    failed.Select(f => new object[]
                    {
                        output.Linkify(RevitUtil.MakeId(f.m.Id)), f.m.Name, f.m.Label, f.why,
                    }).ToList(),
                    new[] { "Element", "Mark", "What", "Why" },
                    title: Py.Fmt("Failed ({0})", failed.Count));
            }
            foreach (string w in plan.Warnings)
                output.PrintMd(Py.Fmt("- {0}", w));

            // no closing dialog: the moved elements stay selected and the output window
            // has the details; only a failure stops to say so
            if (failed.Count > 0)
            {
                Forms.Alert(Py.Fmt("{0} element(s) could not be moved - see the output window for why. The {1} moved " +
                                   "stay selected; one undo step puts them back.", failed.Count, done.Count),
                            title: "Move to Coordinates");
            }
        }

        // -------------------------------------------------------------------
        // 1. helpers
        // -------------------------------------------------------------------

        private static string Mark(Element el)
        {
            try
            {
                Parameter p = el.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                if (p != null && p.HasValue)
                    return Py.Strip(Py.Fmt("{0}", p.AsString() ?? ""));
            }
            catch (Exception) { }
            return "";
        }

        private static string Label(Element el)
        {
            var bits = new List<string>();
            try
            {
                if (el.Category != null)
                    bits.Add(Py.Fmt("{0}", el.Category.Name));
            }
            catch (Exception) { }
            try
            {
                // getattr(el, "Symbol", None): family instances (annotation symbols included)
                FamilySymbol sym = (el as FamilyInstance)?.Symbol;
                if (sym != null)
                    bits.Add(Py.Fmt("{0} : {1}", sym.FamilyName, el.Name));
                else
                    // el.Name raised AttributeError under IronPython on rooms, spaces and areas (a setter-only
                    // Name), so their label is the category alone - kept as pyMEP behaved.
                    bits.Add(Py.Fmt("{0}", RevitUtil.IpyName(el)));
            }
            catch (Exception) { }
            return string.Join(" - ", bits.Where(b => Py.Truthy(b)));
        }

        private double? LevelZ(Element el)
        {
            Document doc = Doc;
            Element lvl = null;
            try
            {
                ElementId lid = el.LevelId;
                if (lid != null && RevitUtil.IdValue(lid) > 0)
                    lvl = doc.GetElement(lid);
            }
            catch (Exception)
            {
                lvl = null;
            }
            if (lvl == null)
            {
                foreach (BuiltInParameter bip in LEVEL_PARAMS)
                {
                    try
                    {
                        Parameter p = el.get_Parameter(bip);
                        if (p != null && p.HasValue && RevitUtil.IdValue(p.AsElementId()) > 0)
                        {
                            Element cand = doc.GetElement(p.AsElementId());
                            if (cand is Level)
                            {
                                lvl = cand;
                                break;
                            }
                        }
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
            }
            if (lvl == null)
                return null;
            // the Python read lvl.ProjectElevation / lvl.Elevation straight off the
            // element: something other than a level there stopped the script
            var level = (Level)lvl;
            try
            {
                return level.ProjectElevation;
            }
            catch (Exception)
            {
                return level.Elevation;
            }
        }

        /// <summary>(point name, XYZ) the element is measured at; (null, null) when it has none.</summary>
        private (string name, XYZ p) Reference(Element el)
        {
            Location loc;
            try
            {
                loc = el.Location;
            }
            catch (Exception)
            {
                loc = null;
            }
            XYZ pt = (loc as LocationPoint)?.Point;
            if (pt != null)
                return ("location", pt);
            Curve crv = (loc as LocationCurve)?.Curve;
            if (crv != null)
            {
                try
                {
                    return ("start", crv.GetEndPoint(0));
                }
                catch (Exception) { }
            }
            try
            {
                BoundingBoxXYZ bb = el.get_BoundingBox(Doc.ActiveView) ?? el.get_BoundingBox(null);
                if (bb != null)
                    return ("centre", new XYZ((bb.Min.X + bb.Max.X) * 0.5, (bb.Min.Y + bb.Max.Y) * 0.5,
                                              (bb.Min.Z + bb.Max.Z) * 0.5));
            }
            catch (Exception) { }
            return (null, null);
        }
    }
}
