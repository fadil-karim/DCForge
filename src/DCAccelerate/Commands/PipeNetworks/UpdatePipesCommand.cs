using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using DCAccelerate.UI;

using L = DCAccelerate.Lib.LinesToPipesLogic;
using P2 = (double x, double y);

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Pipe Networks > Update Pipes (port of
    /// 07_PipeNetworks.panel/02_UpdatePipes.pushbutton/script.py) - update
    /// the RECORDED Lines to Pipes network for the lines and worksets YOU
    /// CHOOSE, in place.
    ///
    /// The dialog's filters (style prefix / line style / workset) pick the
    /// SCOPE. The lines are re-read as they are now, solved exactly like
    /// Lines to Pipes (per-style gradients, Invert Level heads + one outfall
    /// click), and every recorded pipe of the scope is RE-GRADED by
    /// re-setting its curve - element ids, and therefore drawing tags,
    /// survive. Only the scope's fittings are deleted and rebuilt (a
    /// connected tee blocks a curve change); pipes whose line is gone or now
    /// splits differently are swept; scoped lines NEW to the record are
    /// created fresh and start tracking. Everything else in the record is
    /// left alone.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class UpdatePipesCommand : DcaCommand
    {
        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "UpdatePipes");
            Document doc = Doc;
            UIDocument uidoc = UiDoc;

            log.Log("### Update Pipes");

            List<string> styles = LinesToPipes.LineStyleOptions(doc);
            List<string> worksets = LinesToPipes.WorksetOptions(doc);
            var ptOpts = ConnectFixtures.ListPipeTypeOptions(doc);
            var stOpts = ConnectFixtures.ListSystemTypeOptions(doc);
            var segOpts = PipeSizes.ListPipeSegments(doc);
            if (ptOpts.Count == 0 || stOpts.Count == 0)
            {
                Forms.Alert("This model needs at least one pipe type and one piping system type.", exitscript: true);
                throw Script.Exit();
            }

            JObj settings = Config.LoadSettings();
            var (markers, unsetMarkers) = LinesToPipes.FindInvertMarkers(doc);

            var win = new LinesToPipesWindow(doc, styles, worksets, ptOpts, stOpts, segOpts, settings, markers.Count);
            win.ShowDialog();
            if (win.Result == null)
            {
                log.Log("Cancelled - nothing changed.");
                log.Close();
                throw Script.Exit();
            }

            LinesToPipesWindow.Options opt = win.Result;
            settings["lines_style"] = opt.Style;
            settings["lines_prefix"] = opt.Prefix;
            settings["lines_workset"] = string.IsNullOrEmpty(opt.Workset) ? L.ANY_WORKSET : opt.Workset;
            settings["lines_dia_mm"] = opt.DiaMm;
            settings["lines_slope"] = opt.SlopeN;
            if (markers.Count == 0)
                settings["lines_invert_m"] = opt.InvertM;
            settings["lines_pipe_type"] = opt.AutoType ? null : opt.PipeType.name;
            settings["lines_segment"] = opt.Segment.HasValue ? opt.Segment.Value.name : null;
            settings["lines_sys_type"] = opt.SysType.name;
            try
            {
                Config.SaveSettings(settings);
            }
            catch (Exception) { }

            var lines = LinesToPipesWindow.GatherLines(doc, opt.Style, opt.Workset, opt.Prefix);
            log.Log(Py.Fmt("**{}** line(s), dia **{:.0f} mm**{}, default gradient **1:{:g}**, " +
                           "outfall invert **{:.3f} m**",
                           lines.Count, opt.DiaMm,
                           opt.Segment.HasValue ? Py.Fmt(" on segment **{}**", opt.Segment.Value.name) : "",
                           opt.SlopeN, opt.InvertM));

            // ---------------------------------------------------------------------------
            // per-line slopes from the line style names
            // ---------------------------------------------------------------------------
            List<(P2 a, P2 b)> linesMm = lines.Select(r => (r.a, r.b)).ToList();
            var (slopes, customIdx, styled, defaulted) = L.StyleSlopes(lines.Select(r => r.style).ToList(), opt.SlopeN);
            log.Log(Py.Fmt("Slopes: **{}** from their style name, **{}** at the default " +
                           "1:{:g}, **{}** 'Slope Custom'.", styled, defaulted, opt.SlopeN, customIdx.Count));

            // slopes remembered from an earlier build pre-fill the plan window
            JObj prev = LinesToPipes.LoadLinesRecord(Path.Combine(Config.GetExportFolder(doc.Title), "project_files"));
            JObj prevCustom = L.RecordObj(prev, "custom_slopes");
            if (customIdx.Count > 0)
            {
                Dictionary<int, double> preset = L.CustomPreset(customIdx, i => lines[i].el.UniqueId, prevCustom);
                Dictionary<int, double> got = LinesCustomUi.AskCustomSlopes(linesMm, customIdx, preset);
                if (got == null)
                {
                    log.Log("Custom slopes cancelled - nothing changed.");
                    log.Close();
                    throw Script.Exit();
                }
                foreach (var kv in got)
                {
                    slopes[kv.Key] = kv.Value;
                    log.Log(Py.Fmt("- custom line at ({:.1f}, {:.1f}) m: **1:{:g}**",
                                   linesMm[kv.Key].a.x / 1000.0, linesMm[kv.Key].a.y / 1000.0, kv.Value));
                }
            }

            // ---------------------------------------------------------------------------
            // heads + outfall: Invert Level marker nodes pin the HIGH ends; ONE
            // click marks the LOW (outfall) end, which needs no node. Without
            // markers the click is the outfall and the typed invert applies.
            // ---------------------------------------------------------------------------
            List<(P2 xy, double z)> sources = null;
            if (markers.Count > 0)
            {
                // the LINES' work plane is the datum the typed inverts sit above -
                // grab it and resolve every marker against it
                double? datumFt = null;
                foreach (var r in lines)
                {
                    datumFt = LinesToPipes.WorkplaneZFt(r.el);
                    if (datumFt.HasValue)
                        break;
                }
                if (datumFt.HasValue)
                    log.Log(Py.Fmt("Datum from the lines' work plane: internal **{:.3f} m** - " +
                                   "typed inverts are measured above it.",
                                   datumFt.Value * LinesToPipes.MM_PER_FT / 1000.0));
                else
                    log.Log("! the lines expose no work plane - marker levels fall " +
                            "back to each marker's own level");
                (markers, unsetMarkers) = LinesToPipes.FindInvertMarkers(doc, datumZFt: datumFt);
                sources = new List<(P2 xy, double z)>();
                foreach (var (_, mxy, mz) in markers)
                {
                    sources.Add((mxy, mz));
                    log.Log(Py.Fmt("- Invert Level node at ({:.1f}, {:.1f}) m -> HEAD at " +
                                   "**{:.3f} m** - the network falls from it toward the " +
                                   "outfall you click",
                                   mxy.x / 1000.0, mxy.y / 1000.0, mz / 1000.0));
                }
            }

            foreach (var (_, uxy) in unsetMarkers)
            {
                log.Log(Py.Fmt("! Invert Level node at ({:.1f}, {:.1f}) m has NO 'Invert " +
                               "Level' value typed - it pins NOTHING (it used to pin at its " +
                               "own placement height and steepen that branch; type the " +
                               "invert to make it a head)", uxy.x / 1000.0, uxy.y / 1000.0));
            }

            P2 pickMm;
            Reference rf;
            try
            {
                rf = uidoc.Selection.PickObject(
                    ObjectType.Element,
                    markers.Count > 0
                        ? "Click a line near the network's LOW (outfall) end - the " +
                          "Invert Level nodes are the heads it falls from"
                        : "Click a line NEAR ITS OUTFALL END - pipes fall toward it");
            }
            catch (Exception)
            {
                log.Log("Pick cancelled - nothing changed.");
                log.Close();
                throw Script.Exit();
            }
            Element pickEl = doc.GetElement(rf.ElementId);
            XYZ gp = rf.GlobalPoint;
            if (gp != null)
            {
                pickMm = (gp.X * LinesToPipes.MM_PER_FT, gp.Y * LinesToPipes.MM_PER_FT);
            }
            else
            {
                Curve crv = ((CurveElement)pickEl).GeometryCurve;
                XYZ p = crv.GetEndPoint(0);
                pickMm = (p.X * LinesToPipes.MM_PER_FT, p.Y * LinesToPipes.MM_PER_FT);
            }

            // ---------------------------------------------------------------------------
            // tracked UPDATE: existing pipes are re-curved IN PLACE (element ids -
            // and therefore drawing tags - survive); only the fittings are removed
            // up front, since a connected tee blocks a curve change. Leftover old
            // pipes (their line gone or split differently) are swept afterwards.
            // ---------------------------------------------------------------------------
            JObj prevLinePipes = L.RecordObj(prev, "line_pipes");
            JObj prevFittingLines = L.RecordObj(prev, "fitting_lines");
            JArr prevFittingUids = L.RecordArr(prev, "fitting_uids");
            if (prevLinePipes.Count == 0)
            {
                Forms.Alert("Nothing updatable is recorded for this model (or the " +
                            "record is from an older pyMEP) - run Lines to Pipes " +
                            "first; every build it records can then be updated " +
                            "here.", exitscript: true);
                throw Script.Exit();
            }
            var scopeUids = new HashSet<string>(lines.Select(r => r.el.UniqueId));
            List<string> inScope = UpdatePipesLogic.InScope(prevLinePipes, scopeUids);
            List<string> fresh = UpdatePipesLogic.Fresh(scopeUids, prevLinePipes);
            log.Log(Py.Fmt("Scope: **{}** line(s) - **{}** recorded (updated in place), " +
                           "**{}** new to the record (created fresh).",
                           lines.Count, inScope.Count, fresh.Count));

            var reuse = new Dictionary<int, List<Element>>();
            var reusableUids = new List<string>();          // a set: each uid once
            var reusableSeen = new HashSet<string>();
            for (int i = 0; i < lines.Count; i++)
            {
                var pool = new List<Element>();
                JArr recorded = prevLinePipes.Get(lines[i].el.UniqueId) as JArr ?? new JArr();
                foreach (object uidObj in recorded)
                {
                    Element pEl;
                    try
                    {
                        // a non-text entry matches no GetElement overload (TypeError in the Python)
                        pEl = uidObj is string uidS ? doc.GetElement(uidS) : null;
                    }
                    catch (Exception)
                    {
                        pEl = null;
                    }
                    if (pEl is Pipe)
                    {
                        pool.Add(pEl);
                        if (reusableSeen.Add((string)uidObj))
                            reusableUids.Add((string)uidObj);
                    }
                }
                if (pool.Count > 0)
                    reuse[i] = pool;
            }

            int DeleteUids(IEnumerable<string> uids, string label)
            {
                using (var tOld = new Transaction(doc, Brand.Text("Lines to Pipes - " + label)))
                {
                    ReplaceStructure.Quiet(tOld);
                    tOld.Start();
                    int gone = 0;
                    try
                    {
                        foreach (string uid in uids)
                        {
                            Element el;
                            try
                            {
                                el = doc.GetElement(uid);
                            }
                            catch (Exception)
                            {
                                el = null;
                            }
                            if (el != null)
                            {
                                try
                                {
                                    doc.Delete(el.Id);
                                    gone += 1;
                                }
                                catch (Exception) { }
                            }
                        }
                        tOld.Commit();
                    }
                    catch (Exception)
                    {
                        if (tOld.HasStarted() && !tOld.HasEnded())
                            tOld.RollBack();
                        throw;
                    }
                    return gone;
                }
            }

            // only the fittings that belong ENTIRELY to the scope are removed -
            // fittings bridging out of the scope stay (a pipe they still hold is
            // replaced with a fresh one and noted)
            var (delFits, legacyKept) = UpdatePipesLogic.FittingsToDelete(
                prevFittingLines, prevFittingUids, scopeUids, prevLinePipes);
            if (legacyKept)
            {
                // older record: fittings not mapped to their lines - safe to drop
                // them all only when the scope covers every recorded line
                log.Log("! this record predates per-line fittings - update with a " +
                        "filter covering ALL recorded lines once to upgrade it; " +
                        "fittings are kept this run (blocked pipes get fresh " +
                        "replacements).");
            }
            if (delFits.Count > 0)
            {
                int gone = DeleteUids(delFits, "remove the scope's fittings");
                log.Log(Py.Fmt("Fittings removed in scope: **{}** - existing pipes stay and " +
                               "are re-graded in place, so drawing tags keep their host.", gone));
            }

            // ---------------------------------------------------------------------------
            // solve + build (existing pipes re-curved via the reuse pools)
            // ---------------------------------------------------------------------------
            LinesToPipes.Solution sol = LinesToPipes.Solve(linesMm, pickMm, slopes, sources: sources);

            foreach (string s in sol.Skipped)
                log.Log(Py.Fmt("- {}", s));
            log.Log(Py.Fmt("**{}** run(s), **{}** tee(s), **{}** elbow(s) to build.",
                           sol.Runs.Count, sol.Tees.Count, sol.Elbows.Count));
            if (sol.Runs.Count == 0)
            {
                Forms.Alert("Nothing to build - see the report for why every line was skipped.", exitscript: true);
                throw Script.Exit();
            }

            LinesToPipes.BuildResult res;
            try
            {
                res = LinesToPipes.BuildNetworkPipes(doc, sol, opt.SysType.id, opt.PipeType.id, opt.DiaMm,
                                                     markers.Count > 0 ? 0.0 : opt.InvertM,
                                                     log: log.Log,
                                                     segmentId: opt.Segment.HasValue ? opt.Segment.Value.seg.Id : null,
                                                     reuse: reuse);
            }
            catch (Exception ex) when (!(ex is ScriptExit))
            {
                log.Log(Py.FormatExc(ex));
                Forms.Alert(Py.Fmt("Nothing was built - the model is unchanged.\n\n{}", ex.Message),
                            title: "Update Pipes", exitscript: true);
                throw Script.Exit();
            }

            // sweep old pipes that no run reused (their line is gone or now
            // splits differently) - AFTER the build so a failure leaves them be
            try
            {
                var keptUids = new HashSet<string>();
                foreach (Element el2 in res.ReusedElements ?? new List<Element>())
                {
                    try
                    {
                        keptUids.Add(el2.UniqueId);
                    }
                    catch (Exception) { }
                }
                List<string> stale = UpdatePipesLogic.Stale(reusableUids, keptUids);
                if (stale.Count > 0)
                {
                    int gone2 = DeleteUids(stale, "sweep stale pipes");
                    if (gone2 != 0)
                        log.Log(Py.Fmt("Stale old pipe(s) swept: **{}**.", gone2));
                }
            }
            catch (Exception ex)
            {
                log.Log(Py.Fmt("! stale sweep skipped ({})", ex.Message));
            }

            // record the build (per-line pipe map + fittings) for the next update
            try
            {
                string @base = Path.Combine(Config.GetExportFolder(doc.Title), "project_files");
                var customByUid = new JObj();
                foreach (int i in customIdx)
                {
                    if (slopes.ContainsKey(i))
                        customByUid[lines[i].el.UniqueId] = slopes[i];
                }
                var built = new List<(string line, List<string> pieces)>();
                foreach (var kv in res.PiecesByLine ?? new Dictionary<int, List<Element>>())
                {
                    string lu = lines[kv.Key].el.UniqueId;
                    var got = new List<string>();
                    foreach (Element pEl in kv.Value)
                    {
                        try
                        {
                            got.Add(pEl.UniqueId);
                        }
                        catch (Exception) { }
                    }
                    built.Add((lu, got));
                }
                // scoped lines that got NOTHING this run: their old pipes were
                // swept - the record entry is dropped
                JObj linePipes = UpdatePipesLogic.MergeLinePipes(prevLinePipes, built, scopeUids);
                var fittings = new List<(string fitting, List<string> lineUids)>();
                foreach (var (fEl, lidx) in res.FittingLines ?? new List<(Element fitting, List<int> lines)>())
                {
                    try
                    {
                        fittings.Add((fEl.UniqueId, lidx.Select(i => lines[i].el.UniqueId).ToList()));
                    }
                    catch (Exception) { }
                }
                JObj fittingLinesRec = UpdatePipesLogic.MergeFittingLines(prevFittingLines, delFits, fittings);
                List<string> uids = L.RecordUids(linePipes);
                LinesToPipes.SaveLinesRecord(@base, L.MakeRecord(
                    linePipes, fittingLinesRec, opt.Style, opt.Workset, opt.DiaMm, opt.InvertM, opt.SlopeN,
                    opt.PipeType.name, opt.AutoType, opt.SysType.name,
                    opt.Segment.HasValue ? opt.Segment.Value.name : null, pickMm, opt.Prefix,
                    markers.Count > 0, customByUid, uids,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)));
                log.Log(Py.Fmt("Build recorded ({} element(s)) - the next run updates these " +
                               "pipes in place.", uids.Count));
            }
            catch (Exception ex)
            {
                log.Log(Py.Fmt("! build record not saved ({}) - the next run will rebuild " +
                               "instead of update", ex.Message));
            }

            log.Log("#### Summary");
            log.Log(Py.Fmt("- Pipes re-graded in place: **{}**", res.Updated));
            if (res.Left != 0)
                log.Log(Py.Fmt("- Pipes left AS THEY ARE (connected fittings): **{}** - " +
                               "disconnect or rebuild their branches, then update again", res.Left));
            log.Log(Py.Fmt("- Pipes created: **{}**", res.Pipes));
            log.Log(Py.Fmt("- Fittings placed: **{}**", res.Fittings));
            if (res.Failed != 0)
                log.Log(Py.Fmt("- Failed: **{}**", res.Failed));
            foreach (string n in res.Notes)
                log.Log(Py.Fmt("- {}", n));

            Forms.Alert(
                Py.Fmt("Updated {} and built {} pipe(s), {} fitting(s) from {} line(s).{}",
                       res.Updated, res.Pipes, res.Fittings, lines.Count,
                       res.Failed != 0 ? Py.Fmt("\n{} failed - see the report.", res.Failed) : ""),
                title: "Update Pipes");
            log.Close();
        }
    }
}
