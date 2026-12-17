using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Bridges > Update Bridges - bring tracked bridges to their posts and
    /// their newest saved design, in place (port of
    /// 14_Bridges.panel/03_UpdateBridges.pushbutton/script.py).
    ///
    /// For the bridges ticked in the Bridges dialog the four posts are read
    /// again and the newest design file saved for each bridge (if it differs
    /// from the one built) is taken, then BridgeSync brings the model to it
    /// keeping element ids, so dimensions and tags survive: members are
    /// re-curved and re-typed in place, the deck kept, moved or (only when its
    /// outline, fall or level changed) rebuilt. One transaction per bridge.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class UpdateBridgesCommand : DcaCommand
    {
        protected override void Run()
        {
            Output output = Script.GetOutput();
            Document doc = Doc;

            string registryFile = BridgeRevit.RegistryPath(doc);
            JObj registry = Bridge.LoadRegistry(registryFile);
            var bridges = (JObj)registry["bridges"];
            if (bridges.Count == 0)
            {
                Forms.Alert(Py.Fmt("No bridge has been built in this model yet (nothing tracked in {0}).",
                                   registryFile), exitscript: true);
                throw Script.Exit();
            }
            var cands = BridgeSync.DesignCandidates(BridgeSync.DesignFolders(registry));
            List<BridgeRevit.BridgeRow> rows = BridgeSync.BridgeRows(doc, registry, cands);
            BridgeDialog.Choice choice = BridgeDialog.Choose(
                rows, "update",
                intro: "Tick the bridges to update. Each is brought to its posts as they are now and to the newest " +
                       "design saved for it, in place: its elements keep their ids, so dimensions and tags stay.",
                hint: "'posts moved': the posts are not where the bridge was built. 'newer design saved': Bridge " +
                      "Builder saved changes that are not built yet. 'layout updated in pyMEP': built by an older " +
                      "pyMEP layout - updating redraws it with the current one. 'unchanged': nothing to do. 'post ... " +
                      "gone': that post is no longer in the model - Bridge Builder > Edit picks the bridge's posts " +
                      "again (keeping its element ids), Delete Bridges removes it.");
            if (choice == null)
                throw Script.Exit();
            List<string> chosen = choice.Names.Where(n => bridges.ContainsKey(n)).ToList();

            var report = new List<(string name, string note)>();
            foreach (string name in chosen)
            {
                var rec = (JObj)bridges[name];
                var source = (JObj)rec["source"];
                var newer = BridgeSync.NewerDesign(rec, cands);
                JObj design = Bridge.NormalizeDesign(newer != null ? (JObj)newer.Value.parsed["design"] : (JObj)rec["design"]);
                string problem = BridgeRevit.PostsProblem(doc, rec);
                if (problem.Length > 0)
                {
                    report.Add((name, Py.Fmt("SKIPPED - {0}. Bridge Builder > Edit '{1}' picks its posts again (its element " +
                                             "ids are kept); Delete Bridges removes it.", problem, name)));
                    continue;
                }
                Bridge.Frame newFrame;
                try
                {
                    List<JObj> startPosts = BridgeRevit.PostsFromIds(doc, (IEnumerable)source["start_ids"]);
                    List<JObj> endPosts = BridgeRevit.PostsFromIds(doc, (IEnumerable)source["end_ids"]);
                    newFrame = Bridge.FrameFromPosts(startPosts, endPosts);
                }
                catch (ValueError ex)
                {
                    report.Add((name, Py.Fmt("SKIPPED - the posts cannot carry a bridge: {0}", ex.Message)));
                    continue;
                }
                if (newer == null && !Bridge.FrameChanged(Bridge.FrameFromRecord(rec), newFrame) && !Bridge.LayoutOutdated(rec))
                {
                    report.Add((name, "unchanged - the posts have not moved and no newer design has been saved"));
                    continue;
                }
                BridgeSync.Types types;
                try
                {
                    types = BridgeSync.Resolve(doc, design, newFrame);
                }
                catch (ValueError ex)
                {
                    report.Add((name, Py.Fmt("SKIPPED - {0}", ex.Message)));
                    continue;
                }
                double sharedElev = Py.Float(BridgeRevit.ProjectPosition(doc)["elev_m"]);
                BridgeSync.SyncResult res;
                using (var t = new Transaction(doc, Brand.Text(Py.Fmt("pyMEP: Update bridge '{0}'", name))))
                {
                    RevitUtil.Quiet(t);
                    t.Start();
                    try
                    {
                        res = BridgeSync.Sync(doc, name, design, source, newFrame, rec, types, sharedElev,
                                              bridges.Keys.Where(n => n != name).Cast<object>().ToList());
                        t.Commit();
                    }
                    catch (Exception ex)
                    {
                        t.RollBack();
                        report.Add((name, Py.Fmt("FAILED, nothing changed - {0}", ex.Message)));
                        continue;
                    }
                }
                try
                {
                    newFrame = Bridge.FrameFromPosts(BridgeRevit.PostsFromIds(doc, (IEnumerable)source["start_ids"]),
                                                     BridgeRevit.PostsFromIds(doc, (IEnumerable)source["end_ids"]));
                }
                catch (Exception)
                {
                }
                string stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm", Py.Inv);
                JObj extra = newer != null
                    ? new JObj { { "design_file", newer.Value.path }, { "design_mtime", (long)newer.Value.mtime } }   // an int, as IronPython's getmtime
                    : new JObj { { "design_file", rec.Get("design_file") }, { "design_mtime", rec.Get("design_mtime") } };
                object aliases = rec.Get("aliases");
                extra["aliases"] = Py.Truthy(aliases) ? JArr.From((IEnumerable)aliases) : new JArr();
                bridges[name] = Bridge.Record(name, design, source, newFrame, res.MemberIds, res.FloorId, stamp, extra);
                string note = BridgeSync.SummaryLine(res);
                if (newer != null)
                    note = Py.Fmt("design from {0}; ", BridgeSync.Basename(newer.Value.path)) + note;
                if (res.Failed.Count > 0)
                    note += Py.Fmt("; {0} failed", res.Failed.Count);
                report.Add((name, note + Py.Fmt("; span {0:.3f} m", newFrame.Span)));
            }
            try
            {
                Bridge.SaveRegistry(registryFile, registry);
            }
            catch (Exception ex)
            {
                report.Add(("tracking file", Py.Fmt("could not be saved: {0}", ex.Message)));
            }

            output.PrintMd("### Update Bridges");
            output.PrintTable(report.Select(r => new object[] { r.name, r.note }), new[] { "Bridge", "Result" });
            Forms.Alert(string.Join("\n", report.Select(r => Py.Fmt("{0}: {1}", r.name, r.note))), title: "Update Bridges");
        }
    }
}
