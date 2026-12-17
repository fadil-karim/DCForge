using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using DCAccelerate.Commands;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using CS = DCAccelerate.Lib.ChamberSections;
using L = DCAccelerate.Lib.ChamberPlansLogic;
using Element = Autodesk.Revit.DB.Element;

namespace DCAccelerate.UI
{
    /// <summary>
    /// The Chamber Plans dialog (port of the PlansWindow class in
    /// 04_Chambers.panel/01_ChamberPlans.pushbutton/script.py, XAML
    /// lib/pymep_chamber_plans.xaml). The script's module globals it reads
    /// and writes (the seed / workset / template lists, the extents state,
    /// _get_mark, _build_jobs, _plan_text) live on the running command.
    /// </summary>
    public partial class ChamberPlansWindow : Window
    {
        private readonly ChamberPlansCommand _cmd;
        private readonly List<ChamberPlansCommand.TypeOption> _types;
        private readonly List<Element> _sel;
        private readonly bool _ready;
        private bool _filling;
        private List<int> _visible = new List<int>();
        private List<(CheckBox cb, Element fi)> _boxes = new List<(CheckBox cb, Element fi)>();

        /// <summary>self.result - null when the dialog was cancelled or closed.</summary>
        internal ChamberPlansCommand.PlansResult Result { get; private set; }

        internal ChamberPlansWindow(ChamberPlansCommand cmd, List<ChamberPlansCommand.TypeOption> types,
                                    List<Element> selected, JObj remembered)
        {
            _cmd = cmd;
            _types = types;
            _sel = new List<Element>(selected);
            _ready = false;
            _filling = false;
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;

            string levelTxt = "";
            if (_cmd.SrcLevel != null)
                levelTxt = Py.Fmt(", level '{0}'", ChamberPlansCommand.ElemName(_cmd.SrcLevel));
            TxtInfo.Text = (Py.Fmt("Active view: {0} ({1}{2}). Up for the box rotation: {3}.",
                                             ChamberPlansCommand.ElemName(_cmd._view), _cmd.SrcKind, levelTxt,
                                             _cmd.UpLabel));

            int nSel = _sel.Count;
            if (nSel > 0)
            {
                RbSelection.Content = Py.Fmt("use the {0} selected chamber(s)", nSel);
                RbSelection.IsChecked = true;
            }
            else
            {
                RbSelection.Content = "use the selected chambers (nothing is selected)";
                RbSelection.IsEnabled = false;
                RbType.IsChecked = true;
            }

            CmbSeed.Items.Clear();
            foreach (string n in _cmd.SeedNames) CmbSeed.Items.Add(n);
            string first = CS.PickSeedName(_cmd.SeedNames, (string)remembered["seed"]);
            if (first != null) CmbSeed.SelectedItem = first;
            CmbWorkset.Items.Clear();
            CmbWorkset.Items.Add(CS.CURRENT_WORKSET);
            foreach (string n in _cmd.WorksetNames) CmbWorkset.Items.Add(n);
            if (_cmd.WorksetNames.Contains((string)remembered["workset"]))
                CmbWorkset.SelectedItem = (string)remembered["workset"];
            else
                CmbWorkset.SelectedIndex = 0;
            if (_cmd.WorksetNames.Count == 0) CmbWorkset.IsEnabled = false;

            if (_cmd.SeedNames.Count == 0)
            {
                RbExtScope.Content = "scope box: (no scope box in the project to copy - Revit " +
                                     "cannot create one from nothing)";
                RbExtScope.IsEnabled = false;
            }
            if ((string)remembered["extents"] == CS.EXTENTS_SCOPE && _cmd.SeedNames.Count > 0)
                RbExtScope.IsChecked = true;
            else
                RbExtCrop.IsChecked = true;
            TxtW.Text = CS.MmText(remembered["width"]);
            TxtD.Text = CS.MmText(remembered["depth"]);
            TxtParamX.Text = (string)_cmd.Sizing["px"];
            TxtParamY.Text = (string)_cmd.Sizing["py"];
            TxtClear.Text = CS.MmText(_cmd.Sizing["clear"]);
            if ((string)_cmd.Sizing["mode"] == CS.SIZE_PARAMS)
                RbCropParams.IsChecked = true;
            else
                RbCropFixed.IsChecked = true;
            CmbTemplate.Items.Clear();
            foreach (string n in _cmd.TemplateChoices) CmbTemplate.Items.Add(n);
            if (_cmd.TemplateChoices.Contains((string)remembered["template"]))
                CmbTemplate.SelectedItem = (string)remembered["template"];
            else
                CmbTemplate.SelectedIndex = 0;

            FillTypes();
            _ready = true;
            Sync();
        }

        // -- family type list ----------------------------------------------------
        private ChamberPlansCommand.TypeOption CurrentType()
        {
            int idx;
            try { idx = LstTypes.SelectedIndex; }
            catch (Exception) { return null; }
            if (idx < 0 || idx >= _visible.Count) return null;
            return _types[_visible[idx]];
        }

