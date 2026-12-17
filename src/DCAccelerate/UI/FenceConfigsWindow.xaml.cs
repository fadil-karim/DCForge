using System;
using System.Collections.Generic;
using System.Windows;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using Document = Autodesk.Revit.DB.Document;

namespace DCAccelerate.UI
{
    /// <summary>
    /// The Fence Configs LIST window: rows + Move up / Move down + Add new /
    /// Edit / Remove, the global MARK / TOC settings and the settings export
    /// / import (port of ConfigsWindow in
    /// 03_Fencing.panel/00_FenceConfigs.pushbutton/script.py, XAML
    /// lib/pymep_fence_configs.xaml).
    /// </summary>
    public partial class FenceConfigsWindow : Window
    {
        private readonly Document _doc;
        private readonly List<string> _floorLabels;
        private readonly JObj _settings;
        private readonly List<string> _postLabels;
        private readonly List<string> _foundLabels;
        private readonly List<string> _styleNames;
        private readonly List<string> _panelLabels;
        private readonly List<string> _terrainLabels;
        private List<string> _names = new List<string>();
        // getattr(self, "_mark_busy", True): busy until the constructor says otherwise
        private bool _markBusy = true;

        public FenceConfigsWindow(Document doc, JObj settings, List<string> postLabels, List<string> foundLabels,
                                  List<string> styleNames, List<string> panelLabels, List<string> terrainLabels,
                                  List<string> floorLabels = null)
        {
            InitializeComponent();
            Wpf.Setup(this);
            _doc = doc;
            _floorLabels = new List<string>(floorLabels ?? new List<string>());
            _settings = settings;
            _postLabels = postLabels;
            _foundLabels = foundLabels;
            _styleNames = styleNames;
            _panelLabels = panelLabels;
            _terrainLabels = terrainLabels;
            _names = new List<string>();
            _markBusy = false;
            Fill(Py.Get(settings, Fence.SETTINGS_LAST) as string);
        }

        private void Fill(string want)
        {
            JObj cfgs = Fence.GetConfigs(_settings);
            _names = Fence.PriorityOrder(cfgs);
            LstConfigs.Items.Clear();
            for (int i = 0; i < _names.Count; i++)
            {
                string n = _names[i];
                LstConfigs.Items.Add(FenceConfigsLogic.ListRow(
                    i, FenceConfigsLogic.RowText(n, (JObj)cfgs[n], _styleNames)));
            }
            string pick = FenceConfigsLogic.PickAfterFill(cfgs, _names, want);
            LstConfigs.SelectedIndex = _names.IndexOf(pick);
            var mark = Fence.MarkSettings(_settings);
            TxtInfo.Text = FenceConfigsLogic.InfoText(_names.Count, mark.Enabled, mark.Prefix);
            SyncMark();
        }

        /// <summary>The GLOBAL ticks: MARK numbering + prefix, TOC param + equation.</summary>
        private void SyncMark()
        {
            _markBusy = true;
            try
            {
                var mark = Fence.MarkSettings(_settings);
                ChkMark.IsChecked = mark.Enabled;
                if (TxtMarkPrefix.Text != mark.Prefix) TxtMarkPrefix.Text = mark.Prefix;
                var toc = Fence.TocSettings(_settings);
                ChkToc.IsChecked = toc.Enabled;
                if (TxtTocParam.Text != toc.Param) TxtTocParam.Text = toc.Param;
                if (TxtTocFormula.Text != toc.Formula) TxtTocFormula.Text = toc.Formula;
                TxtTocParam.IsEnabled = toc.Enabled;
                TxtTocFormula.IsEnabled = toc.Enabled;
            }
            finally
            {
                _markBusy = false;
            }
        }

        private void on_row_selected(object sender, RoutedEventArgs args)
        {
        }

        /// <summary>
        /// GLOBAL: every configuration numbers its posts (applies on the next
        /// model / Update Fence run).
        /// </summary>
        private void on_mark_toggle(object sender, RoutedEventArgs args)
        {
            if (_markBusy) return;
            try
            {
                _settings[Fence.SETTINGS_MARK] = ChkMark.IsChecked == true;
                Persist();
                Fill(SelectedName());
                StatusText.Text = "";
            }
            catch (Exception ex)
            {
                StatusText.Text = Brand.Text(ex.Message);
            }
        }

        private void on_mark_prefix(object sender, RoutedEventArgs args)
        {
            if (_markBusy) return;
            try
            {
                _settings[Fence.SETTINGS_MARK_PREFIX] = Py.Strip(TxtMarkPrefix.Text ?? "");
                Persist();
            }
            catch (Exception) { }
        }

        /// <summary>
        /// GLOBAL: every foundation gets the TOC equation's value (applies on
        /// the next place / move / Update Fence run).
        /// </summary>
        private void on_toc_toggle(object sender, RoutedEventArgs args)
        {
            if (_markBusy) return;
            try
            {
                _settings[Fence.SETTINGS_TOC] = ChkToc.IsChecked == true;
                Persist();
                SyncMark();
                StatusText.Text = "";
            }
            catch (Exception ex)
            {
                StatusText.Text = Brand.Text(ex.Message);
            }
        }

        private void on_toc_param(object sender, RoutedEventArgs args)
        {
            if (_markBusy) return;
            try
            {
                _settings[Fence.SETTINGS_TOC_PARAM] = Py.Strip(TxtTocParam.Text ?? "");
                Persist();
            }
            catch (Exception) { }
        }

