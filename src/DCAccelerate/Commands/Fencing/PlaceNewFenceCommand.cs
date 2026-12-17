using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using DCAccelerate.UI;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Fencing > Place New Fence - pick a line and a terrain, place the fence
    /// configuration's post + foundation along the line (port of
    /// 03_Fencing.panel/01_PlaceNewFence.pushbutton/script.py).
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class PlaceNewFenceCommand : DcaCommand
    {
        // ------------------------------------------------------------- selection
        private sealed class LineFilter : ISelectionFilter
        {
            public bool AllowElement(Element elem)
            {
                return elem is CurveElement;
            }

            public bool AllowReference(Reference reference, XYZ point)
            {
                return false;
            }
        }

        // The script defines this filter but picks the terrain through
        // FenceRevit.PickTerrain - kept as the Python has it.
        private sealed class TerrainFilter : ISelectionFilter
        {
            private static readonly HashSet<long> TERRAIN_CATS = FenceRevit.TerrainCatIds();

            public bool AllowElement(Element elem)
            {
                try
                {
                    return TERRAIN_CATS.Contains(RevitUtil.IdValue(elem.Category.Id));
                }
                catch (Exception)
                {
                    return false;
                }
            }

            public bool AllowReference(Reference reference, XYZ point)
            {
                return false;
            }
        }

        private Element PickOne(ISelectionFilter selFilter, string prompt)
        {
            try
            {
                Reference r = UiDoc.Selection.PickObject(ObjectType.Element, selFilter, prompt);
                return Doc.GetElement(r.ElementId);
            }
            catch (Exception)            // ESC / right-click
            {
                return null;
            }
        }

        // ------------------------------------------------------------------- run
        protected override void Run()
        {
            Document doc = Doc;
            Output output = Script.GetOutput();
            var log = new Logger(output, "PlaceNewFence");
            log.Log("### Place New Fence");

            JObj settings = Config.LoadSettings();

            var win = new FenceWindow(settings, Py.Fmt("{} configuration(s) saved", Fence.GetConfigs(settings).Count));
            win.ShowDialog();
            if (win.Result == null)
            {
                log.Log("Cancelled - nothing placed.");
                log.Close();
                throw Script.Exit();
            }
            JObj opt = win.Result;

            settings[Fence.SETTINGS_JUSTIFY] = opt["justify"];
            settings[Fence.SETTINGS_LAST] = opt["config"];
            var (markOn, markPrefix) = Fence.MarkSettings(settings);
            var tocSet = Fence.TocSettings(settings);
            (string Param, string Formula)? toc = tocSet.Enabled ? (tocSet.Param, tocSet.Formula) : ((string, string)?)null;
            var tocProbs = new List<string>();

            try
            {
                Config.SaveSettings(settings);
            }
            catch (Exception) { }

            log.Log(PlaceNewFenceLogic.ConfigLine(opt));

            // The config's family in THIS model - a named-but-missing family
            // aborts loudly rather than placing a wrong fence.
            FamilySymbol Resolve(object label, string[] cats, string what)
            {
                if (!Py.Truthy(label)) return null;
                string lbl = Py.Str(label);
                FamilySymbol sym = FenceRevit.SymbolByLabel(doc, lbl, cats);
                if (sym == null)
                {
                    var msg = PlaceNewFenceLogic.MissingFamily(what, lbl);
                    log.Log(msg.Log);
                    log.Close();
                    Forms.Alert(msg.Alert, exitscript: true);
                    throw Script.Exit();
                }
                return sym;
            }

            FamilySymbol postSymbol = Resolve(opt["post"], Fence.POST_CATEGORIES, "post");
            FamilySymbol foundationSymbol = Resolve(opt["foundation"], Fence.FOUNDATION_CATEGORIES, "foundation");
            FamilySymbol panelSymbol = null;
            if (Py.Truthy(opt["panel"]))
            {
                panelSymbol = FenceRevit.SymbolByLabel(doc, Py.Str(opt["panel"]), Fence.PANEL_CATEGORIES);
                if (panelSymbol == null) log.Log(PlaceNewFenceLogic.MissingPanel(opt["panel"]));
            }
            bool samePosts = Py.Truthy(opt["same_end_posts"]);
            bool sameFnds = Py.Truthy(opt["same_end_foundations"]);
            var ends = FenceTools.EndSymbols(
                samePosts, sameFnds, postSymbol, foundationSymbol,
                () => Resolve(opt["end_post"], Fence.POST_CATEGORIES, "end post"),
                () => Resolve(opt["end_foundation"], Fence.FOUNDATION_CATEGORIES, "end foundation"));
            // the PRIMARY carries the record; a foundation-only pair
            // promotes the foundation to primary
            var main = FenceTools.Promote(postSymbol, foundationSymbol);
            var endMain = FenceTools.Promote(ends.EndPost, ends.EndFoundation);

            Element lineEl = PickOne(new LineFilter(), "Pick the LINE to fence along");
            if (lineEl == null)
            {
                log.Log("No line picked - nothing placed.");
                log.Close();
                throw Script.Exit();
            }

            List<(double X, double Y, double Z)> poly = FenceRevit.Tessellate((CurveElement)lineEl);
            if (poly == null || poly.Count == 0)
            {
                log.Close();
                Forms.Alert("That line has no geometry curve.", exitscript: true);
                throw Script.Exit();
            }
            double length = Fence.PolyLength(poly);
            if (length <= 1e-9)
            {
                log.Close();
                Forms.Alert("That line has no length.", exitscript: true);
                throw Script.Exit();
            }
            bool closed = Fence.IsClosed(poly);
            log.Log(PlaceNewFenceLogic.LineLine(RevitUtil.IdValue(lineEl.Id), length, closed));

            // terrain: the CONFIG decides (named topos / AUTO under the
            // line) - an empty answer falls back to picking it
            var resolved = FenceRevit.ResolveTerrains(doc, opt, new[] { (IList<(double X, double Y, double Z)>)poly });
            List<TerrainItem> terrains = resolved.Items;
            if (!string.IsNullOrEmpty(resolved.Note)) log.Log("- " + resolved.Note);
            if (terrains.Count == 0)
            {
                TerrainItem terrain = FenceRevit.PickTerrain(UiDoc, doc, links: Py.Truthy(Py.Get(opt, "link_terrain")));
                if (terrain == null)
                {
                    log.Log("No terrain picked - nothing placed.");
                    log.Close();
                    throw Script.Exit();
                }
                terrains = new List<TerrainItem> { terrain };
            }

            double spacingFt = UnitUtils.ConvertToInternalUnits(Py.Float(opt["spacing_mm"]), UnitTypeId.Millimeters);
            List<double> dists = Fence.Stations(length, spacingFt, Py.Str(opt["justify"]),
                                                Py.Truthy(opt["endpoints"]), closed);
            if (dists.Count == 0)
            {
                log.Close();
                Forms.Alert(PlaceNewFenceLogic.NoStations(opt["spacing_mm"], length), exitscript: true);
                throw Script.Exit();
            }
            if (dists.Count > Fence.MAX_INSTANCES)
            {
                log.Close();
                Forms.Alert(PlaceNewFenceLogic.OverCap(dists.Count, opt["spacing_mm"], length), exitscript: true);
                throw Script.Exit();
            }
            log.Log(Py.Fmt("**{}** station(s) along the line.", dists.Count));

            View3D view3d = FenceRevit.FindView3d(doc);
            if (view3d == null)
            {
                log.Close();
                Forms.Alert(FenceTools.NO_VIEW3D, exitscript: true);
                throw Script.Exit();
            }

            ReferenceIntersector ri = FenceRevit.MakeIntersector(view3d, links: FenceRevit.AnyLinked(terrains));
            double rayZ = FenceRevit.RayStartZ(terrains.Concat(new TerrainItem[] { lineEl }));
            HashSet<object> terrainId = FenceRevit.TerrainKeys(terrains);
            log.Log(Py.Fmt("Ray-casting in 3D view **{}** onto **{}**.",
                           view3d.Name, string.Join(", ", terrains.Select(FenceRevit.TerrainDisplay))));
            List<Level> levels = FenceRevit.SortedLevels(doc);

            object dimsObj = Py.Get(opt, "dims");
            var cfgForDims = new JObj(Py.Truthy(dimsObj) ? (JObj)dimsObj : new JObj());
            cfgForDims["same_ends"] = opt["same_ends"];
            cfgForDims["same_end_posts"] = opt["same_end_posts"];
            cfgForDims["same_end_foundations"] = opt["same_end_foundations"];
            var pick = FenceRevit.StationPick(dists, length, main.Primary, main.Secondary,
                                              endMain.Primary, endMain.Secondary, samePosts, sameFnds);

            List<JObj> records;
            List<double> missed;
            int failed;
            string why;
            var t = new Transaction(doc, Brand.Text("Place New Fence"));
            t.Start();
            try
            {
                object pwp = opt["panel_width_param"];
                (records, missed, failed, why) = FenceRevit.PlaceInstances(
                    doc, pick, poly, dists, terrainId, ri, rayZ, levels,
                    extraRot: Py.Radians(Py.Float(opt["rotation_deg"])),
                    panelSymbol: panelSymbol,
                    panelWidthParam: Py.Truthy(pwp) ? Py.Str(pwp) : null,
                    coordParams: (opt["easting_param"] == null ? null : Py.Str(opt["easting_param"]),
                                  opt["northing_param"] == null ? null : Py.Str(opt["northing_param"])),
                    marks: FenceTools.Marks(markOn, markPrefix, dists.Count),
                    toc: toc, tocProblems: tocProbs, cfg: cfgForDims);
                t.Commit();
            }
            catch (Exception)
            {
                try { t.RollBack(); }
                catch (Exception) { }
                throw;
            }
            finally
            {
                t.Dispose();
            }

            if (tocProbs.Count > 0) log.Log(Py.Fmt("! TOC: {}", tocProbs[0]));
            if (missed.Count > 0) log.Log(PlaceNewFenceLogic.MissedLine(missed));
            if (failed != 0) log.Log(PlaceNewFenceLogic.FailedLine(failed, why));
            log.Log(Py.Fmt("**{}** instance(s) placed.", records.Count));

            long? fenceId = null;
            if (records.Count > 0)
            {
                try
                {
                    string @base = Path.Combine(Config.GetExportFolder(doc.Title), "project_files");
                    JObj rec = PlaceNewFenceLogic.Record(
                        opt, lineEl.UniqueId, terrains.Select(FenceRevit.TerrainUid).ToList(),
                        postSymbol != null, foundationSymbol != null, panelSymbol != null,
                        markOn, markPrefix, records, FenceTools.Stamp(DateTime.Now));
                    fenceId = Fence.AddFence(@base, rec);
                    log.Log(PlaceNewFenceLogic.Recorded(fenceId.Value));
                }
                catch (Exception ex)
                {
                    log.Log(Py.Fmt("! could not record the fence for updates: {}", ex.Message));
                }
            }

            log.Close();
            if (records.Count == 0)
                Forms.Alert(PlaceNewFenceLogic.NothingPlaced(view3d.Name));
            else
                Forms.Alert(PlaceNewFenceLogic.Done(records.Count, missed.Count, failed, fenceId));
        }
    }
}
