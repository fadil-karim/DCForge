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

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Modelling > Quick Merge (port of
    /// 02_Modelling.panel/02b_QuickMerge.pushbutton/script.py) - Merge Pipes
    /// with the remembered settings and no popups.
    ///
    /// Runs exactly what the Merge Pipes button runs, but with the settings
    /// last used in its dialog (slope on/off + ratio, which end's level to
    /// keep, workset for the merged pipe) and without showing any window or
    /// alert. Select the pipes of one or more runs and click; with nothing
    /// selected it drops into pick mode (pick, then Finish on the options
    /// bar). Everything it did - and anything it skipped - is written to the
    /// output report only.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class QuickMergeCommand : DcaCommand
    {
        public const string WS_ACTIVE = "(my active workset)";
        public const string WS_KEEP = "(keep from the merged pipes)";

        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "QuickMerge");
            Document doc = Doc;
            var uidoc = UiDoc;

            log.Log("### Quick Merge");

            // ---------------------------------------------------------------
            // The remembered Merge Pipes settings drive everything - no dialog
            // ---------------------------------------------------------------
            JObj settings = Config.LoadSettings();

            double? slope = null;
            if (Py.Truthy(settings.Get("merge_slope_on", true)))
            {
                try
                {
                    slope = Py.Float(settings.Get("merge_slope", 150.0));
                    if (slope <= 0)
                        slope = 150.0;
                }
                catch (Exception)
                {
                    slope = 150.0;
                }
            }
            object keepObj = settings.Get("merge_keep_end", "bottom");
            string keep = keepObj as string;
            if (keep != "top" && keep != "bottom")
                keep = "bottom";
            object stored = settings.Get("merge_workset");
            object wsName = Py.Truthy(stored) ? stored : WS_ACTIVE;

            object wsArg;
            if (Equals(wsName, WS_ACTIVE))
                wsArg = "active";
            else if (Equals(wsName, WS_KEEP))
                wsArg = "keep";
            else
            {
                wsArg = "keep";
                try
                {
                    bool found = false;
                    foreach (Workset w in new FilteredWorksetCollector(doc).OfKind(
                                 WorksetKind.UserWorkset))
                    {
                        if (Equals(w.Name, wsName))
                        {
                            wsArg = RevitUtil.IdValue(w.Id);
                            found = true;
                            break;
                        }
                    }
                    if (!found)
                    {
                        log.Log(Py.Fmt("Workset '{}' from the remembered settings no longer " +
                                       "exists - keeping the merged pipes' own workset.",
                                       wsName));
                        wsName = WS_KEEP;
                    }
                }
                catch (Exception) { }
            }

            log.Log(Py.Fmt("Slope: {} - keeping the **{}** end's level - workset: **{}**. " +
                           "(Change these in the Merge Pipes dialog.)",
                           slope.HasValue ? Py.Fmt("**1:{:g}**", slope.Value)
                                          : "none (exact extreme endpoints)",
                           keep.ToUpperInvariant(), wsName));

            // ---------------------------------------------------------------
            // 1. Gather the pipes: the selection, or a plain pick (no window)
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
                log.Log("No pipes pre-selected - pick the pipes to merge, then " +
                        "**Finish** on the options bar.");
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
                log.Log("At least two pipes are needed to merge - nothing changed.");
                log.Close();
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
                log.Log("Fewer than two straight pipes in the selection - nothing to " +
                        "merge.");
                log.Close();
                throw Script.Exit();
            }

            // ---------------------------------------------------------------
            // 2. Group into collinear chains
            // ---------------------------------------------------------------
            (List<List<MergePipes.Row>> chains, List<MergePipes.Row> singles) = MergePipes.GroupCollinear(rows);
            if (chains.Count == 0)
            {
                log.Log("None of the selected pipes line up into a run - nothing " +
                        "changed.");
                log.Close();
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
                                                                      slopeN: slope, keepEnd: keep,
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
