using System;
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
    /// Bridges > Delete Bridges - remove built bridges, or stop tracking them
    /// (port of 14_Bridges.panel/04_DeleteBridges.pushbutton/script.py).
    ///
    /// Lists the bridges tracked in this model with the state of their posts
    /// and elements. The ticked ones are either deleted - every recorded
    /// element still in the model and still carrying the bridge's name in
    /// Comments (the deck first, its stiffeners and railings going with it),
    /// never the posts, one undo step per bridge - or forgotten: the record
    /// goes, the elements stay. Either way the posts are free for a new
    /// bridge, and a design file saved before the deletion is not built again
    /// unasked.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class DeleteBridgesCommand : DcaCommand
    {
        protected override void Run()
        {
            Output output = Script.GetOutput();
            Document doc = Doc;

            string registryFile = BridgeRevit.RegistryPath(doc);
            JObj registry = Bridge.LoadRegistry(registryFile);
            if (((JObj)registry["bridges"]).Count == 0)
            {
                Forms.Alert(Py.Fmt("No bridge is tracked in this model (nothing in {0}).", registryFile), exitscript: true);
                throw Script.Exit();
            }
            var cands = BridgeSync.DesignCandidates(BridgeSync.DesignFolders(registry));
            List<BridgeRevit.BridgeRow> rows = BridgeSync.BridgeRows(doc, registry, cands);
            foreach (BridgeRevit.BridgeRow r in rows)
                r.Checked = false;
            BridgeDialog.Choice choice = BridgeDialog.Choose(
                rows, "delete",
                intro: "Tick the bridges to remove. Delete removes their elements from the model; Forget only stops " +
                       "tracking them and leaves the elements where they are.",
                hint: "Only elements still marked with the bridge's name in Comments are deleted - never its posts. " +
                      "Either way the posts are free for a new bridge. 'post ... gone': that post is no longer in the " +
                      "model; the rest of the bridge can still be deleted.");
            if (choice == null)
                throw Script.Exit();
            string action = choice.Action;
            List<string> names = choice.Names;
            bool delete = action == "delete";
            string verb = delete ? "Delete" : "Forget";
            if (Forms.Alert(BridgeSync.RemovalText(doc, registry, names, delete), new[] { verb, "Cancel" },
                            title: Py.Fmt("{0} bridges", verb)) != verb)
                throw Script.Exit();
            var notes = BridgeSync.Remove(doc, registry, names, delete, DateTime.Now.ToString("yyyy-MM-dd HH:mm", Py.Inv),
                                          BridgeSync.TimeNow());
            try
            {
                Bridge.SaveRegistry(registryFile, registry);
            }
            catch (Exception ex)
            {
                notes.Add(("tracking file", Py.Fmt("could not be saved: {0}", ex.Message)));
            }

            output.PrintMd(Py.Fmt("### {0} Bridges", verb));
            output.PrintTable(notes.Select(n => new object[] { n.name, n.note }), new[] { "Bridge", "Result" });
            Forms.Alert(string.Join("\n", notes.Select(n => Py.Fmt("{0}: {1}", n.name, n.note))),
                        title: Py.Fmt("{0} Bridges", verb));
        }
    }
}
