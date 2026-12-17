using System;
using System.IO;
using Autodesk.Revit.Attributes;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Networks > Drainage (port of 01_Networks.pushbutton/script.py) - the
    /// model's node families as editable 3D networks.
    ///
    /// Scans every placed family instance whose FAMILY name contains the
    /// Network Settings filter word (default "node"), groups the instances
    /// into networks by their type name ('STORMWATER - IN - N1' -> system
    /// STORMWATER, flow IN, network N1), joins them with the branches Nodes
    /// to Main tracked and the mains they tee into, and opens the whole
    /// picture in the drainage 3D viewer.
    ///
    /// The dashboard is rebuilt from the model + registry on every launch -
    /// run Inflow Drop Pipe to Collector, hit this again, and the networks
    /// follow. Edits made in the viewer (sizes, gradients, worksets, main end
    /// inverts) download as pymep_network_edits.json; Apply Edits adapts the
    /// model to them.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class NetworksCommand : DcaCommand
    {
        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "Networks");
            var doc = Doc;

            log.Log("### Networks");

            string viewer = Config.GetDrainageDashboardHtml();
            if (string.IsNullOrEmpty(viewer))
            {
                log.Log(Py.Fmt("No drainage viewer HTML found in {}", Config.DashboardDir));
                log.Close();
                Forms.Alert(
                    Py.Fmt("No drainage networks viewer found.\n\nExpected a " +
                           "*drainage*.html inside:\n{}\n\n(or set " +
                           "'drainage_dashboard_html_path' in pyMEP_settings.json).",
                           Config.DashboardDir),
                    exitscript: true);
                throw Script.Exit();
            }

            (string filt, _, _) = DrainageNetworks.NetworksSettings(Config.LoadSettings());

            string @base = Path.Combine(Config.GetExportFolder(doc.Title), "project_files");
            // every tracked element carries its network name as the pyMEP_Network
            // parameter - stamp anything an older version built without it
            try
            {
                int n = DrainageNetworks.BackfillNetworkStamps(doc, @base);
                if (n != 0)
                    log.Log(Py.Fmt("Stamped **{}** element(s) with their pyMEP_Network " +
                                   "value.", n));
            }
            catch (Exception ex)
            {
                log.Log(Py.Fmt("(network stamping skipped: {})", ex.Message));
            }
            log.Log(Py.Fmt("Scanning for families containing **{}** (set the word in " +
                           "**Network Settings**) ...", filt));
            JObj data = DrainageNetworks.BuildDashboardData(doc, @base, filt);
            var networks = (JArr)data["networks"];

            if (networks.Count == 0)
            {
                log.Log(Py.Fmt("No placed families whose family name contains '{}'.", filt));
                log.Close();
                Forms.Alert(
                    Py.Fmt("No placed families whose FAMILY name contains '{}'.\n\n" +
                           "Place some node families, or change the word in Network " +
                           "Settings, and run this again.", filt),
                    exitscript: true);
                throw Script.Exit();
            }

            int nNodes = 0, nBr = 0, nMains = 0;
            foreach (object item in networks)
            {
                var nw = (JObj)item;
                nNodes += ((JArr)nw["nodes"]).Count;
                nBr += ((JArr)nw["branches"]).Count;
                nMains += ((JArr)nw["mains"]).Count;
            }
            log.Log(Py.Fmt("Found **{}** network(s): {} node(s), {} tracked branch(es), " +
                           "{} main run(s).", networks.Count, nNodes, nBr,
                           nMains));
            foreach (object item in networks)
            {
                var nw = (JObj)item;
                log.Log(Py.Fmt("- **{}**: {} nodes, {} branches, {} mains",
                               nw["name"], ((JArr)nw["nodes"]).Count, ((JArr)nw["branches"]).Count,
                               ((JArr)nw["mains"]).Count));
            }
            if (nBr == 0)
                log.Log("(No tracked branches yet - run **Inflow Drop Pipe to Collector** and the " +
                        "pipework appears here automatically.)");

            string dataPath = DrainageNetworks.WriteNetworksJson(@base, data);
            log.Log(Py.Fmt("Networks stored: **{}**", dataPath));

            try
            {
                string launch = DashboardLaunch.WritePreloadHtml(viewer, dataPath, Config.GetExportFolder(doc.Title),
                                                                 outName: "drainage_dashboard.html");
                DashboardLaunch.LaunchHtml(launch);
                log.Log("Dashboard opened. Select a network there to edit it; **Save " +
                        "changes for Revit** downloads the edits file for **Apply " +
                        "Edits**.");
            }
            catch (Exception ex)
            {
                log.Log(Py.Fmt("Couldn't build the preloaded launch copy ({}) - opening the " +
                               "viewer empty instead.", ex.Message));
                DashboardLaunch.LaunchHtml(viewer);
            }
            log.Close();
        }
    }
}
