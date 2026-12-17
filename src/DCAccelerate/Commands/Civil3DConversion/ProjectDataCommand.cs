using System;
using System.IO;
using Autodesk.Revit.Attributes;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Civil 3D LandXML Dashboard > Open Project Data (port of
    /// ExportDashboard.splitpushbutton/01_ProjectData.pushbutton/script.py):
    /// reads the dashboard data file stored by Setup > Project Files (the
    /// project's Civil 3D LandXML), writes a launch copy of the viewer with
    /// the file injected, and opens it - the dashboard goes straight into the
    /// 3D view, no browsing. Falls back to the empty dashboard (with a pointer
    /// at Project Files) when nothing is stored yet.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ProjectDataCommand : DcaCommand
    {
        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "DashboardProjectData");
            var doc = Doc;

            string viewer = Config.GetDashboardHtml();
            if (string.IsNullOrEmpty(viewer))
            {
                log.Log(Py.Fmt("No dashboard HTML found in {}", Config.DashboardDir));
                log.Close();
                Forms.Alert(Py.Fmt("No dashboard HTML found.\n\nDrop the utilities 3D viewer .html " +
                                   "into:\n{}\n\n(or set 'dashboard_html_path' in " +
                                   "pyMEP_settings.json).", Config.DashboardDir),
                            exitscript: true);
                throw Script.Exit();
            }

            log.Log("### Civil 3D LandXML Dashboard - project data");

            string @base = Path.Combine(Config.GetExportFolder(doc.Title), "project_files");
            // the dashboard opens the STORED COPY - bring it up to date with
            // the file it was stored from first, so a re-exported XML shows
            // its new heights without a manual re-store
            (string data, string freshness) = ProjectFiles.RefreshSlot(@base, "dashboard_data");

            if (data == null)
            {
                log.Log("No dashboard data stored for this project yet - opening the " +
                        "dashboard EMPTY. Store the project's LandXML in " +
                        "**Setup > Project Files** and this button will open it " +
                        "automatically.");
                DashboardLaunch.LaunchHtml(viewer);
            }
            else
            {
                log.Log(Py.Fmt("Project data: **{}**", Path.GetFileName(data)));
                if (freshness == "refreshed")
                    log.Log("The original file had CHANGED since it was stored - the " +
                            "stored copy was refreshed, so the dashboard opens with " +
                            "its current content.");
                else if (freshness == "no_source")
                    log.Log("! where this file was stored FROM is unknown (stored by " +
                            "an older pyMEP, or the original moved) - the dashboard " +
                            "opens the stored copy AS IT WAS STORED. If the XML has " +
                            "been re-exported since, store it again in **Setup > " +
                            "Project Files** once; from then on it refreshes itself.");
                else if (freshness == "failed")
                    log.Log("! the original changed but could not be re-copied " +
                            "(locked or unreadable) - the dashboard opens the OLD " +
                            "stored copy. Close whatever holds the file and run this " +
                            "again.");
                try
                {
                    string launch = DashboardLaunch.WritePreloadHtml(viewer, data, Config.GetExportFolder(doc.Title));
                    log.Log("Opening the dashboard preloaded with it.");
                    DashboardLaunch.LaunchHtml(launch);
                }
                catch (Exception ex)
                {
                    log.Log(Py.Fmt("Couldn't build the preloaded launch copy ({}) - opening " +
                                   "the dashboard empty instead.", ex.Message));
                    DashboardLaunch.LaunchHtml(viewer);
                }
            }

            log.Log("Use **Export model** in the dashboard, then Place Structures / " +
                    "Place Pipes here.");
            log.Close();
        }
    }
}
