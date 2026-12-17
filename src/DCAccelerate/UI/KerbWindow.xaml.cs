using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using Document = Autodesk.Revit.DB.Document;
using FamilySymbol = Autodesk.Revit.DB.FamilySymbol;

namespace DCAccelerate.UI
{
    /// <summary>
    /// The Kerb dialog (port of KerbWindow in lib/pymep_kerb_run.py, XAML
    /// lib/pymep_kerb.xaml): family + unit length + parameter names;
    /// remembered in the settings. In FLAT mode the angle parameter and the
    /// slope-fit tick are hidden - neither means anything for a level unit.
    /// </summary>
    public partial class KerbWindow : Window
    {
        private readonly Document _doc;
        private readonly List<string> _labels;
        private readonly string _mode;
        private readonly Dictionary<string, string> _last = new Dictionary<string, string>();
        private readonly Dictionary<string, List<string>> _paramCache = new Dictionary<string, List<string>>();

        /// <summary>What the dialog hands back; null = cancelled.</summary>
        public KerbRun.KerbOptions Result { get; private set; }

        public KerbWindow(Document doc, IDictionary<string, object> settings, List<string> labels, string mode)
        {
            InitializeComponent();
            Wpf.Setup(this);
            _doc = doc;
            Result = null;
            _labels = labels;
            _mode = mode;
            bool angled = mode == KerbRun.ANGLED;
            string fam, ang, lnp;
            double ln;
            bool sfit;
            if (angled)
            {
                var ks = PathLib.KerbSettings(settings);
                fam = ks.Family;
                ln = ks.LengthMm;
                ang = ks.AngleParam;
                lnp = ks.LengthParam;
                sfit = ks.SlopeFit;
            }
            else
            {
                var fs = PathLib.FlatKerbSettings(settings);
                fam = fs.Family;
                ln = fs.LengthMm;
                lnp = fs.LengthParam;
                ang = "";
                sfit = false;
            }
            string title = angled ? "Angled Kerb" : "Flat Kerb";
            Title = title;
            TxtHeader.Text = title;
            Fill(CmbKerb, labels, "");
            Select(CmbKerb, fam);
            TxtLength.Text = Py.Fmt("{:g}", ln);
            FillParams();
            CmbAngleParam.Text = ang;
            CmbLenParam.Text = lnp;
            ChkSlopeFit.IsChecked = sfit;
            if (!angled)
            {
                foreach (UIElement el in new UIElement[] { LblAngleParam, CmbAngleParam, ChkSlopeFit })
                    Show(el, false);
                TxtHint.Text = KerbRun.FLAT_HINT;
            }
            CmbKerb.SelectionChanged += OnFamilyChanged;
            TxtInfo.Text = Py.Fmt("{} placeable famil{} found.", labels.Count, labels.Count == 1 ? "y" : "ies");
        }

        /// <summary>HIDE what is not needed (collapsed, not greyed).</summary>
        private static void Show(UIElement el, bool on)
        {
            try
            {
                el.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (Exception)
            {
                el.IsEnabled = on;
            }
        }

        /// <summary>The parameter dropdowns list the PICKED family's own writable instance parameters.</summary>
        private void FillParams()
        {
            try
            {
                string lbl = Picked();
                List<string> names;
                if (!_paramCache.TryGetValue(lbl, out names))
                {
                    FamilySymbol sym = lbl.Length > 0
                        ? FenceRevit.SymbolByLabel(_doc, lbl, PathLib.KERB_CATEGORIES)
                        : null;
                    names = FenceRevit.FamilyInstanceParams(_doc, sym);
                    _paramCache[lbl] = names;
                }
                foreach (ComboBox combo in new[] { CmbAngleParam, CmbLenParam })
                {
                    string keep = combo.Text;
                    combo.Items.Clear();
                    foreach (string nm in names) combo.Items.Add(nm);
                    combo.Text = keep;
                }
            }
            catch (Exception) { }
        }

        private void OnFamilyChanged(object sender, SelectionChangedEventArgs args)
        {
            FillParams();
        }

        private static void Fill(ComboBox combo, IEnumerable<string> labels, string needle)
        {
            combo.Items.Clear();
            combo.Items.Add(KerbRun.NONE_LABEL);
            needle = Py.Strip(needle ?? "").ToLowerInvariant();
            foreach (string lbl in labels)
            {
                if (needle.Length > 0 && !Py.In(needle, lbl.ToLowerInvariant())) continue;
                combo.Items.Add(lbl);
            }
            combo.SelectedIndex = 0;
        }

        private static void Select(ComboBox combo, string label)
        {
            if (string.IsNullOrEmpty(label))
            {
                combo.SelectedIndex = 0;
                return;
            }
            for (int i = 0; i < combo.Items.Count; i++)
            {
                if (Py.Str(combo.Items[i]) == label)
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            combo.Items.Add(label);
            combo.SelectedIndex = combo.Items.Count - 1;
        }

        private string Picked()
        {
            string lbl = Py.Str(CmbKerb.SelectedItem ?? KerbRun.NONE_LABEL);
            return lbl == KerbRun.NONE_LABEL ? "" : lbl;
        }

        private void on_kerb_search(object sender, TextChangedEventArgs args)
        {
            try
            {
                // fired during InitializeComponent the Python raised an
                // AttributeError here, swallowed below
                if (_labels == null || CmbKerb == null) return;
                string needle = Py.Strip(TxtKerbSearch.Text ?? "");
                string current = Picked();
                if (current.Length > 0) _last["kerb"] = current;
                Fill(CmbKerb, _labels, needle);
                int? want = null;
                string lastKerb;
                _last.TryGetValue("kerb", out lastKerb);
                foreach (string cand in new[] { current, lastKerb })
                {
                    if (want != null) break;
                    if (!string.IsNullOrEmpty(cand))
                    {
                        for (int i = 0; i < CmbKerb.Items.Count; i++)
                        {
                            if (Py.Str(CmbKerb.Items[i]) == cand)
                            {
                                want = i;
                                break;
                            }
                        }
                    }
                }
                if (want == null) want = needle.Length > 0 && CmbKerb.Items.Count > 1 ? 1 : 0;
                CmbKerb.SelectedIndex = want.Value;
                TextBox box = TxtKerbSearch;
                if (!box.IsKeyboardFocusWithin)
                {
                    box.Focus();
                    box.CaretIndex = (box.Text ?? "").Length;
                }
            }
            catch (Exception) { }
        }

        private void on_go(object sender, RoutedEventArgs args)
        {
            string fam = Picked();
            if (fam.Length == 0)
            {
                StatusText.Text = "Pick a kerb family.";
                return;
            }
            double ln;
            try
            {
                ln = Py.Float(TxtLength.Text);
            }
            catch (Exception)
            {
                ln = 0.0;
            }
            if (ln <= 0)
            {
                StatusText.Text = "Unit length must be a positive number (mm).";
                return;
            }
            bool angled = _mode == KerbRun.ANGLED;
            Result = new KerbRun.KerbOptions
            {
                Family = fam,
                LengthMm = ln,
                AngleParam = angled ? Py.Strip(CmbAngleParam.Text ?? "") : "",
                LengthParam = Py.Strip(CmbLenParam.Text ?? ""),
                SlopeFit = ChkSlopeFit.IsChecked == true && angled,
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
