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
using CoordRow = DCForge.UI.ElementCoordsWindow.CoordRow;

namespace DCForge.Commands
{
    /// <summary>
    /// Site > Element Coordinates (port of
    /// 13_Site.panel/02_ElementCoordinates.pushbutton/script.py) - the
    /// coordinates of the selected elements, in the coordinate system and
    /// unit of your choice, ready to copy.
    ///
    /// For each element: the location point of a family instance (or any
    /// point-located element), the start and end of a curve-located element
    /// (pipes, walls, lines), else the centre of its bounding box. Shown as
    /// internal model coordinates, relative to the project base point, or as
    /// shared easting / northing / elevation, in metres, millimetres or
    /// feet, with the element's level and its offset above it. 'Copy table'
    /// puts a tab-separated table on the clipboard; 'Copy as x, y lines'
    /// gives name, x, y per element in the format Place at Coordinates reads.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ElementCoordinatesCommand : DcfCommand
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
            // 1. The elements
            // ---------------------------------------------------------------
            var elements = new List<Element>();
            try
            {
                elements = UiDoc.Selection.GetElementIds().Select(i => doc.GetElement(i))
                    .Where(e => e != null).ToList();
            }
            catch (Exception)
            {
                elements = new List<Element>();
            }
            if (elements.Count == 0)
            {
                try
                {
                    IList<Reference> refs = UiDoc.Selection.PickObjects(
                        ObjectType.Element, "Pick the elements to read, then Finish");
                    elements = refs.Select(r => doc.GetElement(r.ElementId)).Where(e => e != null).ToList();
                }
                catch (Exception)
                {
                    throw Script.Exit();
                }
            }
            if (elements.Count == 0)
                throw Script.Exit();

            // ---------------------------------------------------------------
            // 2. Where the model sits: project position and base point
            // ---------------------------------------------------------------
            var position = new PlaceCoords.Position();
            var notes = new List<string>();
            try
            {
                ProjectPosition pos = doc.ActiveProjectLocation.GetProjectPosition(XYZ.Zero);
                position.East = pos.EastWest;
                position.North = pos.NorthSouth;
                position.Elev = pos.Elevation;
                position.Angle = pos.Angle;
                try
                {
                    notes.Add(Py.Fmt("Shared coordinates follow the active project location " +
                                     "'{0}'.", doc.ActiveProjectLocation.Name));
                }
                catch (Exception) { }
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

            // ---------------------------------------------------------------
            // 3. One or two rows per element
            // ---------------------------------------------------------------
            var rows = new List<CoordRow>();
            var skipped = new List<Element>();
            foreach (Element el in elements)
            {
                List<(string name, XYZ p)> pts = Points(el);
                if (pts.Count == 0)
                {
                    skipped.Add(el);
                    continue;
                }
                string name = Mark(el);
                string label = Label(el);
                foreach (var (pname, p) in pts)
                {
                    var (levelName, off) = LevelOf(el, p.Z);
                    rows.Add(new CoordRow
                    {
                        Id = RevitUtil.IdValue(el.Id), Name = name, Point = pname,
                        X = p.X, Y = p.Y, Z = p.Z,
                        Label = label, LevelName = levelName, Offset = off,
                        Level = levelName,
                    });
                }
            }
            if (rows.Count == 0)
            {
                Forms.Alert("None of the selected elements has a location point, a curve " +
                            "or a bounding box to read.", exitscript: true);
                throw Script.Exit();
            }

            JObj settings = Config.LoadSettings();

            // ---------------------------------------------------------------
            // 4. The dialog
            // ---------------------------------------------------------------
            var win = new ElementCoordsWindow(rows, elements.Count, skipped.Count, notes, position, settings);
            win.ShowDialog();

            // ---------------------------------------------------------------
            // 5. The output window keeps a copy, all three systems in metres
            // ---------------------------------------------------------------
            output.PrintMd(Py.Fmt("### Element Coordinates ({0} point(s), metres)", rows.Count));
            var table = new List<object[]>();
            foreach (CoordRow r in rows)
            {
                var (ix, iy, iz) = PlaceCoords.CoordsIn("internal", r.X, r.Y, r.Z);
                var (px, py, pz) = PlaceCoords.CoordsIn("pbp", r.X, r.Y, r.Z, position);
                var (sx, sy, sz) = PlaceCoords.CoordsIn("shared", r.X, r.Y, r.Z, position);
                table.Add(new object[]
                {
                    output.Linkify(RevitUtil.MakeId(r.Id.Value)), r.Name, r.Point,
                    r.Label,
                    Py.Truthy(r.LevelName)
                        ? Py.Fmt("{0} ({1}{2:.3f})", r.LevelName, r.Offset.Value >= 0 ? "+" : "",
                                 r.Offset.Value * FT_TO_M)
                        : "",
                    Py.Fmt("{0:.3f}, {1:.3f}, {2:.3f}", ix * FT_TO_M, iy * FT_TO_M, iz * FT_TO_M),
                    Py.Fmt("{0:.3f}, {1:.3f}, {2:.3f}", px * FT_TO_M, py * FT_TO_M, pz * FT_TO_M),
                    Py.Fmt("{0:.3f}, {1:.3f}, {2:.3f}", sx * FT_TO_M, sy * FT_TO_M, sz * FT_TO_M),
                });
            }
            output.PrintTable(table, new[]
            {
                "Element", "Mark", "Point", "What", "Level (offset m)", "Internal x, y, z",
                "Project base point x, y, z", "Shared E, N, elevation",
            });
            if (notes.Count > 0)
                output.PrintMd(string.Join(" ", notes));
        }

        // -------------------------------------------------------------------
        // 3. helpers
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

        /// <summary>
        /// The element's level name and the offset (feet) of z above it;
        /// ("", null) when it has none.
        /// </summary>
        private (string name, double? offset) LevelOf(Element el, double z)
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
                            lvl = doc.GetElement(p.AsElementId());
                            if (lvl is Level)
                                break;
                            lvl = null;
                        }
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
            }
            if (lvl == null)
                return ("", null);
            // the Python read lvl.ProjectElevation / lvl.Elevation straight off the
            // element: something other than a level there stopped the script
            var level = (Level)lvl;
            double lz;
            try
            {
                lz = level.ProjectElevation;
            }
            catch (Exception)
            {
                lz = level.Elevation;
            }
            return (Py.Fmt("{0}", level.Name), z - lz);
        }

        /// <summary>[(point name, XYZ)] for the element.</summary>
        private static List<(string name, XYZ p)> Points(Element el)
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
                return new List<(string name, XYZ p)> { ("location", pt) };
            Curve crv = (loc as LocationCurve)?.Curve;
            if (crv != null)
            {
                try
                {
                    return new List<(string name, XYZ p)> { ("start", crv.GetEndPoint(0)), ("end", crv.GetEndPoint(1)) };
                }
                catch (Exception) { }
            }
            try
            {
                BoundingBoxXYZ bb = el.get_BoundingBox(null);
                if (bb != null)
                    return new List<(string name, XYZ p)>
                    {
                        ("bbox centre", new XYZ((bb.Min.X + bb.Max.X) * 0.5,
                                                (bb.Min.Y + bb.Max.Y) * 0.5,
                                                (bb.Min.Z + bb.Max.Z) * 0.5)),
                    };
            }
            catch (Exception) { }
            return new List<(string name, XYZ p)>();
        }
    }
}
