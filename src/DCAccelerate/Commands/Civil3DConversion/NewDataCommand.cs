using System.IO;
using Autodesk.Revit.Attributes;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Civil 3D LandXML Dashboard > New Data (port of
    /// ExportDashboard.splitpushbutton/02_NewData.pushbutton/script.py): open
    /// the dashboard EMPTY - browse (or drag &amp; drop) a fresh Civil 3D
    /// LandXML export. Store that file in Setup > Project Files and the main
    /// button opens it automatically next time.
    ///
    /// Which viewer opens: the 'dashboard_html_path' override in the
    /// settings, else the NEWEST *.html in content/dashboard.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class NewDataCommand : DcaCommand
    {
        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "DashboardNewData");

            string path = Config.GetDashboardHtml();
            if (string.IsNullOrEmpty(path))
            {
                log.Log(Py.Fmt("No dashboard HTML found in {}", Config.DashboardDir));
                log.Close();
                Forms.Alert(Py.Fmt("No dashboard HTML found.\n\nDrop the utilities 3D viewer .html " +
                                   "into:\n{}\n\n(or set 'dashboard_html_path' in " +
                                   "pyMEP_settings.json).", Config.DashboardDir),
                            exitscript: true);
                throw Script.Exit();
            }

            log.Log("### Civil 3D LandXML Dashboard - new data");
            log.Log(Py.Fmt("Opening **{}** empty - browse or drop the LandXML in the browser.",
                           Path.GetFileName(path)));
            DashboardLaunch.LaunchHtml(path);
            log.Log("Tip: store that LandXML in **Setup > Project Files** and the main " +
                    "button opens it automatically next time.");
            log.Close();
        }
    }
}
