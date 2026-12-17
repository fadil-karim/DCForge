using System;
using System.Collections.Generic;
using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using DCAccelerate.Core;
using Application = Autodesk.Revit.ApplicationServices.Application;

namespace DCAccelerate.Lib
{
    // Revit half of lib/pymep_topo_cut.py (the result container, the numbers and the
    // template search live in src/DCAccelerate.Core/Lib/TopoCut.cs)
    public static partial class TopoCut
    {
        /// <summary>What a cut run did, element by element (the container itself is in the Core half).</summary>
        public sealed class CutResult : CutResult<ElementId>
        {
        }

        private static void Say(Action<string> log, string msg)
        {
            if (log != null) log(msg);
        }

        // -----------------------------------------------------------------
        // Geometry helpers
        // -----------------------------------------------------------------

        /// <summary>
        /// Yield every non-empty Solid in a GeometryElement, recursing into
        /// GeometryInstances (so family geometry like equipment is included).
        /// </summary>
        private static IEnumerable<Solid> IterSolids(GeometryElement geomElem)
        {
            if (geomElem == null) yield break;
            foreach (GeometryObject g in geomElem)
            {
                if (g is Solid solid)
                {
                    if (solid.Volume > 1e-9 && solid.Faces.Size > 0) yield return solid;
                }
                else if (g is GeometryInstance instance)
                {
                    GeometryElement instGeom = instance.GetInstanceGeometry();
                    foreach (Solid s in IterSolids(instGeom)) yield return s;
                }
            }
        }

        /// <summary>All solids for an element at fine detail, in model coordinates.</summary>
        private static List<Solid> ElementSolids(Element elem)
        {
            var opts = new Options();
            opts.ComputeReferences = false;
            opts.IncludeNonVisibleObjects = false;
            opts.DetailLevel = ViewDetailLevel.Fine;
            GeometryElement ge = elem.get_Geometry(opts);
            return new List<Solid>(IterSolids(ge));
        }

        /// <summary>Return (min_z, max_z) in feet across all solid vertices, or (null, null).</summary>
        private static (double? lo, double? hi) SolidsMinZAndTop(IEnumerable<Solid> solids)
        {
            var zs = new List<double>();
            foreach (Solid s in solids)
            {
                BoundingBoxXYZ bb = s.GetBoundingBox();     // solid-local box; transform corners
                // GetBoundingBox returns a box in the solid's own coordinate space.
                // For Revit solids from get_Geometry this space is the model space,
                // but the Transform may be non-identity, so apply it.
                Transform tf = bb.Transform;
                foreach (double ix in new[] { bb.Min.X, bb.Max.X })
                {
                    foreach (double iy in new[] { bb.Min.Y, bb.Max.Y })
                    {
                        foreach (double iz in new[] { bb.Min.Z, bb.Max.Z })
                        {
                            XYZ p = tf.OfPoint(new XYZ(ix, iy, iz));
                            zs.Add(p.Z);
                        }
                    }
                }
            }
            return MinZAndTop(zs);
        }

        /// <summary>
        /// Project the union of solids straight down onto a horizontal plane
        /// at zPlaneFt and return a list of CurveLoop describing the outer
        /// bottom outline. Uses ExtrusionAnalyzer on each solid; loops are
        /// returned in the analyzer's plane (which we set at zPlaneFt) so
        /// they already sit at the correct elevation.
        ///
        /// Returns an empty list if no analyzer succeeds.
        /// </summary>
        private static List<CurveLoop> BottomOutlineLoops(IEnumerable<Solid> solids, double zPlaneFt)
        {
            var origin = new XYZ(0.0, 0.0, zPlaneFt);
            // Plane through origin with normal +Z; in-plane axes X and Y.
            Plane plane = Plane.CreateByNormalAndOrigin(XYZ.BasisZ, origin);

            var loops = new List<CurveLoop>();
            foreach (Solid s in solids)
            {
                ExtrusionAnalyzer analyzer;
                try
                {
                    analyzer = ExtrusionAnalyzer.Create(s, plane, XYZ.BasisZ);
                }
                catch (Exception)
                {
                    continue;
                }
                Face baseFace;
                try
                {
                    baseFace = analyzer.GetExtrusionBase();
                }
                catch (Exception)
                {
                    continue;
                }
                if (baseFace == null) continue;
                // The face's edge loops are the projected outline. Pull each loop's
                // curves into a CurveLoop. The face lies in our plane (z = zPlaneFt).
                IList<CurveLoop> faceLoops;
                try
                {
                    faceLoops = baseFace.GetEdgesAsCurveLoops();
                }
                catch (Exception)
                {
                    faceLoops = null;
                }

                if (faceLoops != null && faceLoops.Count > 0)
                {
                    foreach (CurveLoop cl in faceLoops) loops.Add(cl);
                }
                else
                {
                    // Fallback: rebuild from EdgeLoops if GetEdgesAsCurveLoops missing.
                    foreach (EdgeArray edgeArray in baseFace.EdgeLoops)
                    {
                        var curves = new List<Curve>();
                        foreach (Edge e in edgeArray) curves.Add(e.AsCurve());
                        CurveLoop cl = CurvesToLoop(curves);
                        if (cl != null) loops.Add(cl);
                    }
                }
            }
            return loops;
        }

