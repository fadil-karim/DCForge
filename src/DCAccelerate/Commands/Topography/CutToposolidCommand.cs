using System;
using System.Collections.Generic;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Cut Toposolid - excavate a Toposolid using the bottom outline of the
    /// current selection of ducts / conduit and electrical equipment
    /// (port of 03_Topography.panel/01_CutToposolid.pushbutton/script.py).
    ///
    /// Workflow:
    ///
    ///   1. Reads the *current selection*. Keeps model elements that have real
    ///      solid geometry (conduit, cable tray, ducts, fittings, electrical
    ///      equipment, etc.). Annotations and elements with no solid are skipped.
    ///   2. Asks you to pick the target Toposolid.
    ///   3. For each selected element it projects the solid straight down to get
    ///      the true bottom outline, builds a vertical void from that outline up to
    ///      just past the top of the Toposolid, and cuts the Toposolid with it via
    ///      InstanceVoidCutUtils.
    ///
    /// No 45 degree batter yet - the cut is a straight vertical prism. The cutter
    /// instances are left in the model (deleting them removes the cut) and tagged
    /// with the comment 'pyMEP_TopoCut' so they can be found later.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class CutToposolidCommand : DcaCommand
    {
        // -------------------------------------------------------------------
        // Helpers
        // -------------------------------------------------------------------

        /// <summary>
        /// True if the element yields at least one non-empty solid (recursing
        /// into family geometry).
        /// </summary>
        private static bool HasSolid(Element elem)
        {
            var opts = new Options();
            opts.ComputeReferences = false;
            opts.IncludeNonVisibleObjects = false;
            opts.DetailLevel = ViewDetailLevel.Fine;
            GeometryElement ge;
            try
            {
                ge = elem.get_Geometry(opts);
            }
            catch (Exception)
            {
                return false;
            }
            if (ge == null) return false;
            return GeomHasSolid(ge);
        }

        private static bool GeomHasSolid(GeometryElement geomElem)
        {
            foreach (GeometryObject g in geomElem)
            {
                if (g is Solid solid)
                {
                    if (solid.Volume > 1e-9 && solid.Faces.Size > 0) return true;
                }
                else if (g is GeometryInstance instance)
                {
                    try
                    {
                        if (GeomHasSolid(instance.GetInstanceGeometry())) return true;
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
            }
            return false;
        }

        private static string CatName(Element elem)
        {
            try
            {
                Category c = elem.Category;
                return c != null ? c.Name : "(no category)";
            }
            catch (Exception)
            {
                return "(no category)";
            }
        }

        /// <summary>
        /// Identify a Toposolid by its built-in category, without importing the
        /// Toposolid type (which only exists in Revit 2024+ assemblies).
        /// </summary>
        private static bool IsToposolid(Element elem)
        {
            if (elem == null) return false;
            try
            {
                Category cat = elem.Category;
                if (cat == null) return false;
#if REVIT2023_OR_GREATER
                return RevitUtil.IdValue(cat.Id) == RevitUtil.CatValue(BuiltInCategory.OST_Toposolid);
#else
                // Revit 2022 has no BuiltInCategory.OST_Toposolid: the script's comparison raised
                // there and the name test below decided, every time.
                return Py.Strip(CatName(elem)).ToLowerInvariant() == "toposolid";
#endif
            }
            catch (Exception)
            {
                // OST_Toposolid may not exist on very old API; fall back to name.
                return Py.Strip(CatName(elem)).ToLowerInvariant() == "toposolid";
            }
        }

        /// <summary>
        /// Every Toposolid in the model; null on a Revit version without
        /// Toposolids (2022 has no Toposolid category, 2023 the category but no
        /// Toposolid elements).
        /// </summary>
        private static IList<Element> AllToposolids(Document doc)
        {
#if REVIT2024_OR_GREATER
            return new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_Toposolid)
                .WhereElementIsNotElementType()
                .ToElements();
#else
            return null;
#endif
        }

        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "CutToposolid");
            Document doc = Doc;
            UIDocument uidoc = UiDoc;

            log.Log("### Cut Toposolid");

            // ---------------------------------------------------------------
            // 1. Gather the current selection -> cuttable elements
            // ---------------------------------------------------------------
            var selIds = new List<ElementId>(uidoc.Selection.GetElementIds());
            if (selIds.Count == 0)
            {
                Forms.Alert(
                    "Nothing is selected.\n\n" +
                    "Select the ducts / conduit and electrical equipment you want to cut " +
                    "out of the Toposolid, then run this again.",
                    title: "Cut Toposolid", exitscript: true);
                throw Script.Exit();
            }

            var cutIds = new List<ElementId>();
            int skipped = 0;
            var catCount = new Dictionary<string, int>();
            foreach (ElementId eid in selIds)
            {
                Element el = doc.GetElement(eid);
                if (el == null)
                {
                    skipped += 1;
                    continue;
                }
                // Skip any Toposolid that happens to be in the selection - it is a target,
                // not a cutter.
                if (IsToposolid(el))
                {
                    skipped += 1;
                    continue;
                }
                if (HasSolid(el))
                {
                    cutIds.Add(eid);
                    string cn = CatName(el);
                    catCount[cn] = Py.Get(catCount, cn, 0) + 1;
                }
                else
                {
                    skipped += 1;
                }
            }

            if (cutIds.Count == 0)
            {
                Forms.Alert(
                    "None of the selected elements have solid geometry to cut with.\n\n" +
                    "Select ducts / conduit / electrical equipment (model elements with " +
                    "3D geometry).",
                    title: "Cut Toposolid", exitscript: true);
                throw Script.Exit();
            }

            log.Log(Py.Fmt("Selected **{}** cuttable element(s); skipped {}.",
                           cutIds.Count, skipped));
            foreach (string cn in Py.Sorted(catCount.Keys))
                log.Log(Py.Fmt("  - {} x {}", catCount[cn], cn));

            // ---------------------------------------------------------------
            // 2. Pick the Toposolid
            // ---------------------------------------------------------------
            // If exactly one Toposolid exists in the model, offer to use it directly;
            // otherwise (or if the user prefers) pick interactively.
            IList<Element> found = AllToposolids(doc);
            if (found == null)
            {
                Forms.Alert(
                    "This version of Revit has no Toposolids.\n\n" +
                    "Cut Toposolid works in Revit 2024 and later.",
                    title: "Cut Toposolid", exitscript: true);
                throw Script.Exit();
            }
            var allTopo = new List<Element>(found);

            Element toposolid = null;
            if (allTopo.Count == 1)
            {
                Element only = allTopo[0];
                bool useIt = Forms.Alert(
                    Py.Fmt("Cut this Toposolid?\n\n  {}  (Id {})",
                           RevitUtil.SafeName(only), RevitUtil.IdValue(only.Id)),
                    title: "Cut Toposolid", yes: true, no: true);
                if (useIt) toposolid = only;
            }

            if (toposolid == null)
            {
                Element picked;
                try
                {
                    Reference reference = uidoc.Selection.PickObject(
                        ObjectType.Element, "Pick the Toposolid to cut");
                    picked = reference != null ? doc.GetElement(reference.ElementId) : null;
                }
                catch (Exception)
                {
                    picked = null;
                }
                if (picked == null)
                {
                    log.Log("No Toposolid picked - cancelled.");
                    log.Close();
                    throw Script.Exit();
                }
                if (!IsToposolid(picked))
                {
                    Forms.Alert(
                        Py.Fmt("That element is a '{}', not a Toposolid.\n\nRun again and pick a " +
                               "Toposolid.", CatName(picked)),
                        title: "Cut Toposolid", exitscript: true);
                    throw Script.Exit();
                }
                toposolid = picked;
            }

            log.Log(Py.Fmt("Toposolid: **{}** (Id {}).",
                           RevitUtil.SafeName(toposolid), RevitUtil.IdValue(toposolid.Id)));

            // ---------------------------------------------------------------
            // 3. Cut
            // ---------------------------------------------------------------
            TopoCut.CutResult res;
            try
            {
                res = TopoCut.CutToposolidFromElements(
                    doc, cutIds, toposolid,
                    topClearanceMm: 50.0,
                    log: log.Log);
            }
            catch (Exception ex)
            {
                Forms.Alert(ex.Message, title: "Cut Toposolid");
                log.Log(Py.Fmt("Error: {}", ex.Message));
                log.Close();
                throw Script.Exit();
            }

            log.Log("---");
            log.Log("### Done");
            log.Log(Py.Fmt("Cut **{}** of {} element(s) into the Toposolid.",
                           res.CutCount, cutIds.Count));

            if (res.NoGeometry.Count > 0)
                log.Log(Py.Fmt("- {} had no usable solid.", res.NoGeometry.Count));
            if (res.SilhouetteFailed.Count > 0)
                log.Log(Py.Fmt("- {} could not be projected to a bottom outline " +
                               "(or sit above the topo).", res.SilhouetteFailed.Count));
            if (res.FamilyFailed.Count > 0)
                log.Log(Py.Fmt("- {} failed during void-family creation.", res.FamilyFailed.Count));
            if (res.CutFailed.Count > 0)
                log.Log(Py.Fmt("- {} threw during the cut itself.", res.CutFailed.Count));

            if (res.CutCount != 0)
            {
                log.Log("");
                log.Log(Py.Fmt("Cutter instances are tagged with the comment " +
                               "`{}` so they can be found later. Deleting a cutter removes its " +
                               "cut.", TopoCut.CUTTER_MARK));
            }

            // Surface a short summary dialog too.
            string summary = Py.Fmt("Cut {} of {} selected element(s) into the Toposolid.",
                                    res.CutCount, cutIds.Count);
            int fails = res.NoGeometry.Count + res.SilhouetteFailed.Count +
                        res.FamilyFailed.Count + res.CutFailed.Count;
            if (fails != 0)
                summary += Py.Fmt("\n\n{} element(s) were skipped or failed - see the report " +
                                  "window for the breakdown.", fails);
            Forms.Alert(summary, title: "Cut Toposolid");

            log.Close();
            // Only auto-close the report when everything cut cleanly - if anything
            // failed, the summary dialog points the user at this window.
            if (fails == 0) output.SelfDestruct(8);
        }
    }
}
