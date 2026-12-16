using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI.Selection;
using DCForge.Core;
using DCForge.Framework;
using DCForge.Lib;

namespace DCForge.Commands
{
    /// <summary>
    /// Fencing > Fence Network - model a whole fence layout from its LINES:
    /// each line's LINE STYLE picks its fence configuration, corners get the
    /// highest-priority end post, the in-between posts run at the spacing
    /// (port of 03_Fencing.panel/03_FenceNetwork.pushbutton/script.py).
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class FenceNetworkCommand : DcfCommand
    {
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

        /// <summary>
        /// Pre-selected model lines, or a normal multi-select: click lines
        /// AND/OR drag a selection box (the filter lets only curves in) - press
        /// ENTER (or hit FINISH on the options bar) to lock the selection in;
        /// ESC cancels.
        /// </summary>
        private List<CurveElement> GetLines()
        {
            List<CurveElement> picked = RevitSelection.Get().Elements.OfType<CurveElement>().ToList();
            if (picked.Count > 0) return picked;
            IList<Reference> refs;
            try
            {
                using (new EnterFinishesPick(UiApp))
                {
                    refs = UiDoc.Selection.PickObjects(ObjectType.Element, new LineFilter(), FenceNetworkLogic.PICK_PROMPT);
                }
            }
            catch (Exception)
            {
                return new List<CurveElement>();
            }
            var got = new List<CurveElement>();
            var seen = new HashSet<long>();
            foreach (Reference r in refs)
            {
                Element el = Doc.GetElement(r.ElementId);
                if (el is CurveElement ce && !seen.Contains(RevitUtil.IdValue(el.Id)))
                {
                    seen.Add(RevitUtil.IdValue(el.Id));
                    got.Add(ce);
                }
            }
            return got;
        }

        protected override void Run()
        {
            Document doc = Doc;
            Output output = Script.GetOutput();
            var log = new Logger(output, "FenceNetwork");

            log.Log("### Fence Network");

            JObj settings = Config.LoadSettings();
            JObj cfgs = Fence.GetConfigs(settings);
            var tocSet = Fence.TocSettings(settings);
            (string Param, string Formula)? toc = tocSet.Enabled ? (tocSet.Param, tocSet.Formula) : ((string, string)?)null;
            Dictionary<string, string> bound = FenceNetworkLogic.Bound(cfgs);
            if (bound.Count == 0)
            {
                log.Log(FenceNetworkLogic.NOT_BOUND_LOG);
                log.Close();
                Forms.Alert(FenceNetworkLogic.NOT_BOUND, exitscript: true);
                throw Script.Exit();
            }

            List<CurveElement> lines = GetLines();
            if (lines.Count == 0)
            {
                log.Log("No lines picked - nothing modelled.");
                log.Close();
                throw Script.Exit();
            }
            log.Log(Py.Fmt("**{}** line(s) picked.", lines.Count));

            var styles = new Dictionary<string, int>();
            foreach (CurveElement el in lines)
            {
                string st = FenceRevit.LineStyleName(el);
                styles[st] = Py.Get(styles, st, 0) + 1;
            }

            // terrain: the highest-priority MAPPED config decides (named
            // topos / AUTO under the lines) - an empty answer falls back to
            // picking it like before
            var terrains = new List<TerrainItem>();
            string tCfg = FenceNetworkLogic.TerrainConfig(cfgs, styles);
            if (tCfg != null)
            {
                var resolved = FenceRevit.ResolveTerrains(
                    doc, (JObj)cfgs[tCfg],
                    lines.Select(FenceRevit.Tessellate).Where(pl => pl != null && pl.Count > 0)
                         .Select(pl => (IList<(double X, double Y, double Z)>)pl).ToList());
                terrains = resolved.Items;
                if (!string.IsNullOrEmpty(resolved.Note)) log.Log(FenceNetworkLogic.TerrainNote(tCfg, resolved.Note));
            }
            if (terrains.Count == 0)
            {
                bool linksOk = FenceNetworkLogic.LinksOk(cfgs);
                TerrainItem picked = FenceRevit.PickTerrain(UiDoc, doc, links: linksOk);
                if (picked == null)
                {
                    log.Log("No terrain picked - nothing modelled.");
                    log.Close();
                    throw Script.Exit();
                }
                terrains = new List<TerrainItem> { picked };
            }

            // mapping preview - what will happen, before anything is placed
            List<string> linesTxt = FenceNetworkLogic.PreviewLines(styles, bound, cfgs);
            foreach (string lt in linesTxt) log.Log("- " + lt);
            // a skipped style next to a config bound to a style NO picked
            // line carries is almost always a RENAMED line style
            string hint = FenceNetworkLogic.Hint(styles, bound, cfgs);
            if (hint != null) log.Log("! " + hint);
            string prioTxt = FenceNetworkLogic.PriorityText(cfgs);
            log.Log(FenceNetworkLogic.PriorityLine(prioTxt));
            if (!Forms.Alert(FenceNetworkLogic.Confirm(linesTxt, hint, prioTxt), yes: true, no: true))
            {
                log.Log("Cancelled - nothing modelled.");
                log.Close();
                throw Script.Exit();
            }

            View3D view3d = FenceRevit.FindView3d(doc);
            if (view3d == null)
            {
                log.Close();
                Forms.Alert(FenceTools.NO_VIEW3D, exitscript: true);
                throw Script.Exit();
            }

            // re-modelling over lines an OLD network record covers REPLACES
            // it - its posts go, its record goes, no doubling
            string @base = Path.Combine(Config.GetExportFolder(doc.Title), "project_files");
            var lineUids = new HashSet<object>(lines.Select(el => (object)el.UniqueId));
            var polys = lines.Select(FenceRevit.Tessellate).Where(pl => pl != null && pl.Count > 0).ToList();
            double nearTol = FenceRevit.Mm2Ft(FenceRevit.NODE_TOL_MM);

            // An old network record over the SAME fence: shared line uid, or
            // (after the lines were SPLIT into new ids) surviving posts sitting
            // ON the new lines.
            bool Covers(IDictionary<string, object> r0)
            {
                if (FenceTools.Dicts(Py.Get(r0, "lines")).Any(l => lineUids.Contains(Py.Get(l, "uid")))) return true;
                foreach (var instD in FenceTools.Dicts(Py.Get(r0, "instances")))
                {
                    Element el0;
                    XYZ lp;
                    try
                    {
                        object u = Py.Get(instD, "uid");
                        el0 = doc.GetElement(Py.Truthy(u) ? Py.Str(u) : "");
                        lp = ((LocationPoint)el0.Location).Point;
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                    if (el0 == null) continue;
                    foreach (var pl in polys)
                    {
                        var pr = Fence.ProjectToPoly(pl, lp.X, lp.Y);
                        if (pr != null && pr.Value.Away <= nearTol) return true;
                    }
                }
                return false;
            }

            var stale = new List<JObj>();
            foreach (object o in (JArr)Fence.LoadFences(@base)["fences"])
            {
                var r0 = (JObj)o;
                if (Equals(Py.Get(r0, "kind"), "network") && Covers(r0)) stale.Add(r0);
            }

            List<JObj> records;
            List<string> notes;
            int placed, missed;
            var t = new Transaction(doc, Brand.Text("Fence Network"));
            t.Start();
            try
            {
                foreach (JObj r0 in stale)
                {
                    int gone = 0;
                    foreach (var instD in FenceTools.Dicts(Py.Get(r0, "instances")))
                    {
                        foreach (object uid in new[] { Py.Get(instD, "uid"), Py.Get(instD, "foundation_uid") })
                        {
                            if (!Py.Truthy(uid)) continue;
                            Element el0 = doc.GetElement(Py.Str(uid));
                            if (el0 != null)
                            {
                                try
                                {
                                    doc.Delete(el0.Id);
                                    gone += 1;
                                }
                                catch (Exception) { }
                            }
                        }
                    }
                    log.Log(FenceNetworkLogic.Superseding(Py.Get(r0, "id"), gone));
                }
                (records, notes, placed, missed) = FenceRevit.ModelNetwork(
                    doc, lines, terrains, cfgs, view3d, say: log.Log,
                    markOpts: Fence.MarkSettings(settings), tocOpts: toc);
                t.Commit();
            }
            catch (ValueError ex)
            {
                try { t.RollBack(); }
                catch (Exception) { }
                t.Dispose();
                log.Log(Py.Fmt("! {}", ex.Message));
                log.Close();
                Forms.Alert(FenceNetworkLogic.Stopped(ex.Message), exitscript: true);
                throw Script.Exit();
            }
            catch (Exception)
            {
                try { t.RollBack(); }
                catch (Exception) { }
                t.Dispose();
                throw;
            }
            t.Dispose();

            if (missed != 0) log.Log(Py.Fmt("! **{}** point(s) had NO terrain hit.", missed));
            log.Log(Py.Fmt("**{}** instance(s) placed.", placed));

            foreach (JObj r0 in stale)
            {
                try
                {
                    Fence.DropFence(@base, Py.Get(r0, "id"));
                }
                catch (Exception) { }
            }

            long? netId = null;
            if (records.Count > 0)
            {
                try
                {
                    // terrains[0].UniqueId: a LINKED first terrain is a
                    // (link, element) tuple in the Python, which has no
                    // UniqueId - the record then fails like this.
                    if (terrains[0].IsLinked) throw new Exception("'tuple' object has no attribute 'UniqueId'");
                    JObj rec = FenceNetworkLogic.Record(
                        terrains[0].Element.UniqueId, terrains.Select(FenceRevit.TerrainUid),
                        lines.Select(el => (el.UniqueId, FenceRevit.LineStyleName(el))),
                        records, FenceTools.Stamp(DateTime.Now));
                    netId = Fence.AddFence(@base, rec);
                    log.Log(FenceNetworkLogic.Recorded(netId.Value));
                }
                catch (Exception ex)
                {
                    log.Log(Py.Fmt("! could not record the network for updates: {}", ex.Message));
                }
            }

            log.Close();
            if (placed == 0)
                Forms.Alert(FenceNetworkLogic.NOTHING_PLACED);
            else
                Forms.Alert(FenceNetworkLogic.Done(placed, missed, netId));
        }
    }
}