        /// <summary>Build a CurveLoop from an unordered list of contiguous curves.</summary>
        private static CurveLoop CurvesToLoop(IEnumerable<Curve> curves)
        {
            try
            {
                var cl = new CurveLoop();
                foreach (Curve c in curves) cl.Append(c);
                return cl;
            }
            catch (Exception)
            {
                // Try reversing / reordering minimally - Revit edge arrays are
                // usually already contiguous, so a plain append normally works.
                return null;
            }
        }

        /// <summary>The outer boundary loops of a projected outline (the rule is in the Core half).</summary>
        private static List<CurveLoop> OuterLoopOnly(IList<CurveLoop> loops)
        {
            return OuterLoopOnly(loops, cl => LoopPlanArea(cl));
        }

        /// <summary>Signed area of a CurveLoop projected to XY (shoelace on tessellation).</summary>
        private static double LoopPlanArea(CurveLoop cl)
        {
            var pts = new List<(double X, double Y)>();
            foreach (Curve c in cl)
            {
                foreach (XYZ p in c.Tessellate()) pts.Add((p.X, p.Y));
            }
            return LoopPlanArea(pts);
        }

        // -----------------------------------------------------------------
        // Void family generation
        // -----------------------------------------------------------------

        /// <summary>
        /// Locate a Generic Model family template (.rft). Tries the app's
        /// family template path for common localised names; raises if none
        /// found.
        /// </summary>
        private static string VoidFamilyTemplatePath(Application app)
        {
            string @base = "";
            try
            {
                @base = app.FamilyTemplatePath ?? "";
            }
            catch (Exception)
            {
                @base = "";
            }
            return VoidFamilyTemplatePath(@base);
        }

        /// <summary>
        /// Return a copy of <paramref name="curve"/> with every point moved
        /// to z = zFt, so the profile lies exactly on the horizontal sketch
        /// plane. Lines and arcs are rebuilt analytically; anything else is
        /// approximated by a polyline through its tessellation. Returns null
        /// if it cannot be rebuilt.
        /// </summary>
        private static Curve FlattenCurveToZ(Curve curve, double zFt)
        {
            XYZ Flat(XYZ p)
            {
                return new XYZ(p.X, p.Y, zFt);
            }

            try
            {
                if (curve is Line)
                {
                    XYZ p0 = Flat(curve.GetEndPoint(0));
                    XYZ p1 = Flat(curve.GetEndPoint(1));
                    if (p0.DistanceTo(p1) < 1e-9) return null;
                    return Line.CreateBound(p0, p1);
                }

                if (curve is Arc)
                {
                    XYZ p0 = Flat(curve.GetEndPoint(0));
                    XYZ p1 = Flat(curve.GetEndPoint(1));
                    XYZ mid = Flat(curve.Evaluate(0.5, true));
                    try
                    {
                        return Arc.Create(p0, p1, mid);
                    }
                    catch (Exception)
                    {
                        // Degenerate arc after flattening - fall back to a chord.
                        if (p0.DistanceTo(p1) < 1e-9) return null;
                        return Line.CreateBound(p0, p1);
                    }
                }

                // Generic curve: approximate with the first/last tessellation chord.
                var pts = new List<XYZ>(curve.Tessellate());
                if (pts.Count >= 2)
                {
                    XYZ p0 = Flat(pts[0]);
                    XYZ p1 = Flat(pts[pts.Count - 1]);
                    if (p0.DistanceTo(p1) < 1e-9) return null;
                    return Line.CreateBound(p0, p1);
                }
            }
            catch (Exception)
            {
                return null;
            }
            return null;
        }

