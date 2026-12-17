using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Autodesk.Revit.Attributes;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Networks > Apply Edits (port of
    /// 02_NetworkTools.stack/01_ApplyEdits.pushbutton/script.py) - adapt the
    /// model to the Networks dashboard's saved changes.
    ///
    /// Picks the NEWEST pymep_network_edits*.json out of the Network Settings
    /// edits folder (default: Downloads), then per edited network: resizes /
    /// re-grades its mains, sets an end invert where one was typed, moves
    /// worksets, and rebuilds the tracked branches against the main as it now
    /// lies - the same delete-heal-rebuild machinery Update Nodes uses, all in
    /// ONE undo step.
    ///
    /// The dashboard keeps ONE edits file documented (every change rewrites
    /// it), so this button is the whole update: each save carries a
    /// timestamp, the last applied one is remembered, and the same save never
    /// applies twice - while the file itself stays in place for the dashboard
    /// to keep writing to.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ApplyEditsCommand : DcaCommand
    {
        // open(path, "rb").read().decode("utf-8-sig", "replace")
        private static string ReadText(string path)
        {
            byte[] raw = File.ReadAllBytes(path);
            int skip = (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) ? 3 : 0;
            return new UTF8Encoding(false, false).GetString(raw, skip, raw.Length - skip);
        }

        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "ApplyNetworkEdits");
            var doc = Doc;

            log.Log("### Apply Edits");

            (_, string folder, bool confirm) = DrainageNetworks.NetworksSettings(Config.LoadSettings());
            if (!(folder.Length > 0 && Directory.Exists(folder)))
                folder = Config.GetDownloadsFolder();
            string path = DrainageNetworks.FindEditsFile(folder);
            if (path == null)
            {
                log.Log(Py.Fmt("No pymep_network_edits*.json in {}", folder));
                log.Close();
                Forms.Alert(
                    Py.Fmt("No edits file found in\n{}\n\nOpen the Networks dashboard, " +
                           "change something on a network and hit 'Save changes for " +
                           "Revit' - then run this again. (The folder is set in Network " +
                           "Settings; blank = Downloads.)", folder),
                    exitscript: true);
                throw Script.Exit();
            }

            string text = ReadText(path);
            JObj edits;
            try
            {
                edits = DrainageNetworks.ParseEdits(text);
            }
            catch (ValueError ex)
            {
                log.Log(Py.Fmt("'{}' rejected: {}", path, ex.Message));
                log.Close();
                Forms.Alert(Py.Fmt("'{}' doesn't hold any applicable dashboard edits:\n\n" +
                                   "{}\n\nChange something in the Networks dashboard " +
                                   "first - it keeps the file up to date.",
                                   Path.GetFileName(path), ex.Message), exitscript: true);
                throw Script.Exit();
            }

            JObj settings = Config.LoadSettings();
            string stamp = DrainageNetworks.EditsStamp(edits, path);
            if (stamp.Length > 0 && settings.Get("networks_applied_stamp") is string applied && applied == stamp)
            {
                log.Log(Py.Fmt("The newest save ({}) was already applied - nothing new.",
                               stamp));
                log.Close();
                Forms.Alert(
                    "These edits were already applied.\n\nChange something in the " +
                    "Networks dashboard (it re-saves the file) and run this " +
                    "again.", exitscript: true);
                throw Script.Exit();
            }

            var names = new List<string>();
            foreach (object item in (JArr)edits["edits"])
            {
                object nm = ((JObj)item).Get("network");
                // a network name that is not text is shown through str() (the Python's join would refuse it)
                names.Add(Py.Truthy(nm) ? (nm as string ?? Py.Str(nm)) : "?");
            }
            log.Log(Py.Fmt("Edits file: **{}**", path));
            log.Log(Py.Fmt("Networks to adapt: **{}**", string.Join(", ", names)));
            if (confirm && !Forms.Alert(
                    Py.Fmt("Apply the dashboard edits from\n{}\n\nNetworks: {}\n\nThe " +
                           "mains and tracked branches of these networks will be " +
                           "reshaped/rebuilt (one undo step).",
                           Path.GetFileName(path), string.Join(", ", names)),
                    yes: true, cancel: true))
            {
                log.Log("Cancelled - nothing changed.");
                log.Close();
                throw Script.Exit();
            }

            string @base = Path.Combine(Config.GetExportFolder(doc.Title), "project_files");
            DrainageNetworks.ApplySummary res;
            try
            {
                res = DrainageNetworks.ApplyEdits(doc, @base, edits, log: log.Log);
            }
            catch (Exception ex) when (!(ex is ScriptExit))
            {
                log.Log(Py.FormatExc(ex));
                log.Close();
                Forms.Alert(Py.Fmt("Applying the edits failed - everything was rolled " +
                                   "back:\n\n{}", ex.Message), exitscript: true);
                throw Script.Exit();
            }

            if (stamp.Length > 0)
            {
                settings["networks_applied_stamp"] = stamp;
                try
                {
                    Config.SaveSettings(settings);
                }
                catch (Exception) { }
                log.Log(Py.Fmt("Save **{}** remembered as applied - the file stays put for " +
                               "the dashboard to keep writing to.", stamp));
            }

            log.Log("#### Summary");
            log.Log(Py.Fmt("- Networks adapted: **{}**", res.Networks));
            log.Log(Py.Fmt("- Main runs reshaped: **{}**", res.Mains));
            log.Log(Py.Fmt("- Branches rebuilt: **{}**", res.Branches));
            if (res.Worksets != 0)
                log.Log(Py.Fmt("- Elements moved to a new workset: **{}**",
                               res.Worksets));
            if (res.Failed != 0)
                log.Log(Py.Fmt("- Failed: **{}** (see above)", res.Failed));
            log.Log("Open the dashboard again and it shows the model as it now is.");
            log.Close();
        }
    }
}
