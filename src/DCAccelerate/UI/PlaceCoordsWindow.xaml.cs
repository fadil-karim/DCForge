using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using Level = Autodesk.Revit.DB.Level;

namespace DCAccelerate.UI
{
    /// <summary>
    /// Place at Coordinates - the dialog (the PlaceWindow class of
    /// 13_Site.panel/01_PlaceAtCoordinates.pushbutton/script.py over
    /// lib/pymep_place_coords.xaml): family type (searched within a
    /// category), level, coordinate system, unit and the typed points.
    /// </summary>
    public partial class PlaceCoordsWindow : Window
    {
        /// <summary>A loaded family type as the script lists it (the Python's entry dict).</summary>
        public sealed class FamilyEntry : PlaceCoords.Entry
        {
            /// <summary>The FamilySymbol's id.</summary>
            public long Id;
            /// <summary>str(fam.FamilyPlacementType).</summary>
            public string Placement = "";
            /// <summary>FAMILY_HOSTING_BEHAVIOR for hosted families: 1 wall, 2 floor, 3 ceiling, 4 roof, 5 face, 0 none.</summary>
            public int Host;
            /// <summary>The note after the name in the list ("" when none).</summary>
            public string Tag = "";
            /// <summary>The category's id number, 0 without a category.</summary>
            public long Bic;
        }

        /// <summary>What the dialog hands back (the Python's result dict).</summary>
        public sealed class PlaceResult
        {
            public FamilyEntry Family;
            public Level Level;
            public List<PlaceCoords.TypedPoint> Points;
            public List<(int line, string text, string why)> Errors;
            public string System;
            public string Units;
            /// <summary>The category filter, null for all categories.</summary>
            public string Category;
        }

        public const int LIST_CAP = 400;

        public const string S_CATEGORY = "place_coords_category";
        public const string S_FAMILY = "place_coords_family";
        public const string S_LEVEL = "place_coords_level";
        public const string S_SYSTEM = "place_coords_system";
        public const string S_UNITS = "place_coords_units";

        private readonly List<FamilyEntry> _entries;
        private readonly List<string> _categories;
        private readonly List<Level> _levels;
        private readonly bool _pbpKnown;
        private bool _ready;
        private List<FamilyEntry> _filtered = new List<FamilyEntry>();

        /// <summary>win.result: null when cancelled.</summary>
        public PlaceResult Result { get; private set; }

        public PlaceCoordsWindow(List<FamilyEntry> entries, List<string> categories, List<Level> levels,
                                 List<string> levelLabels, string activeLevel, JObj settings, bool pbpKnown)
        {
            _entries = entries;
            _categories = categories;
            _levels = levels;
            _pbpKnown = pbpKnown;
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            _ready = false;
            _filtered = new List<FamilyEntry>();
            CmbCategory.Items.Add(Py.Fmt("All categories  ({0})", _entries.Count));
            foreach (string c in _categories)
                CmbCategory.Items.Add(Py.Fmt("{0}  ({1})", c, _entries.Count(e => e.Category == c)));
            string remembered = settings.Get(S_CATEGORY) as string;
            CmbCategory.SelectedIndex = remembered != null && _categories.Contains(remembered)
                ? _categories.IndexOf(remembered) + 1 : 0;
            foreach (string lbl in levelLabels)
                CmbLevel.Items.Add(lbl);
            List<string> names = _levels.Select(l => Py.Fmt("{0}", l.Name)).ToList();
            string want = settings.Get(S_LEVEL) as string;
            if (want == null || !names.Contains(want))
                want = activeLevel;
            CmbLevel.SelectedIndex = want != null && names.Contains(want) ? names.IndexOf(want) : 0;
            foreach ((string key, string lbl) in PlaceCoords.SYSTEMS)
                CmbSystem.Items.Add(lbl);
            List<string> keys = PlaceCoords.SYSTEMS.Select(s => s.key).ToList();
            want = Or(settings.Get(S_SYSTEM), "internal");
            CmbSystem.SelectedIndex = keys.Contains(want) ? keys.IndexOf(want) : 0;
            foreach ((string key, string lbl) in PlaceCoords.UNITS)
                CmbUnits.Items.Add(lbl);
            List<string> ukeys = PlaceCoords.UNITS.Select(u => u.key).ToList();
            want = Or(settings.Get(S_UNITS), "m");
            CmbUnits.SelectedIndex = ukeys.Contains(want) ? ukeys.IndexOf(want) : 0;
            _ready = true;
            Filter(prefer: settings.Get(S_FAMILY));
            PointsInfo();
        }