        /// <summary>
        /// Create a family document containing a single void extrusion of
        /// <paramref name="loops"/> from zBottomFt to zTopFt, with 'Cut with
        /// Voids When Loaded' = yes. Returns the open family Document
        /// (caller loads then closes it).
        /// </summary>
        private static Document BuildVoidFamilyDoc(Application app, string templatePath, IEnumerable<CurveLoop> loops,
                                                   double zBottomFt, double zTopFt)
        {
            Document fdoc = app.NewFamilyDocument(templatePath);

            using (var t = new Transaction(fdoc, "Build void extrusion"))
            {
                t.Start();
                try
                {
                    // Sketch plane at z_bottom (the family create extrusion takes a plane
                    // and a positive extrusion depth measured along the plane normal).
                    var origin = new XYZ(0.0, 0.0, zBottomFt);
                    Plane plane = Plane.CreateByNormalAndOrigin(XYZ.BasisZ, origin);
                    SketchPlane sp = SketchPlane.Create(fdoc, plane);

                    // Convert CurveLoops -> CurveArrArray expected by NewExtrusion.
                    // NewExtrusion requires every profile curve to lie *on* the sketch
                    // plane. The analyzer base face is already at z_bottom_ft, but float
                    // noise can put a vertex a hair off-plane and make NewExtrusion throw,
                    // so each curve is flattened to exactly z_bottom_ft first.
                    var arrArr = new CurveArrArray();
                    foreach (CurveLoop cl in loops)
                    {
                        var ca = new CurveArray();
                        foreach (Curve c in cl)
                        {
                            Curve fc = FlattenCurveToZ(c, zBottomFt);
                            if (fc != null) ca.Append(fc);
                        }
                        if (ca.Size > 0) arrArr.Append(ca);
                    }

                    double depth = zTopFt - zBottomFt;
                    if (depth <= 0) throw new ValueError("Void extrusion depth must be positive.");

                    // is_solid = False -> a void form.
                    fdoc.FamilyCreate.NewExtrusion(false, arrArr, sp, depth);

                    // Make the void unattached & cutting: set the family's
                    // "Cut with Voids When Loaded" flag. This is a *family parameter*,
                    // so it must be set through the FamilyManager, not via
                    // OwnerFamily.get_Parameter(...).Set(...) (which returns null).
                    // The family has no solid of its own, so the void cuts nothing
                    // inside the family and therefore stays "unattached" - exactly what
                    // InstanceVoidCutUtils.AddInstanceVoidCut requires.
                    try
                    {
                        FamilyManager fm = fdoc.FamilyManager;
                        FamilyParameter fp = fm.get_Parameter(BuiltInParameter.FAMILY_ALLOW_CUT_WITH_VOIDS);
                        if (fp != null) fm.Set(fp, 1);
                    }
                    catch (Exception) { }

                    t.Commit();
                }
                catch (Exception)
                {
                    t.RollBack();
                    t.Dispose();        // let go of the transaction before its document closes
                    try
                    {
                        fdoc.Close(false);
                    }
                    catch (Exception) { }
                    throw;
                }
            }

            return fdoc;
        }

        /// <summary>
        /// Save the family doc to a temp .rfa and close it. Returns the file's
        /// path; LoadSavedFamily loads it and removes it.
        /// </summary>
        private static string SaveFamilyDoc(Document fdoc, string familyName)
        {
            string tmpDir = MkDTemp("pymep_topocut_");
            string rfaPath = Path.Combine(tmpDir, familyName + ".rfa");

            var sao = new SaveAsOptions();
            sao.OverwriteExistingFile = true;
            fdoc.SaveAs(rfaPath, sao);
            fdoc.Close(false);
            return rfaPath;
        }

