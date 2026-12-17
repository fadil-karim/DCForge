using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using FamilyInstance = Autodesk.Revit.DB.FamilyInstance;
using View = Autodesk.Revit.DB.View;
using RevitUtil = DCAccelerate.Lib.RevitUtil;
using SPL = DCAccelerate.Lib.SheetsPipelineLogic;

namespace DCAccelerate.UI
{
    /// <summary>
    /// The Sheets Full Pipeline dialog (the PipeWindow class of
    /// 00_SheetsPipeline.pushbutton/script.py, pymep_sheets_pipeline.xaml):
    /// one tab per step - chambers, plans, sections, sheets, dimensions.
    /// </summary>
    public partial class SheetsPipelineWindow : Window
    {
        /// <summary>One family type that has placed, Marked instances (a type_options entry).</summary>
        public sealed class TypeOption
        {
            public string Label;
            public long TypeId;
            public List<FamilyInstance> Insts;
        }

        /// <summary>What the dialog offers: the script's module-level values the Python window read.</summary>
        public sealed class Data
        {
            public List<TypeOption> TypeOptions;
            public Func<FamilyInstance, string> GetMark;     // _get_mark
            public string WantPlan;                          // the active plan's name when it is a source plan
            public Dictionary<string, View> PlanByName;
            public List<string> PlanNames, PlanTemplateNames, SectionTemplateNames;
            public List<string> SeedNames, WorksetNames, VftLabels, TbNames, ViewportNames, DimNames;
            public JObj Settings, Rem, RemPlans, RemSize, RemSec, RemSheet, RemDim;
        }

        /// <summary>win.result: the options plus the ticked chambers and the source plan.</summary>
        public sealed class PipeResult
        {
            public SPL.Options Opt;
            public List<FamilyInstance> Chambers;
            public View Source;
        }

        public PipeResult Result { get; private set; }

        private readonly Data _d;
        private bool _ready;
        private readonly Dictionary<long, bool> _typeState = new Dictionary<long, bool>();
        private readonly Dictionary<long, bool> _chamberState = new Dictionary<long, bool>();   // element id -> ticked
        private List<CheckBox> _typeBoxes = new List<CheckBox>();
        private List<CheckBox> _chamberBoxes = new List<CheckBox>();
        private List<(string label, FamilyInstance fi)> _pool = new List<(string, FamilyInstance)>();   // chambers of the ticked types
        private readonly DimRulesUi.RuleList _rules;