        private void FillTypes()
        {
            string query = "";
            try { query = TxtTypeFilter.Text ?? ""; }
            catch (Exception) { }
            List<int> keep = CS.FilterLabels(_types.Select(d => d.Label), query);
            int? current = null;
            ChamberPlansCommand.TypeOption cur = CurrentType();
            if (cur != null) current = _types.IndexOf(cur);
            _filling = true;
            try
            {
                _visible = keep;
                LstTypes.Items.Clear();
                foreach (int i in keep) LstTypes.Items.Add(_types[i].Label);
                if (current != null && keep.Contains(current.Value))
                    LstTypes.SelectedIndex = keep.IndexOf(current.Value);
                else if (keep.Count == 1)
                    LstTypes.SelectedIndex = 0;
            }
            finally
            {
                _filling = false;
            }
            FillChambers(CurrentType());
        }

        private void FillChambers(ChamberPlansCommand.TypeOption tdict)
        {
            PnlChambers.Children.Clear();
            _boxes = new List<(CheckBox cb, Element fi)>();
            var rows = new List<(string label, Element fi)>();
            if (tdict != null)
            {
                foreach (Element fi in tdict.Insts)
                {
                    string mk = ChamberPlansCommand.GetMark(fi);
                    rows.Add((Py.Fmt("{0}   (Id {1})", !string.IsNullOrEmpty(mk) ? mk : "<no mark>",
                                     RevitUtil.IdValue(fi.Id)), fi));
                }
            }
            rows = Py.Sorted(rows, r => r.label.ToLowerInvariant());
            string query = "";
            try { query = TxtMarkFilter.Text ?? ""; }
            catch (Exception) { }
            rows = CS.FilterLabels(rows.Select(r => r.label), query).Select(i => rows[i]).ToList();
            foreach (var (label, fi) in rows)
            {
                var cb = new CheckBox();
                cb.Content = label;
                cb.IsChecked = true;
                cb.Margin = new Thickness(0, 2, 0, 2);
                cb.Checked += OnBox;
                cb.Unchecked += OnBox;
                PnlChambers.Children.Add(cb);
                _boxes.Add((cb, fi));
            }
            Sync();
        }

        private List<Element> Ticked()
        {
            return _boxes.Where(b => b.cb.IsChecked == true).Select(b => b.fi).ToList();
        }

        private void SetAll(bool on)
        {
            foreach (var (cb, _) in _boxes) cb.IsChecked = on;
            Sync();
        }

        private List<Element> Chambers()
        {
            if (RbSelection.IsChecked == true && _sel.Count > 0) return new List<Element>(_sel);
            return Ticked();
        }

        private Element Seed()
        {
            try
            {
                var name = CmbSeed.SelectedItem as string;
                return name != null ? Py.Get(_cmd.SbByName, name, null) : null;
            }
            catch (Exception) { return null; }
        }

        // Push the extents controls into the run state the preview and the
        // run read. Returns an error message, or null.
        private string ReadExtents()
        {
            L.Extents e = _cmd.Ext;
            e.Mode = RbExtScope.IsChecked == true ? CS.EXTENTS_SCOPE : CS.EXTENTS_CROP;
            if (e.Mode == CS.EXTENTS_SCOPE) return null;
            if (RbCropParams.IsChecked == true)
            {
                e.CropSizeMode = CS.SIZE_PARAMS;
                string px = Py.Strip(TxtParamX.Text ?? "");
                string py = Py.Strip(TxtParamY.Text ?? "");
                if (px.Length == 0 || py.Length == 0)
                    return "Give the chamber's parameter names along X and Y.";
                double? clear = L.Mm0(TxtClear.Text);
                if (clear == null) return "Clearance must be a number of mm (0 or more).";
                e.CropParamX = px;
                e.CropParamY = py;
                e.CropClearFt = clear.Value / L.FT;
            }
            else
            {
                e.CropSizeMode = CS.SIZE_FIXED;
                double? w = CS.ParseMm(TxtW.Text);
                double? d = CS.ParseMm(TxtD.Text);
                if (w == null || d == null) return "Crop size along X and Y must be positive mm.";
                e.CropWFt = w.Value / L.FT;
                e.CropDFt = d.Value / L.FT;
            }
            return null;
        }

        // -- state -> UI -----------------------------------------------------------
        private void Sync()
        {
            if (!_ready) return;
            try
            {
                bool byType = RbType.IsChecked == true;
                PnlType.IsEnabled = byType;
                bool scope = RbExtScope.IsChecked == true;
                PnlScope.IsEnabled = scope;
                PnlCrop.IsEnabled = !scope;
                bool prm = RbCropParams.IsChecked == true;
                PnlCropFixed.IsEnabled = !prm;
                PnlCropParams.IsEnabled = prm;
                if (byType)
                {
                    int total = _boxes.Count;
                    if (total > 0)
                        TxtChamberCount.Text = Py.Fmt("{0} of {1} chamber(s) ticked.", Ticked().Count, total);
                    else
                        TxtChamberCount.Text = "Pick a chamber family type above.";
                }
                else
                {
                    TxtChamberCount.Text = Py.Fmt("Boxes and plans for the {0} selected chamber(s).", _sel.Count);
                }
                StatusText.Text = "";
            }
            catch (Exception) { }
            RefreshPlan();
        }