        /// <summary>settings.get(key) or dflt - as text; a value that is no text matches no key.</summary>
        private static string Or(object value, string dflt)
        {
            if (!Py.Truthy(value)) return dflt;
            return value as string ?? "\0";
        }

        // -- choices ------------------------------------------------------------------

        public string Category()
        {
            int idx = CmbCategory.SelectedIndex;
            return 0 < idx && idx <= _categories.Count ? _categories[idx - 1] : null;
        }

        public FamilyEntry Family()
        {
            int idx = LstFamilies.SelectedIndex;
            return 0 <= idx && idx < _filtered.Count ? _filtered[idx] : null;
        }

        public Level SelectedLevel()
        {
            int idx = CmbLevel.SelectedIndex;
            return 0 <= idx && idx < _levels.Count ? _levels[idx] : _levels[0];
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

        public (List<PlaceCoords.TypedPoint> points, List<(int line, string text, string why)> errors) Points()
        {
            return PlaceCoords.ParsePoints(TxtPoints.Text);
        }

        // -- display ------------------------------------------------------------------

        private void Filter(object prefer = null)
        {
            if (!_ready) return;
            // keep = prefer or (self.family() or {}).get("label")
            object keep = Py.Truthy(prefer) ? prefer : Family()?.Label;
            _filtered = PlaceCoords.Search(_entries, TxtSearch.Text, Category());
            LstFamilies.Items.Clear();
            List<FamilyEntry> shown = Py.Slice(_filtered, null, LIST_CAP);
            foreach (FamilyEntry e in shown)
            {
                string text = Py.Truthy(Category()) ? e.Label : Py.Fmt("{0}    [{1}]", e.Label, e.Category);
                if (Py.Truthy(e.Tag))
                    text = Py.Fmt("{0}    - {1}", text, e.Tag);
                LstFamilies.Items.Add(text);
            }
            List<string> labels = shown.Select(e => e.Label).ToList();
            string keepText = keep as string;
            if (keepText != null && labels.Contains(keepText))
                LstFamilies.SelectedIndex = labels.IndexOf(keepText);
            else if (_filtered.Count == 1)
                LstFamilies.SelectedIndex = 0;
            int n = _filtered.Count;
            if (n == 0)
                TxtFamilyInfo.Text = "No family type matches - try fewer words or another category.";
            else if (n > LIST_CAP)
                TxtFamilyInfo.Text = Py.Fmt("{0} types match - the first {1} are listed; type more words.", n, LIST_CAP);
            else
                TxtFamilyInfo.Text = Py.Fmt("{0} type(s) match.", n);
        }

        private void PointsInfo()
        {
            if (!_ready) return;
            var (pts, errs) = Points();
            string text = PlaceCoords.SummaryText(pts, errs, Units());
            if (CoordSystem() == "pbp" && !_pbpKnown)
                text += " The project base point's position cannot be read in this Revit - treated as the internal origin.";
            TxtPointsInfo.Text = text;
        }

        // -- handlers -------------------------------------------------------------------

        private void on_category_changed(object sender, SelectionChangedEventArgs args)
        {
            Filter();
        }

        private void on_search_changed(object sender, TextChangedEventArgs args)
        {
            Filter();
        }

        private void on_family_changed(object sender, SelectionChangedEventArgs args)
        {
            if (StatusText == null) return;
            StatusText.Text = "";
        }

        private void on_points_changed(object sender, RoutedEventArgs args)
        {
            PointsInfo();
        }

        private void on_place(object sender, RoutedEventArgs args)
        {
            FamilyEntry fam = Family();
            if (fam == null)
            {
                StatusText.Text = "Pick a family type from the list.";
                return;
            }
            var (pts, errs) = Points();
            if (pts.Count == 0)
            {
                StatusText.Text = errs.Count == 0
                    ? "Type at least one point: x, y  or  x, y, z."
                    : Py.Fmt("No usable point - {0}", PlaceCoords.SummaryText(pts, errs, Units()));
                return;
            }
            Result = new PlaceResult
            {
                Family = fam, Level = SelectedLevel(), Points = pts,
                Errors = errs, System = CoordSystem(),
                Units = Units(), Category = Category(),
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