        public SheetsPipelineWindow(Data d)
        {
            _d = d;
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            _ready = false;
            foreach (TypeOption t in _d.TypeOptions) _typeState[t.TypeId] = false;

            // --- 2 Plans ---
            Fill(CmbSourcePlan, _d.PlanNames, _d.WantPlan);
            if (_d.SeedNames.Count == 0)
            {
                RbExtScope.Content = "scope box: (no scope box in the project to copy)";
                RbExtScope.IsEnabled = false;
            }
            if ((string)_d.RemPlans["extents"] == ChamberSections.EXTENTS_SCOPE && _d.SeedNames.Count > 0)
                RbExtScope.IsChecked = true;
            else
                RbExtCrop.IsChecked = true;
            TxtW.Text = ChamberSections.MmText(_d.RemPlans["width"]);
            TxtD.Text = ChamberSections.MmText(_d.RemPlans["depth"]);
            if ((string)_d.RemSize["mode"] == ChamberSections.SIZE_PARAMS)
                RbCropParams.IsChecked = true;
            else
                RbCropFixed.IsChecked = true;
            Fill(CmbSeed, _d.SeedNames, ChamberSections.PickSeedName(_d.SeedNames, _d.RemPlans["seed"] as string));
            Fill(CmbWorkset, _d.WorksetNames, _d.RemPlans["workset"] as string, first: ChamberSections.CURRENT_WORKSET);
            if (_d.WorksetNames.Count == 0)
                CmbWorkset.IsEnabled = false;
            var tmplChoices = new List<string> { ChamberSections.PLANS_TEMPLATE_ACTIVE, ChamberSections.PLANS_TEMPLATE_NONE };
            tmplChoices.AddRange(_d.PlanTemplateNames);
            Fill(CmbPlanTemplate, tmplChoices, _d.RemPlans["template"] as string);

            // --- 3 Sections ---
            TxtOffset.Text = ChamberSections.MmText(_d.RemSec["offset"]);
            TxtHeight.Text = ChamberSections.MmText(_d.RemSec["height"]);
            TxtDepth.Text = ChamberSections.MmText(_d.RemSec["depth"]);
            TxtParamX.Text = (string)_d.RemSize["px"];
            TxtParamY.Text = (string)_d.RemSize["py"];
            TxtParamH.Text = (string)_d.RemSize["ph"];
            TxtClear.Text = ChamberSections.MmText(_d.RemSize["clear"]);
            if ((string)_d.RemSize["mode"] == ChamberSections.SIZE_PARAMS)
                RbSizeParams.IsChecked = true;
            else
                RbSizeFixed.IsChecked = true;
            ChkSameType.IsChecked = Py.Truthy(_d.RemSec["same"]);
            Fill(CmbTypeAll, _d.VftLabels, _d.RemSec["type"] as string);
            var sideTypes = (JObj)_d.RemSec["side_types"];
            ComboBox[] sides = SideCombos();
            for (int i = 0; i < SPL.SIDE_LETTERS.Length; i++)
            {
                object want = sideTypes.Get(SPL.SIDE_LETTERS[i]);
                if (!Py.Truthy(want)) want = _d.RemSec["type"];
                Fill(sides[i], _d.VftLabels, want as string);
            }
            ChkCutOnly.IsChecked = Py.Truthy(_d.RemSec["cut_only"]);

            // --- 4 Sheets ---
            string remTb = (string)_d.Rem["titleblock"];
            Fill(CmbTitleBlock, _d.TbNames, remTb, first: SPL.NO_TITLEBLOCK);
            if (!Py.Truthy(remTb) && _d.TbNames.Count > 0)
                CmbTitleBlock.SelectedIndex = 1;
            TxtNumber.Text = (string)_d.Rem["number"];
            TxtName.Text = (string)_d.Rem["name"];
            TxtStart.Text = Py.Fmt("{0}", _d.Rem["start"]);
            TxtPerSheet.Text = Py.Fmt("{0}", _d.Rem["per_sheet"]);
            CmbScale.Items.Clear();
            foreach (int n in SheetSetup.SCALE_CHOICES)
                CmbScale.Items.Add(SheetSetup.ScaleText(n));
            CmbScale.Text = SheetSetup.ScaleText(_d.RemSheet["scale"]);
            TxtGap.Text = ChamberSections.MmText(_d.RemSheet["gap"]);
            TxtLeft.Text = ChamberSections.MmText(_d.RemSheet["left"]);
            TxtTop.Text = ChamberSections.MmText(_d.RemSheet["top"]);
            TxtLabel.Text = ChamberSections.MmText(_d.RemSheet["label"]);
            Fill(CmbSheetPlanTemplate, _d.PlanTemplateNames, _d.RemSheet["plan_template"] as string,
                 first: SheetSetup.LEAVE_TEMPLATE);
            Fill(CmbSheetSectionTemplate, _d.SectionTemplateNames, _d.RemSheet["section_template"] as string,
                 first: SheetSetup.LEAVE_TEMPLATE);
            Fill(CmbViewportType, _d.ViewportNames, _d.RemSheet["viewport_type"] as string,
                 first: SheetSetup.DEFAULT_VIEWPORT);

            // --- 5 Dimensions ---
            ChkDims.IsChecked = Py.Truthy(_d.Rem["dims"]);
            Fill(CmbDimType, _d.DimNames,
                 ChamberSections.PickDimTypeName(_d.DimNames, _d.RemDim["dim_type"] as string));
            _rules = new DimRulesUi.RuleList(this, ChamberSections.DimRules(_d.Settings),
                                             settings: _d.Settings, save: Config.SaveSettings);

            // No type is ticked yet, so the chamber list opens with every
            // chamber (FillChambers also syncs the rest of the dialog).
            FillTypes();
            _ready = true;
            FillChambers();
        }