        /// <summary>
        /// Save the equation as typed - parameter names resolve per foundation
        /// at run time, so no early check here; the run reports the first
        /// problem it hits.
        /// </summary>
        private void on_toc_formula(object sender, RoutedEventArgs args)
        {
            if (_markBusy) return;
            try
            {
                _settings[Fence.SETTINGS_TOC_FORMULA] = Py.Strip(TxtTocFormula.Text ?? "");
                Persist();
            }
            catch (Exception) { }
        }

        private string SelectedName()
        {
            int i = LstConfigs.SelectedIndex;
            if (0 <= i && i < _names.Count) return _names[i];
            return null;
        }

        private void Persist()
        {
            try
            {
                Config.SaveSettings(_settings);
            }
            catch (Exception) { }
        }

        /// <summary>
        /// Open the editor; on Save, store (renaming when the name changed on
        /// an edit). The priority comes from the LIST: an edit keeps its
        /// place, a new config joins at the bottom.
        /// </summary>
        private void RunEditor(string title, string name, JObj cfg, bool editing)
        {
            var win = new FenceConfigEditWindow(_doc, title, name, cfg, _postLabels, _foundLabels, _styleNames,
                                                _panelLabels, _terrainLabels, _floorLabels);
            win.ShowDialog();
            FenceConfigsLogic.EditResult r = win.Result;
            if (r == null) return;
            string error = FenceConfigsLogic.StoreResult(_settings, r, name, cfg, editing);
            if (error != null)
            {
                StatusText.Text = Brand.Text(error);
                return;
            }
            Persist();
            Fill(r.Name);
            StatusText.Text = "";
        }

        private void on_add(object sender, RoutedEventArgs args)
        {
            JObj cfgs = Fence.GetConfigs(_settings);
            string name = FenceConfigsLogic.NewConfigName(cfgs);
            // dict(F.DEFAULT_CONFIG): a shallow copy
            RunEditor("Add fence configuration", name, new JObj(Fence.DEFAULT_CONFIG), false);
        }

        /// <summary>Edit button - and a double-click on a row.</summary>
        private void on_edit(object sender, RoutedEventArgs args)
        {
            string name = SelectedName();
            if (name == null) return;
            object cfgObj;
            if (!Fence.GetConfigs(_settings).TryGetValue(name, out cfgObj) || cfgObj == null) return;
            RunEditor(Py.Fmt("Edit fence configuration - {}", name), name, (JObj)cfgObj, true);
        }

        private void Move(int delta)
        {
            int i = LstConfigs.SelectedIndex;
            List<string> order = FenceConfigsLogic.MovedOrder(_names, i, delta);
            if (order == null) return;
            Fence.RenumberPriorities(_settings, order);
            Persist();
            Fill(order[i + delta]);
            StatusText.Text = "";
        }

        private void on_up(object sender, RoutedEventArgs args)
        {
            try { Move(-1); }
            catch (Exception ex) { StatusText.Text = Brand.Text(ex.Message); }
        }

        private void on_down(object sender, RoutedEventArgs args)
        {
            try { Move(1); }
            catch (Exception ex) { StatusText.Text = Brand.Text(ex.Message); }
        }

        private void on_remove(object sender, RoutedEventArgs args)
        {
            try
            {
                string name = SelectedName();
                if (name == null) return;
                Fence.DeleteConfig(_settings, name);
                Persist();
                Fill(null);
                StatusText.Text = "";
            }
            catch (Exception ex)
            {
                StatusText.Text = Brand.Text(ex.Message);
            }
        }

        /// <summary>Every fence configuration + the global MARK / TOC settings into a JSON file.</summary>
        private void on_export(object sender, RoutedEventArgs args)
        {
            try
            {
                string path = Forms.SaveFile(fileExt: "json", defaultName: "pyMEP_fence_settings");
                if (string.IsNullOrEmpty(path)) return;
                JObj data = Fence.ExportSettings(_settings);
                PyFile.Write(path, Json.Dumps(data, indent: 2, sortKeys: true));
                StatusText.Text = "";
                TxtInfo.Text = Py.Fmt("Exported {} configuration(s) to {}", Fence.GetConfigs(_settings).Count, path);
            }
            catch (Exception ex)
            {
                StatusText.Text = Brand.Text(Py.Fmt("Export failed: {}", ex.Message));
            }
        }

        /// <summary>
        /// Merge a settings export: configurations by NAME (the file wins),
        /// the global toggles taken over.
        /// </summary>
        private void on_import(object sender, RoutedEventArgs args)
        {
            try
            {
                string path = Forms.PickFile("json");
                if (string.IsNullOrEmpty(path)) return;
                object data = Json.Parse(PyFile.Read(path));
                var merged = Fence.MergeSettings(_settings, data);
                Persist();
                Fill(SelectedName());
                StatusText.Text = "";
                TxtInfo.Text = Py.Fmt("Imported: {} new configuration(s), {} updated, {} setting(s) taken over.",
                                      merged.Added, merged.Updated, merged.Others);
            }
            catch (Exception ex)
            {
                // ValueError and every other failure read the same
                StatusText.Text = Brand.Text(Py.Fmt("Import failed: {}", ex.Message));
            }
        }

        private void on_close(object sender, RoutedEventArgs args)
        {
            Close();
        }
    }
}
