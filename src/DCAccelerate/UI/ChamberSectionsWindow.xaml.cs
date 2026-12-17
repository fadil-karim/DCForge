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
using Document = Autodesk.Revit.DB.Document;
using Element = Autodesk.Revit.DB.Element;
using Logic = DCAccelerate.Lib.CreateSectionsLogic;

namespace DCAccelerate.UI
{
    /// <summary>
    /// The Create Chamber Sections dialog (port of the SectionsWindow class in
    /// 04_Chambers.panel/02_CreateSections.pushbutton/script.py, XAML
    /// lib/pymep_chamber_sections.xaml). The script's module globals it reads
    /// (the document and the sizing settings) are handed in.
    /// </summary>
    public partial class ChamberSectionsWindow : Window
    {
        /// <summary>One placed family type of the dialog's type list (the Python's type_options dict).</summary>
        public sealed class TypeOption
        {
            public string Label { get; set; }
            public long TypeId { get; set; }
            public List<Element> Insts { get; set; }
        }

        /// <summary>What Create sections hands back to the script (the Python result dict).</summary>
        public sealed class SectionsResult
        {
            public List<Element> Chambers { get; set; }
            public string Source { get; set; }
            public double? Offset { get; set; }
            public double? Height { get; set; }
            public double? Depth { get; set; }
            public bool Same { get; set; }
            /// <summary>Section type label per FINAL side letter.</summary>
            public Dictionary<string, string> Types { get; set; }
            public bool CutOnly { get; set; }
            /// <summary>CS.SIZE_PARAMS or CS.SIZE_FIXED (whatever the pipeline passed, when headless).</summary>
            public object SizeMode { get; set; }
            public string Px { get; set; }
            public string Py { get; set; }
            public string Ph { get; set; }
            public double? Clear { get; set; }
        }

        private readonly Document _doc;
        private bool _ready;
        private bool _filling;
        private readonly List<TypeOption> _types;
        private List<int> _visible = new List<int>();                    // indexes into _types shown in LstTypes
        private List<(CheckBox cb, Element fi)> _boxes = new List<(CheckBox cb, Element fi)>();
        private readonly List<Element> _sel;

        /// <summary>self.result - null when the dialog was cancelled or closed.</summary>
        public SectionsResult Result { get; private set; }

        public ChamberSectionsWindow(Document doc, List<TypeOption> types, List<Element> selected,
                                     List<string> typeLabels, JObj remembered, JObj sizing)
        {
            _doc = doc;
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            _ready = false;
            _filling = false;
            _types = types;
            _visible = new List<int>();
            _boxes = new List<(CheckBox cb, Element fi)>();
            _sel = new List<Element>(selected);

            int nSel = _sel.Count;
            if (nSel != 0)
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

            var combos = new List<ComboBox> { CmbTypeAll };
            combos.AddRange(SideCombos());
            foreach (ComboBox cmb in combos)
            {
                cmb.Items.Clear();
                foreach (string lb in typeLabels) cmb.Items.Add(lb);
            }
            Select(CmbTypeAll, remembered.Get("type"));
            var sideTypes = remembered.Get("side_types") as IDictionary<string, object>;
            ComboBox[] sides = SideCombos();
            for (int i = 0; i < sides.Length; i++)
            {
                string letter = Logic.SIDE_LETTERS[i];
                object want = sideTypes != null && sideTypes.ContainsKey(letter) ? sideTypes[letter] : null;
                Select(sides[i], Py.Truthy(want) ? want : remembered.Get("type"));
            }
            ChkSameType.IsChecked = Py.Truthy(remembered.Get("same"));
            ChkCutOnly.IsChecked = Py.Truthy(remembered.Get("cut_only"));
            TxtOffset.Text = CS.MmText(remembered.Get("offset"));
            TxtHeight.Text = CS.MmText(remembered.Get("height"));
            TxtDepth.Text = CS.MmText(remembered.Get("depth"));
            TxtParamX.Text = sizing.Get("px") as string;
            TxtParamY.Text = sizing.Get("py") as string;
            TxtParamH.Text = sizing.Get("ph") as string;
            TxtClear.Text = CS.MmText(sizing.Get("clear"));
            if (CS.SIZE_PARAMS.Equals(sizing.Get("mode")))
                RbSizeParams.IsChecked = true;
            else
                RbSizeFixed.IsChecked = true;

            FillTypes();
            _ready = true;
            Sync();
        }

        // -- section type combos -------------------------------------------------
        private ComboBox[] SideCombos()
        {
            return new[] { CmbTypeA, CmbTypeB, CmbTypeC, CmbTypeD };
        }

