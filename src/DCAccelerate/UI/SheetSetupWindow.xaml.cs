using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using SS = DCAccelerate.Lib.SheetSetup;

namespace DCAccelerate.UI
{
    /// <summary>
    /// The Chamber Sheet Setup dialog (port of the SheetWindow class in
    /// 04_Chambers.panel/03_SheetSetup.pushbutton/script.py, XAML
    /// lib/pymep_sheet_setup.xaml). The script's module globals it reads -
    /// the names of the plan templates, section templates and viewport
    /// types - are handed in, sorted.
    /// </summary>
    public partial class SheetSetupWindow : Window
    {
        private readonly bool _ready;
        private readonly List<SheetSetupLogic.Row> _rows;
        private readonly Dictionary<string, bool> _state;
        private List<CheckBox> _boxes = new List<CheckBox>();

        /// <summary>self.result - null when the dialog was cancelled or closed.</summary>
        public SheetSetupLogic.Options Result { get; private set; }

        public SheetSetupWindow(List<SheetSetupLogic.Row> rows, JObj remembered, string info,
                                List<string> planTemplates, List<string> sectionTemplates,
                                List<string> viewportTypes)
        {
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            _ready = false;
            _rows = rows;
            _state = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (SheetSetupLogic.Row r in rows) _state[r.Key] = false;
            _boxes = new List<CheckBox>();
            TxtInfo.Text = info;
            CmbScale.Items.Clear();
            foreach (int n in SS.SCALE_CHOICES)
                CmbScale.Items.Add(SS.ScaleText(n));
            CmbScale.Text = SS.ScaleText(remembered["scale"]);
            FillTemplates(CmbPlanTemplate, planTemplates, remembered["plan_template"]);
            FillTemplates(CmbSectionTemplate, sectionTemplates, remembered["section_template"]);
            FillTemplates(CmbViewportType, viewportTypes, remembered["viewport_type"], SS.DEFAULT_VIEWPORT);
            TxtGap.Text = Py.Fmt("{0:g}", remembered["gap"]);
            TxtLeft.Text = Py.Fmt("{0:g}", remembered["left"]);
            TxtTop.Text = Py.Fmt("{0:g}", remembered["top"]);
            TxtLabel.Text = Py.Fmt("{0:g}", remembered["label"]);
            Rebuild();
            _ready = true;
        }

        private static void FillTemplates(ComboBox cmb, List<string> names, object remembered,
                                          string first = SS.LEAVE_TEMPLATE)
        {
            cmb.Items.Clear();
            cmb.Items.Add(first);
            foreach (string n in names)
                cmb.Items.Add(n);
            var rem = remembered as string;
            if (Py.Truthy(remembered) && rem != null && names.Contains(rem))
                cmb.SelectedItem = rem;
            else
                cmb.SelectedIndex = 0;
        }

        private List<SheetSetupLogic.Row> VisibleRows()
        {
            string query = "";
            try
            {
                query = TxtFilter.Text ?? "";
            }
            catch (Exception)
            {
            }
            List<int> keep = SS.FilterLabels(_rows.Select(r => r.Label), query);
            return keep.Select(i => _rows[i]).ToList();
        }

        private void Rebuild()
        {
            PnlMarks.Children.Clear();
            _boxes = new List<CheckBox>();
            foreach (SheetSetupLogic.Row r in VisibleRows())
            {
                var cb = new CheckBox();
                cb.Content = r.Label;
                cb.IsChecked = Py.Get(_state, r.Key, false);
                cb.IsEnabled = r.Free > 0;
                cb.Margin = new Thickness(0, 2, 0, 2);
                cb.Tag = r.Key;
                cb.Checked += OnBox;
                cb.Unchecked += OnBox;
                PnlMarks.Children.Add(cb);
                _boxes.Add(cb);
            }
            Count();
        }

        private void OnBox(object sender, RoutedEventArgs args)
        {
            try
            {
                var cb = (CheckBox)sender;
                _state[(string)cb.Tag] = cb.IsChecked == true;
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
                TxtCount.Text = Py.Fmt("{0} of {1} chamber(s) ticked.", n, _rows.Count);
                StatusText.Text = "";
            }
            catch (Exception)
            {
            }
        }

        private void SetAll(bool on)
        {
            foreach (CheckBox cb in _boxes)
            {
                if (cb.IsEnabled)
                    cb.IsChecked = on;
            }
            Count();
        }

        private void on_filter(object sender, TextChangedEventArgs args)
        {
            // fires during InitializeComponent too, before the fields exist
            if (_ready)
                Rebuild();
        }

        private void on_tick_all(object sender, RoutedEventArgs args)
        {
            SetAll(true);
        }

        private void on_tick_none(object sender, RoutedEventArgs args)
        {
            SetAll(false);
        }

        private void on_go(object sender, RoutedEventArgs args)
        {
            List<string> keys = _rows.Where(r => Py.Get(_state, r.Key, false)).Select(r => r.Key).ToList();
            if (keys.Count == 0)
            {
                StatusText.Text = "Tick at least one chamber.";
                return;
            }
            long? scale = SS.ParseScale(CmbScale.Text);
            if (scale == null)
            {
                StatusText.Text = "Scale must look like 1:20 (or just 20).";
                return;
            }
            var vals = new Dictionary<string, double>();
            foreach (var field in new[]
                     {
                         ("gap", TxtGap, "Gap"),
                         ("left", TxtLeft, "Left margin"),
                         ("top", TxtTop, "Top margin"),
                         ("label", TxtLabel, "Title room"),
                     })
            {
                double? v = SheetSetupLogic.Mm0(field.Item2.Text);
                if (v == null)
                {
                    StatusText.Text = Py.Fmt("{0} must be a number of mm (0 or more).", field.Item3);
                    return;
                }
                vals[field.Item1] = v.Value;
            }
            Result = new SheetSetupLogic.Options
            {
                Keys = keys,
                Scale = scale.Value,
                Gap = vals["gap"],
                Left = vals["left"],
                Top = vals["top"],
                Label = vals["label"],
                PlanTemplate = SS.TemplateChoice(CmbPlanTemplate.SelectedItem),
                SectionTemplate = SS.TemplateChoice(CmbSectionTemplate.SelectedItem),
                ViewportType = SS.TemplateChoice(CmbViewportType.SelectedItem),
            };
            Close();
        }

        private void on_cancel(object sender, RoutedEventArgs args)
        {
            Result = null;
            Close();
        }
    }
}
