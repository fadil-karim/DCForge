using System;
using System.Collections.Generic;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using DCAccelerate.UI;
using SymbolRow = DCAccelerate.Lib.PipeToFamily.SymbolRow;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Civil 3D Conversion > Family at Pipe Top (port of
    /// 01_Civil3DConversion.panel/05_PipeToFamily.pushbutton/script.py) -
    /// place a family instance on top of everything selected, and optionally
    /// delete those originals afterwards.
    ///
    /// The inverse of Structure to Pipe: select what came in from a Civil 3D
    /// conversion - pipes, conduits, ducts, or placed families - pick the
    /// family type to sit on them (chamber, gully, cover, node), and each one
    /// gets an instance on its top: the higher end of a line element, the
    /// top of a family's box. Tick the checkbox to have each original removed
    /// once its family is placed.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class PipeToFamilyCommand : DcaCommand
    {
        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "PipeToFamily");
            Document doc = Doc;

            log.Log("### Family at Pipe Top");

            // ---------------------------------------------------------------
            // 1. What was selected to sit on
            // ---------------------------------------------------------------
            List<Element> hosts = PipeToFamily.SelectedHosts(doc, UiDoc);
            if (hosts.Count == 0)
            {
                Forms.Alert("Select what the family should sit on first - pipes, " +
                            "conduits, ducts or placed families - then run Family at " +
                            "Pipe Top.", exitscript: true);
                throw Script.Exit();
            }
            log.Log(Py.Fmt("**{}** element(s) selected.", hosts.Count));

            // ---------------------------------------------------------------
            // 2. The family types this model can place
            // ---------------------------------------------------------------
            List<SymbolRow> rows = PipeToFamily.SymbolRows(doc);
            if (rows.Count == 0)
            {
                Forms.Alert("This model has no loadable family types to place. Load a " +
                            "family first.", exitscript: true);
                throw Script.Exit();
            }

            JObj settings = Config.LoadSettings();

            // ---------------------------------------------------------------
            // 3. Dialog: which family type, and what to do with the pipe
            // ---------------------------------------------------------------
            var win = new PipeToFamilyWindow(hosts.Count, rows, settings);
            win.ShowDialog();
            if (win.Result == null)
            {
                log.Log("Cancelled - nothing changed.");
                log.Close();
                throw Script.Exit();
            }

            SymbolRow row = win.Result.Row;
            bool deleteHosts = win.Result.Delete;
            log.Log(Py.Fmt("Family: **{}**{}",
                           row.Label, deleteHosts ? " (originals deleted afterwards)" : ""));

            settings["topfam_label"] = row.Label;
            settings["topfam_delete"] = deleteHosts;
            try
            {
                Config.SaveSettings(settings);
            }
            catch (Exception)
            {
            }

            // ---------------------------------------------------------------
            // 4. Place
            // ---------------------------------------------------------------
            PipeToFamily.PlaceResult res;
            try
            {
                res = PipeToFamily.PlaceAtTops(doc, hosts, (ElementId)row.Id, deleteHosts: deleteHosts, log: log.Log);
            }
            catch (Exception ex)
            {
                log.Log(Py.FormatExc(ex));
                Forms.Alert(Py.Fmt("Nothing was placed - the model is unchanged.\n\n" +
                                   "{}", ex.Message), title: "Family at Pipe Top", exitscript: true);
                throw Script.Exit();
            }

            log.Log("#### Summary");
            log.Log(Py.Fmt("- Families placed: **{}**", res.Placed));
            if (res.Deleted != 0)
                log.Log(Py.Fmt("- Originals deleted: **{}**", res.Deleted));
            if (res.Failed != 0)
                log.Log(Py.Fmt("- Skipped: **{}**", res.Failed));

            Forms.Alert(PipeToFamily.PlacementSummary(res.Placed, res.Deleted, res.Failed),
                        title: "Family at Pipe Top");
            log.Close();
        }
    }
}
