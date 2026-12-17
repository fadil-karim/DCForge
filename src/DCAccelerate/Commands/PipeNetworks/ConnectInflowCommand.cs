using System;
using System.Collections.Generic;
using System.IO;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using DCAccelerate.UI;

using P2 = (double x, double y);
using P3 = (double x, double y, double z);

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Pipe Networks > Connect Inflow to Collector (port of
    /// 07_PipeNetworks.panel/03_ConnectInflow.pushbutton/script.py) - pipe
    /// nodes into a collector run.
    ///
    /// THE COLLECTOR finds itself: a candidate pipe DIRECTLY UNDER the node
    /// takes the drop straight down; otherwise the single ray along the
    /// node's drawn ARROW (the wire, 180 degrees off the API facing - no
    /// other direction is ever tried) picks the first candidate pipe it
    /// meets, plan-nearest as the last resort. Pre-select ONE pipe together
    /// with the nodes to FORCE that pipe as every branch's collector instead
    /// - that also unlocks the main resize / re-grade options.
    ///
    /// WHICH nodes, your choice:
    ///   - SELECT them first: exactly those nodes get connected, mixed types
    ///     welcome;
    ///   - or select NOTHING: the dialog opens straight away and its
    ///     category > family > type cascade (or search) plus the NODE
    ///     WORKSET filter choose every placed, still-unconnected node of
    ///     that type on that workset.
    ///
    /// Per node: a drop pipe from its outlet connector (diameter taken from
    /// THE NODE's own connector, snapped to the main type's routing sizes), a
    /// bend at its base, a run falling at 1:n to meet the main as it lies,
    /// and a TEE JUNCTION into the main. Nodes whose outlet is already
    /// connected are left alone. Branches take the main's pipe type, system
    /// type and level; each tee splits the main and later nodes tie into
    /// whichever piece spans their position.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ConnectInflowCommand : DcaCommand
    {
        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "NodesToMain");
            Document doc = Doc;

            log.Log("### Connect Inflow to Collector");

            // ---------------------------------------------------------------
            // 1. The NODES (and optionally ONE forced collector pipe), straight
            //    from selection. No pipe selected = AIM MODE: each node finds its
            //    collector along its own rotation, nothing to pick.
            // ---------------------------------------------------------------
            Element main = null;
            var selNodes = new List<FamilyInstance>();
            foreach (ElementId eid in UiDoc.Selection.GetElementIds())
            {
                Element el = doc.GetElement(eid);
                if (el is Pipe)
                {
                    if (main == null)
                    {
                        main = el;
                    }
                    else
                    {
                        Forms.Alert("Select just ONE pipe (to force it as the " +
                                    "collector), or none - each node then finds " +
                                    "its collector along its own rotation.",
                                    exitscript: true);
                        throw Script.Exit();
                    }
                }
                else if (el is FamilyInstance && ConnectFixtures.HasPoint(el))
                {
                    selNodes.Add((FamilyInstance)el);
                }
            }

            // nothing pre-selected -> straight to the dialog: its family cascade
            // + Node workset filter choose the nodes, no picking
            if (selNodes.Count > 0)
                log.Log(Py.Fmt("Nodes chosen BY SELECTION: **{}**.", selNodes.Count));

            P3 a = default(P3), b = default(P3);
            double? mainDiaFt = null;
            var cand = new List<(Element key, P2 a, P2 b)>();   // aim mode: [(pipe, (ax, ay), (bx, by)), ...]
            var candWs = new List<string>();                    // the workset name of each candidate
            if (main != null)
            {
                try
                {
                    var info = ConnectFixtures.MainPipeInfo(main);
                    a = info.a;
                    b = info.b;
                    mainDiaFt = info.diaFt;
                }
                catch (Exception ex) when (!(ex is ScriptExit))
                {
                    log.Log(Py.Fmt("{}", ex.Message));
                    log.Close();
                    Forms.Alert(ex.Message, exitscript: true);
                    throw Script.Exit();
                }
                log.Log(Py.Fmt("Collector FORCED by selection: '{}'.", RevitUtil.SafeName(main)));
            }
            else
            {
                // every readable, non-vertical pipe is a candidate for the rays -
                // a drop pipe has no plan length and cannot catch one, and tee
                // debris (stubs under ~450 mm) must not catch under/ray picks
                foreach (Element p in new FilteredElementCollector(doc).OfClass(typeof(Pipe)))
                {
                    P3 ca, cb;
                    try
                    {
                        var info = ConnectFixtures.MainPipeInfo(p);
                        ca = info.a;
                        cb = info.b;
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                    if (ConnectInflowLogic.TooShortInPlan(ca, cb))
                        continue;
                    cand.Add((p, (ca.x, ca.y), (cb.x, cb.y)));
                    candWs.Add(LinesToPipes.WorksetName(doc, p) ?? "");
                }
                if (cand.Count == 0)
                {
                    Forms.Alert("No pipes in the model to aim at - draw the " +
                                "collector runs first (or pre-select one pipe to " +
                                "force it).", exitscript: true);
                    throw Script.Exit();
                }
                log.Log(Py.Fmt("AIM MODE: **{}** candidate pipe(s) - pick the collector " +
                               "pipes' WORKSET in the dialog; each node tees into the first " +
                               "candidate its rotation meets.", cand.Count));
            }

            // ---------------------------------------------------------------
            // 2. The node types placed in this model (families with a pipe connector)
            // ---------------------------------------------------------------
            List<ConnectFixtures.NodeRow> rows = ConnectFixtures.NodeTypeRows(doc);
            if (rows.Count == 0 && selNodes.Count == 0)
            {
                Forms.Alert("No placed families with a pipe connector in this " +
                            "model - nothing to pipe up.", exitscript: true);
                throw Script.Exit();
            }
            // 'already connected' = outlet physically connected OR a live tracked
            // branch (grade-first runs don't hook the outlet connector)
            HashSet<string> tracked;
            try
            {
                tracked = NodesTrack.TrackedNodeUids(
                    doc, Path.Combine(Config.GetExportFolder(doc.Title), "project_files"));
            }
            catch (Exception)
            {
                tracked = new HashSet<string>();
            }

            bool IsDone(Element n)
            {
                return tracked.Contains(n.UniqueId) || ConnectFixtures.OutletIsConnected(n);
            }

            foreach (ConnectFixtures.NodeRow r in rows)
            {
                var todoOfRow = new List<FamilyInstance>();
                foreach (FamilyInstance i in r.Insts)
                    if (!IsDone(i)) todoOfRow.Add(i);
                r.Todo = todoOfRow;
            }

            JObj settings = Config.LoadSettings();

            double? curGrad = main != null ? ConnectFixtures.MainGradient(a, b) : null;
            List<(string name, ElementId id)> ptOpts = ConnectFixtures.ListPipeTypeOptions(doc);
            List<(string name, ElementId id)> stOpts = ConnectFixtures.ListSystemTypeOptions(doc);

            var win = new NodesToMainWindow(
                rows, selNodes,
                main != null
                    ? new NodesToMainWindow.MainInfo
                    {
                        Name = RevitUtil.SafeName(main), DiaFt = mainDiaFt.Value, CurGrad = curGrad,
                    }
                    : null,
                candWs, LinesToPipes.WorksetOptions(doc), ptOpts, stOpts, settings);
            win.ShowDialog();
            if (win.Result == null)
            {
                log.Log("Cancelled - nothing changed.");
                log.Close();
                throw Script.Exit();
            }
            NodesToMainWindow.NodesResult res = win.Result;

            ConnectFixtures.NodeRow row = res.Row;
            double slope = res.Slope;
            string diaMode = res.DiaMode;
            string diaParam = res.DiaParam;
            string label;
            List<FamilyInstance> insts, todo;
            if (row != null)
            {
                // family-type mode: everything unconnected of that type, cut down
                // to the picked NODE WORKSET
                label = row.Label;
                insts = row.Insts;
                todo = row.Todo;
                settings[ConnectInflowLogic.KEY_LABEL] = label;
                string nodeWs = res.NodeWorkset ?? "";
                if (nodeWs.Length > 0)
                {
                    var kept = new List<FamilyInstance>();
                    foreach (FamilyInstance n in todo)
                        if (LinesToPipes.WorksetName(doc, n) == nodeWs) kept.Add(n);
                    todo = kept;
                    label = Py.Fmt("{} [{}]", label, nodeWs);
                }
            }
            else
            {
                // selection mode: exactly the picked nodes
                label = Py.Fmt("{} selected node(s)", selNodes.Count);
                insts = new List<FamilyInstance>(selNodes);
                todo = new List<FamilyInstance>();
                foreach (FamilyInstance n in insts)
                    if (!IsDone(n)) todo.Add(n);
            }
            settings[ConnectInflowLogic.KEY_SLOPE] = slope;
            settings[ConnectInflowLogic.KEY_DIA_PARAM] = ConnectInflowLogic.DiaParamSetting(diaMode, diaParam);
            settings[ConnectInflowLogic.KEY_MAIN_KEEP] = res.MainKeep;
            settings[ConnectInflowLogic.KEY_PIPE_TYPE] = res.PipeType != null ? res.PipeType.Value.name : "";
            settings[ConnectInflowLogic.KEY_SYS_TYPE] = res.SysType != null ? res.SysType.Value.name : "";
            settings[ConnectInflowLogic.KEY_PIPES_WORKSET] = res.PipesWorkset ?? "";
            settings[ConnectInflowLogic.KEY_NODE_WORKSET] = res.NodeWorkset ?? "";
            try
            {
                Config.SaveSettings(settings);
            }
            catch (Exception) { }

            // aim mode: only the chosen workset's pipes can catch a ray - no
            // more teeing into random pipes from other systems
            if (main == null)
            {
                string wsPick = res.PipesWorkset ?? "";
                if (wsPick.Length > 0)
                {
                    var keptCand = new List<(Element key, P2 a, P2 b)>();
                    for (int i = 0; i < cand.Count && i < candWs.Count; i++)
                        if (candWs[i] == wsPick) keptCand.Add(cand[i]);
                    cand = keptCand;
                    if (cand.Count == 0)
                    {
                        Forms.Alert(Py.Fmt("No candidate pipes on workset '{}' - nothing " +
                                           "to aim at.", wsPick), exitscript: true);
                        throw Script.Exit();
                    }
                    log.Log(Py.Fmt("Collector pipes filtered to workset **{}**: **{}** " +
                                   "candidate(s).", wsPick, cand.Count));
                }
                else
                {
                    log.Log(Py.Fmt("Collector pipes: ANY workset ({} candidate(s)).", cand.Count));
                }
            }

            ElementId ptId = res.PipeType != null ? res.PipeType.Value.id : null;
            ElementId stId = res.SysType != null ? res.SysType.Value.id : null;
            log.Log(ConnectInflowLogic.ScopeLine(label, insts.Count, todo.Count, slope, res.FixedDia,
                                                 diaMode, diaParam));
            log.Log(ConnectInflowLogic.BranchLine(res.PipeType != null ? res.PipeType.Value.name : null,
                                                  res.SysType != null ? res.SysType.Value.name : null,
                                                  res.InvertM));
            if (todo.Count == 0)
            {
                log.Log("Everything in scope is already connected - nothing to do.");
                log.Close();
                Forms.Alert(Py.Fmt("Every chosen node ({}) is already " +
                                   "connected.", label), exitscript: true);
                throw Script.Exit();
            }

            // ---------------------------------------------------------------
            // 3. Model everything in ONE go: a TransactionGroup wraps the optional
            //    main re-grade and every branch, assimilated into a single undo
            //    step. Tees split the main, so track the pieces and tie each node
            //    into the one spanning it.
            // ---------------------------------------------------------------
            var mainSegs = main != null ? new List<Element> { main } : new List<Element>();

            Element NearestSeg(P3 outletXyz)
            {
                var distances = new List<double?>();
                foreach (Element seg in mainSegs)
                {
                    P3 sa, sb;
                    try
                    {
                        var info = ConnectFixtures.MainPipeInfo(seg);
                        sa = info.a;
                        sb = info.b;
                    }
                    catch (Exception)
                    {
                        distances.Add(null);
                        continue;
                    }
                    distances.Add(ConnectFixtures.PlanDistToSegment(outletXyz, sa, sb));
                }
                return mainSegs[ConnectFixturesLogic.NearestIndex(distances)];
            }

            // (pipe, how) - a candidate DIRECTLY UNDER the node (within ~300 mm
            // in plan) wins outright: the drop goes straight down into it.
            // Otherwise the single ray along the node's drawn ARROW picks the
            // first candidate it meets (no other direction is tried - the
            // hand-axis ray built runs 90 degrees off the arrow). NO nearest
            // fallback: a node whose arrow hits nothing is SKIPPED and reported
            // - blind-nearest is how mis-rotated nodes all chained into one
            // stray branch and drew a star of criss-crossing runs.
            (Element key, string how) AimTarget(Element node, P3 outletXyz)
            {
                Func<P2, P2, P2, P2, (double x, double y, double t)?> rayFn = ConnectFixtures.RayHitsMain;
                Func<P2, P2, P2, double> distFn = ConnectFixtures.PlanDistToSegment;
                return LinesToPipes.AimPick((outletXyz.x, outletXyz.y),
                                            ConnectFixtures.NodeAimDirections(node), cand,
                                            rayFn, distFn, under: 1.0, fallback: false);
            }

            // Keep the candidate lines honest after a tee: the aimed pipe was
            // re-curved and the split-off half is a fresh element.
            void RefreshCand(Element target, Element newSeg)
            {
                for (int i2 = 0; i2 < cand.Count; i2++)
                {
                    if (RevitUtil.IdValue(cand[i2].key.Id) == RevitUtil.IdValue(target.Id))
                    {
                        try
                        {
                            var info = ConnectFixtures.MainPipeInfo(target);
                            cand[i2] = (target, (info.a.x, info.a.y), (info.b.x, info.b.y));
                        }
                        catch (Exception) { }
                        break;
                    }
                }
                if (newSeg != null)
                {
                    try
                    {
                        var info = ConnectFixtures.MainPipeInfo(newSeg);
                        cand.Add((newSeg, (info.a.x, info.a.y), (info.b.x, info.b.y)));
                    }
                    catch (Exception) { }
                }
            }

            int done = 0;
            int failed = 0;
            int fittingNotes = 0;
            var aimMissed = new List<string>();

            // the type name (e.g. STORMWATER - IN) seeds a NEW collector's name;
            // in selection mode the first picked node provides it
            string netName = row != null ? row.Type : RevitUtil.SafeName(todo[0].Symbol);
            string @base = Path.Combine(Config.GetExportFolder(doc.Title), "project_files");

            // names already in use - every new collector picks the next free one
            var existing = new HashSet<string>();
            try
            {
                foreach (string k in NetParam.CollectByNetwork(doc).Keys)
                    existing.Add(k);
            }
            catch (Exception) { }
            try
            {
                foreach (object item in (JArr)NodesTrack.LoadBranches(@base)["branches"])
                {
                    var r0 = (JObj)item;
                    if (Py.Truthy(r0.Get("collector")))
                    {
                        // pyMEP only ever stores text here; a non-text value cannot name a collector
                        var nm = r0["collector"] as string;
                        if (nm != null) existing.Add(nm);
                    }
                }
            }
            catch (Exception) { }

            // THE COLLECTOR'S IDENTITY: reuse the name already stamped on the run,
            // else allocate the next free '<type> - C<n>' - type names carry no
            // network number any more, the collector pipe does. In aim mode each
            // AIMED pipe gets (or keeps) its own identity.
            var collectors = new Dictionary<string, string>();

            string CollectorFor(Element target)
            {
                string key = Py.Str(RevitUtil.IdValue(target.Id));
                string known;
                if (collectors.TryGetValue(key, out known))
                    return known;
                string name = NetParam.NetworkValue(target);
                if (string.IsNullOrEmpty(name))
                    name = DrainageNetworks.NextCollectorName(existing, netName);
                existing.Add(name);
                collectors[key] = name;
                return name;
            }

            string collector;
            if (main != null)
            {
                collector = CollectorFor(main);
                log.Log(Py.Fmt("Collector network: **{}** (carried by every element's " +
                               "pyMEP_Network parameter).", collector));
            }
            else
            {
                collector = null;
                log.Log(Py.Fmt("Collector networks are assigned PER AIMED PIPE - each pipe " +
                               "keeps its stamped pyMEP_Network name or takes the next free " +
                               "'{} - C<n>'.", netName));
            }

            using (var tg = new TransactionGroup(doc, Brand.Text("Connect Inflow to Collector")))
            {
                tg.Start();
                try
                {
                    // the network parameter rides on everything this run creates
                    if (!NetParam.EnsureNetworkParam(doc))
                        log.Log("(pyMEP_Network parameter not bound - stamping skipped)");
                    if (main != null && res.MainDia != null)
                    {
                        try
                        {
                            ConnectFixtures.SetPipeDia(doc, main, res.MainDia.Value, log: log.Log);
                        }
                        catch (Exception ex)
                        {
                            log.Log(Py.Fmt("! Couldn't resize the main ({}) - keeping its current " +
                                           "size.", ex.Message));
                        }
                    }
                    if (main != null && res.MainSlope != null)
                    {
                        try
                        {
                            ConnectFixtures.RegradeMain(doc, main, res.MainSlope, keep: res.MainKeep, log: log.Log);
                        }
                        catch (Exception ex)
                        {
                            log.Log(Py.Fmt("! Couldn't re-grade the main ({}) - branches meet it " +
                                           "as it lies.", ex.Message));
                        }
                    }
                    // the line the tracker uses to find the main's pieces later - taken
                    // AFTER any resize/re-grade so it matches what gets built against
                    if (main != null)
                    {
                        var info0 = ConnectFixtures.MainPipeInfo(main);
                        a = info0.a;
                        b = info0.b;
                    }

                    foreach (FamilyInstance node in todo)
                    {
                        log.Log(Py.Fmt("**{}** (id {}):", RevitUtil.SafeName(node), RevitUtil.IdValue(node.Id)));
                        try
                        {
                            (P3? oXyzOrNone, double? connDia) = ConnectFixtures.FixtureOutletInfo(node);
                            if (oXyzOrNone == null)
                            {
                                failed += 1;
                                log.Log("  ! no outlet point - skipped");
                                continue;
                            }
                            P3 oXyz = oXyzOrNone.Value;
                            double? nodeDia;
                            if (res.FixedDia != null && res.FixedDia.Value != 0.0)
                                nodeDia = res.FixedDia;
                            else if (diaMode == "conn")
                                nodeDia = connDia;
                            else if (diaMode == "param")
                                nodeDia = ConnectFixtures.NodeDiaMm(node, diaParam);
                            else
                                nodeDia = ConnectFixtures.NodeDiaMm(node);
                            bool hasDia = nodeDia != null && nodeDia.Value != 0.0;
                            double diaMm = hasDia ? nodeDia.Value : 100.0;
                            if (!hasDia)
                                log.Log(Py.Fmt("  ! no size on '{}' - using 100 mm",
                                               string.IsNullOrEmpty(diaParam) ? "connector/DIA" : diaParam));
                            Element seg;
                            (P3 a, P3 b) recLine;
                            string col;
                            if (main != null)
                            {
                                seg = NearestSeg(oXyz);
                                recLine = (a, b);
                                col = collector;
                            }
                            else
                            {
                                string how;
                                (seg, how) = AimTarget(node, oXyz);
                                if (seg == null)
                                {
                                    failed += 1;
                                    if (how == "miss")
                                    {
                                        aimMissed.Add(RevitUtil.SafeName(node));
                                        log.Log("  ! its ARROW hits no collector pipe - " +
                                                "SKIPPED (rotate the node to face the " +
                                                "collector, or pre-select a main pipe to " +
                                                "force it)");
                                    }
                                    else
                                    {
                                        log.Log("  ! no pipe to aim at - skipped");
                                    }
                                    continue;
                                }
                                if (how == "under")
                                    log.Log("  directly over the pipe - dropped straight " +
                                            "in");
                                var tinfo = ConnectFixtures.MainPipeInfo(seg);
                                recLine = (tinfo.a, tinfo.b);
                                col = CollectorFor(seg);
                                log.Log(Py.Fmt("  -> '{}' ({})", RevitUtil.SafeName(seg), col));
                            }
                            ConnectFixtures.BranchSummary r = ConnectFixtures.ConnectFixtureToMain(
                                doc, node, seg, slope, diaMm,
                                invertM: res.InvertM,
                                log: log.Log, pipeTypeId: ptId,
                                systemTypeId: stId,
                                useRotation: true);
                            done += 1;
                            fittingNotes += r.FittingMisses;
                            if (r.NewMainSegment != null)
                                mainSegs.Add(r.NewMainSegment);
                            if (main == null)
                            {
                                // the tee re-curved the aimed pipe and may have split
                                // off a fresh piece - keep the ray candidates honest,
                                // and both pieces carry the collector name
                                RefreshCand(seg, r.NewMainSegment);
                                if (r.NewMainSegment != null)
                                    collectors[Py.Str(RevitUtil.IdValue(r.NewMainSegment.Id))] = col;
                                try
                                {
                                    var pieces = new List<Element> { seg };
                                    if (r.NewMainSegment != null) pieces.Add(r.NewMainSegment);
                                    NetParam.StampNetwork(doc, pieces, col);
                                }
                                catch (Exception) { }
                            }
                            // the collector name rides on the node, its branch and every
                            // fitting Revit slipped in - the dashboard groups by it
                            try
                            {
                                var els = new List<Element>
                                {
                                    node, r.Down, r.Sloped, r.Stub, r.Elbow, r.Elbow2, r.Tee,
                                };
                                els.AddRange(NetParam.WithConnectedFittings(
                                    new Element[] { r.Down, r.Sloped, r.Stub }));
                                NetParam.StampNetwork(doc, els, col);
                            }
                            catch (Exception) { }
                            // track it so Sync Input Nodes can adapt when the node moves
                            try
                            {
                                JObj rec = NodesTrack.MakeRecord(
                                    node, r, slope, diaMm, res.InvertM,
                                    res.PipeType != null ? res.PipeType.Value.name : "",
                                    res.SysType != null ? res.SysType.Value.name : "",
                                    recLine,
                                    row != null ? row.Label : NodeLabel(node));
                                rec["collector"] = col;
                                NodesTrack.AddBranch(@base, rec);
                            }
                            catch (Exception ex)
                            {
                                log.Log(Py.Fmt("  (branch not tracked: {})", ex.Message));
                            }
                        }
                        catch (Exception ex)
                        {
                            failed += 1;
                            log.Log(Py.FormatExc(ex));
                            log.Log(Py.Fmt("  ! not connected: {}", ex.Message));
                        }
                    }
                    // every piece of the (split) forced collector belongs to the
                    // network too (aim mode stamps its pieces per node, as it goes)
                    if (main != null)
                    {
                        try
                        {
                            NetParam.StampNetwork(doc, mainSegs, collector);
                        }
                        catch (Exception) { }
                    }
                    // one go: everything lands as a SINGLE undo step
                    tg.Assimilate();
                }
                catch (Exception)
                {
                    try
                    {
                        tg.RollBack();
                    }
                    catch (Exception) { }
                    throw;
                }
            }

            log.Log("#### Summary");
            foreach (string line in ConnectInflowLogic.SummaryLines(
                         main != null, done, todo.Count, mainSegs.Count,
                         new HashSet<string>(collectors.Values).Count, fittingNotes, aimMissed, failed))
                log.Log(line);
            log.Close();
        }

        /// <summary>_node_label: 'Category : Family : Type' of one node.</summary>
        private static string NodeLabel(FamilyInstance n)
        {
            string cat = "(no category)", fam = "?", typ = "?";
            try
            {
                FamilySymbol sym = n.Symbol;
                typ = RevitUtil.SafeName(sym);
                fam = RevitUtil.SafeName(sym.Family);
                if (sym.Category != null)
                    cat = sym.Category.Name;
            }
            catch (Exception) { }
            return Py.Fmt("{} : {} : {}", cat, fam, typ);
        }
    }
}
