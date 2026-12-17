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
    /// Move to Coordinates - the dialog (the MoveWindow class of
    /// 13_Site.panel/03_MoveToCoordinates.pushbutton/script.py over
    /// lib/pymep_move_coords.xaml): the selected elements with where they
    /// are, the typed targets, and a preview of every move.
    /// </summary>
    public partial class MoveCoordsWindow : Window
    {
        public const string S_SYSTEM = "place_coords_system";
        public const string S_UNITS = "place_coords_units";

        /// <summary>An element of the script: a <see cref="PlaceCoords.Movable"/> plus the point's name and whether it is pinned.</summary>
        public sealed class MovableElement : PlaceCoords.Movable
        {
            /// <summary>"location", "start" or "centre".</summary>
            public string Point = "";
            public bool Pinned;
        }

        /// <summary>What the dialog hands back (the Python's result dict).</summary>
        public sealed class MoveResult
        {
            public PlaceCoords.MovePlan Plan;
            public string System;
            public string Units;
            public bool Unpin;
        }

        private readonly List<MovableElement> _elements;
        private readonly PlaceCoords.Position _position;
        private bool _ready;
        private int _sync;            // > 0 while the list is being refilled by code

        /// <summary>win.result: null when cancelled.</summary>
        public MoveResult Result { get; private set; }

        public MoveCoordsWindow(List<MovableElement> elements, int skippedCount, List<string> notes,
                                PlaceCoords.Position position, JObj settings)
        {
            _elements = elements;
            _position = position;
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            _ready = false;
            _sync = 0;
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
            TxtInfo.Text = Py.Fmt("{0} element(s) selected{1}{2}",
                _elements.Count,
                skippedCount > 0 ? Py.Fmt("; {0} without a position were left out", skippedCount) : "",
                notes.Count > 0 ? ". " + string.Join(" ", notes) : ".");
            _ready = true;
            FillList();
            LstElements.SelectedIndex = 0;
            Refresh();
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

        private void FillList()
        {
            int keep = LstElements.SelectedIndex;
            _sync += 1;
            try
            {
                LstElements.Items.Clear();
                string unit = Units();
                foreach (MovableElement e in _elements)
                {
                    var (X, Y, Z) = PlaceCoords.CoordsIn(CoordSystem(), e.X, e.Y, e.Z, _position);
                    // (name or "-").ljust(10)[:10]
                    string name = (Py.Truthy(e.Name) ? e.Name : "-").PadRight(10).Substring(0, 10);
                    LstElements.Items.Add(Py.Fmt("{0}  {1}  ({2})  {3}, {4}{5}{6}",
                        name, e.Label, e.Point,
                        PlaceCoords.Fmt(X, unit), PlaceCoords.Fmt(Y, unit),
                        e.Flat ? "" : Py.Fmt(", {0}", PlaceCoords.Fmt(Z, unit)),
                        e.Pinned ? "  [pinned]" : ""));
                }
                if (0 <= keep && keep < _elements.Count)
                    LstElements.SelectedIndex = keep;
            }
            finally
            {
                _sync -= 1;
            }
        }

        /// <summary>(plan, "") or (null, why not).</summary>
        public (PlaceCoords.MovePlan plan, string err) Plan()
        {
            var (pts, errs) = PlaceCoords.ParsePoints(TxtPoints.Text);
            if (pts.Count == 0)
                return (null, errs.Count == 0
                    ? "Type where to move to - x, y  or  x, y, z."
                    : PlaceCoords.SummaryText(pts, errs, Units()));
            // only east, north, angle, pbp_x, pbp_y are handed on
            var pos = new PlaceCoords.Position
            {
                East = _position.East, North = _position.North, Angle = _position.Angle,
                PbpX = _position.PbpX, PbpY = _position.PbpY,
            };
            List<PlaceCoords.PreparedPoint> targets = PlaceCoords.Prepare(pts, Units(), 0.0, CoordSystem(), pos);
            PlaceCoords.MovePlan plan;
            try
            {
                plan = PlaceCoords.PlanMoves(_elements, targets, reference: Math.Max(0, LstElements.SelectedIndex));
            }
            catch (ValueError ex)
            {
                return (null, Py.Fmt("{0}", ex.Message));
            }
            if (errs.Count > 0)
                plan.Warnings.Add(PlaceCoords.SummaryText(new List<PlaceCoords.TypedPoint>(), errs, Units()));
            return (plan, "");
        }

        private void Refresh()
        {
            if (!_ready) return;
            var (plan, err) = Plan();
            if (plan == null)
            {
                TxtPlan.Text = err;
                BtnMove.IsEnabled = false;
                return;
            }
            TxtPlan.Text = PlaceCoords.MovesText(plan, CoordSystem(), Units(), position: _position);
            BtnMove.IsEnabled = plan.Moves.Count > 0;
        }

        private void on_changed(object sender, RoutedEventArgs args)
        {
            if (!_ready || _sync != 0) return;
            string name = (sender as FrameworkElement)?.Name ?? "";
            if (name == "CmbSystem" || name == "CmbUnits")
                FillList();
            Refresh();
        }

        private void on_move(object sender, RoutedEventArgs args)
        {
            var (plan, err) = Plan();
            if (plan == null || plan.Moves.Count == 0)
            {
                StatusText.Text = Py.Truthy(err) ? err : "Nothing to move.";
                return;
            }
            Result = new MoveResult
            {
                Plan = plan, System = CoordSystem(), Units = Units(),
                Unpin = ChkUnpin.IsChecked == true,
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
