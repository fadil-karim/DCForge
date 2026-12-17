using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.UI
{
    /// <summary>
    /// Map file names onto THIS model's names (port of MappingWindow in
    /// lib/pymep_project_data_ui.py, XAML from lib/pymep_map_list.xaml).
    /// rows: [(kind_key, kind_header, file_name, [model candidates])] - only
    /// names without an exact model match belong here. Result:
    /// {kind_key: {file_name: model_name}} holding ONLY the redirected rows,
    /// or null on cancel.
    /// </summary>
    public partial class MapListWindow : Window
    {
        /// <summary>{kind: {file_name: model_name}} (JObj of JObj), or null on cancel.</summary>
        public JObj Result { get; private set; }

        private sealed class Row
        {
            public string Kind;            // null = a kind header
            public string Name;
            public ComboBox Combo;
            public FrameworkElement Container;
            public string Header;
        }

        private readonly List<Row> _rows = new List<Row>();

        public MapListWindow(IEnumerable<(string kind, string header, string name, List<string> candidates)> rows)
        {
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            ProjectDataUi.ForceOnTop(this);
            try
            {
                Build(rows);
            }
            catch (Exception) { }
            RefreshCount();
        }

        private void Build(IEnumerable<(string kind, string header, string name, List<string> candidates)> rows)
        {
            string lastKind = null;
            foreach (var (kind, header, name, candidates) in rows)
            {
                if (kind != lastKind)
                {
                    var hdr = new TextBlock();
                    hdr.Text = header;
                    hdr.FontWeight = FontWeights.SemiBold;
                    hdr.Margin = new Thickness(0, 8, 0, 4);
                    PnlRows.Children.Add(hdr);
                    _rows.Add(new Row { Kind = null, Name = null, Combo = null, Container = hdr, Header = header });
                    lastKind = kind;
                }
                var grid = new Grid();
                grid.Margin = new Thickness(0, 2, 0, 2);
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                var lbl = new TextBlock();
                lbl.Text = name;
                lbl.TextWrapping = TextWrapping.Wrap;
                lbl.Margin = new Thickness(0, 4, 10, 0);
                Grid.SetColumn(lbl, 0);
                var cmb = new ComboBox();
                cmb.Items.Add(ProjectDataUi.AS_IS);
                foreach (string cand in candidates ?? new List<string>())
                    cmb.Items.Add(cand);
                cmb.SelectedIndex = 0;
                cmb.SelectionChanged += (s, e) => RefreshCount();
                Grid.SetColumn(cmb, 1);
                grid.Children.Add(lbl);
                grid.Children.Add(cmb);
                PnlRows.Children.Add(grid);
                _rows.Add(new Row { Kind = kind, Name = name, Combo = cmb, Container = grid, Header = null });
            }
        }

        /// <summary>"n of m redirected" in the footer: on opening and whenever a combo changes.</summary>
        private void RefreshCount()
        {
            try
            {
                int n = 0, total = 0;
                foreach (Row r in _rows)
                {
                    if (r.Kind == null) continue;
                    total++;
                    if (r.Combo.SelectedIndex > 0) n++;
                }
                TxtCount.Text = ProjectDataUi.RedirectedText(n, total);
            }
            catch (Exception) { }
        }

        private void on_search(object sender, TextChangedEventArgs args)
        {
            try
            {
                string text = TxtSearch.Text ?? "";
                foreach (Row r in _rows)
                {
                    if (r.Kind == null) continue;
                    bool show = ProjectDataUi.MapRowVisible(r.Name, text);
                    r.Container.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                }
            }
            catch (Exception) { }
        }

        private void on_ok(object sender, RoutedEventArgs args)
        {
            var res = new JObj();
            foreach (Row r in _rows)
            {
                if (r.Kind == null) continue;
                string pick;
                try
                {
                    pick = r.Combo.SelectedItem != null ? Py.Str(r.Combo.SelectedItem) : ProjectDataUi.AS_IS;
                    if (pick.Length == 0) pick = ProjectDataUi.AS_IS;     // str(cmb.SelectedItem or AS_IS)
                }
                catch (Exception)
                {
                    pick = ProjectDataUi.AS_IS;
                }
                // A row without a file name (a nameless item in a damaged
                // file) cannot be a dictionary key here; Python keyed it on
                // None. Such a row stays "as is".
                if (pick != ProjectDataUi.AS_IS && r.Name != null)
                {
                    var inner = res.Get(r.Kind) as JObj;
                    if (inner == null)
                    {
                        inner = new JObj();
                        res[r.Kind] = inner;
                    }
                    inner[r.Name] = pick;
                }
            }
            Result = res;
            Close();
        }

        private void on_cancel(object sender, RoutedEventArgs args)
        {
            Result = null;
            Close();
        }
    }
}
