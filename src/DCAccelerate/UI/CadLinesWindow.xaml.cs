using System;
using System.Collections.Generic;
using System.Data;
using System.Windows;
using System.Windows.Controls;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using Level = Autodesk.Revit.DB.Level;
using View = Autodesk.Revit.DB.View;

namespace DCAccelerate.UI
{
    /// <summary>
    /// Copy CAD Lines - the dialog (port of the CadLinesWindow class of
    /// 15_CADCoordination.panel/01_CopyCADLines.pushbutton/script.py over
    /// lib/pymep_cad_lines.xaml): the layers to tick, the line style and
    /// where to make the lines.
    /// </summary>
    public partial class CadLinesWindow : Window
    {
        /// <summary>What the dialog hands back (the Python's self.result dict).</summary>
        public sealed class Choice
        {
            public List<string> Layers;
            public string Style;
            public string Mode;          // "model" or "detail"
            public Level Level;          // null for detail lines
        }

        private readonly IDictionary<string, int> _counts;
        private readonly IList<Level> _levels;
        private readonly DataTable _table;

        /// <summary>self.result: null when cancelled.</summary>
        public Choice Result { get; private set; }

        public CadLinesWindow(string cadName, string cadKind, int curveCount, IDictionary<string, int> counts,
                              IList<string> styleNames, IList<Level> levels, View view, bool detailOk, JObj settings)
        {
            InitializeComponent();
            Wpf.Setup(this);
            _counts = counts;
            _levels = levels;
            Result = null;
            TxtCad.Text = Py.Fmt("{0} ({1}) - {2} line(s) on {3} layer(s).",
                                 cadName, cadKind, curveCount, counts.Count);
            var table = new DataTable("layers");
            table.Columns.Add("Pick", typeof(bool));
            table.Columns.Add("Layer", typeof(string));
            table.Columns.Add("Lines", typeof(int));
            // settings.get(CL.SETTINGS_LAYERS) or []
            object remembered = settings.Get(CadLines.SETTINGS_LAYERS);
            var ticked = Py.Truthy(remembered) ? remembered as System.Collections.IEnumerable : null;
            foreach (CadLines.LayerRow r in CadLines.LayerRows(counts, ticked))
            {
                DataRow row = table.NewRow();
                row["Pick"] = r.Pick;
                row["Layer"] = r.Name;
                row["Lines"] = r.Count;
                table.Rows.Add(row);
            }
            _table = table;
            GridLayers.ItemsSource = table.DefaultView;
            table.ColumnChanged += (s, a) => on_ticked(null, null);
            foreach (string n in styleNames) CmbStyle.Items.Add(n);
            CmbStyle.SelectedItem = CadLines.DefaultStyle(styleNames, settings.Get(CadLines.SETTINGS_STYLE) as string);
            object wantLevel = settings.Get(CadLines.SETTINGS_LEVEL);
            for (int i = 0; i < levels.Count; i++)
            {
                Level l = levels[i];
                CmbLevel.Items.Add(Py.Fmt("{0}  ({1:.3f} m)", l.Name, l.Elevation * 0.3048));
                if (wantLevel is string && l.Name == (string)wantLevel) CmbLevel.SelectedIndex = i;
            }
            if (CmbLevel.SelectedIndex < 0)
            {
                // the active view's own level, else the lowest
                var ids = new List<long>();
                foreach (Level l in levels) ids.Add(RevitUtil.IdValue(l.Id));
                try
                {
                    int at = ids.IndexOf(RevitUtil.IdValue(view.GenLevel.Id));
                    if (at < 0) throw new ValueError("list.index(x): x not in list");
                    CmbLevel.SelectedIndex = at;
                }
                catch (Exception)
                {
                    CmbLevel.SelectedIndex = 0;
                }
            }
            if (detailOk)
            {
                TxtDetailHint.Text = Py.Fmt("in '{0}'", view.Name);
            }
            else
            {
                RadDetail.IsEnabled = false;
                TxtDetailHint.Text = Py.Fmt("'{0}' cannot take detail lines from a plan - open a plan or drafting " +
                                            "view for detail lines", view.Name);
            }
            if (Equals(settings.Get(CadLines.SETTINGS_MODE), "model") || !detailOk)
                RadModel.IsChecked = true;
            on_mode(null, null);
            on_ticked(null, null);
        }

        /// <summary>The ticked layers, every row (the search filter aside).</summary>
        private List<string> Ticked()
        {
            var names = new List<string>();
            foreach (DataRow r in _table.Rows)
            {
                if (Equals(r["Pick"], true)) names.Add(Py.Fmt("{0}", r["Layer"]));
            }
            return names;
        }

        private void on_ticked(object sender, EventArgs args)
        {
            if (_table == null || TxtCount == null) return;
            var names = new List<string>();
            foreach (string x in Ticked())
            {
                if (!names.Contains(x)) names.Add(x);   // set(self.ticked())
            }
            int n = 0;
            foreach (string x in names) n += Py.Get(_counts, x, 0);
            TxtCount.Text = Py.Fmt("{0} layer(s) ticked - {1} line(s) to copy.", names.Count, n);
        }

        private void on_find(object sender, TextChangedEventArgs args)
        {
            if (_table == null) return;
            try
            {
                _table.DefaultView.RowFilter = CadLines.RowFilter(TxtFind.Text);
            }
            catch (Exception)
            {
                _table.DefaultView.RowFilter = "";
            }
        }

        private void TickShown(bool value)
        {
            foreach (DataRowView rv in _table.DefaultView)
                rv["Pick"] = value;
            on_ticked(null, null);
        }

        private void on_all(object sender, RoutedEventArgs args)
        {
            TickShown(true);
        }

        private void on_none(object sender, RoutedEventArgs args)
        {
            TickShown(false);
        }

        private void on_mode(object sender, RoutedEventArgs args)
        {
            if (CmbLevel == null || RadModel == null) return;   // Checked fires during InitializeComponent
            CmbLevel.IsEnabled = RadModel.IsChecked == true;
        }

        private void on_copy(object sender, RoutedEventArgs args)
        {
            List<string> names = Ticked();
            if (names.Count == 0)
            {
                StatusText.Text = "Tick at least one layer.";
                return;
            }
            if (CmbStyle.SelectedItem == null)
            {
                StatusText.Text = "Choose a line style.";
                return;
            }
            bool model = RadModel.IsChecked == true;
            if (model && CmbLevel.SelectedIndex < 0)
            {
                StatusText.Text = "Choose the level for the model lines.";
                return;
            }
            Result = new Choice
            {
                Layers = names,
                Style = Py.Fmt("{0}", CmbStyle.SelectedItem),
                Mode = model ? "model" : "detail",
                Level = model ? _levels[CmbLevel.SelectedIndex] : null,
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