        /// <summary>
        /// _fill: fill a combo (optionally with a leading fixed entry) and
        /// select <paramref name="want"/> when present, else the first item.
        /// </summary>
        private static void Fill(ComboBox cmb, IEnumerable<string> names, string want, string first = null)
        {
            cmb.Items.Clear();
            if (first != null) cmb.Items.Add(first);
            foreach (string n in names) cmb.Items.Add(n);
            if (Py.Truthy(want) && cmb.Items.Contains(want))
                cmb.SelectedItem = want;
            else if (cmb.Items.Count > 0)
                cmb.SelectedIndex = 0;
        }

        private ComboBox[] SideCombos()
        {
            return new[] { CmbTypeA, CmbTypeB, CmbTypeC, CmbTypeD };
        }

        // -- 1 Chambers ------------------------------------------------------------
        private void FillTypes()
        {
            PnlTypes.Children.Clear();
            _typeBoxes = new List<CheckBox>();
            string query = "";
            try
            {
                query = TxtTypeFilter.Text ?? "";
            }
            catch (Exception)
            {
            }
            List<int> keep = ChamberSections.FilterLabels(_d.TypeOptions.Select(t => t.Label), query);
            foreach (int i in keep)
            {
                TypeOption t = _d.TypeOptions[i];
                var cb = new CheckBox();
                cb.Content = t.Label;
                bool on;
                cb.IsChecked = _typeState.TryGetValue(t.TypeId, out on) && on;
                cb.Margin = new Thickness(0, 2, 0, 2);
                cb.Tag = t.TypeId;
                cb.Checked += OnTypeBox;
                cb.Unchecked += OnTypeBox;
                PnlTypes.Children.Add(cb);
                _typeBoxes.Add(cb);
            }
        }

        private void OnTypeBox(object sender, RoutedEventArgs args)
        {
            try
            {
                var cb = (CheckBox)sender;
                _typeState[Convert.ToInt64(cb.Tag)] = cb.IsChecked == true;
            }
            catch (Exception)
            {
            }
            if (_ready)
                FillChambers();
        }

        private void FillChambers()
        {
            var rows = new List<(string label, FamilyInstance fi)>();
            bool anyType = _typeState.Values.Any(v => v);
            foreach (TypeOption t in _d.TypeOptions)
            {
                // No type ticked = search across every chamber.
                bool on;
                if (anyType && !(_typeState.TryGetValue(t.TypeId, out on) && on))
                    continue;
                foreach (FamilyInstance fi in t.Insts)
                    rows.Add((SPL.ChamberRowLabel(_d.GetMark(fi), t.Label), fi));
            }
            rows = Py.Sorted(rows, r => SheetSetup.NaturalKey(r.label));
            _pool = rows;
            string query = "";
            try
            {
                query = TxtMarkFilter.Text ?? "";
            }
            catch (Exception)
            {
            }
            List<int> keep = ChamberSections.FilterLabels(rows.Select(r => r.label), query);
            PnlChambers.Children.Clear();
            _chamberBoxes = new List<CheckBox>();
            foreach (int i in keep)
            {
                var (label, fi) = rows[i];
                long id = RevitUtil.IdValue(fi.Id);
                var cb = new CheckBox();
                cb.Content = label;
                bool on;
                cb.IsChecked = _chamberState.TryGetValue(id, out on) && on;
                cb.Margin = new Thickness(0, 2, 0, 2);
                cb.Tag = id;
                cb.Checked += OnChamberBox;
                cb.Unchecked += OnChamberBox;
                PnlChambers.Children.Add(cb);
                _chamberBoxes.Add(cb);
            }
            Sync();
        }

