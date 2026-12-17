using System;
using System.IO;
using Autodesk.Revit.Attributes;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Install Update - fetch the newest published build from GitHub and
    /// deploy it over the live add-in, in one go.
    ///
    /// Flow (engine in Lib/Updater.cs):
    ///   1. Resolve the latest release (else the newest tag) and compare
    ///      against the installed version.
    ///   2. Download the build into Downloads\DCAccelerate.zip (staged write). If
    ///      the download fails but Downloads already holds a DCAccelerate.zip,
    ///      offers to install that instead.
    ///   3. Deploy: the new version is extracted into a folder of its own
    ///      and the pointer Revit's loader follows is moved to it; on
    ///      success the zip is deleted and the old folder goes at the next
    ///      Revit start. Any failure changes nothing. Older versions stay
    ///      reinstallable via Settings > Updates.
    ///   4. Switches the running Revit session over AUTOMATICALLY so the
    ///      new version is live - accepting the install is the go-ahead.
    ///
    /// Settings keys (pyMEP_settings.json): 'dcaccelerate_github_repo'
    /// ("owner/repo"), 'github_token' (optional - private repos / API rate
    /// limits), 'update_downloads_folder' (optional override of the
    /// Downloads folder).
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class InstallUpdateCommand : DcaCommand
    {
        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "InstallUpdate");

            string repo = Config.GetGitHubRepo();
            string token = Config.GetGitHubToken();
            string downloads = Config.GetDownloadsFolder();
            string localVer = Config.GetLocalVersion();

            log.Log("### Install Update");
            log.Log(Py.Fmt("Repo: **{}**", repo));
            log.Log(Py.Fmt("Installed version: **{}**", !string.IsNullOrEmpty(localVer) ? localVer : "(no version.txt)"));

            // A repository renamed or transferred on GitHub answers under its
            // new address; follow it once here and remember it when the
            // settings file named the old one, so the next run goes straight
            // there. (An address the settings would read as the built-in one
            // anyway is not worth saving: it is found again the same way.)
            string moved = Updater.ResolveRepo(repo, token, log.Log);
            if (moved != repo)
            {
                bool remember = Config.NormalizeGitHubRepo(moved) != repo;
                repo = moved;
                try
                {
                    JObj s = Config.LoadSettings();
                    if (remember && Config.SavedGitHubRepo(s) != null)
                    {
                        s[Config.GITHUB_REPO_KEY] = repo;
                        Config.SaveSettings(s);
                        log.Log("Saved the new address in the settings.");
                    }
                }
                catch (Exception) { }
            }

            if (!Directory.Exists(downloads))
            {
                Forms.Alert(
                    Py.Fmt("Downloads folder not found:\n{}\n\nSet the " +
                           "'update_downloads_folder' key in pyMEP_settings.json to the " +
                           "folder you want updates staged in.", downloads),
                    exitscript: true);
                throw Script.Exit();
            }

            (string label, string zipUrl) = Updater.ResolveLatest(repo, token);
            log.Log(Py.Fmt("Latest on GitHub: **{}**", label));

            if (!string.IsNullOrEmpty(localVer) && localVer == label)
            {
                if (Forms.Alert(
                        Py.Fmt("You already have the latest version ({}).\n\n" +
                               "Download and reinstall it anyway?", label),
                        new[] { "Reinstall", "Cancel" },
                        title: "Up to date") != "Reinstall")
                {
                    log.Log("Already up to date - cancelled.");
                    log.Close();
                    throw Script.Exit();
                }
            }

            string zipPath = Updater.DownloadPackageZip(label, zipUrl, repo: repo, token: token,
                                                        downloads: downloads, log: log.Log);
            if (zipPath == null)
            {
                string fallback = Path.Combine(downloads, Updater.PackageName);
                if (File.Exists(fallback))
                {
                    string fbTs = File.GetLastWriteTime(fallback).ToString("yyyy-MM-dd HH:mm", Py.Inv);
                    if (Forms.Alert(
                            Py.Fmt("The download failed (full details in the output window).\n\n" +
                                   "Downloads already contains a {} from " +
                                   "{}.\n\nInstall that one instead?", Updater.PackageName, fbTs),
                            new[] { "Install existing zip", "Cancel" },
                            title: "Download failed") == "Install existing zip")
                    {
                        zipPath = fallback;
                        label = Py.Fmt("(existing zip, {})", fbTs);
                    }
                }
                if (zipPath == null)
                {
                    log.Close();
                    Forms.Alert(
                        "Download failed - nothing was changed.\n\n" +
                        "The output window lists every URL tried and the exact " +
                        "error for each. Usual causes: no internet access from " +
                        "inside Revit, or a proxy/firewall blocking github.com / " +
                        "objects.githubusercontent.com. A release published only " +
                        "minutes ago may also still be waiting for its build - try " +
                        "again shortly.\n\n" +
                        "A 'github_token' key in pyMEP_settings.json lifts the " +
                        "GitHub API rate limit on shared office connections (and " +
                        "is required for private repos).",
                        exitscript: true);
                    throw Script.Exit();
                }
            }

            if (Forms.Alert(
                    Py.Fmt("Install {} over the live add-in?\n\nInstalled version: {}\n\n" +
                           "The previous version's folder is removed after a successful " +
                           "install - any version can be reinstalled from Settings > " +
                           "Updates > Install a specific version.",
                           label, !string.IsNullOrEmpty(localVer) ? localVer : "(no version.txt)"),
                    new[] { "Install", "Cancel" },
                    title: "Install Update") != "Install")
            {
                log.Log("Cancelled.");
                log.Close();
                throw Script.Exit();
            }

            Updater.DeployResult deployed;
            try
            {
                deployed = Updater.DeployZip(zipPath, log.Log, Session.RevitYear.ToString());
            }
            catch (Exception ex)
            {
                log.Log(Py.FormatExc(ex));
                log.Close();
                Forms.Alert(Py.Fmt("{}", ex.Message), exitscript: true);
                throw Script.Exit();
            }

            string newVer = deployed.Version;
            log.Log(Py.Fmt("### Installed **{}**", !string.IsNullOrEmpty(newVer) ? newVer : "(no version.txt in zip)"));
            if (!Updater.IsRegistered(Session.RevitYear.ToString()))
                log.Log(Py.Fmt("Note: Revit {} does not start {} through its setup (a development " +
                               "build?) - run {} once so the installed version is the one Revit loads.",
                               Session.RevitYear, Brand.Name, Updater.SetupName));
            else if (Updater.UnderFormerName)
                log.Log(Py.Fmt("Note: this copy was installed as {} and still runs from that install's folders. " +
                               "It keeps updating itself there; running {} once moves it to {}'s own.",
                               Brand.FormerName, Updater.SetupName, Brand.Name));

            // accepting the upgrade IS the go-ahead: switch this Revit session
            // over straight away so the new version is live - no second
            // question
            log.Log("Switching this Revit session to the new version ...");
            // The switch re-points every button, but Revit builds each
            // panel's layout ONCE per session: a button added to an existing
            // stack has nowhere to go until Revit itself restarts. Say so
            // rather than let a new tool look missing.
            log.Log("Note: buttons added to an existing stacked column only appear " +
                    "after Revit is fully restarted.");
            log.Close();
            string problem = App.SwitchTo(Updater.FindAssembly(deployed.Root, Session.RevitYear.ToString()), UiApp);
            if (problem != null)
                Forms.Alert(Py.Fmt(
                    "Installed {}, but this Revit session could not switch to it ({}).\n\n" +
                    "Restart Revit to start using it.",
                    !string.IsNullOrEmpty(newVer) ? newVer : "the update", problem));
        }
    }
}
