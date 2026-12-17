using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using UIApplication = Autodesk.Revit.UI.UIApplication;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using Document = Autodesk.Revit.DB.Document;

namespace DCAccelerate.UI
{
    /// <summary>
    /// Settings - one WPF window for every setting.
    ///
    /// Layout (SettingsWindow.xaml): category sidebar on the left, the
    /// picked category's controls on the right, OK / Cancel / Apply at the
    /// bottom - nothing is written to the settings file until OK or Apply.
    ///
    /// Categories:
    ///   General       - export folder, output window auto-close
    ///   Ducts         - Build Ducts type / system names
    ///   Pipes         - placement names + the LandXML survey origin
    ///   Annotate      - label offset
    ///   Updates       - GitHub repo/token + install any released version
    ///   Ribbon Panels - which panels the tab shows
    /// </summary>
    public partial class SettingsWindow : Window
    {
        private readonly UIApplication _uiapp;
        private readonly Document _doc;
        private List<string> _versions = new List<string>();
        private List<KeyValuePair<CheckBox, string>> _panelBoxes;

        public SettingsWindow(UIApplication uiapp, Document doc)
        {
            InitializeComponent();
            Wpf.Setup(this);
            _uiapp = uiapp;
            _doc = doc;
            LoadState();
            CatList.SelectedIndex = 0;
        }

        // ------------------------------------------------------------------
        // state <-> controls
        // ------------------------------------------------------------------

        /// <summary>s.get(key, "") or ""</summary>
        private static string Text(JObj s, string key)
        {
            object v = s.Get(key);
            return Py.Truthy(v) ? Py.Str(v) : "";
        }

        private void LoadState()
        {
            JObj s = Config.LoadSettings();

            // General
            TxtExportOverride.Text = Text(s, "export_folder_override");
            ChkAutoClose.IsChecked = Config.GetAutoCloseOutput();
            ChkHideOutput.IsChecked = Config.GetHideOutput();
            RefreshActiveExport();

            // Ducts
            TxtDuctType.Text = Text(s, "duct_type_name");
            HintDuctType.Text = Py.Fmt(
                "Rectangular Revit duct type used by Build Ducts. " +
                "Blank = default: {}", Config.DEFAULT_DUCT_TYPE_NAME);
            TxtDuctSystem.Text = Text(s, "duct_system_type_name");
            HintDuctSystem.Text = Py.Fmt(
                "MEP system type assigned to built ducts. " +
                "Blank = default: {}", Config.DEFAULT_DUCT_SYSTEM_NAME);

            // Pipes
            TxtPipeType.Text = Text(s, "pipe_type_name");
            HintPipeType.Text = Py.Fmt(
                "Revit pipe type used by Place Pipes. " +
                "Blank = default: {}", Config.DEFAULT_PIPE_TYPE_NAME);
            TxtPipeSystem.Text = Text(s, "pipe_system_type_name");
            HintPipeSystem.Text = Py.Fmt(
                "Piping system type assigned to placed pipes. " +
                "Blank = default: {}", Config.DEFAULT_PIPE_SYSTEM_NAME);
            TxtPipeLevel.Text = Text(s, "pipe_host_level");
            HintPipeLevel.Text = Py.Fmt(
                "Level placed pipes are hosted on (elevations still come from " +
                "the export's Z values). Blank = default: {}",
                Config.DEFAULT_PIPE_HOST_LEVEL);
            TxtSegment.Text = Text(s, "landxml_segment_name");
            double[] lx = Config.GetLandXmlSurveyTransform();
            TxtLxE.Text = Py.Fmt("{:.4f}", lx[0]);
            TxtLxN.Text = Py.Fmt("{:.4f}", lx[1]);
            TxtLxZ.Text = Py.Fmt("{:.4f}", lx[2]);
            TxtLxRot.Text = Py.Fmt("{:.4f}", lx[3]);

            // Annotate
            TxtAnnOffset.Text = Py.Fmt("{:g}", Config.GetAnnotatePipeOffsetMm());
            HintAnnOffset.Text = Py.Fmt(
                "Perpendicular distance each auto-placed label sits from its " +
                "pipe's midpoint, in model mm. Default: {:g}",
                Config.DEFAULT_ANNOTATE_PIPE_OFFSET_MM);

            // Updates
            string local = Config.GetLocalVersion();
            TxtInstalledVer.Text = !string.IsNullOrEmpty(local) ? local : "(no version.txt)";
            TxtRepo.Text = Config.GetGitHubRepo();
            HintRepo.Text = Py.Fmt("Default: {}", Config.DEFAULT_GITHUB_REPO);
            PwdToken.Password = Config.GetGitHubToken();

            // Ribbon Panels (ticked = shown)
            HashSet<string> hidden = RibbonPanels.HiddenFromSettings(s);
            foreach (KeyValuePair<CheckBox, string> box in PanelChecks())
                box.Key.IsChecked = !hidden.Contains(box.Value);
        }

