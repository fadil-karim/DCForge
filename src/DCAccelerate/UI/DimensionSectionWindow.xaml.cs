using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using DCAccelerate.Commands;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using View = Autodesk.Revit.DB.View;
using RevitUtil = DCAccelerate.Lib.RevitUtil;

namespace DCAccelerate.UI
{
    /// <summary>
    /// The Dimension Section dialog (the DimWindow class of
    /// 06_DimensionSection.pushbutton/script.py, pymep_dimension_section.xaml):
    /// which sections, the dimension type and the rule list.
    /// </summary>
    public partial class DimensionSectionWindow : Window
    {
        /// <summary>dlg.result: {"views", "dim_type", "rules"}, or null when cancelled.</summary>
        public sealed class DimResult
        {
            public List<View> Views;
            public string DimType;
            public List<JObj> Rules;
        }

        public DimResult Result { get; private set; }

        private readonly bool _ready;
        private readonly Dictionary<long, bool> _state = new Dictionary<long, bool>();   // view id -> ticked
        private List<CheckBox> _boxes = new List<CheckBox>();
        private readonly DimRulesUi.RuleList _rules;

        // the script's module globals the Python window read
        private readonly bool _activeIsSection;
        private readonly View _active;
        private readonly List<View> _sheetSections;
        private readonly List<View> _allSections;
        private readonly List<string> _dimNames;

        public DimensionSectionWindow(JObj remembered, bool activeIsSection, View active, List<View> sheetSections,
                                      List<View> allSections, List<string> dimNames, JObj settings)
        {
            _activeIsSection = activeIsSection;
            _active = active;
            _sheetSections = sheetSections ?? new List<View>();
            _allSections = allSections ?? new List<View>();
            _dimNames = dimNames ?? new List<string>();
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            _ready = false;
            if (_activeIsSection)
            {
                GrpSections.Visibility = Visibility.Collapsed;
                TxtInfo.Text = Py.Fmt("Section '{0}' is open: it is the one dimensioned.",
                                      DimensionSectionCommand.ElemName(_active));
            }
            else
            {
                if (_sheetSections.Count > 0)
                {
                    TxtInfo.Text = Py.Fmt("Sheet {0}: its {1} section(s) are listed and ticked. " +
                                          "Tick more from the whole project if you like.",
                                          DimensionSectionCommand.ElemName(_active), _sheetSections.Count);
                    ChkAllProject.IsChecked = false;
                }
                else
                {
                    TxtInfo.Text = "No section is open: tick the sections to dimension.";
                    ChkAllProject.IsChecked = true;
                    ChkAllProject.IsEnabled = false;
                }
                foreach (View v in _sheetSections) _state[RevitUtil.IdValue(v.Id)] = true;
            }
            CmbDimType.Items.Clear();
            foreach (string n in _dimNames) CmbDimType.Items.Add(n);
            string first = ChamberSections.PickDimTypeName(_dimNames, remembered.Get("dim_type") as string);
            if (first != null) CmbDimType.SelectedItem = first;
            _rules = new DimRulesUi.RuleList(this, (JArr)remembered["rules"], settings: settings,
                                             save: Config.SaveSettings);
            Rebuild();
            _ready = true;
        }

        private List<View> Pool()
        {
            if (ChkAllProject.IsChecked == true || _sheetSections.Count == 0) return _allSections;
            return _sheetSections;
        }

        private void Rebuild()
        {
            PnlSections.Children.Clear();
            _boxes = new List<CheckBox>();
            List<View> pool = Pool();
            string query = "";
            try
            {
                query = TxtFilter.Text ?? "";
            }
            catch (Exception)
            {
            }
            List<int> keep = ChamberSections.FilterLabels(pool.Select(DimensionSectionCommand.ElemName), query);
            foreach (int i in keep)
            {
                View v = pool[i];
                long id = RevitUtil.IdValue(v.Id);
                var cb = new CheckBox();
                cb.Content = DimensionSectionCommand.ElemName(v);
                bool on;
                cb.IsChecked = _state.TryGetValue(id, out on) && on;
                cb.Margin = new Thickness(0, 2, 0, 2);
                cb.Tag = id;
                cb.Checked += OnBox;
                cb.Unchecked += OnBox;
                PnlSections.Children.Add(cb);
                _boxes.Add(cb);
            }
            Count();
        }

        private void OnBox(object sender, RoutedEventArgs args)
        {
            try
            {
                var cb = (CheckBox)sender;
                _state[Convert.ToInt64(cb.Tag)] = cb.IsChecked == true;
            }
            catch (Exception)
            {
            }
            Count();
        }

        private void Count()
        {
            try
            {
                int n = _state.Count(kv => kv.Value);
                TxtCount.Text = Py.Fmt("{0} section(s) ticked.", n);
                StatusText.Text = "";
            }
            catch (Exception)
            {
            }
        }

        private void SetAll(bool on)
        {
            foreach (CheckBox cb in _boxes) cb.IsChecked = on;
            Count();
        }

        private void on_filter(object sender, TextChangedEventArgs args)
        {
            if (_ready) Rebuild();
        }

        private void on_scope_changed(object sender, RoutedEventArgs args)
        {
            if (_ready) Rebuild();
        }

        private void on_tick_all(object sender, RoutedEventArgs args)
        {
            SetAll(true);
        }

        private void on_tick_none(object sender, RoutedEventArgs args)
        {
            SetAll(false);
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

        private void on_go(object sender, RoutedEventArgs args)
        {
            List<View> views;
            if (_activeIsSection)
            {
                views = new List<View> { _active };
            }
            else
            {
                var ids = new HashSet<long>(_state.Where(kv => kv.Value).Select(kv => kv.Key));
                views = _allSections.Where(v => ids.Contains(RevitUtil.IdValue(v.Id))).ToList();
                if (views.Count == 0)
                {
                    StatusText.Text = "Tick at least one section.";
                    return;
                }
            }
            var name = CmbDimType.SelectedItem as string;
            if (_dimNames.Count > 0 && string.IsNullOrEmpty(name))
            {
                StatusText.Text = "Pick a dimension type.";
                return;
            }
            List<JObj> rules = _rules.Rules.Cast<JObj>().ToList();
            if (rules.Count == 0)
            {
                StatusText.Text = "Nothing to add - use + to put a string in the list.";
                return;
            }
            Result = new DimResult { Views = views, DimType = name, Rules = rules };
            Close();
        }

        private void on_cancel(object sender, RoutedEventArgs args)
        {
            Result = null;
            Close();
        }
    }
}
