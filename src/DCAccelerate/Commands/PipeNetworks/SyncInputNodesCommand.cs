using System;
using System.IO;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Pipe Networks > Sync Input Nodes (port of
    /// 07_PipeNetworks.panel/05_SyncInputNodes.pushbutton/script.py) - adapt
    /// the tracked node branches to where the nodes are NOW.
    ///
    /// Every tracked inflow branch lives in the project's file store. Hit
    /// this after moving (or deleting) nodes:
    ///   - untouched nodes with an intact branch are left alone;
    ///   - moved nodes - and nodes that were TURNED or had their family's
    ///     'Drop Pipe' yes/no toggled - get their old branch deleted, the
    ///     main healed across the old tee, and the branch REBUILT with the
    ///     same settings against the node and main as they now are;
    ///   - deleted nodes get their branch removed and the main healed.
    ///
    /// Everything runs in one go (a single undo step).
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class SyncInputNodesCommand : DcaCommand
    {
        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "UpdateNodes");
            Document doc = Doc;

            log.Log("### Sync Input Nodes");

            string @base = Path.Combine(Config.GetExportFolder(doc.Title), "project_files");
            NodesTrack.UpdateSummary res;
            try
            {
                res = NodesTrack.UpdateBranches(doc, @base, log: log.Log);
            }
            catch (Exception ex) when (!(ex is ScriptExit))
            {
                log.Log(Py.FormatExc(ex));
                log.Close();
                Forms.Alert(Py.Fmt("Update failed - nothing was changed:\n\n{}", ex.Message),
                            exitscript: true);
                throw Script.Exit();
            }

            if (res.None)
            {
                log.Log("No tracked branches yet - branches are tracked automatically " +
                        "as the inflow buttons build them.");
                log.Close();
                Forms.Alert("No tracked branches for this project yet.\n\n" +
                            "Branches are tracked automatically as the inflow " +
                            "buttons build them.", exitscript: true);
                throw Script.Exit();
            }

            log.Log("#### Summary");
            log.Log(Py.Fmt("- Unchanged: **{}**", res.Unchanged));
            log.Log(Py.Fmt("- Rebuilt (node moved): **{}**", res.Rebuilt));
            log.Log(Py.Fmt("- Removed (node deleted): **{}**", res.Removed));
            if (res.Failed != 0)
                log.Log(Py.Fmt("- Failed: **{}** (see above)", res.Failed));
            log.Close();
        }
    }
}
