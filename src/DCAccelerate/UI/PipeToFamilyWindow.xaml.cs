using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using SymbolRow = DCAccelerate.Lib.PipeToFamily.SymbolRow;

namespace DCAccelerate.UI
{
    /// <summary>
    /// Family at Pipe Top - the dialog (the TopFamilyWindow class of
    /// 01_Civil3DConversion.panel/05_PipeToFamily.pushbutton/script.py over
    /// lib/pymep_pipe_to_family.xaml): which family type (category &gt;
    /// family &gt; type cascade, or a search over all three), and whether the
    /// originals are deleted afterwards.
    /// </summary>
    public partial class PipeToFamilyWindow : Window
    {
        /// <summary>What the dialog hands back (the Python's result dict).</summary>
        public sealed class TopFamilyResult
        {
            public SymbolRow Row;
            public bool Delete;
        }

        private readonly List<SymbolRow> _rows;
        private List<SymbolRow> _shown = new List<SymbolRow>();
        private bool _loading = true;

        /// <summary>win.result: null when cancelled.</summary>
        public TopFamilyResult Result { get; private set; }

        public PipeToFamilyWindow(int hostCount, List<SymbolRow> rows, JObj settings)
        {
            _rows = rows;
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            _shown = new List<SymbolRow>();
            _loading = true;
            TxtInfo.Text = Py.Fmt("{} element(s) selected", hostCount);
            ChkDelete.IsChecked = Py.Truthy(settings.Get("topfam_delete", false));

            CmbCat.Items.Clear();
            foreach (string c in PipeToFamily.SymbolCategories(_rows))
                CmbCat.Items.Add(c);
            object want = settings.Get("topfam_label");
            SymbolRow prev = null;
            foreach (SymbolRow r in _rows)
            {
                if (want is string && r.Label == (string)want)
                {
                    prev = r;
                    break;
                }
            }
            _loading = false;
            CmbCat.SelectedItem = prev != null ? prev.Cat : (CmbCat.Items.Count != 0 ? CmbCat.Items[0] : null);
            if (prev != null)
            {
                CmbFam.SelectedItem = prev.Fam;
                for (int i = 0; i < _shown.Count; i++)
                {
                    if (_shown[i].Label == prev.Label)
                    {
                        CmbType.SelectedIndex = i;
                        break;
                    }
                }
            }
        }

        // ---- cascade ----------------------------------------------------------
        private void FillFams()
        {
            object cat = CmbCat.SelectedItem;
            CmbFam.Items.Clear();
            if (cat == null)
                return;
            foreach (string f in PipeToFamily.SymbolFamilies(_rows, Py.Str(cat)))
                CmbFam.Items.Add(f);
            if (CmbFam.Items.Count != 0)
                CmbFam.SelectedIndex = 0;
        }

        private void FillTypes()
        {
            object cat = CmbCat.SelectedItem, fam = CmbFam.SelectedItem;
            ShowRows(cat != null && fam != null
                         ? PipeToFamily.SymbolTypesIn(_rows, Py.Str(cat), Py.Str(fam))
                         : new List<SymbolRow>());
        }

        private void ShowRows(IEnumerable<SymbolRow> shown)
        {
            _shown = shown.ToList();
            CmbType.Items.Clear();
            foreach (SymbolRow r in _shown)
                CmbType.Items.Add(string.IsNullOrEmpty(TxtSearch.Text) ? r.Type : r.Label);
            if (CmbType.Items.Count != 0)
                CmbType.SelectedIndex = 0;
        }

        private void on_cat_changed(object sender, SelectionChangedEventArgs args)
        {
            if (_loading || CmbFam == null)
                return;
            FillFams();
            FillTypes();
        }

        private void on_fam_changed(object sender, SelectionChangedEventArgs args)
        {
            if (_loading || CmbType == null)
                return;
            FillTypes();
        }

        private void on_search(object sender, TextChangedEventArgs args)
        {
            if (_loading || StatusText == null)
                return;
            string query = TxtSearch.Text;
            List<SymbolRow> hits = PipeToFamily.SearchSymbolRows(_rows, query);
            if (hits.Count != 0)
            {
                foreach (ComboBox c in new[] { CmbCat, CmbFam })
                    c.IsEnabled = false;
                ShowRows(hits);
                StatusText.Text = "";
            }
            else if (Py.Strip(query ?? "").Length != 0)
            {
                ShowRows(new List<SymbolRow>());
                StatusText.Text = Py.Fmt("Nothing matches '{}'.", query);
            }
            else
            {
                foreach (ComboBox c in new[] { CmbCat, CmbFam })
                    c.IsEnabled = true;
                FillTypes();
                StatusText.Text = "";
            }
        }

        // ---- buttons ----------------------------------------------------------
        private void on_place(object sender, RoutedEventArgs args)
        {
            int i = CmbType.SelectedIndex;
            if (i < 0 || i >= _shown.Count)
            {
                StatusText.Text = "Pick a family type to place.";
                return;
            }
            Result = new TopFamilyResult { Row = _shown[i], Delete = ChkDelete.IsChecked == true };
            Close();
        }

        private void on_cancel(object sender, RoutedEventArgs args)
        {
            Result = null;
            Close();
        }
    }
}