        private static void Select(ComboBox cmb, object label)
        {
            try
            {
                if (Py.Truthy(label) && cmb.Items.Contains(label))
                    cmb.SelectedItem = label;
                else if (cmb.Items.Count != 0)
                    cmb.SelectedIndex = 0;
            }
            catch (Exception) { }
        }

        // -- family type list ----------------------------------------------------
        private TypeOption CurrentType()
        {
            int idx;
            try
            {
                idx = LstTypes.SelectedIndex;
            }
            catch (Exception)
            {
                return null;
            }
            if (idx < 0 || idx >= _visible.Count) return null;
            return _types[_visible[idx]];
        }

        private void FillTypes()
        {
            string query = "";
            try
            {
                query = TxtTypeFilter.Text ?? "";
            }
            catch (Exception) { }
            List<int> keep = CS.FilterLabels(_types.Select(d => d.Label), query);
            int? current = null;
            TypeOption cur = CurrentType();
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

        private void FillChambers(TypeOption tdict)
        {
            PnlChambers.Children.Clear();
            _boxes = new List<(CheckBox cb, Element fi)>();
            var rows = new List<(string label, Element fi)>();
            foreach (Element fi in (tdict != null ? tdict.Insts : new List<Element>()))
            {
                string mk = CreateSectionsCommand.GetMark(fi);
                rows.Add((Logic.ChamberRowLabel(mk, RevitUtil.IdValue(fi.Id)), fi));
            }
            Py.Sort(rows, r => r.label.ToLowerInvariant());
            string query = "";
            try
            {
                query = TxtMarkFilter.Text ?? "";
            }
            catch (Exception) { }
            rows = CS.FilterLabels(rows.Select(r => r.label), query).Select(i => rows[i]).ToList();
            foreach (var row in rows)
            {
                var cb = new CheckBox();
                cb.Content = row.label;
                cb.IsChecked = rows.Count == 1;
                cb.Margin = new Thickness(0, 2, 0, 2);
                cb.Checked += OnBox;
                cb.Unchecked += OnBox;
                PnlChambers.Children.Add(cb);
                _boxes.Add((cb, row.fi));
            }
            Sync();
        }

        private List<Element> Ticked()
        {
            return _boxes.Where(b => b.cb.IsChecked == true).Select(b => b.fi).ToList();
        }

        private void SetAll(bool on)
        {
            foreach (var b in _boxes) b.cb.IsChecked = on;
            Sync();
        }

        // -- state -> UI -----------------------------------------------------------
        private void Sync()
        {
            if (!_ready) return;
            try
            {
                bool byType = RbType.IsChecked == true;
                PnlType.IsEnabled = byType;
                bool byParams = RbSizeParams.IsChecked == true;
                PnlFixed.IsEnabled = !byParams;
                PnlParams.IsEnabled = byParams;
                bool same = ChkSameType.IsChecked == true;
                CmbTypeAll.Visibility = same ? Visibility.Visible : Visibility.Collapsed;
                PnlPerSide.Visibility = same ? Visibility.Collapsed : Visibility.Visible;
                if (byType)
                {
                    int total = _boxes.Count;
                    if (total != 0)
                        TxtChamberCount.Text = Py.Fmt("{0} of {1} chamber(s) ticked.", Ticked().Count, total);
                    else
                        TxtChamberCount.Text = "Pick a chamber family type above.";
                }
                else
                {
                    TxtChamberCount.Text = Py.Fmt("Sections go around the {0} selected chamber(s).", _sel.Count);
                }
                StatusText.Text = "";
            }
            catch (Exception) { }
        }

        // -- handlers ----------------------------------------------------------------
        private void on_source_changed(object sender, RoutedEventArgs args)
        {
            Sync();
        }

        private void on_type_filter(object sender, TextChangedEventArgs args)
        {
            if (!_ready) return;
            FillTypes();
        }

        private void on_type_selected(object sender, SelectionChangedEventArgs args)
        {
            if (!_ready || _filling) return;
            FillChambers(CurrentType());
        }

        private void on_mark_filter(object sender, TextChangedEventArgs args)
        {
            // Narrow the chamber tick list to the Marks matching the search;
            // ticks already made are kept on the boxes that stay listed.
            if (_ready && !_filling)
            {
                var ticked = new HashSet<long>(Ticked().Select(fi => RevitUtil.IdValue(fi.Id)));
                FillChambers(CurrentType());
                foreach (var b in _boxes)
                    if (ticked.Count != 0 && !ticked.Contains(RevitUtil.IdValue(b.fi.Id)))
                        b.cb.IsChecked = false;
                Sync();
            }
        }

        private void on_tick_all(object sender, RoutedEventArgs args)
        {
            SetAll(true);
        }

        private void on_tick_none(object sender, RoutedEventArgs args)
        {
            SetAll(false);
        }

        private void on_same_changed(object sender, RoutedEventArgs args)
        {
            Sync();
        }

        private void on_size_mode(object sender, RoutedEventArgs args)
        {
            Sync();
        }

        private void OnBox(object sender, RoutedEventArgs args)
        {
            Sync();
        }

        private void on_go(object sender, RoutedEventArgs args)
        {
            // Chambers
            List<Element> chambers;
            string source;
            if (RbSelection.IsChecked == true && _sel.Count != 0)
            {
                chambers = new List<Element>(_sel);
                if (chambers.Count == 1)
                {
                    Element sym = _doc.GetElement(chambers[0].GetTypeId());
                    source = sym != null ? CreateSectionsCommand.TypeLabel(sym) : "(selection)";
                }
                else
                {
                    source = "(selection)";
                }
            }
            else
            {
                TypeOption tdict = CurrentType();
                if (tdict == null)
                {
                    StatusText.Text = "Pick a chamber family type.";
                    return;
                }
                chambers = Ticked();
                if (chambers.Count == 0)
                {
                    StatusText.Text = "Tick at least one chamber to section.";
                    return;
                }
                source = tdict.Label;
            }
            // Box: typed, or from the chamber's parameters + clearance
            double? offset = null, height = null, depth = null;
            bool byParams = RbSizeParams.IsChecked == true;
            var names = new Dictionary<string, string>();
            double? clear = null;
            if (byParams)
            {
                foreach (var f in new[] { ("px", TxtParamX, "Along X"), ("py", TxtParamY, "Along Y"),
                                          ("ph", TxtParamH, "Height") })
                {
                    string nm = Py.Strip(f.Item2.Text ?? "");
                    if (nm.Length == 0)
                    {
                        StatusText.Text = Py.Fmt("Give the chamber's parameter name for '{0}'.", f.Item3);
                        return;
                    }
                    names[f.Item1] = nm;
                }
                clear = Logic.Mm0(TxtClear.Text);
                if (clear == null)
                {
                    StatusText.Text = "Clearance must be a number of mm (0 or more).";
                    return;
                }
            }
            else
            {
                var vals = new double?[3];
                var fields = new[] { (TxtOffset, "Offset"), (TxtHeight, "Height"), (TxtDepth, "Depth") };
                for (int i = 0; i < fields.Length; i++)
                {
                    double? v = CS.ParseMm(fields[i].Item1.Text);
                    if (v == null)
                    {
                        StatusText.Text = Py.Fmt("{0} must be a positive number of mm.", fields[i].Item2);
                        return;
                    }
                    vals[i] = v;
                }
                offset = vals[0];
                height = vals[1];
                depth = vals[2];
            }
            // Section types, by FINAL letter
            bool same = ChkSameType.IsChecked == true;
            var types = new Dictionary<string, string>();
            if (same)
            {
                var lb = CmbTypeAll.SelectedItem as string;
                if (string.IsNullOrEmpty(lb))
                {
                    StatusText.Text = "Pick a section type.";
                    return;
                }
                foreach (string letter in Logic.SIDE_LETTERS) types[letter] = lb;
            }
            else
            {
                ComboBox[] sides = SideCombos();
                for (int i = 0; i < sides.Length; i++)
                {
                    string letter = Logic.SIDE_LETTERS[i];
                    var lb = sides[i].SelectedItem as string;
                    if (string.IsNullOrEmpty(lb))
                    {
                        StatusText.Text = Py.Fmt("Pick a section type for SIDE {0}.", letter);
                        return;
                    }
                    types[letter] = lb;
                }
            }
            Result = new SectionsResult
            {
                Chambers = chambers,
                Source = source,
                Offset = offset,
                Height = height,
                Depth = depth,
                Same = same,
                Types = types,
                CutOnly = ChkCutOnly.IsChecked == true,
                SizeMode = byParams ? CS.SIZE_PARAMS : CS.SIZE_FIXED,
                Px = names.ContainsKey("px") ? names["px"] : "",
                Py = names.ContainsKey("py") ? names["py"] : "",
                Ph = names.ContainsKey("ph") ? names["ph"] : "",
                Clear = clear,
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
