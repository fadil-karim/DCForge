using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using DCAccelerate.UI;
using FamilyEntry = DCAccelerate.UI.PlaceCoordsWindow.FamilyEntry;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Site > Place at Coordinates (port of
    /// 13_Site.panel/01_PlaceAtCoordinates.pushbutton/script.py) - place a
    /// family type at typed x, y points on a level, with an optional z
    /// offset above the level.
    ///
    /// The dialog asks for the family type (searched by any words of the
    /// family or type name, within a category), the level, what the typed
    /// coordinates are relative to (internal origin, project base point, or
    /// shared easting / northing), their unit, and the points themselves -
    /// one per line as x, y or x, y, z. z is the offset above the level and
    /// 0 when left out; an extra word on a line becomes the instance's Mark.
    ///
    /// Every point becomes one instance, placed in one transaction, by the
    /// family's placement type: level based families through the level
    /// overload (the point's z gives the offset), work-plane based families
    /// on the level's plane with the offset written afterwards, columns at
    /// the level with the base offset set, wall / floor / ceiling / roof
    /// hosted families on the nearest host at the point, view based (2D)
    /// families in the active view, line based families and beams along a
    /// line from the point (a typed x1, y1, x2, y2, else 1 m east), adaptive
    /// components with their placement points spread along that line.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class PlaceAtCoordinatesCommand : DcaCommand
    {
        private const double FT_TO_M = 0.3048;
        private static readonly string[] POINT_TYPES = { "OneLevelBased", "TwoLevelsBased", "WorkPlaneBased",
                                                         "OneLevelBasedHosted" };
        private static readonly string[] LINE_TYPES = { "CurveBased", "CurveBasedDetail", "CurveDrivenStructural" };
        private static readonly Dictionary<int, string> HOST_NAMES = new Dictionary<int, string>
        {
            { 1, "wall" }, { 2, "floor" }, { 3, "ceiling" }, { 4, "roof" }, { 5, "face" },
        };
        private const double HOST_REACH_FT = 1.0 / 0.3048;            // a wall within 1 m of the point
        private const double HOST_REACH_Z_FT = 5.0 / 0.3048;          // a floor / roof within 5 m vertically
        private static readonly Dictionary<string, string> TAGS = new Dictionary<string, string>
        {
            { "ViewBased", "2D - goes in the active view" },
            { "CurveBased", "line based - x1, y1, x2, y2 or 1 m east" },
            { "CurveBasedDetail", "2D line based - in the active view" },
            { "CurveDrivenStructural", "beam / brace - x1, y1, x2, y2 or 1 m east" },
            { "Adaptive", "adaptive - points spread along the line" },
            { "TwoLevelsBased", "column" },
            { "WorkPlaneBased", "work plane based" },
        };

        private static readonly BuiltInParameter[] OFFSET_PARAMS =
        {
            BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM, BuiltInParameter.INSTANCE_ELEVATION_PARAM,
            BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM,
        };

        private View _view2d;
        private readonly Dictionary<int, List<Element>> _hosts = new Dictionary<int, List<Element>>();

        protected override void Run()
        {
            Output output = Script.GetOutput();
            Document doc = Doc;

            // ---------------------------------------------------------------
            // 1. What the model offers: point-placed family types, levels, position
            // ---------------------------------------------------------------
            var entries = new List<FamilyEntry>();
            foreach (FamilySymbol sym0 in new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)))
            {
                try
                {
                    Family fam = sym0.Family;
                    if (fam == null || fam.IsInPlace)
                        continue;
                    string placement = Py.Fmt("{0}", fam.FamilyPlacementType.ToString());
                    int host = placement == "OneLevelBasedHosted" ? HostingBehaviour(fam) : 0;
                    Category cat = sym0.Category;
                    string catName = cat != null ? Py.Fmt("{0}", cat.Name) : "(no category)";
                    entries.Add(new FamilyEntry
                    {
                        Id = RevitUtil.IdValue(sym0.Id),
                        Label = PlaceCoords.TypeLabel(fam.Name, RevitUtil.TypeName(sym0)),
                        Category = catName, Placement = placement, Host = host,
                        Tag = TagFor(placement, host),
                        Bic = cat != null ? RevitUtil.IdValue(cat.Id) : 0,
                    });
                }
                catch (Exception)
                {
                    continue;
                }
            }
            Py.Sort(entries, e => (e.Category.ToLowerInvariant(), e.Label.ToLowerInvariant()));
            if (entries.Count == 0)
            {
                Forms.Alert("No family types are loaded in this model.", exitscript: true);
                throw Script.Exit();
            }

            _view2d = null;
            try
            {
                string vt = Py.Fmt("{0}", doc.ActiveView.ViewType.ToString());
                if (!new[] { "ThreeD", "Schedule", "ProjectBrowser", "SystemBrowser",
                             "Report", "CostReport", "Walkthrough", "Rendering", "Internal",
                             "DrawingSheet", "Undefined" }.Contains(vt))
                    _view2d = doc.ActiveView;
            }
            catch (Exception)
            {
                _view2d = null;
            }
            // sorted(set(...), key=lower): the set's order is the entries' order here
            List<string> categories = Py.Sorted(entries.Select(e => e.Category).Distinct(),
                                                s => s.ToLowerInvariant());

            List<Level> levels = Py.Sorted(new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>(),
                                           l => l.Elevation);
            if (levels.Count == 0)
            {
                Forms.Alert("The model has no levels.", exitscript: true);
                throw Script.Exit();
            }

            List<string> levelLabels = levels.Select(l => Py.Fmt("{0}  ({1:+.3f} m)", l.Name, l.Elevation * FT_TO_M))
                                             .ToList();
            string activeLevel = null;
            try
            {
                Level gl = doc.ActiveView.GenLevel;
                activeLevel = gl != null ? Py.Fmt("{0}", gl.Name) : null;
            }
            catch (Exception)
            {
                activeLevel = null;
            }

            // position = {east, north, angle, pbp_x, pbp_y}: elev and pbp_z stay 0
            var position = new PlaceCoords.Position();
            bool pbpKnown = false;
            try
            {
                ProjectPosition pos = doc.ActiveProjectLocation.GetProjectPosition(XYZ.Zero);
                position.East = pos.EastWest;
                position.North = pos.NorthSouth;
                position.Angle = pos.Angle;
            }
            catch (Exception) { }
            try
            {
                BasePoint bp = BasePoint.GetProjectBasePoint(doc);          // 2020.2+
                position.PbpX = bp.Position.X;
                position.PbpY = bp.Position.Y;
                pbpKnown = true;
            }
            catch (Exception)
            {
                pbpKnown = false;
            }

            JObj settings = Config.LoadSettings();

            // ---------------------------------------------------------------
            // 3. The dialog
            // ---------------------------------------------------------------
            var win = new PlaceCoordsWindow(entries, categories, levels, levelLabels, activeLevel, settings, pbpKnown);
            win.ShowDialog();
            if (win.Result == null)
                throw Script.Exit();
            PlaceCoordsWindow.PlaceResult res = win.Result;
            try
            {
                settings[PlaceCoordsWindow.S_CATEGORY] = res.Category ?? "";
                settings[PlaceCoordsWindow.S_FAMILY] = res.Family.Label;
                settings[PlaceCoordsWindow.S_LEVEL] = Py.Fmt("{0}", res.Level.Name);
                settings[PlaceCoordsWindow.S_SYSTEM] = res.System;
                settings[PlaceCoordsWindow.S_UNITS] = res.Units;
                Config.SaveSettings(settings);
            }
            catch (Exception) { }

            Level level = res.Level;
            FamilyEntry entry = res.Family;
            List<PlaceCoords.PreparedPoint> prepared = PlaceCoords.Prepare(res.Points, res.Units, LevelZ(level),
                                                                           res.System, position);
            FamilySymbol sym = doc.GetElement(RevitUtil.MakeId(entry.Id)) as FamilySymbol;
            if (sym == null)
            {
                Forms.Alert("The family type is no longer in the model.", exitscript: true);
                throw Script.Exit();
            }
            StructuralType stype = StructuralTypeFor(entry.Bic);

            // ---------------------------------------------------------------
            // 4. Place - one transaction
            // ---------------------------------------------------------------
            var placed = new List<(PlaceCoords.PreparedPoint pt, Element inst, string how, string note)>();
            var failed = new List<(PlaceCoords.PreparedPoint pt, string why)>();
            var t = new Transaction(doc, Brand.Text(Py.Fmt("pyMEP: Place {0} at {1} point(s)",
                                                           entry.Label, prepared.Count)));
            RevitUtil.Quiet(t);
            t.Start();
            try
            {
                try
                {
                    if (!sym.IsActive)
                    {
                        sym.Activate();
                        doc.Regenerate();
                    }
                }
                catch (Exception) { }
                foreach (PlaceCoords.PreparedPoint pt in prepared)
                {
                    try
                    {
                        var (inst, how) = PlaceOne(sym, entry, level, pt, stype);
                        var notes = new[]
                        {
                            POINT_TYPES.Contains(entry.Placement) || entry.Placement == "Invalid"
                                ? FixOffset(inst, pt) : "",
                            SetMark(inst, pt.Name),
                        }.Where(n => n.Length > 0);
                        placed.Add((pt, inst, how, string.Join("; ", notes)));
                    }
                    catch (Exception ex)
                    {
                        failed.Add((pt, Py.Fmt("{0}", ex.Message)));
                    }
                }
                t.Commit();
            }
            catch (Exception ex)
            {
                t.RollBack();
                Forms.Alert(Py.Fmt("Failed, nothing placed:\n\n{0}", ex.Message), exitscript: true);
                throw Script.Exit();
            }

            // ---------------------------------------------------------------
            // 5. Report
            // ---------------------------------------------------------------
            try
            {
                var ids = new List<ElementId>();
                foreach (var p in placed)
                    ids.Add(p.inst.Id);
                if (ids.Count > 0)
                    UiDoc.Selection.SetElementIds(ids);
            }
            catch (Exception) { }

            string sysname = NameOf(PlaceCoords.SYSTEMS, res.System);
            string unitname = NameOf(PlaceCoords.UNITS, res.Units);
            output.PrintMd("### Place at Coordinates");
            output.PrintMd(Py.Fmt("**Family type:** {0}  |  **Level:** {1}  |  **Coordinates:** {2}, in {3}  |  " +
                                  "**Placed:** {4}  |  **Failed:** {5}  |  **Lines skipped:** {6}",
                                  entry.Label, level.Name, sysname, unitname, placed.Count,
                                  failed.Count, res.Errors.Count));
            if (placed.Count > 0)
            {
                output.PrintTable(
                    placed.Select(p => new object[]
                    {
                        output.Linkify(p.inst.Id), Py.Truthy(p.pt.Name) ? p.pt.Name : "", p.pt.Typed,
                        Py.Fmt("{0:.3f}, {1:.3f}", p.pt.X * FT_TO_M, p.pt.Y * FT_TO_M),
                        Py.Fmt("{0:.3f}", p.pt.Offset * FT_TO_M), p.how, p.note,
                    }).ToList(),
                    new[] { "Element", "Mark", "Typed", "Internal x, y (m)", "Offset (m)", "How", "Notes" },
                    title: Py.Fmt("Placed ({0})", placed.Count));
            }
            if (failed.Count > 0)
            {
                output.PrintTable(
                    failed.Select(f => new object[] { f.pt.Line, f.pt.Typed, f.why }).ToList(),
                    new[] { "Line", "Typed", "Why" },
                    title: Py.Fmt("Failed ({0})", failed.Count));
            }
            if (res.Errors.Count > 0)
            {
                output.PrintTable(
                    res.Errors.Select(e => new object[] { e.line, Py.Strip(e.text), e.why }).ToList(),
                    new[] { "Line", "Text", "Why" },
                    title: Py.Fmt("Lines skipped ({0})", res.Errors.Count));
            }

            // no closing dialog: the placed instances are left selected and the output
            // window has the details; only a failure stops to say so
            if (failed.Count > 0)
            {
                Forms.Alert(Py.Fmt("{0} of {1} point(s) FAILED - see the output window for why. The {2} placed are " +
                                   "selected; one undo step removes them.",
                                   failed.Count, failed.Count + placed.Count, placed.Count),
                            title: "Place at Coordinates");
            }
        }

        /// <summary>dict(pairs).get(key, key)</summary>
        private static string NameOf(IReadOnlyList<(string key, string label)> pairs, string key)
        {
            string found = key;
            foreach ((string k, string label) in pairs)
                if (k == key) found = label;
            return found;
        }

        // -------------------------------------------------------------------
        // 1. helpers
        // -------------------------------------------------------------------

        /// <summary>1 wall, 2 floor, 3 ceiling, 4 roof, 5 face, 0 none.</summary>
        private static int HostingBehaviour(Family fam)
        {
            try
            {
                Parameter prm = fam.get_Parameter(BuiltInParameter.FAMILY_HOSTING_BEHAVIOR);
                return prm != null ? prm.AsInteger() : 0;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        private static string TagFor(string placement, int host)
        {
            if (placement == "OneLevelBasedHosted")
                return Py.Fmt("needs a {0} at the point", Py.Get(HOST_NAMES, host, "host"));
            return Py.Get(TAGS, placement, "");
        }

        /// <summary>
        /// The level's internal z (ProjectElevation; the Python fell back to
        /// Elevation on versions without it - every supported Revit has it).
        /// </summary>
        private static double LevelZ(Level level)
        {
            try
            {
                return level.ProjectElevation;
            }
            catch (Exception)
            {
                return level.Elevation;
            }
        }

        // -------------------------------------------------------------------
        // 2. Placing one instance
        // -------------------------------------------------------------------

        private static StructuralType StructuralTypeFor(long bic)
        {
            try
            {
                if (bic == RevitUtil.CatValue(BuiltInCategory.OST_StructuralFoundation))
                    return StructuralType.Footing;
                if (bic == RevitUtil.CatValue(BuiltInCategory.OST_StructuralColumns))
                    return StructuralType.Column;
                if (bic == RevitUtil.CatValue(BuiltInCategory.OST_StructuralFraming))
                    return StructuralType.Beam;
            }
            catch (Exception) { }
            return StructuralType.NonStructural;
        }

        private List<Element> HostCandidates(int kind)
        {
            List<Element> els;
            if (_hosts.TryGetValue(kind, out els))
                return els;
            try
            {
                if (kind == 1)
                    els = new FilteredElementCollector(Doc).OfClass(typeof(Wall)).ToList();
                else if (kind == 2)
                    els = new FilteredElementCollector(Doc).OfClass(typeof(Floor)).ToList();
                else if (kind == 3)
                    els = new FilteredElementCollector(Doc).OfCategory(BuiltInCategory.OST_Ceilings)
                        .WhereElementIsNotElementType().ToList();
                else if (kind == 4)
                    els = new FilteredElementCollector(Doc).OfClass(typeof(RoofBase)).ToList();
                else
                    els = new List<Element>();
            }
            catch (Exception)
            {
                els = new List<Element>();
            }
            _hosts[kind] = els;
            return els;
        }

        /// <summary>
        /// The wall nearest the point (within 1 m), or the floor / ceiling /
        /// roof under or over it (within 5 m vertically), else null.
        /// </summary>
        private Element FindHost(int kind, XYZ p)
        {
            Element best = null;
            double? bestD = null;
            foreach (Element el in HostCandidates(kind))
            {
                double d;
                try
                {
                    if (kind == 1)
                    {
                        // el.Location.Curve: a wall without a location curve raises -> skipped
                        Curve crv = ((LocationCurve)el.Location).Curve;
                        IntersectionResult res = crv.Project(new XYZ(p.X, p.Y, crv.GetEndPoint(0).Z));
                        if (res == null)
                            continue;
                        d = res.Distance;
                        if (d > HOST_REACH_FT)
                            continue;
                    }
                    else
                    {
                        BoundingBoxXYZ bb = el.get_BoundingBox(null);
                        if (bb == null)
                            continue;
                        if (!(bb.Min.X - 0.1 <= p.X && p.X <= bb.Max.X + 0.1
                              && bb.Min.Y - 0.1 <= p.Y && p.Y <= bb.Max.Y + 0.1))
                            continue;
                        d = bb.Min.Z <= p.Z && p.Z <= bb.Max.Z
                            ? 0.0
                            : Math.Min(Math.Abs(p.Z - bb.Min.Z), Math.Abs(p.Z - bb.Max.Z));
                        if (d > HOST_REACH_Z_FT)
                            continue;
                    }
                }
                catch (Exception)
                {
                    continue;
                }
                if (bestD == null || d < bestD.Value)
                {
                    best = el;
                    bestD = d;
                }
            }
            return best;
        }

        private static string HostName(Element host)
        {
            try
            {
                return Py.Fmt("{0} {1}", host.Category.Name, RevitUtil.IdValue(host.Id));
            }
            catch (Exception)
            {
                return "host";
            }
        }

        /// <summary>
        /// The new instance, and a note on how it got there - by the
        /// family's placement type.
        /// </summary>
        private (Element inst, string how) PlaceOne(FamilySymbol sym, FamilyEntry entry, Level level,
                                                    PlaceCoords.PreparedPoint pt, StructuralType stype)
        {
            Document doc = Doc;
            View view2d = _view2d;
            string placement = entry.Placement;
            var p = new XYZ(pt.X, pt.Y, pt.Z);
            var attempts = new List<(string how, Func<Element> make)>();
            if (placement == "ViewBased")
            {
                if (view2d == null)
                    throw new RuntimeError("a 2D family goes in a view - open a plan, section " +
                                           "or drafting view and run again");
                attempts.Add((Py.Fmt("in view '{0}'", view2d.Name),
                              () => doc.Create.NewFamilyInstance(p, sym, view2d)));
            }
            else if (LINE_TYPES.Contains(placement))
            {
                var (ex, ey) = PlaceCoords.LineEnd(pt);
                Line line = Line.CreateBound(p, new XYZ(ex, ey, pt.Z));
                string how = Py.Fmt("along a line to {0:.3f}, {1:.3f}{2}",
                                    ex * FT_TO_M, ey * FT_TO_M, pt.HasEnd ? "" : " (1 m east)");
                if (placement == "CurveBasedDetail")
                {
                    if (view2d == null)
                        throw new RuntimeError("a 2D line based family goes in a view - open a " +
                                               "plan, section or drafting view and run again");
                    attempts.Add((how + " in the active view",
                                  () => doc.Create.NewFamilyInstance(line, sym, view2d)));
                }
                else if (placement == "CurveDrivenStructural")
                {
                    StructuralType st = stype == StructuralType.Beam || stype == StructuralType.Brace
                        ? stype : StructuralType.Beam;
                    attempts.Add((how + " as a beam",
                                  () => doc.Create.NewFamilyInstance(line, sym, level, st)));
                }
                else
                {
                    attempts.Add((how + " on the level",
                                  () => doc.Create.NewFamilyInstance(line, sym, level, stype)));
                    if (view2d != null)
                        attempts.Add((how + " in the active view",
                                      () => doc.Create.NewFamilyInstance(line, sym, view2d)));
                }
            }
            else if (placement == "Adaptive")
            {
                Func<Element> adaptive = () =>
                {
                    FamilyInstance inst = AdaptiveComponentInstanceUtils.CreateAdaptiveComponentInstance(doc, sym);
                    List<ElementId> ids = AdaptiveComponentInstanceUtils
                        .GetInstancePlacementPointElementRefIds(inst).ToList();
                    List<(double x, double y)> pts = PlaceCoords.SpreadPoints(pt, ids.Count);
                    for (int i = 0; i < Math.Min(ids.Count, pts.Count); i++)
                    {
                        // rp.Position = XYZ(...): a placement point is a ReferencePoint
                        var rp = (ReferencePoint)doc.GetElement(ids[i]);
                        rp.Position = new XYZ(pts[i].x, pts[i].y, pt.Z);
                    }
                    return inst;
                };
                attempts.Add(("as an adaptive component", adaptive));
            }
            else if (placement == "OneLevelBasedHosted")
            {
                Element host = FindHost(entry.Host, p);
                if (host == null)
                    throw new RuntimeError(Py.Fmt("needs a {0} at the point - none within reach",
                                                  Py.Get(HOST_NAMES, entry.Host, "host")));
                string hn = HostName(host);
                attempts.Add((Py.Fmt("hosted on {0}", hn),
                              () => doc.Create.NewFamilyInstance(p, sym, host, level, stype)));
                attempts.Add((Py.Fmt("hosted on {0}, no level", hn),
                              () => doc.Create.NewFamilyInstance(p, sym, host, stype)));
            }
            else
            {
                if (placement == "WorkPlaneBased")
                    attempts.Add(("on the level's plane", () => doc.Create.NewFamilyInstance(
                        level.GetPlaneReference(), p, XYZ.BasisX, sym)));
                attempts.Add(("on the level", () => doc.Create.NewFamilyInstance(
                    p, sym, level, stype)));
                attempts.Add(("on the active work plane", () => doc.Create.NewFamilyInstance(
                    p, sym, stype)));
                if (view2d != null)
                    attempts.Add((Py.Fmt("in view '{0}'", view2d.Name),
                                  () => doc.Create.NewFamilyInstance(p, sym, view2d)));
            }
            Exception last = null;
            foreach (var (how, make) in attempts)
            {
                try
                {
                    Element inst = make();
                    if (inst != null)
                        return (inst, how);
                }
                catch (Exception ex)
                {
                    last = ex;
                }
            }
            throw new RuntimeError(last != null ? Py.Fmt("{0}", last.Message) : "no instance made");
        }

        /// <summary>
        /// Make sure the instance sits at the point's z: when the placement
        /// ignored it (columns, work-plane based families), write the offset
        /// into the instance's offset parameter.
        /// </summary>
        private static string FixOffset(Element inst, PlaceCoords.PreparedPoint pt)
        {
            try
            {
                // inst.Location.Point: anything but a point location raised and fell through
                XYZ loc = ((LocationPoint)inst.Location).Point;
                if (loc != null && Math.Abs(loc.Z - pt.Z) < 1e-6)
                    return "";
            }
            catch (Exception) { }
            if (Math.Abs(pt.Offset) < 1e-9)
                return "";
            foreach (BuiltInParameter bip in OFFSET_PARAMS)
            {
                try
                {
                    Parameter prm = inst.get_Parameter(bip);
                    if (prm != null && !prm.IsReadOnly && prm.StorageType == StorageType.Double)
                    {
                        if (prm.Set(pt.Offset))
                            return Py.Fmt("offset written to '{0}'", prm.Definition.Name);
                    }
                }
                catch (Exception)
                {
                    continue;
                }
            }
            return "offset could NOT be set - check the instance";
        }

        private static string SetMark(Element inst, string name)
        {
            if (string.IsNullOrEmpty(name))
                return "";
            try
            {
                Parameter prm = inst.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                if (prm != null && !prm.IsReadOnly && prm.Set(Py.Fmt("{0}", name)))
                    return "";
            }
            catch (Exception) { }
            return "Mark not set";
        }
    }
}