        /// <summary>
        /// Load the saved .rfa into <paramref name="doc"/> (inside the caller's
        /// open Transaction), return the loaded Family element. The temp file
        /// is removed afterwards.
        /// </summary>
        private static Family LoadSavedFamily(Document doc, string rfaPath, string familyName)
        {
            Family loadedFamily;
            bool ok = doc.LoadFamily(rfaPath, out loadedFamily);
            Family fam = ok ? loadedFamily : null;

            try
            {
                // os.remove raises when the file is not there, which also skips the rmdir
                if (File.Exists(rfaPath))
                {
                    File.Delete(rfaPath);
                    Directory.Delete(Path.GetDirectoryName(rfaPath));      // os.rmdir: only an empty folder goes
                }
            }
            catch (Exception) { }

            if (!ok || fam == null)
            {
                // LoadFamily returns False if a family of the same name already
                // exists; fetch it by name in that case.
                fam = null;
                foreach (Element e in new FilteredElementCollector(doc).OfClass(typeof(Family)))
                {
                    var f = (Family)e;
                    if (RevitUtil.SafeName(f) == familyName)
                    {
                        fam = f;
                        break;
                    }
                }
            }
            return fam;
        }

        /// <summary>Return the (activated) first FamilySymbol of a loaded family.</summary>
        private static FamilySymbol FirstSymbol(Document doc, Family family)
        {
            var symIds = new List<ElementId>(family.GetFamilySymbolIds());
            if (symIds.Count == 0) return null;
            var sym = (FamilySymbol)doc.GetElement(symIds[0]);
            if (sym == null) return null;
            if (!sym.IsActive)
            {
                sym.Activate();
                doc.Regenerate();
            }
            return sym;
        }

        // -----------------------------------------------------------------
        // Main entry point
        // -----------------------------------------------------------------

