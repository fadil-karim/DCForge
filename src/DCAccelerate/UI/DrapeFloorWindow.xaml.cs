using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using DCAccelerate.Core;
using DCAccelerate.Framework;

namespace DCAccelerate.UI
{
    /// <summary>
    /// One dialog for everything: existing-corners-only mode, edge
    /// spacing, the interior grid on/off, and the grid's OWN X / Y
    /// spacings with a 'match X' tick that keeps Y equal to X.
    /// (Port of the DrapeWindow class of 02_DrapeFloor.pushbutton/script.py;
    /// the markup is lib/pymep_drape_floor.xaml.)
    /// </summary>
    public partial class DrapeFloorWindow : Window
    {
        public const string ALL_TOPO = "(all terrain - host model + links)";

        /// <summary>What read_values gives: the script's 'opt' dictionary.</summary>
        public sealed class Values
        {
            public bool Corners;
            public double? Edge;
            public bool Grid;
            public double? Gx;
            public double? Gy;
            public bool Match;
            public bool MatchEdge;
            public int TopoIdx;
            public string TopoLbl;
            public string Hit;
        }

        /// <summary>The values read on Drape; null when the dialog was cancelled or closed.</summary>
        public Values Result { get; private set; }

        public DrapeFloorWindow(JObj settings, string infoText, IEnumerable<string> topoLabels)
        {
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            TxtInfo.Text = infoText;
            CmbTopo.Items.Clear();
            CmbTopo.Items.Add(ALL_TOPO);
            foreach (string lbl in topoLabels)
                CmbTopo.Items.Add(lbl);
            CmbTopo.SelectedIndex = 0;
            object stored = settings.Get("drape_topo");
            object want = Py.Truthy(stored) ? stored : ALL_TOPO;
            for (int i = 0; i < CmbTopo.Items.Count; i++)
            {
                if (want is string && Py.Str(CmbTopo.Items[i]) == (string)want)
                {
                    CmbTopo.SelectedIndex = i;
                    break;
                }
            }
            if (Equals(settings.Get("drape_hit", "top"), "low"))
                RadHitLow.IsChecked = true;
            else
                RadHitTop.IsChecked = true;
            ChkCorners.IsChecked = settings.GetBool("drape_corners_only", false);
            TxtEdge.Text = Py.Fmt("{:g}",
                Py.Float(settings.Get("drape_spacing_mm", 5000.0)));
            ChkGrid.IsChecked = settings.GetBool("drape_grid", false);
            TxtGridX.Text = Py.Fmt("{:g}",
                Py.Float(settings.Get("drape_grid_x_mm",
                                      settings.Get("drape_spacing_mm", 5000.0))));
            TxtGridY.Text = Py.Fmt("{:g}",
                Py.Float(settings.Get("drape_grid_y_mm",
                                      settings.Get("drape_spacing_mm", 5000.0))));
            ChkMatch.IsChecked = settings.GetBool("drape_grid_match", true);
            ChkMatchEdge.IsChecked = settings.GetBool("drape_grid_match_edge", false);
            on_match_edge(null, null);
            on_match(null, null);
            on_corners(null, null);
        }

        private static double? Num(TextBox box)
        {
            try
            {
                double v = Py.Float(box.Text);
                return v > 0 ? v : (double?)null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// {'corners', 'edge', 'grid', 'gx', 'gy'} (mm), or null when
        /// a needed field is not a positive number.
        /// </summary>
        private Values ReadValues()
        {
            bool corners = ChkCorners.IsChecked == true;
            int topoIdx = CmbTopo.SelectedIndex;
            object selected = CmbTopo.SelectedItem;
            string topoLbl = Py.Str(Py.Truthy(selected) ? selected : ALL_TOPO);
            string hit = RadHitLow.IsChecked == true ? "low" : "top";
            if (corners)
                return new Values
                {
                    Corners = true, Edge = null, Grid = false,
                    Gx = null, Gy = null,
                    Match = ChkMatch.IsChecked == true,
                    MatchEdge = ChkMatchEdge.IsChecked == true,
                    TopoIdx = topoIdx, TopoLbl = topoLbl,
                    Hit = hit,
                };
            double? edge = Num(TxtEdge);
            if (edge == null)
                return null;
            bool grid = ChkGrid.IsChecked == true;
            double? gx = null, gy = null;
            if (grid)
            {
                gx = ChkMatchEdge.IsChecked == true
                    ? edge : Num(TxtGridX);
                gy = ChkMatch.IsChecked == true ? gx : Num(TxtGridY);
                if (gx == null || gy == null)
                    return null;
            }
            return new Values
            {
                Corners = false, Edge = edge, Grid = grid,
                Gx = gx, Gy = gy,
                Match = ChkMatch.IsChecked == true,
                MatchEdge = ChkMatchEdge.IsChecked == true,
                TopoIdx = topoIdx, TopoLbl = topoLbl,
                Hit = hit,
            };
        }

        private void on_corners(object sender, RoutedEventArgs args)
        {
            try
            {
                bool corners = ChkCorners.IsChecked == true;
                TxtEdge.IsEnabled = !corners;
                ChkGrid.IsEnabled = !corners;
                if (corners)
                    ChkGrid.IsChecked = false;
                on_grid(null, null);
            }
            catch (Exception)
            {
            }
        }

        private void on_grid(object sender, RoutedEventArgs args)
        {
            try
            {
                bool on = ChkGrid.IsChecked == true;
                ChkMatchEdge.IsEnabled = on;
                ChkMatch.IsEnabled = on;
                TxtGridX.IsEnabled = (on &&
                                      !(ChkMatchEdge.IsChecked == true));
                TxtGridY.IsEnabled = (on &&
                                      !(ChkMatch.IsChecked == true));
            }
            catch (Exception)
            {
            }
        }

        private void on_match_edge(object sender, RoutedEventArgs args)
        {
            try
            {
                bool match = ChkMatchEdge.IsChecked == true;
                TxtGridX.IsEnabled = (!match
                                      && ChkGrid.IsChecked == true);
                if (match)
                    TxtGridX.Text = TxtEdge.Text;
            }
            catch (Exception)
            {
            }
        }

        private void on_edge(object sender, RoutedEventArgs args)
        {
            try
            {
                if (ChkMatchEdge.IsChecked == true)
                    TxtGridX.Text = TxtEdge.Text;
            }
            catch (Exception)
            {
            }
        }

        private void on_match(object sender, RoutedEventArgs args)
        {
            try
            {
                bool match = ChkMatch.IsChecked == true;
                TxtGridY.IsEnabled = (!match
                                      && ChkGrid.IsChecked == true);
                if (match)
                    TxtGridY.Text = TxtGridX.Text;
            }
            catch (Exception)
            {
            }
        }

        private void on_grid_x(object sender, RoutedEventArgs args)
        {
            try
            {
                if (ChkMatch.IsChecked == true)
                    TxtGridY.Text = TxtGridX.Text;
            }
            catch (Exception)
            {
            }
        }

        private void on_drape(object sender, RoutedEventArgs args)
        {
            Values v = ReadValues();
            if (v == null)
            {
                StatusText.Text = "Every spacing must be a positive " +
                                  "number (mm).";
                return;
            }
            Result = v;
            Close();
        }

        private void on_cancel(object sender, RoutedEventArgs args)
        {
            Result = null;
            Close();
        }
    }
}
