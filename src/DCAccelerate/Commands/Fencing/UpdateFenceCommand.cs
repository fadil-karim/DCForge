using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Fencing > Update Fence - re-drape recorded fences after the line, the
    /// terrain OR the configuration changed; rebuild recorded fence networks
    /// (port of 03_Fencing.panel/02_UpdateFence.pushbutton/script.py). No
    /// dialog - every recorded fence updates in ONE go.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class UpdateFenceCommand : DcaCommand
    {
        /// <summary>One recorded fence resolved against the model and the current config.</summary>
        private sealed class Row
        {
            public JObj Rec;
            public Element Line;
            public List<TerrainItem> Terrains;
            public List<(JObj Inst, Element El)> Survivors;
            public JObj Eff;
            public List<Element> NetLines;
            public string Plan;
            public bool Superseded;
            public object SupersededBy;
        }

        private Document _doc;

        /// <summary>_nm - an element's name, "?" when it has none (unused by the script, kept as it has it).</summary>
        private static string Nm(Element el)
        {
            try
            {
                string n = el.Name;
                if (!string.IsNullOrEmpty(n)) return n;
            }
            catch (Exception) { }
            try
            {
                return FenceRevit.ElementName(el);
            }
            catch (Exception)
            {
                return "?";
            }
        }

        private Element ByUid(object uid)
        {
            if (!Py.Truthy(uid)) return null;
            try
            {
                return _doc.GetElement(Py.Str(uid));
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// The record's terrain element(s) still in the model - newer records
        /// carry terrain_uids (a config can drape over several topos), older
        /// ones a single terrain_uid.
        /// </summary>
        private List<TerrainItem> TerrainsOf(JObj rec)
        {
            object uidsObj = Py.Get(rec, "terrain_uids");
            var uids = new List<object>();
            if (Py.Truthy(uidsObj))
                uids.AddRange(((System.Collections.IEnumerable)uidsObj).Cast<object>());
            else if (Py.Truthy(Py.Get(rec, "terrain_uid")))
                uids.Add(rec["terrain_uid"]);
            var outList = new List<TerrainItem>();
            foreach (object uid in uids)
            {
                TerrainItem el = FenceRevit.TerrainByUid(_doc, uid);
                if (el != null) outList.Add(el);
            }
            return outList;
        }

        private static double Mm2Ft(object mm)
        {
            return UnitUtils.ConvertToInternalUnits(Py.Float(mm), UnitTypeId.Millimeters);
        }

        private List<(JObj Inst, Element El)> SurvivorsOf(JObj rec)
        {
            var survivors = new List<(JObj Inst, Element El)>();
            foreach (var instD in FenceTools.Dicts(Py.Get(rec, "instances")))
            {
                Element el = ByUid(Py.Get(instD, "uid"));
                if (el != null) survivors.Add(((JObj)instD, el));
            }
            return survivors;
        }

        /// <summary>Delete the instances and their foundations (each failure ignored).</summary>
        private void DeleteSurvivors(IEnumerable<(JObj Inst, Element El)> survivors)
        {
            foreach (var s in survivors)
            {
                try { _doc.Delete(s.El.Id); }
                catch (Exception) { }
                Element fEl = ByUid(Py.Get(s.Inst, "foundation_uid"));
                if (fEl != null)
                {
                    try { _doc.Delete(fEl.Id); }
                    catch (Exception) { }
                }
            }
        }

        protected override void Run()
        {
            Document doc = Doc;
            _doc = doc;
            Output output = Script.GetOutput();
            var log = new Logger(output, "UpdateFence");

            log.Log("### Update Fence");

            string @base = Path.Combine(Config.GetExportFolder(doc.Title), "project_files");
            JObj data = Fence.LoadFences(@base);
            var fences = (JArr)data["fences"];
            if (fences.Count == 0)
            {
                log.Log(UpdateFenceLogic.NONE_RECORDED_LOG);
                log.Close();
                Forms.Alert(UpdateFenceLogic.NONE_RECORDED, exitscript: true);
                throw Script.Exit();
            }

            JObj settings = Config.LoadSettings();
            var (markOn, markPrefix) = Fence.MarkSettings(settings);
            var tocSet = Fence.TocSettings(settings);
            (string Param, string Formula)? toc = tocSet.Enabled ? (tocSet.Param, tocSet.Formula) : ((string, string)?)null;
            var tocProbs = new List<string>();

            // ---- NEW lines: styled lines no record owns yet - a network they
            // TOUCH adopts them on update (the intersection becomes a corner)
            HashSet<string> boundStyles = UpdateFenceLogic.BoundStyles(Fence.GetConfigs(settings));
            HashSet<object> recordedUids = UpdateFenceLogic.RecordedUids(fences);
            var freeLines = new List<(Element El, IList<(double X, double Y, double Z)> Poly)>();
            if (boundStyles.Count > 0)
            {
                foreach (CurveElement el in new FilteredElementCollector(doc).OfClass(typeof(CurveElement)))
                {
                    try
                    {
                        if (!boundStyles.Contains(FenceRevit.LineStyleName(el))) continue;
                        if (recordedUids.Contains(el.UniqueId)) continue;
                        List<(double X, double Y, double Z)> pl = FenceRevit.Tessellate(el);
                        if (pl != null && pl.Count > 0 && Fence.PolyLength(pl) > 1e-9) freeLines.Add((el, pl));
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
            }
            var freeKeyed = freeLines.Select(f => (RevitUtil.IdValue(f.El.Id), f.Poly)).ToList();
            var claimed = new HashSet<long>();
            double touchTol = FenceRevit.Mm2Ft(FenceRevit.NODE_TOL_MM);

            // ---- resolve every record against the model + the CURRENT config ----
            var rows = new List<Row>();
            foreach (object recObj in fences)
            {
                var rec = (JObj)recObj;
                if (Equals(Py.Get(rec, "kind"), "network"))
                {
                    List<TerrainItem> nTerrains = TerrainsOf(rec);
                    var netLines = new List<Element>();
                    int goneLines = 0;
                    foreach (var l in FenceTools.Dicts(Py.Get(rec, "lines")))
                    {
                        Element el = ByUid(Py.Get(l, "uid"));
                        if (el == null) goneLines += 1;
                        else netLines.Add(el);
                    }
                    var nSurvivors = SurvivorsOf(rec);
                    var nNotes = new List<string>();
                    if (goneLines != 0) nNotes.Add(UpdateFenceLogic.GoneLines(goneLines));
                    // adopt free styled lines that TOUCH this network (chains of
                    // new lines join transitively)
                    int adopted = 0;
                    if (netLines.Count > 0)
                    {
                        var memberPolys = netLines.Select(el => FenceRevit.Tessellate((CurveElement)el))
                                                  .Where(pl => pl != null && pl.Count > 0)
                                                  .Select(pl => (IList<(double X, double Y, double Z)>)pl)
                                                  .ToList();
                        foreach (int i in UpdateFenceLogic.AdoptTouching(freeKeyed, claimed, memberPolys, touchTol))
                        {
                            netLines.Add(freeLines[i].El);
                            adopted += 1;
                        }
                    }
                    if (adopted != 0) nNotes.Add(UpdateFenceLogic.Joining(adopted));
                    string nPlan = UpdateFenceLogic.NetworkPlan(nTerrains.Count > 0, netLines.Count, nSurvivors.Count);
                    rows.Add(new Row
                    {
                        Rec = rec, Line = null, Terrains = nTerrains, Survivors = nSurvivors, Eff = null,
                        NetLines = netLines, Plan = UpdateFenceLogic.WithNotes(nPlan, nNotes),
                    });
                    continue;
                }
                Element lineEl = ByUid(Py.Get(rec, "line_uid"));
                List<TerrainItem> terrains = TerrainsOf(rec);
                var survivors = SurvivorsOf(rec);
                object cfgName = Py.Get(rec, "config");
                JObj eff = Fence.EffectiveConfig(settings, cfgName as string, rec);
                List<string> notes = UpdateFenceLogic.ConfigNotes(rec, eff, markOn, markPrefix);
                int gone = FenceTools.Len(Py.Get(rec, "instances")) - survivors.Count;
                if (gone != 0) notes.Add(UpdateFenceLogic.GonePosts(gone));

                int? nStations = null;
                if (lineEl != null && terrains.Count > 0)
                {
                    List<(double X, double Y, double Z)> poly = FenceRevit.Tessellate((CurveElement)lineEl);
                    if (poly != null && poly.Count > 0 && Fence.PolyLength(poly) > 1e-9)
                    {
                        List<double> dists = Fence.Stations(Fence.PolyLength(poly), Mm2Ft(eff["spacing_mm"]),
                                                            Py.Str(FenceTools.Or(Py.Get(rec, "justify"), Fence.JUSTIFY_START)),
                                                            Py.Truthy(eff["endpoints"]), Fence.IsClosed(poly));
                        nStations = dists.Count;
                    }
                }
                string plan = UpdateFenceLogic.FencePlan(
                    lineEl != null, terrains.Count > 0, nStations, survivors.Count,
                    Py.Truthy(Py.Get(rec, "instances")),
                    UpdateFenceLogic.FamiliesChanged(rec, eff, markOn, markPrefix));
                rows.Add(new Row
                {
                    Rec = rec, Line = lineEl, Terrains = terrains, Survivors = survivors, Eff = eff,
                    NetLines = null, Plan = UpdateFenceLogic.WithNotes(plan, notes),
                });
            }

            // ---- overlapping network records = the SAME fence stacked (records
            // from before superseding existed, or re-runs over split lines):
            // keep the NEWEST, mark the rest superseded
            List<Row> netRows = rows.Where(r => Equals(Py.Get(r.Rec, "kind"), "network")).ToList();
            foreach (var s in UpdateFenceLogic.Superseded(netRows.Select(r => (IDictionary<string, object>)r.Rec).ToList()))
            {
                Row row = netRows[s.Row];
                object keepId = Py.Get(netRows[s.Keep].Rec, "id");
                row.Superseded = true;
                row.SupersededBy = keepId;
                row.Plan = UpdateFenceLogic.SupersededPlan(keepId, s.GroupSize, row.Survivors.Count);
            }

            log.Log(Py.Fmt("**{}** fence(s) recorded.", rows.Count));

            // no confirmation dialog - EVERY recorded fence updates; the log
            // above already says what will happen per fence
            foreach (Row row in rows) log.Log(Py.Fmt("- {}: {}", Fence.FenceLabel(row.Rec), row.Plan));
            List<Row> picked = rows;

            View3D view3d = FenceRevit.FindView3d(doc);
            if (view3d == null)
            {
                log.Close();
                Forms.Alert(FenceTools.NO_VIEW3D, exitscript: true);
                throw Script.Exit();
            }
            ReferenceIntersector ri = FenceRevit.MakeIntersector(
                view3d, links: picked.Any(r => FenceRevit.AnyLinked(r.Terrains ?? new List<TerrainItem>())));
            List<Level> levels = FenceRevit.SortedLevels(doc);
            log.Log(Py.Fmt("Ray-casting in 3D view **{}**.", view3d.Name));

            var results = new List<(string Label, string Action, string Note)>();
            var updates = new List<JObj>();      // records to write back after the commit
            var drops = new List<object>();      // fence ids to drop

            var t = new Transaction(doc, Brand.Text("Update Fence"));
            t.Start();
            try
            {
                foreach (Row row in picked)
                {
                    JObj rec = row.Rec;
                    Element lineEl = row.Line;
                    List<TerrainItem> terrains = row.Terrains;
                    var survivors = row.Survivors;
                    JObj eff = row.Eff;
                    string label = Fence.FenceLabel(rec);
                    object fid = Py.Get(rec, "id");
                    if (Equals(Py.Get(rec, "kind"), "network"))
                    {
                        if (row.Superseded)
                        {
                            DeleteSurvivors(survivors);
                            if (UpdateFenceLogic.DropSuperseded(fid, row.SupersededBy)) drops.Add(fid);
                            results.Add((label, "superseded", UpdateFenceLogic.SupersededNote(row.SupersededBy, survivors.Count)));
                            continue;
                        }
                        if (terrains.Count == 0 || row.NetLines.Count == 0)
                        {
                            if (survivors.Count == 0)
                            {
                                drops.Add(fid);
                                results.Add((label, "dropped", UpdateFenceLogic.NET_DROPPED));
                            }
                            else
                            {
                                results.Add((label, "skipped", UpdateFenceLogic.NET_SKIPPED));
                            }
                            continue;
                        }
                        if (survivors.Count == 0)
                        {
                            // every post deleted by hand = the fence was removed
                            // on purpose - resurrecting it would DOUBLE anything
                            // modelled since
                            drops.Add(fid);
                            results.Add((label, "dropped", UpdateFenceLogic.NET_POSTS_GONE));
                            continue;
                        }
                        // the old posts go and the network is re-modelled in
                        // one sub-transaction: a rebuild that stops undoes the
                        // deletion, so the posts and the record stay as they were
                        List<JObj> netRecords;
                        List<string> netNotes;
                        int placed, missedN;
                        using (var sub = new SubTransaction(doc))
                        {
                            sub.Start();
                            try
                            {
                                DeleteSurvivors(survivors);
                                (netRecords, netNotes, placed, missedN) = FenceRevit.ModelNetwork(
                                    doc, row.NetLines.Cast<CurveElement>(), terrains, Fence.GetConfigs(settings), view3d,
                                    markOpts: (markOn, markPrefix), tocOpts: toc);
                            }
                            catch (ValueError ex)
                            {
                                sub.RollBack();
                                results.Add((label, "failed", ex.Message));
                                continue;
                            }
                            sub.Commit();
                        }
                        foreach (string nn in netNotes) log.Log(Py.Fmt("- network {}: {}", fid, nn));
                        updates.Add(UpdateFenceLogic.UpdatedNetwork(
                            rec, netRecords,
                            row.NetLines.Select(el => (el.UniqueId, FenceRevit.LineStyleName(el))),
                            FenceTools.Stamp(DateTime.Now)));
                        results.Add((label, "rebuilt", UpdateFenceLogic.NetworkRebuilt(survivors.Count, placed, missedN)));
                        continue;
                    }
                    if (lineEl == null || terrains.Count == 0)
                    {
                        if (survivors.Count == 0)
                        {
                            drops.Add(fid);
                            results.Add((label, "dropped", UpdateFenceLogic.FENCE_DROPPED));
                        }
                        else
                        {
                            results.Add((label, "skipped", UpdateFenceLogic.FENCE_SKIPPED));
                        }
                        continue;
                    }

                    List<(double X, double Y, double Z)> poly = FenceRevit.Tessellate((CurveElement)lineEl);
                    if (poly == null || poly.Count == 0 || Fence.PolyLength(poly) <= 1e-9)
                    {
                        results.Add((label, "skipped", UpdateFenceLogic.NO_LENGTH));
                        continue;
                    }
                    double length = Fence.PolyLength(poly);
                    List<double> dists = Fence.Stations(length, Mm2Ft(eff["spacing_mm"]),
                                                        Py.Str(FenceTools.Or(Py.Get(rec, "justify"), Fence.JUSTIFY_START)),
                                                        Py.Truthy(eff["endpoints"]), Fence.IsClosed(poly));
                    if (dists.Count == 0)
                    {
                        results.Add((label, "skipped", UpdateFenceLogic.NO_STATIONS));
                        continue;
                    }
                    if (dists.Count > Fence.MAX_INSTANCES)
                    {
                        results.Add((label, "skipped", UpdateFenceLogic.OverCap(dists.Count)));
                        continue;
                    }

                    double rayZ = FenceRevit.RayStartZ(terrains.Concat(new TerrainItem[] { lineEl }));
                    HashSet<object> terrainId = FenceRevit.TerrainKeys(terrains);
                    double extraRot = Py.Radians(Py.Float(eff["rotation_deg"]));
                    List<string> cfgNotes = UpdateFenceLogic.ConfigNotes(rec, eff, markOn, markPrefix);

                    if (survivors.Count == 0 && Py.Truthy(Py.Get(rec, "instances")))
                    {
                        drops.Add(fid);
                        results.Add((label, "dropped", UpdateFenceLogic.FENCE_POSTS_GONE));
                        continue;
                    }
                    var pairs = Fence.PairStations(survivors.Select(s => s.Inst).ToList(), dists);
                    if (UpdateFenceLogic.FamiliesChanged(rec, eff, markOn, markPrefix)) pairs = null;
                    List<JObj> records;
                    List<double> missed;
                    int failed;
                    string action, note;
                    var coordParams = (eff["easting_param"] == null ? null : Py.Str(eff["easting_param"]),
                                       eff["northing_param"] == null ? null : Py.Str(eff["northing_param"]));
                    if (pairs != null)
                    {
                        var elByUid = new Dictionary<object, Element>();
                        foreach (var s in survivors) elByUid[Py.Get(s.Inst, "uid")] = s.El;
                        var triples = pairs.Select(p => (p.Instance, elByUid[Py.Get(p.Instance, "uid")], p.Station)).ToList();
                        (records, missed, failed) = FenceRevit.MoveInstances(
                            doc, triples, poly, terrainId, ri, rayZ, extraRot,
                            coordParams: coordParams, toc: toc, tocProblems: tocProbs, cfg: eff);
                        action = "moved";
                        note = UpdateFenceLogic.MovedNote(records.Count, missed.Count, failed);
                    }
                    else
                    {
                        var bad = new List<string>();

                        FamilySymbol Resolve(object lbl, string[] cats, string what)
                        {
                            if (!Py.Truthy(lbl)) return null;
                            FamilySymbol sym = FenceRevit.SymbolByLabel(doc, Py.Str(lbl), cats);
                            if (sym == null) bad.Add(UpdateFenceLogic.NotInModel(what, Py.Str(lbl)));
                            return sym;
                        }

                        FamilySymbol postSymbol = Resolve(eff["post"], Fence.POST_CATEGORIES, "post");
                        FamilySymbol foundationSymbol = Resolve(eff["foundation"], Fence.FOUNDATION_CATEGORIES, "foundation");
                        bool samePosts = Py.Truthy(eff["same_end_posts"]);
                        bool sameFnds = Py.Truthy(eff["same_end_foundations"]);
                        var ends = FenceTools.EndSymbols(
                            samePosts, sameFnds, postSymbol, foundationSymbol,
                            () => Resolve(eff["end_post"], Fence.POST_CATEGORIES, "end post"),
                            () => Resolve(eff["end_foundation"], Fence.FOUNDATION_CATEGORIES, "end foundation"));
                        if (bad.Count > 0)
                        {
                            results.Add((label, "failed", string.Join("; ", bad)));
                            continue;
                        }
                        var main = FenceTools.Promote(postSymbol, foundationSymbol);
                        var endMain = FenceTools.Promote(ends.EndPost, ends.EndFoundation);
                        if (main.Primary == null && endMain.Primary == null)
                        {
                            results.Add((label, "failed", UpdateFenceLogic.PLACES_NOTHING));
                            continue;
                        }
                        // the families are all there: only now do the old posts go
                        DeleteSurvivors(survivors);
                        FamilySymbol panelSymbol = null;
                        if (Py.Truthy(eff["panel"]))
                        {
                            panelSymbol = FenceRevit.SymbolByLabel(doc, Py.Str(eff["panel"]), Fence.PANEL_CATEGORIES);
                            if (panelSymbol == null) log.Log(UpdateFenceLogic.MissingPanel(fid, eff["panel"]));
                        }
                        var pick = FenceRevit.StationPick(dists, length, main.Primary, main.Secondary,
                                                          endMain.Primary, endMain.Secondary, samePosts, sameFnds);
                        object pwp = eff["panel_width_param"];
                        string why;
                        (records, missed, failed, why) = FenceRevit.PlaceInstances(
                            doc, pick, poly, dists, terrainId, ri, rayZ, levels, extraRot,
                            panelSymbol: panelSymbol,
                            panelWidthParam: Py.Truthy(pwp) ? Py.Str(pwp) : null,
                            coordParams: coordParams,
                            marks: FenceTools.Marks(markOn, markPrefix, dists.Count),
                            toc: toc, tocProblems: tocProbs, cfg: eff);
                        action = "rebuilt";
                        note = UpdateFenceLogic.RebuiltNote(survivors.Count, records.Count, why);
                    }
                    note = UpdateFenceLogic.FinishNote(note, cfgNotes, missed.Count, failed);

                    updates.Add(UpdateFenceLogic.UpdatedRecord(rec, eff, records, markOn, markPrefix,
                                                               FenceTools.Stamp(DateTime.Now)));
                    results.Add((label, action, note));
                }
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

            // registry writes AFTER the model commit, so a rollback never leaves
            // the record pointing at instances that were not really changed
            foreach (JObj rec in updates)
            {
                try
                {
                    Fence.UpdateFence(@base, rec);
                }
                catch (Exception ex)
                {
                    log.Log(Py.Fmt("! could not save fence {}: {}", Py.Get(rec, "id"), ex.Message));
                }
            }
            foreach (object fid in drops)
            {
                try
                {
                    Fence.DropFence(@base, fid);
                }
                catch (Exception) { }
            }

            foreach (string line in UpdateFenceLogic.SummaryLines(results)) log.Log(line);
            log.Close();
            Forms.Alert(UpdateFenceLogic.FinishedMessage(results), title: "Fences updated");
        }
    }
}