        /// <summary>
        /// [(checkbox, panel-title prefix)] - one box per entry of
        /// RibbonPanels.HIDEABLE_PANELS, in ribbon order, made the first
        /// time the page is read so a new panel needs no change here.
        /// </summary>
        private List<KeyValuePair<CheckBox, string>> PanelChecks()
        {
            if (_panelBoxes == null)
            {
                var boxes = new List<KeyValuePair<CheckBox, string>>();
                PnlPanelChecks.Children.Clear();
                for (int i = 0; i < RibbonPanels.HIDEABLE_PANELS.Length; i++)
                {
                    string key = RibbonPanels.HIDEABLE_PANELS[i];
                    var chk = new CheckBox();
                    chk.Content = key;
                    chk.IsChecked = true;
                    chk.Margin = new Thickness(0, i == 0 ? 2 : 6, 0, 0);
                    PnlPanelChecks.Children.Add(chk);
                    boxes.Add(new KeyValuePair<CheckBox, string>(chk, key));
                }
                _panelBoxes = boxes;
            }
            return _panelBoxes;
        }

        private void RefreshActiveExport()
        {
            string active;
            try { active = _doc != null ? Config.GetExportFolder(_doc.Title) : "(no open document)"; }
            catch (Exception) { active = "(no open document)"; }
            TxtActiveExport.Text = Py.Fmt("Active export folder:  {}", active);
        }

        private double? ParseFloat(TextBox textbox, string what)
        {
            double value;
            if (Py.TryFloat(Py.Strip(textbox.Text ?? ""), out value)) return value;
            Forms.Alert(Py.Fmt("'{}' is not a valid number for {}.", textbox.Text, what));
            return null;
        }

