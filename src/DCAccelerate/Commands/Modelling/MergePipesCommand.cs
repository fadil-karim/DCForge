using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI.Selection;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using DCAccelerate.UI;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Modelling > Merge Pipes (port of
    /// 02_Modelling.panel/02_MergePipes.pushbutton/script.py) - collapse
    /// selected straight runs of pipe into single pipes.
    ///
    /// Select the pipes that make up a run (the short couplings between them
    /// don't need selecting - just the pipes) and click the button. Every set
    /// of collinear pipes among the selection is replaced by ONE pipe spanning
    /// the run's two extreme endpoints, at the EXACT XYZ of those outermost
    /// segment ends - nothing is re-projected or rounded. The original pipes
    /// are deleted, along with the couplings that sat entirely inside the run;
    /// fittings where the run meets the rest of the model (elbows, tees) are
    /// kept and reconnected to the new pipe's matching end.
    ///
    /// The new pipe inherits the run's longest segment: its pipe type, system
    /// type, pipe segment (material + schedule), level, workset, Mark and
    /// comments. Diameter is the run's (the largest when a run mixes sizes -
    /// reported, never silently). Pipes in the selection that line up with
    /// nothing are left untouched.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class MergePipesCommand : DcaCommand
    {
        public const string WS_ACTIVE = "(my active workset)";
        public const string WS_KEEP = "(keep from the merged pipes)";

        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "MergePipes");
            Document doc = Doc;
            var uidoc = UiDoc;

            log.Log("### Merge Pipes");

            // ---------------------------------------------------------------
            // The settings window: slope 1:n + which end's level stays as is.
            // Modal after a pre-selection; MODELESS and parked just under the
            // ribbon while pick mode runs, so the settings sit next to
            // Finish / Cancel.
            // ---------------------------------------------------------------
            JObj settings = Config.LoadSettings();
            List<string> wsNames = LinesToPipes.WorksetOptions(doc);

            MergePipesWindow.Values opts = null;

            // ---------------------------------------------------------------
            // 1. Gather the pipes: a pre-selection works as before; nothing
            //    selected drops into PICK mode - the settings float under the
            //    ribbon while you choose pipes, then Finish on the options bar
            // ---------------------------------------------------------------
            var pipes = new List<Element>();
            foreach (ElementId eid in uidoc.Selection.GetElementIds())
            {
                Element el = doc.GetElement(eid);
                if (el is Pipe)
                    pipes.Add(el);
            }

            if (pipes.Count < 2)
            {
                log.Log("No pipes pre-selected - pick the pipes to merge in the view " +
                        "(the settings sit under the ribbon), then **Finish** on the " +
                        "options bar.");

                var pickWin = new MergePipesWindow("Pick the pipes in the view, set the slope " +
                                                   "here, then Finish on the options bar.",
                                                   settings, wsNames, WS_ACTIVE, WS_KEEP,
                                                   modeless: true);
                pickWin.Show();
                IList<Reference> refs;
                try
                {
                    refs = uidoc.Selection.PickObjects(
                        ObjectType.Element, new PickFilter(e => e is Pipe, (r, p) => false),
                        "Pick the pipes to merge, then Finish");
                }
                catch (Exception)          // Esc / Cancel on the options bar
                {
                    refs = null;
                }
                opts = pickWin.ReadValues();    // whatever was set while picking
                try
                {
                    pickWin.Close();
                }
                catch (Exception) { }
                if (refs == null)
                {
                    log.Log("Pick cancelled - nothing changed.");
                    log.Close();
                    throw Script.Exit();
                }
                foreach (Reference r in refs)
                {
                    Element el = doc.GetElement(r.ElementId);
                    if (el is Pipe)
                        pipes.Add(el);
                }
            }

            if (pipes.Count < 2)
            {
                Forms.Alert("At least two pipes are needed to merge.\n\n" +
                            "Tip: pick all the pipes that make up a run (you can " +
                            "leave the couplings between them unpicked).",
                            exitscript: true);
                throw Script.Exit();
            }

            log.Log(Py.Fmt("Working on **{}** pipe(s).", pipes.Count));
            var pipesById = new Dictionary<long, Element>();
            foreach (Element p in pipes)
                pipesById[RevitUtil.IdValue(p.Id)] = p;

            (List<MergePipes.Row> rows, List<string> notes) = MergePipes.ReadPipeRows(pipes);
            foreach (string n in notes)
                log.Log(n);
            if (rows.Count < 2)
            {
                Forms.Alert("Fewer than two straight pipes in the selection - " +
                            "nothing to merge.", exitscript: true);
                throw Script.Exit();
            }

            // ---------------------------------------------------------------
            // 2. Group into collinear chains
            // ---------------------------------------------------------------
            (List<List<MergePipes.Row>> chains, List<MergePipes.Row> singles) = MergePipes.GroupCollinear(rows);
            if (chains.Count == 0)
            {
                Forms.Alert("None of the selected pipes line up into a run.\n\n" +
                            "Merge joins pipes whose ends line up end-to-end along a " +
                            "run - the turn between them can be any angle, and gaps " +
                            "along the line are fine. These run parallel and offset " +
                            "to the side (more than a pipe diameter apart), so they " +
                            "don't share a line.", exitscript: true);
                throw Script.Exit();
            }

            log.Log(Py.Fmt("Found **{}** run(s) to merge; {} selected pipe(s) line up with " +
                           "nothing and will be left alone.", chains.Count, singles.Count));

            for (int ci = 0; ci < chains.Count; ci++)
            {
                List<MergePipes.Row> chain = chains[ci];
                var dias = Py.Sorted(new HashSet<double>(chain.Select(r => Py.Round(RevitUtil.Ft2Mm(r.DiaFt), 0))));
                log.Log(Py.Fmt("Run {}: {} pipes -> 1  ({} mm)",
                               ci + 1, chain.Count,
                               string.Join("/", dias.Select(d => Py.Fmt("{:.0f}", d)))));
                var gaps = MergePipes.ChainGaps(chain);
                if (gaps.Count > 0)
                {
                    double big = gaps[0].gapFt;          // max(g[0] for g in gaps)
                    foreach (var g in gaps)
                        if (g.gapFt > big) big = g.gapFt;
                    log.Log(Py.Fmt("  (largest gap along it **{:.0f} mm** - check it is meant " +
                                   "to be one pipe)", RevitUtil.Ft2Mm(big)));
                }
            }

            // ---------------------------------------------------------------
            // 2b. The settings: already collected under the ribbon in pick
            //     mode; the modal dialog runs for a pre-selection (or when the
            //     pick-mode slope text wasn't a valid number)
            // ---------------------------------------------------------------
            if (opts == null)
            {
                var win = new MergePipesWindow(Py.Fmt("{} run(s) from {} selected pipe(s)",
                                                      chains.Count, rows.Count),
                                               settings, wsNames, WS_ACTIVE, WS_KEEP);
                win.ShowDialog();
                if (win.Result == null)
                {
                    log.Log("Cancelled - nothing changed.");
                    log.Close();
                    throw Script.Exit();
                }
                opts = win.Result;
            }

            settings["merge_slope_on"] = opts.Slope.HasValue;
            if (opts.Slope.HasValue)
                settings["merge_slope"] = opts.Slope.Value;
            settings["merge_keep_end"] = opts.Keep;
            settings["merge_workset"] = opts.Workset;
            // resolve the pick for merge_chain: 'active' / 'keep' / a workset id
            object wsArg;
            if (opts.Workset == WS_ACTIVE)
                wsArg = "active";
            else if (opts.Workset == WS_KEEP)
                wsArg = "keep";
            else
            {
                wsArg = "keep";
                try
                {
                    foreach (Workset w in new FilteredWorksetCollector(doc).OfKind(
                                 WorksetKind.UserWorkset))
                    {
                        if (w.Name == opts.Workset)
                        {
                            wsArg = RevitUtil.IdValue(w.Id);
                            break;
                        }
                    }
                }
                catch (Exception) { }
            }
            log.Log(Py.Fmt("Merged pipes' workset: **{}**.", opts.Workset));
            try
            {
                Config.SaveSettings(settings);
            }
            catch (Exception) { }

            log.Log(Py.Fmt("Slope: {} - keeping the **{}** end's level.",
                           opts.Slope.HasValue ? Py.Fmt("**1:{:g}**", opts.Slope.Value)
                                               : "none (exact extreme endpoints)",
                           opts.Keep.ToUpperInvariant()));

            // ---------------------------------------------------------------
            // 3. Merge each chain (each in its own transaction)
            // ---------------------------------------------------------------
            int merged = 0;
            int newPipes = 0;
            int deletedCouplings = 0;
            int wsMixedRuns = 0;
            int failed = 0;
            for (int ci = 0; ci < chains.Count; ci++)
            {
                List<MergePipes.Row> chain = chains[ci];
                log.Log(Py.Fmt("Run {}:", ci + 1));
                try
                {
                    MergePipes.MergeResult res = MergePipes.MergeChain(doc, pipesById, chain, log: log.Log,
                                                                      slopeN: opts.Slope, keepEnd: opts.Keep,
                                                                      workset: wsArg);
                    merged += res.Pipes;
                    newPipes += 1;
                    deletedCouplings += res.Internal;
                    if (res.WsMixed)
                        wsMixedRuns += 1;
                }
                catch (Exception ex)
                {
                    failed += 1;
                    log.Log(Py.FormatExc(ex));
                    log.Log(Py.Fmt("  ! run {} not merged: {}", ci + 1, ex.Message));
                }
            }

            log.Log("#### Summary");
            log.Log(Py.Fmt("- Runs merged: **{}**", newPipes));
            log.Log(Py.Fmt("- Pipes removed: **{}** (plus {} coupling fitting(s))",
                           merged, deletedCouplings));
            if (wsMixedRuns != 0)
                log.Log(Py.Fmt("- Runs whose pipes were on DIFFERENT worksets: **{}** - their " +
                               "new pipes are on the ACTIVE workset (see above)",
                               wsMixedRuns));
            if (failed != 0)
                log.Log(Py.Fmt("- Runs that failed: **{}** (left untouched)", failed));

            log.Close();
        }
    }
}