        private void OnChamberBox(object sender, RoutedEventArgs args)
        {
            try
            {
                var cb = (CheckBox)sender;
                _chamberState[Convert.ToInt64(cb.Tag)] = cb.IsChecked == true;
            }
            catch (Exception)
            {
            }
            Sync();
        }

        /// <summary>Ticked chambers, in Mark order, restricted to the ticked types.</summary>
        private List<FamilyInstance> Chambers()
        {
            var res = new List<FamilyInstance>();
            foreach (var (_, fi) in _pool)
            {
                bool on;
                if (_chamberState.TryGetValue(RevitUtil.IdValue(fi.Id), out on) && on) res.Add(fi);
            }
            return res;
        }

        private void SetAll(bool on)
        {
            foreach (CheckBox cb in _chamberBoxes) cb.IsChecked = on;
            Sync();
        }

        // -- state -> UI -------------------------------------------------------------
        private void Sync()
        {
            if (!_ready) return;
            try
            {
                int n = Chambers().Count;
                TxtCount.Text = SPL.CountText(n, _pool.Count, TxtPerSheet.Text);
                bool scope = RbExtScope.IsChecked == true;
                PnlScope.IsEnabled = scope;
                PnlCrop.IsEnabled = !scope;
                PnlCropFixed.IsEnabled = RbCropFixed.IsChecked == true;
                bool prms = RbSizeParams.IsChecked == true;
                PnlFixed.IsEnabled = !prms;
                PnlParams.IsEnabled = prms;
                bool same = ChkSameType.IsChecked == true;
                CmbTypeAll.Visibility = same ? Visibility.Visible : Visibility.Collapsed;
                PnlPerSide.Visibility = same ? Visibility.Collapsed : Visibility.Visible;
                bool dimsOn = ChkDims.IsChecked == true;
                foreach (UIElement ctl in new UIElement[] { CmbDimType, LstRules, BtnRuleAdd, BtnRuleEdit, BtnRuleRemove,
                                                            PnlRuleEditor, CmbDimSet, BtnSetSave, PnlSetSave })
                    ctl.IsEnabled = dimsOn;
                DimRulesUi.RuleList rl = _rules;
                BtnSetDelete.IsEnabled = dimsOn && rl != null && rl.SelectedSet() != null;
                StatusText.Text = "";
            }
            catch (Exception)
            {
            }
        }

        // -- handlers -----------------------------------------------------------------
        private void on_type_filter(object sender, TextChangedEventArgs args)
        {
            if (_ready) FillTypes();
        }

        private void on_mark_filter(object sender, TextChangedEventArgs args)
        {
            if (_ready) FillChambers();
        }

        private void on_tick_all(object sender, RoutedEventArgs args)
        {
            SetAll(true);
        }

        private void on_tick_none(object sender, RoutedEventArgs args)
        {
            SetAll(false);
        }

        private void on_extents(object sender, RoutedEventArgs args)
        {
            Sync();
        }

        private void on_crop_size(object sender, RoutedEventArgs args)
        {
            Sync();
        }

        private void on_size_mode(object sender, RoutedEventArgs args)
        {
            Sync();
        }

        private void on_same_changed(object sender, RoutedEventArgs args)
        {
            Sync();
        }

        private void on_dims(object sender, RoutedEventArgs args)
        {
            Sync();
        }

        private void on_rule_add(object sender, RoutedEventArgs args)
        {
            _rules.OnAdd();
        }

        private void on_rule_edit(object sender, RoutedEventArgs args)
        {
            _rules.OnEdit();
        }

        private void on_rule_remove(object sender, RoutedEventArgs args)
        {
            _rules.OnRemove();
        }

        private void on_rule_save(object sender, RoutedEventArgs args)
        {
            _rules.OnSave();
        }

        private void on_rule_cancel(object sender, RoutedEventArgs args)
        {
            _rules.OnCancel();
        }