        /// <summary>
        /// Cut <paramref name="toposolid"/> upward with the bottom outline of
        /// each element.
        ///
        ///   doc:            active Document.
        ///   elementIds:     the ElementIds to cut with.
        ///   toposolid:      the Toposolid Element to cut.
        ///   topClearanceMm: extra height (mm) the void rises ABOVE the top
        ///                   of the Toposolid, so the cut fully breaks the
        ///                   surface.
        ///   log:            optional log callback.
        ///
        /// Returns: CutResult.
        /// </summary>
        public static CutResult CutToposolidFromElements(Document doc, IEnumerable<ElementId> elementIds, Element toposolid,
                                                         double topClearanceMm = 50.0, Action<string> log = null)
        {
            Application app = doc.Application;
            var result = new CutResult();

            if (!InstanceVoidCutUtilsCanCut(toposolid))
                throw new ValueError(
                    "The chosen Toposolid reports it cannot be cut by a void " +
                    "(InstanceVoidCutUtils.CanBeCutWithVoid == False). Check that the " +
                    "element really is a Toposolid and not a legacy Toposurface, and " +
                    "that it is not in a linked model.");

            // Top of the toposolid bounding box (model Z, feet) - all voids rise to
            // this plus clearance so the cut clears the surface everywhere.
            BoundingBoxXYZ topoBb = toposolid.get_BoundingBox(null);
            if (topoBb == null) throw new ValueError("Could not read the Toposolid bounding box.");
            double topoTopFt = topoBb.Max.Z;
            double zTopFt = ZTop(topoTopFt, topClearanceMm);

            string templatePath = VoidFamilyTemplatePath(app);
            Say(log, Py.Fmt("Void template: `{}`", Path.GetFileName(templatePath)));
            Say(log, Py.Fmt("Cut rises to Z = top of topo + {:.0f} mm.", topClearanceMm));

            foreach (ElementId eid in elementIds)
            {
                Element elem = doc.GetElement(eid);
                if (elem == null) continue;

                List<Solid> solids = ElementSolids(elem);
                if (solids.Count == 0)
                {
                    result.NoGeometry.Add(eid);
                    continue;
                }

                double? minZFt = SolidsMinZAndTop(solids).lo;
                if (minZFt == null)
                {
                    result.NoGeometry.Add(eid);
                    continue;
                }

                if (minZFt.Value >= zTopFt)
                {
                    // Element sits above the topo top - nothing meaningful to cut.
                    result.SilhouetteFailed.Add(eid);
                    continue;
                }

                // Bottom outline at the element's lowest plane.
                List<CurveLoop> loops = BottomOutlineLoops(solids, minZFt.Value);
                loops = OuterLoopOnly(loops);
                if (loops.Count == 0)
                {
                    result.SilhouetteFailed.Add(eid);
                    continue;
                }

                string familyName = VoidFamilyName(RevitUtil.IdValue(eid));

                // Build the void family for this element and save it to disk - the
                // family document's own transaction; none is open in the model.
                string rfaPath;
                try
                {
                    Document fdoc = BuildVoidFamilyDoc(
                        app, templatePath, loops, minZFt.Value, zTopFt);
                    rfaPath = SaveFamilyDoc(fdoc, familyName);
                }
                catch (Exception ex)
                {
                    Say(log, Py.Fmt("  - element {}: family build failed ({})",
                                    RevitUtil.IdValue(eid), ex.Message));
                    result.FamilyFailed.Add(eid);
                    continue;
                }

                // One transaction per element: load the family, activate its type,
                // place the instance at the origin (void carries world coords) and
                // cut. Any failure rolls all of it back.
                using (var t = new Transaction(doc, Py.Fmt("Cut Toposolid with element {}",
                                                            RevitUtil.IdValue(eid))))
                {
                    t.Start();
                    FamilySymbol sym;
                    try
                    {
                        Family fam = LoadSavedFamily(doc, rfaPath, familyName);
                        sym = fam != null ? FirstSymbol(doc, fam) : null;
                    }
                    catch (Exception ex)
                    {
                        t.RollBack();
                        Say(log, Py.Fmt("  - element {}: family build failed ({})",
                                        RevitUtil.IdValue(eid), ex.Message));
                        result.FamilyFailed.Add(eid);
                        continue;
                    }
                    if (sym == null)
                    {
                        t.RollBack();
                        result.FamilyFailed.Add(eid);
                        continue;
                    }

                    try
                    {
                        // The Python first tries a two-argument NewFamilyInstance(location,
                        // symbol); Revit has no such overload, so that call always failed and
                        // its fallback - this (location, symbol, StructuralType) one - ran.
                        FamilyInstance inst = doc.Create.NewFamilyInstance(new XYZ(0, 0, 0), sym, StructuralType.NonStructural);
                        doc.Regenerate();

                        // Stamp a comment so cutters can be found / removed later.
                        try
                        {
                            Parameter cp = inst.get_Parameter(
                                BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
                            if (cp != null && !cp.IsReadOnly) cp.Set(CUTTER_MARK);
                        }
                        catch (Exception) { }

                        InstanceVoidCutUtilsAdd(doc, toposolid, inst);
                        t.Commit();
                        result.CutCount += 1;
                        result.CutterIds.Add(inst.Id);
                    }
                    catch (Exception ex)
                    {
                        t.RollBack();
                        Say(log, Py.Fmt("  - element {}: cut failed ({})",
                                        RevitUtil.IdValue(eid), ex.Message));
                        result.CutFailed.Add(eid);
                    }
                }
            }

            return result;
        }

        // -----------------------------------------------------------------
        // Thin wrappers around InstanceVoidCutUtils so the calls sit in one place.
        // -----------------------------------------------------------------

        public static bool InstanceVoidCutUtilsCanCut(Element element)
        {
            return InstanceVoidCutUtils.CanBeCutWithVoid(element);
        }

        public static void InstanceVoidCutUtilsAdd(Document doc, Element element, Element cuttingInstance)
        {
            InstanceVoidCutUtils.AddInstanceVoidCut(doc, element, cuttingInstance);
        }

        // -----------------------------------------------------------------
        // Module notes
        // -----------------------------------------------------------------
        // Why generate void families instead of native Toposolid void editing?
        //
        //   * Revit's interactive "Cut Geometry" / model-in-place void workflow on
        //     Toposolids is notoriously unreliable (Autodesk + RevitForum threads
        //     report "nothing happens", "cannot delete joined elements", phase and
        //     join conflicts). There is no public API to add a sketched void to a
        //     Toposolid's own definition.
        //   * InstanceVoidCutUtils.AddInstanceVoidCut is the documented, stable API
        //     for cutting a host with an unattached family void, and Toposolid is a
        //     supported host (CanBeCutWithVoid gates this). One cutter family
        //     instance per element keeps each cut independently removable.
        //
        // Coordinate handling: ExtrusionAnalyzer base loops and the void extrusion
        // are built directly in model coordinates (feet) at the element's true min Z,
        // so the placed family instance needs no transform - it is dropped at the
        // origin and its geometry already lands in the right place.
    }
}
