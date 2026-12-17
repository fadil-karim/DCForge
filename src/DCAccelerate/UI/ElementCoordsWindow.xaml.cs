using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.UI
{
    /// <summary>
    /// Element Coordinates - the dialog (the CoordsWindow class of
    /// 13_Site.panel/02_ElementCoordinates.pushbutton/script.py over
    /// lib/pymep_element_coords.xaml): the read coordinates in the chosen
    /// system and unit, with the two copy buttons.
    /// </summary>
    public partial class ElementCoordsWindow : Window
    {
        public const string S_SYSTEM = "place_coords_system";
        public const string S_UNITS = "place_coords_units";

        /// <summary>A row of the script: a <see cref="PlaceCoords.Row"/> plus the level name and the offset above it.</summary>
        public sealed class CoordRow : PlaceCoords.Row
        {
            /// <summary>The level's name, "" when the element has none.</summary>
            public string LevelName = "";
            /// <summary>The point's height above that level in feet, null without a level.</summary>
            public double? Offset;

            public CoordRow Copy()
            {
                return (CoordRow)MemberwiseClone();
            }
        }

        private readonly List<CoordRow> _rows;
        private readonly PlaceCoords.Position _position;
        private readonly JObj _settings;
        private bool _ready;

        public ElementCoordsWindow(List<CoordRow> rows, int elementCount, int skippedCount, List<string> notes,
                                   PlaceCoords.Position position, JObj settings)
        {
            _rows = rows;
            _position = position;
            _settings = settings;
            InitializeComponent();
            Wpf.Setup(this);
            _ready = false;
            foreach ((string key, string lbl) in PlaceCoords.SYSTEMS)
                CmbSystem.Items.Add(lbl);
            List<string> keys = PlaceCoords.SYSTEMS.Select(s => s.key).ToList();
            string want = Or(settings.Get(S_SYSTEM), "internal");
            CmbSystem.SelectedIndex = keys.Contains(want) ? keys.IndexOf(want) : 0;
            foreach ((string key, string lbl) in PlaceCoords.UNITS)
                CmbUnits.Items.Add(lbl);
            List<string> ukeys = PlaceCoords.UNITS.Select(u => u.key).ToList();
            want = Or(settings.Get(S_UNITS), "m");
            CmbUnits.SelectedIndex = ukeys.Contains(want) ? ukeys.IndexOf(want) : 0;
            TxtInfo.Text = Py.Fmt("{0} element(s), {1} point(s).{2}{3}",
                elementCount - skippedCount, _rows.Count,
                skippedCount > 0
                    ? Py.Fmt(" {0} element(s) without a readable position were skipped.", skippedCount) : "",
                notes.Count > 0 ? " " + string.Join(" ", notes) : "");
            _ready = true;
            ShowRows();
        }

        /// <summary>settings.get(key) or dflt - as text; a value that is no text matches no key.</summary>
        private static string Or(object value, string dflt)
        {
            if (!Py.Truthy(value)) return dflt;
            return value as string ?? "\0";
        }

        public string CoordSystem()
        {
            int idx = CmbSystem.SelectedIndex;
            return 0 <= idx && idx < PlaceCoords.SYSTEMS.Count ? PlaceCoords.SYSTEMS[idx].key : "internal";
        }

        public string Units()
        {
            int idx = CmbUnits.SelectedIndex;
            return 0 <= idx && idx < PlaceCoords.UNITS.Count ? PlaceCoords.UNITS[idx].key : "m";
        }

        private List<CoordRow> Rows()
        {
            string unit = Units();
            var res = new List<CoordRow>();
            foreach (CoordRow r in _rows)
            {
                CoordRow r2 = r.Copy();
                if (Py.Truthy(r.LevelName) && r.Offset != null)
                    r2.Level = Py.Fmt("{0} ({1}{2})", r.LevelName, r.Offset.Value >= 0 ? "+" : "",
                                      PlaceCoords.Fmt(r.Offset.Value, unit));
                res.Add(r2);
            }
            return res;
        }

        public string Table()
        {
            return PlaceCoords.CoordsTable(Rows(), CoordSystem(), Units(), position: _position);
        }

        private void ShowRows()
        {
            if (!_ready) return;
            TxtCoords.Text = Table().Replace("\t", "    ");
            StatusText.Text = "";
        }

        /// <summary>The clipboard, through WPF and else Windows Forms; false when neither is reachable.</summary>
        public static bool CopyText(string text)
        {
            try
            {
                Clipboard.SetText(text);
                return true;
            }
            catch (Exception) { }
            try
            {
                System.Windows.Forms.Clipboard.SetText(text);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private void on_changed(object sender, SelectionChangedEventArgs args)
        {
            ShowRows();
        }

        private void on_copy(object sender, RoutedEventArgs args)
        {
            bool ok = CopyText(Table());
            StatusText.Text = ok ? "Table copied - paste into a spreadsheet." : "Could not reach the clipboard.";
        }

        private void on_copy_lines(object sender, RoutedEventArgs args)
        {
            string text = PlaceCoords.PlaceLines(Rows(), CoordSystem(), Units(), position: _position);
            bool ok = CopyText(text);
            StatusText.Text = ok
                ? Py.Fmt("{0} line(s) copied - paste into Place at Coordinates " +
                         "with '{1}' and {2} chosen there.",
                         Rows().Count, PlaceCoords.SYSTEMS.First(s => s.key == CoordSystem()).label,
                         PlaceCoords.UNITS.First(u => u.key == Units()).label)
                : "Could not reach the clipboard.";
        }

        private void on_close(object sender, RoutedEventArgs args)
        {
            try
            {
                _settings[S_SYSTEM] = CoordSystem();
                _settings[S_UNITS] = Units();
                Config.SaveSettings(_settings);
            }
            catch (Exception) { }
            Close();
        }
    }
}