        private void on_set_changed(object sender, SelectionChangedEventArgs args)
        {
            // fires while the rule list fills the dropdown, before _rules is set
            if (_rules != null) _rules.OnSetChanged();
        }

        private void on_set_save(object sender, RoutedEventArgs args)
        {
            _rules.OnSetSave();
        }

        private void on_set_save_ok(object sender, RoutedEventArgs args)
        {
            _rules.OnSetSaveOk();
        }

        private void on_set_save_cancel(object sender, RoutedEventArgs args)
        {
            _rules.OnSetSaveCancel();
        }

        private void on_set_delete(object sender, RoutedEventArgs args)
        {
            _rules.OnSetDelete();
        }

        private void on_kind_changed(object sender, RoutedEventArgs args)
        {
            if (_rules != null) _rules.OnKindChanged();
        }

        private void Fail(string text)
        {
            StatusText.Text = text;
        }

        private void on_go(object sender, RoutedEventArgs args)
        {
            List<FamilyInstance> chambers = Chambers();
            string sourceName = CmbSourcePlan.SelectedItem as string;
            View source = null;
            if (sourceName != null) _d.PlanByName.TryGetValue(sourceName, out source);
            ComboBox[] sides = SideCombos();
            var f = new SPL.Form
            {
                HaveChambers = chambers.Count > 0,
                SourceFound = source != null,
                ExtScope = RbExtScope.IsChecked == true,
                CropParams = RbCropParams.IsChecked == true,
                TxtW = TxtW.Text,
                TxtD = TxtD.Text,
                HaveSeedNames = _d.SeedNames.Count > 0,
                Seed = CmbSeed.SelectedItem as string,
                Workset = CmbWorkset.SelectedItem as string,
                WorksetNames = _d.WorksetNames,
                PlanTemplate = CmbPlanTemplate.SelectedItem as string,
                SizeParams = RbSizeParams.IsChecked == true,
                TxtParamX = TxtParamX.Text,
                TxtParamY = TxtParamY.Text,
                TxtParamH = TxtParamH.Text,
                TxtClear = TxtClear.Text,
                TxtOffset = TxtOffset.Text,
                TxtHeight = TxtHeight.Text,
                TxtDepth = TxtDepth.Text,
                Same = ChkSameType.IsChecked == true,
                TypeAll = CmbTypeAll.SelectedItem as string,
                SideTypes = sides.Select(c => c.SelectedItem as string).ToArray(),
                CutOnly = ChkCutOnly.IsChecked == true,
                Titleblock = CmbTitleBlock.SelectedItem as string,
                TxtNumber = TxtNumber.Text,
                TxtName = TxtName.Text,
                TxtStart = TxtStart.Text,
                TxtPerSheet = TxtPerSheet.Text,
                ScaleText = CmbScale.Text,
                TxtGap = TxtGap.Text,
                TxtLeft = TxtLeft.Text,
                TxtTop = TxtTop.Text,
                TxtLabel = TxtLabel.Text,
                SheetPlanTemplate = CmbSheetPlanTemplate.SelectedItem as string,
                SheetSectionTemplate = CmbSheetSectionTemplate.SelectedItem as string,
                ViewportType = CmbViewportType.SelectedItem as string,
                Dims = ChkDims.IsChecked == true,
                DimType = CmbDimType.SelectedItem as string,
                HaveDimNames = _d.DimNames.Count > 0,
                Rules = _rules.Rules.Cast<JObj>().ToList(),
                RemPlans = _d.RemPlans,
                RemSize = _d.RemSize,
                RemSec = _d.RemSec,
            };
            string error;
            SPL.Options o = SPL.Validate(f, out error);
            if (o == null)
            {
                Fail(error);
                return;
            }
            Result = new PipeResult { Opt = o, Chambers = chambers, Source = source };
            Close();
        }

        private void on_cancel(object sender, RoutedEventArgs args)
        {
            Result = null;
            Close();
        }
    }
}
