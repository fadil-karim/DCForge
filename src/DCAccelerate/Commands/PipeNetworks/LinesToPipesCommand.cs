using System;
using System.Collections.Generic;
using System.Globalization;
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

using L = DCAccelerate.Lib.LinesToPipesLogic;
using P2 = (double x, double y);

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Pipe Networks > Lines to Pipes (port of
    /// 07_PipeNetworks.panel/01_LinesToPipes.pushbutton/script.py) - turn the
    /// model lines you drew into a graded pipe network.
    ///
    /// Every line is graded at ITS OWN slope, read from its line style name:
    /// 'Pipe 1-80' runs at 1:80, 'Pipe 1-150' at 1:150. A style whose name
    /// carries no number uses the dialog's default gradient, and a 'Slope
    /// Custom' style opens a clickable plan of the network asking for each
    /// custom line's gradient. Lines crossing or ending on another line are
    /// teed in at the level of the run they meet; end-to-end joints get
    /// elbows.
    ///
    /// This button ALWAYS CREATES NEW pipes and records them; Update Pipes
    /// (next door) re-grades a recorded network in place for the lines and
    /// worksets you choose, keeping element ids and drawing tags.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class LinesToPipesCommand : DcaCommand
    {
        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "LinesToPipes");
            Document doc = Doc;
            UIDocument uidoc = UiDoc;

            log.Log("### Lines to Pipes");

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
            // solve + build - ALWAYS fresh pipes; Update Pipes handles in-place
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
                                                     segmentId: opt.Segment.HasValue ? opt.Segment.Value.seg.Id : null);
            }
            catch (Exception ex) when (!(ex is ScriptExit))
            {
                log.Log(Py.FormatExc(ex));
                Forms.Alert(Py.Fmt("Nothing was built - the model is unchanged.\n\n{}", ex.Message),
                            title: "Lines to Pipes", exitscript: true);
                throw Script.Exit();
            }

            // record the build (per-line pipe map + fittings), MERGED into what
            // other runs recorded - Update Pipes updates any of it by scope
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
                JObj linePipes = L.MergeLinePipes(L.RecordObj(prev, "line_pipes"), built);
                var fittings = new List<(string fitting, List<string> lineUids)>();
                foreach (var (fEl, lidx) in res.FittingLines ?? new List<(Element fitting, List<int> lines)>())
                {
                    try
                    {
                        fittings.Add((fEl.UniqueId, lidx.Select(i => lines[i].el.UniqueId).ToList()));
                    }
                    catch (Exception) { }
                }
                JObj fittingLinesRec = L.MergeFittingLines(L.RecordObj(prev, "fitting_lines"), fittings);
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
            log.Log(Py.Fmt("- Pipes created: **{}**", res.Pipes));
            log.Log(Py.Fmt("- Fittings placed: **{}**", res.Fittings));
            if (res.Failed != 0)
                log.Log(Py.Fmt("- Failed: **{}**", res.Failed));
            foreach (string n in res.Notes)
                log.Log(Py.Fmt("- {}", n));

            Forms.Alert(
                Py.Fmt("Built {} pipe(s) and {} fitting(s) from {} line(s).{}",
                       res.Pipes, res.Fittings, lines.Count,
                       res.Failed != 0 ? Py.Fmt("\n{} failed - see the report.", res.Failed) : ""),
                title: "Lines to Pipes");
            log.Close();
        }
    }
}