        /// <summary>
        /// Validate + write everything to the settings file. Returns true
        /// when saved, false when validation failed (window stays open,
        /// nothing written).
        /// </summary>
        private bool Apply()
        {
            double? lxE = ParseFloat(TxtLxE, "Easting E0");
            if (lxE == null) { CatList.SelectedIndex = 2; return false; }
            double? lxN = ParseFloat(TxtLxN, "Northing N0");
            if (lxN == null) { CatList.SelectedIndex = 2; return false; }
            double? lxZ = ParseFloat(TxtLxZ, "Base elevation Z0");
            if (lxZ == null) { CatList.SelectedIndex = 2; return false; }
            double? lxRot = ParseFloat(TxtLxRot, "Rotation");
            if (lxRot == null) { CatList.SelectedIndex = 2; return false; }
            double? annOff = ParseFloat(TxtAnnOffset, "the label offset");
            if (annOff == null || annOff.Value < 0)
            {
                if (annOff != null) Forms.Alert("The label offset must be 0 or more mm.");
                CatList.SelectedIndex = 3;
                return false;
            }

            JObj s = Config.LoadSettings();
            s["export_folder_override"] = Py.Strip(TxtExportOverride.Text);
            s["auto_close_output"] = ChkAutoClose.IsChecked == true;
            s["hide_output"] = ChkHideOutput.IsChecked == true;

            s["duct_type_name"] = Py.Strip(TxtDuctType.Text);
            s["duct_system_type_name"] = Py.Strip(TxtDuctSystem.Text);

            s["pipe_type_name"] = Py.Strip(TxtPipeType.Text);
            s["pipe_system_type_name"] = Py.Strip(TxtPipeSystem.Text);
            s["pipe_host_level"] = Py.Strip(TxtPipeLevel.Text);
            s["landxml_segment_name"] = Py.Strip(TxtSegment.Text);
            s["landxml_off_e_m"] = lxE.Value;
            s["landxml_off_n_m"] = lxN.Value;
            s["landxml_off_z_m"] = lxZ.Value;
            s["landxml_rot_deg"] = lxRot.Value;

            s["annotate_pipe_offset_mm"] = annOff.Value;

            s[Config.GITHUB_REPO_KEY] = Config.NormalizeGitHubRepo(TxtRepo.Text);
            s["github_token"] = Py.Strip(PwdToken.Password);

            var hidden = new JArr();
            foreach (KeyValuePair<CheckBox, string> box in PanelChecks())
                if (box.Key.IsChecked != true) hidden.Add(box.Value);
            s["hidden_panels"] = hidden;
            Config.SaveSettings(s);

            // flip the ribbon right away - startup re-applies the choice on
            // every Revit start
            try { RibbonBuilder.ApplyPanelVisibility(hidden.OfType<string>(), Session.Manifest.Tab); }
            catch (Exception) { }

            RefreshActiveExport();
            StatusText.Text = "Saved.";
            return true;
        }

        // ------------------------------------------------------------------
        // navigation
        // ------------------------------------------------------------------
        private void on_category_changed(object sender, SelectionChangedEventArgs args)
        {
            // raised while the XAML is still loading (the pages come after the list)
            if (PanelRibbon == null) return;
            var panels = new[] { PanelGeneral, PanelDucts, PanelPipes, PanelAnnotate, PanelUpdates, PanelRibbon };
            int idx = CatList.SelectedIndex;
            for (int i = 0; i < panels.Length; i++)
                panels[i].Visibility = i == idx ? Visibility.Visible : Visibility.Collapsed;
        }

        // ------------------------------------------------------------------
        // General
        // ------------------------------------------------------------------
        private void on_browse_export(object sender, RoutedEventArgs args)
        {
            string folder = Forms.PickFolder(title: "Pick an export folder (overrides the default)");
            if (!string.IsNullOrEmpty(folder)) TxtExportOverride.Text = folder;
        }

        private void on_clear_export(object sender, RoutedEventArgs args)
        {
            TxtExportOverride.Text = "";
        }

        private void on_open_export(object sender, RoutedEventArgs args)
        {
            string path;
            try { path = _doc != null ? Config.GetExportFolder(_doc.Title) : ""; }
            catch (Exception) { path = ""; }
            if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
                Shell.Open(path);
            else
                Forms.Alert(Py.Fmt("Folder does not exist:\n{}", !string.IsNullOrEmpty(path) ? path : "(no open document)"));
        }

        // ------------------------------------------------------------------
        // Updates
        // ------------------------------------------------------------------
        private void on_load_versions(object sender, RoutedEventArgs args)
        {
            string repo = Config.NormalizeGitHubRepo(TxtRepo.Text);
            string token = Py.Strip(PwdToken.Password);
            StatusText.Text = "Contacting GitHub...";
            try
            {
                // where the repository lives now (renamed, moved, or still
                // under the name it had before the product was renamed)
                repo = Updater.ResolveRepo(repo, token);
                _versions = Updater.ListVersions(repo, token);
            }
            catch (Exception ex)
            {
                _versions = new List<string>();
                StatusText.Text = "";
                Forms.Alert(Py.Fmt(
                    "Couldn't list versions from GitHub ({}):\n\n{}\n\nIf the " +
                    "repository is private, fill in the access token above.",
                    repo, ex.Message));
                return;
            }
            string cur = Config.GetLocalVersion();
            CmbVersions.Items.Clear();
            foreach (string v in _versions)
                CmbVersions.Items.Add(v + (v == cur ? "   (installed)" : ""));
            if (_versions.Count > 0)
            {
                CmbVersions.SelectedIndex = 0;
                StatusText.Text = Py.Fmt("{} versions found.", _versions.Count);
            }
            else
            {
                StatusText.Text = "";
                Forms.Alert(Py.Fmt("No tagged versions found on {}.", repo));
            }
        }