        private void RefreshPlan()
        {
            try
            {
                string err = ReadExtents();
                List<Element> chambers = Chambers();
                if (chambers.Count == 0)
                {
                    TxtPlan.Text = "Pick or tick chambers above.";
                    return;
                }
                if (!string.IsNullOrEmpty(err))
                {
                    TxtPlan.Text = err;
                    return;
                }
                var js = _cmd.BuildJobs(chambers, Seed());
                TxtPlan.Text = _cmd.PlanText(js);
            }
            catch (Exception ex)
            {
                TxtPlan.Text = Py.Fmt("(could not preview: {0})", ex.Message);
            }
        }

        // -- handlers ----------------------------------------------------------------
        private void on_source_changed(object sender, RoutedEventArgs e)
        {
            Sync();
        }

        private void on_type_filter(object sender, TextChangedEventArgs e)
        {
            if (_ready) FillTypes();
        }

        private void on_type_selected(object sender, SelectionChangedEventArgs e)
        {
            if (!_ready || _filling) return;
            FillChambers(CurrentType());
        }

        // Narrow the chamber tick list to the Marks matching the search; ticks
        // already made are kept on the boxes that stay listed.
        private void on_mark_filter(object sender, TextChangedEventArgs e)
        {
            if (_ready && !_filling)
            {
                var ticked = new HashSet<long>(Ticked().Select(fi => RevitUtil.IdValue(fi.Id)));
                FillChambers(CurrentType());
                foreach (var (cb, fi) in _boxes)
                {
                    if (ticked.Count > 0 && !ticked.Contains(RevitUtil.IdValue(fi.Id)))
                        cb.IsChecked = false;
                }
                Sync();
            }
        }

        private void on_tick_all(object sender, RoutedEventArgs e)
        {
            SetAll(true);
        }

        private void on_tick_none(object sender, RoutedEventArgs e)
        {
            SetAll(false);
        }

        private void on_seed_changed(object sender, SelectionChangedEventArgs e)
        {
            if (_ready) RefreshPlan();
        }

        private void on_extents(object sender, RoutedEventArgs e)
        {
            Sync();
        }

        private void on_size_mode(object sender, RoutedEventArgs e)
        {
            Sync();
        }

        private void OnBox(object sender, RoutedEventArgs e)
        {
            Sync();
        }

        private void on_go(object sender, RoutedEventArgs e)
        {
            List<Element> chambers = Chambers();
            if (chambers.Count == 0)
            {
                if (RbType.IsChecked == true && CurrentType() == null)
                    StatusText.Text = "Pick a chamber family type.";
                else
                    StatusText.Text = "Tick at least one chamber.";
                return;
            }
            string err = ReadExtents();
            if (!string.IsNullOrEmpty(err))
            {
                StatusText.Text = err;
                return;
            }
            L.Extents ext = _cmd.Ext;
            Element seed = ext.Mode == CS.EXTENTS_SCOPE ? Seed() : null;
            if (ext.Mode == CS.EXTENTS_SCOPE && seed == null)
            {
                StatusText.Text = "Pick the seed scope box to copy.";
                return;
            }
            var tmpl = CmbTemplate.SelectedItem as string;
            if (string.IsNullOrEmpty(tmpl))
            {
                StatusText.Text = "Pick a plan view template option.";
                return;
            }
            var js = _cmd.BuildJobs(chambers, seed);
            if (js.Jobs.Count == 0)
            {
                StatusText.Text = Py.Fmt("None of the {0} chamber(s) has a Mark - scope boxes and " +
                                         "plans are named from the instance parameter 'Mark'.", chambers.Count);
                return;
            }
            var todo = js.Jobs.Where(j => j.BoxState == "create" || j.BoxState == "misplaced" ||
                                          j.ViewState == "create").ToList();
            if (todo.Count == 0)
            {
                StatusText.Text = "Nothing to do - every chamber with a Mark already has " +
                                  "its plan view" + (ext.Mode == CS.EXTENTS_SCOPE ? " and scope box." : ".");
                return;
            }
            string source;
            if (RbSelection.IsChecked == true && _sel.Count > 0)
                source = "(selection)";
            else
                source = CurrentType().Label;
            var ws = CmbWorkset.SelectedItem as string;
            Result = new ChamberPlansCommand.PlansResult
            {
                Chambers = chambers, Source = source, Seed = seed, Template = tmpl,
                Workset = ws != null && _cmd.Worksets.ContainsKey(ws) ? ws : "",
            };
            Close();
        }

        private void on_cancel(object sender, RoutedEventArgs e)
        {
            Result = null;
            Close();
        }
    }
}
