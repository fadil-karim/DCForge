using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using DCAccelerate.UI;
using Tri = System.ValueTuple<System.ValueTuple<double, double, double>, System.ValueTuple<double, double, double>, System.ValueTuple<double, double, double>>;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Topography > Drape Floor - drape selected floors onto the Toposolid /
    /// Topography below them (port of
    /// 03_Topography.panel/02_DrapeFloor.pushbutton/script.py).
    ///
    /// Samples points along each floor's sketch boundary (and optionally an
    /// interior grid with its OWN X / Y spacings), ray-casts straight DOWN
    /// onto terrain in the host model or any loaded link, then adds the hits
    /// as slab-shape points so the floor follows the ground. Floors with
    /// openings are handled - hole loops are respected when generating the
    /// interior grid. One dialog collects everything; every value is
    /// remembered between runs.
    ///
    /// Each floor's previous shape edits are reset first and shape editing is
    /// switched on AFTER the reset (the reset switches it off and wipes the
    /// vertices - the other order leaves the editor off and every point is
    /// refused). The floor's own sketch corners are lifted onto the terrain,
    /// then the sampled points are added; a point Revit refuses at the
    /// terrain level is added on the slab and lifted instead, and Revit's
    /// own refusal text is shown when nothing could be added.
    ///
    /// Targets OST_Toposolid where it exists and falls back to legacy
    /// OST_Topography.
    ///
    /// The pure pieces (sampling maths, the slab-shape editing logic) live in
    /// DCAccelerate.Lib.DrapeFloorLogic; the rays and the geometry fallback are in
    /// DrapeFloorCommand.Terrain.cs, the adapters over Revit's shape editor
    /// in DrapeFloorCommand.SlabEditor.cs.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed partial class DrapeFloorCommand : DcaCommand
    {
        private const double RAY_START_Z = 30000.0;     // ft - LAST-RESORT ray start when no bbox reads;
                                                        // the real start is computed just above the
                                                        // candidates (ReferenceIntersector silently
                                                        // misses hits when the origin is kilometres
                                                        // from the geometry - a fixed 9 km start found
                                                        // NOTHING over a 12 m-high site)
        private const double DEDUPE_TOL = 0.01;         // ft (~3 mm) - merge coincident sample points
        private const double MIN_HIT_PROXIMITY = 1e-9;

        private Logger log;

        protected override void Run()
        {
            Output output = Script.GetOutput();
            log = new Logger(output, "DrapeFloor");

            log.Log("### Drape floor to topo");

            Main();
        }

        // ------------------------------------------------------------------ selection
        private sealed class FloorFilter : ISelectionFilter
        {
            public bool AllowElement(Element elem)
            {
                return elem is Floor;
            }

            public bool AllowReference(Reference reference, XYZ position)
            {
                return false;
            }
        }

        private List<Floor> GetFloors()
        {
            List<Floor> picked = RevitSelection.Get().Elements.OfType<Floor>().ToList();
            if (picked.Count > 0)
                return picked;
            // pick ONE BY ONE: every click adds a floor, and a single ESC (or
            // right-click) CONTINUES with what was picked - no options-bar
            // Finish click. (Revit never routes the Enter key to a script in
            // pick mode, so ESC is the keyboard's 'done'.)
            var got = new List<Floor>();
            var seen = new HashSet<long>();
            while (true)
            {
                Reference r;
                try
                {
                    r = UiDoc.Selection.PickObject(
                        ObjectType.Element, new FloorFilter(),
                        Py.Fmt("Pick floors to drape one by one ({} picked) - press " +
                               "ESC to continue", got.Count));
                }
                catch (Exception)               // ESC / right-click: done
                {
                    break;
                }
                Element el = Doc.GetElement(r.ElementId);
                if (el is Floor && !seen.Contains(RevitUtil.IdValue(el.Id)))
                {
                    seen.Add(RevitUtil.IdValue(el.Id));
                    got.Add((Floor)el);
                }
            }
            return got;
        }

        // ------------------------------------------------------------------- geometry
        /// <summary>Sketch profile as a list of loops, each a list of DB curves.</summary>
        private List<List<Curve>> BoundaryLoops(Floor floor)
        {
            Element found = Doc.GetElement(floor.SketchId);
            var sketch = found as Sketch;
            if (sketch == null)
                // what the Python's sketch.Profile said on a missing sketch - the text ends up in the report
                throw new MissingMemberException(Py.Fmt("'{}' object has no attribute 'Profile'",
                                                        found == null ? "NoneType" : found.GetType().Name));
            CurveArrArray profile = sketch.Profile;
            if (profile == null)
                throw new InvalidOperationException("iteration over non-sequence of type NoneType");
            var loops = new List<List<Curve>>();
            foreach (CurveArray loop in profile)
            {
                var curves = new List<Curve>();
                foreach (Curve c in loop)
                    curves.Add(c);
                loops.Add(curves);
            }
            return loops;
        }

        /// <summary>
        /// Points along a sketch curve at &lt;= spacing apart, endpoints
        /// included. UNBOUND curves (a full circle or ellipse drawn as one
        /// sketch edge - planters, kerb islands) cannot Evaluate(normalized),
        /// so they are tessellated and resampled at the spacing instead.
        /// </summary>
        private static List<XYZ> SampleCurve(Curve curve, double spacing)
        {
            bool bound;
            try
            {
                bound = curve.IsBound;
            }
            catch (Exception)
            {
                bound = true;
            }
            var pts = new List<XYZ>();
            if (!bound)
            {
                var tess = new List<(double x, double y, double z)>();
                foreach (XYZ q in curve.Tessellate())
                    tess.Add((q.X, q.Y, q.Z));
                foreach ((double x, double y, double z) in DrapeFloorLogic.ResamplePoly(tess, spacing))
                    pts.Add(new XYZ(x, y, z));
                return pts;
            }
            int n = DrapeFloorLogic.Steps(curve.Length, spacing);
            for (int i = 0; i <= n; i++)
                pts.Add(curve.Evaluate((double)i / n, true));
            return pts;
        }

        /// <summary>
        /// The curve's end points; an UNBOUND closed edge (full circle)
        /// has none, so its quarter points stand in.
        /// </summary>
        private static List<XYZ> CurveCorners(Curve curve)
        {
            try
            {
                if (curve.IsBound)
                    return new List<XYZ> { curve.GetEndPoint(0), curve.GetEndPoint(1) };
            }
            catch (Exception)
            {
            }
            var tess = new List<XYZ>(curve.Tessellate());
            var corners = new List<XYZ>();
            if (tess.Count == 0)
                return corners;
            int step = Math.Max(1, Py.FloorDiv(tess.Count, 4));
            for (int i = 0; i < tess.Count; i += step)
                corners.Add(tess[i]);
            return corners;
        }

        private static List<XYZ> Dedupe(IEnumerable<XYZ> points, double tol = DEDUPE_TOL)
        {
            var kept = new List<XYZ>();
            foreach (XYZ p in points)
            {
                bool allApart = true;
                foreach (XYZ q in kept)
                {
                    if (!(p.DistanceTo(q) > tol))
                    {
                        allApart = false;
                        break;
                    }
                }
                if (allApart)
                    kept.Add(p);
            }
            return kept;
        }

        /// <summary>
        /// Tessellate a sketch loop into a closed 2D polygon (handles
        /// arcs).
        /// </summary>
        private static List<(double x, double y)> LoopToPoly(List<Curve> loopCurves)
        {
            var poly = new List<XYZ>();
            foreach (Curve c in loopCurves)
            {
                var tess = new List<XYZ>(c.Tessellate());
                poly.AddRange(Py.Slice(tess, null, -1));    // last pt = next curve's first pt
            }
            var plan = new List<(double x, double y)>();
            foreach (XYZ p in poly)
                plan.Add((p.X, p.Y));
            return plan;
        }

        /// <summary>
        /// The retry position ~50 mm inside the loops for a point the slab
        /// rejected (DrapeFloorLogic.NudgeInward), as a point; null when no
        /// direction lands inside.
        /// </summary>
        private static XYZ NudgeInward(XYZ p, List<List<(double x, double y)>> polys)
        {
            (double X, double Y, double Z)? q = DrapeFloorLogic.NudgeInward((p.X, p.Y, p.Z), polys);
            if (q == null)
                return null;
            return new XYZ(q.Value.X, q.Value.Y, q.Value.Z);
        }

        private static List<XYZ> GridPoints(Floor floor, List<List<(double x, double y)>> polys,
                                            double spacingX, double spacingY)
        {
            var pts = new List<XYZ>();
            BoundingBoxXYZ bb = floor.get_BoundingBox(null);
            if (bb == null)
                return pts;
            foreach ((double x, double y) in DrapeFloorLogic.GridPoints(
                         bb.Min.X, bb.Min.Y, bb.Max.X, bb.Max.Y, polys, spacingX, spacingY))
                pts.Add(new XYZ(x, y, 0.0));
            return pts;
        }

        // ------------------------------------------------------------------------ run
        private void Main()
        {
            JObj settings = Config.LoadSettings();

            List<Floor> floors = GetFloors();
            if (floors.Count == 0)
            {
                log.Log("Nothing selected - nothing changed.");
                log.Close();
                throw Script.Exit();
            }
            log.Log(Py.Fmt("Draping **{}** floor(s).", floors.Count));

            List<(string label, TerrainKey key)> topoItems = TerrainElements();
            var win = new DrapeFloorWindow(settings, Py.Fmt("{} floor(s) selected",
                floors.Count), topoItems.Select(item => item.label).ToList());
            win.ShowDialog();
            if (win.Result == null)
            {
                log.Log("Cancelled - nothing changed.");
                log.Close();
                throw Script.Exit();
            }
            DrapeFloorWindow.Values opt = win.Result;

            settings["drape_topo"] = opt.TopoLbl;
            settings["drape_hit"] = opt.Hit;
            settings["drape_corners_only"] = opt.Corners;
            if (!opt.Corners)
            {
                settings["drape_spacing_mm"] = opt.Edge;
                settings["drape_grid"] = opt.Grid;
                if (opt.Grid)
                {
                    settings["drape_grid_x_mm"] = opt.Gx;
                    settings["drape_grid_y_mm"] = opt.Gy;
                }
                settings["drape_grid_match"] = opt.Match;
                settings["drape_grid_match_edge"] = opt.MatchEdge;
            }
            try
            {
                Config.SaveSettings(settings);
            }
            catch (Exception)
            {
            }

            Func<double, double> mm2ft = v => UnitUtils.ConvertToInternalUnits(v, UnitTypeId.Millimeters);

            bool cornersOnly = opt.Corners;
            bool includeGrid = opt.Grid;
            double? spacing = null, gxFt = null, gyFt = null;
            if (cornersOnly)
            {
                log.Log("Existing sketch CORNERS only - no extra edge points, no " +
                        "grid.");
            }
            else if (includeGrid)
            {
                spacing = mm2ft(opt.Edge.Value);
                gxFt = mm2ft(opt.Gx.Value);
                gyFt = mm2ft(opt.Gy.Value);
                var ties = new List<string>();
                if (opt.MatchEdge)
                    ties.Add("X matches the edges");
                if (opt.Match)
                    ties.Add("Y matches X");
                log.Log(Py.Fmt("Edges at **{:g} mm**; interior grid at **{:g} x {:g} " +
                               "mm**{}.", opt.Edge.Value, opt.Gx.Value, opt.Gy.Value,
                               ties.Count > 0
                                   ? Py.Fmt(" ({})", string.Join(", ", ties))
                                   : ""));
            }
            else
            {
                spacing = mm2ft(opt.Edge.Value);
                log.Log(Py.Fmt("Edges at **{:g} mm**, no interior grid.",
                               opt.Edge.Value));
            }

            View3D view3d = FindView3d();
            if (view3d == null)
            {
                log.Close();
                Forms.Alert("No 3D view found in the model - create one and " +
                            "re-run.", exitscript: true);
                throw Script.Exit();
            }

            TerrainKey target = null;
            if (opt.TopoIdx > 0 && opt.TopoIdx <= topoItems.Count)
                target = topoItems[opt.TopoIdx - 1].key;
            bool lowest = (opt.Hit == "low");
            log.Log(Py.Fmt("Ray-casting in 3D view **{}** onto **{}** - the **{}** " +
                           "surface wins where they stack.",
                           view3d.Name,
                           target != null ? opt.TopoLbl
                               : "every toposolid / topography (host model + links)",
                           lowest ? "LOWEST" : "TOPMOST"));

            Func<ReferenceWithContext, bool> match = HitMatcher(TerrainCategoryIds(), target);
            ReferenceIntersector ri = MakeIntersector(view3d);
            var down = new XYZ(0, 0, -1);
            double rayZ = RayStartZ(floors, topoItems, target);
            log.Log(Py.Fmt("Rays start at internal **{:.1f} m** (just above the " +
                           "candidates).", rayZ * 0.3048));

            // geometry fallback state: built lazily on the FIRST ray miss, a
            // single diagnostic probe explains WHY the rays are missing
            List<Tri> stateTris = null;
            bool stateProbed = false;
            int stateFromMesh = 0;

            XYZ GroundHit(double x, double y)
            {
                XYZ hit = NearestTerrainHit(ri, new XYZ(x, y, rayZ), down, match,
                                            lowest: lowest);
                if (hit != null)
                    return hit;
                if (!stateProbed)
                {
                    stateProbed = true;
                    ProbeRay(ri, new XYZ(x, y, rayZ), down);
                }
                if (stateTris == null)
                {
                    stateTris = TerrainTriangles(topoItems, target);
                    log.Log(Py.Fmt("Falling back to the terrain's OWN geometry " +
                                   "(view-independent): {} triangle(s) read.",
                                   stateTris.Count));
                }
                double? z = MeshLib.SurfaceZ(stateTris, x, y, lowest: lowest);
                if (z == null)
                    return null;
                stateFromMesh += 1;
                return new XYZ(x, y, z.Value);
            }

            int totalAdded = 0, totalMissed = 0, totalRejected = 0;
            string firstReject = null;
            RevitTx.Run(Doc, "Drape floors to topo", () =>
            {
                foreach (Floor floor in floors)
                {
                    List<List<Curve>> loops;
                    try
                    {
                        loops = BoundaryLoops(floor);
                    }
                    catch (Exception err)
                    {
                        log.Log(Py.Fmt("! floor {}: could not read its sketch ({}) - " +
                                       "skipped", floor.Id, err.Message));
                        continue;
                    }

                    var pts = new List<XYZ>();
                    foreach (List<Curve> loop in loops)
                    {
                        foreach (Curve c in loop)
                        {
                            if (cornersOnly)
                                pts.AddRange(CurveCorners(c));
                            else
                                pts.AddRange(SampleCurve(c, spacing.Value));
                        }
                    }
                    pts = Dedupe(pts);

                    // the loop polygons serve the grid AND the inward-nudge
                    // retry for boundary points the slab rejects
                    var polys = new List<List<(double x, double y)>>();
                    foreach (List<Curve> l in loops)
                        polys.Add(LoopToPoly(l));
                    if (includeGrid)
                    {
                        List<XYZ> grid = GridPoints(floor, polys,
                                                    gxFt.Value, gyFt.Value);
                        pts = Dedupe(pts.Concat(grid).ToList());
                    }

                    // start CLEAN and ENABLED: previous shape edits wiped so a
                    // re-run heals a spiked floor, THEN shape editing on (the
                    // reset switches it off - see PrepareEditor)
                    var slab = new RevitSlabFloor(floor);
                    DrapeFloorLogic.ISlabEditor editor;
                    (bool reset, bool enabled, int vertices) ed;
                    Func<double, double, double, DrapeFloorLogic.ISlabVertex> draw;
                    try
                    {
                        (editor, ed) = DrapeFloorLogic.PrepareEditor(slab, Doc.Regenerate);
                        draw = DrapeFloorLogic.PointDrawer(editor);
                    }
                    catch (Exception err)
                    {
                        log.Log(Py.Fmt("! floor {}: cannot be shape-edited (slope arrow " +
                                       "/ span direction / in a group?): {} - skipped",
                                       floor.Id, err.Message));
                        continue;
                    }
                    Action<DrapeFloorLogic.ISlabVertex, double> modify = DrapeFloorLogic.VertexModifier(editor);
                    if (!ed.enabled)
                        log.Log(Py.Fmt("- floor {}: Revit did not report shape editing ON " +
                                       "after the reset - trying anyway.", floor.Id));
                    else if (ed.vertices == 0)
                        log.Log(Py.Fmt("- floor {}: shape editing is on but Revit lists no " +
                                       "corner vertices - only added points will drape.",
                                       floor.Id));

                    // the flat top the 'add on the slab, then lift' fallback
                    // starts from - read BEFORE any corner moves
                    double? faceZ = null;
                    try
                    {
                        foreach (DrapeFloorLogic.ISlabVertex v in editor.SlabShapeVertices)
                        {
                            faceZ = v.Position.Value.Z;
                            break;
                        }
                    }
                    catch (Exception)
                    {
                        faceZ = null;
                    }
                    if (faceZ == null)
                    {
                        try
                        {
                            faceZ = floor.get_BoundingBox(null).Max.Z;
                        }
                        catch (Exception)
                        {
                            faceZ = null;
                        }
                    }

                    // 1) MOVE the slab's OWN vertices (sketch corners - outer
                    //    boundary AND hole loops) onto the terrain. Only ever
                    //    ADDING points left these behind at the level, which
                    //    tore the surface down to a 'set at zero' with a
                    //    doubled point beside every corner.
                    int cornersUp = 0, cornersLeft = 0, missed = 0;
                    var vertXy = new List<(double x, double y)>();
                    if (modify != null)
                    {
                        List<DrapeFloorLogic.ISlabVertex> verts;
                        try
                        {
                            verts = new List<DrapeFloorLogic.ISlabVertex>(editor.SlabShapeVertices);
                        }
                        catch (Exception)
                        {
                            verts = new List<DrapeFloorLogic.ISlabVertex>();
                        }
                        foreach (DrapeFloorLogic.ISlabVertex v in verts)
                        {
                            (double X, double Y, double Z)? vp;
                            try
                            {
                                vp = v.Position;
                            }
                            catch (Exception)
                            {
                                continue;
                            }
                            // a position Revit hands back empty fails HERE, outside the try, as in the Python
                            vertXy.Add((vp.Value.X, vp.Value.Y));
                            XYZ hit = GroundHit(vp.Value.X, vp.Value.Y);
                            if (hit == null)
                                missed += 1;
                            else if (DrapeFloorLogic.SetVertexZ(modify, v, hit.Z))
                                cornersUp += 1;
                            else
                                cornersLeft += 1;
                        }
                    }
                    else
                    {
                        log.Log("- this Revit's shape editor can't MOVE existing " +
                                "vertices - the sketch corners keep their level.");
                    }

                    // 2) the sampled points: an existing vertex is already
                    //    handled, so a sample sitting ON one is dropped - THAT
                    //    was the doubled point
                    if (vertXy.Count > 0)
                    {
                        var keep = new List<XYZ>();
                        foreach (XYZ p in pts)
                        {
                            bool onV = false;
                            foreach ((double vx, double vy) in vertXy)
                            {
                                if (DrapeFloorLogic.Sq(p.X - vx) + DrapeFloorLogic.Sq(p.Y - vy)
                                        <= DrapeFloorLogic.Sq(DrapeFloorLogic.VERTEX_XY_TOL))
                                {
                                    onV = true;
                                    break;
                                }
                            }
                            if (!onV)
                                keep.Add(p);
                        }
                        pts = keep;
                    }
                    if (cornersOnly && modify != null)
                        pts = new List<XYZ>();      // the slab's vertices ARE the corners

                    var adder = new DrapeFloorLogic.PointAdder(slab, editor, draw, modify, faceZ,
                                                               Doc.Regenerate, log.Log);

                    int added = 0, rejected = 0, nudged = 0;
                    foreach (XYZ p in pts)
                    {
                        XYZ hit = GroundHit(p.X, p.Y);
                        if (hit == null)
                        {
                            missed += 1;
                            continue;
                        }
                        if (adder.Add(hit.X, hit.Y, hit.Z))
                        {
                            added += 1;
                            continue;
                        }
                        // the slab rejected the point (curved edges are
                        // approximated by straight segments, so a point ON the
                        // true arc can sit just outside) - retry ~50 mm inward
                        // with a FRESH ray so the level stays on the terrain
                        XYZ q = NudgeInward(hit, polys);
                        XYZ h2 = null;
                        if (q != null)
                            h2 = GroundHit(q.X, q.Y);
                        if (h2 != null && adder.Add(h2.X, h2.Y, h2.Z))
                        {
                            added += 1;
                            nudged += 1;
                            continue;
                        }
                        rejected += 1;
                    }

                    totalAdded += added + cornersUp;
                    totalMissed += missed;
                    totalRejected += rejected;
                    log.Log(Py.Fmt("**Floor {}** - {} corner(s) lifted, {} point(s) " +
                                   "added{}{}{}{}",
                                   floor.Id, cornersUp, added,
                                   nudged != 0 ? Py.Fmt(" ({} nudged inward off a curved edge)",
                                                        nudged) : "",
                                   missed != 0 ? Py.Fmt(", {} no terrain hit", missed)
                                       : "",
                                   rejected != 0 ? Py.Fmt(", {} rejected by the slab", rejected)
                                       : "",
                                   cornersLeft != 0 ? Py.Fmt(", {} corner(s) would not move", cornersLeft)
                                       : ""));
                    if (rejected != 0 && !string.IsNullOrEmpty(adder.FirstError))
                    {
                        log.Log(Py.Fmt("- the slab's FIRST rejection said: **{}**",
                                       adder.FirstError));
                        if (firstReject == null)
                            firstReject = adder.FirstError;
                    }
                }
            });

            if (stateFromMesh != 0)
                log.Log(Py.Fmt("**{}** point(s) came from the terrain's own geometry - " +
                               "the view ray-cast missed them.", stateFromMesh));
            log.Close();
            if (totalAdded == 0 && totalRejected > 0)
                Forms.Alert(Py.Fmt("The terrain WAS found, but the slab REJECTED every " +
                                   "point ({}).\n\nRevit's reason (first refusal):\n" +
                                   "{}\n\nOther causes: the floor is in a GROUP, has a " +
                                   "SLOPE ARROW or a sloped sketch line, or its type " +
                                   "blocks shape editing.",
                                   totalRejected,
                                   !string.IsNullOrEmpty(firstReject) ? firstReject : "(none given)"));
            else if (totalAdded == 0)
                Forms.Alert(Py.Fmt("No terrain hits found - not by ray-casting in " +
                                   "view \"{}\", and not in the terrain geometry under " +
                                   "the floor(s) either.\n\nThe report window lists " +
                                   "what the rays DID hit and which terrain " +
                                   "candidates were read - check the floors actually " +
                                   "sit over the terrain in plan.", view3d.Name));
            else
                Forms.Alert(Py.Fmt("Done: {} point(s) added across {} floor(s), {} " +
                                   "ray(s) missed, {} rejected by the slab{}.",
                                   totalAdded, floors.Count, totalMissed,
                                   totalRejected,
                                   stateFromMesh != 0
                                       ? Py.Fmt(" ({} from the terrain's own geometry)",
                                                stateFromMesh)
                                       : ""));
        }
    }
}