        private void on_install_version(object sender, RoutedEventArgs args)
        {
            int idx = CmbVersions.SelectedIndex;
            if (idx < 0 || idx >= _versions.Count)
            {
                Forms.Alert("Click 'Load versions' and pick a version first.");
                return;
            }
            string ver = _versions[idx];
            string repo = Config.NormalizeGitHubRepo(TxtRepo.Text);
            string token = Py.Strip(PwdToken.Password);
            string cur = Config.GetLocalVersion();
            if (Forms.Alert(
                    Py.Fmt("Install {} over the live add-in (currently {})?\n\n" +
                           "The current version's folder is removed after a successful " +
                           "install - every version stays reinstallable from here.",
                           ver, !string.IsNullOrEmpty(cur) ? cur : "(no version.txt)"),
                    new[] { "Install", "Cancel" },
                    title: "Install version") != "Install")
                return;
            StatusText.Text = Py.Fmt("Downloading {}...", ver);
            repo = Updater.ResolveRepo(repo, token);
            string zipPath = Updater.DownloadPackageZip(ver, Updater.ZipUrlFor(repo, ver), repo: repo, token: token);
            if (zipPath == null)
            {
                StatusText.Text = "";
                Forms.Alert(Py.Fmt(
                    "Download of {} failed - nothing was changed.\n\nIf the " +
                    "repository is private, fill in the access token above.", ver));
                return;
            }
            Updater.DeployResult deployed;
            try
            {
                deployed = Updater.DeployZip(zipPath, year: Session.RevitYear.ToString());
            }
            catch (Exception ex)
            {
                StatusText.Text = "";
                Forms.Alert(Py.Fmt("{}", ex.Message));
                return;
            }
            string newVer = !string.IsNullOrEmpty(deployed.Version) ? deployed.Version : ver;
            TxtInstalledVer.Text = newVer;
            StatusText.Text = Py.Fmt("Installed {}.", newVer);
            // accepting the install IS the go-ahead: switch this Revit
            // session over straight away so the picked version is live - no
            // second question
            Close();
            string problem = App.SwitchTo(Updater.FindAssembly(deployed.Root, Session.RevitYear.ToString()), _uiapp);
            if (problem != null)
                Forms.Alert(Py.Fmt(
                    "Installed {}, but this Revit session could not switch to it ({})." +
                    "\n\nRestart Revit to start using it.", newVer, problem));
        }

        // ------------------------------------------------------------------
        // bottom bar
        // ------------------------------------------------------------------
        private void on_open_settings_file(object sender, RoutedEventArgs args)
        {
            if (!File.Exists(Config.ConfigFile)) Config.SaveSettings(Config.LoadSettings());
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo(Config.ConfigFile) { UseShellExecute = true };
                System.Diagnostics.Process.Start(psi);
            }
            catch (Exception ex)
            {
                Forms.Alert(Py.Fmt("Couldn't open {}:\n{}", Config.ConfigFile, ex.Message));
            }
        }

        private void on_ok(object sender, RoutedEventArgs args)
        {
            if (Apply()) Close();
        }

        private void on_apply(object sender, RoutedEventArgs args)
        {
            Apply();
        }

        private void on_cancel(object sender, RoutedEventArgs args)
        {
            Close();
        }
    }
}
