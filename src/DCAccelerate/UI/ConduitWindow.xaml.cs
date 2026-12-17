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
    /// Pipes to Conduits - the dialog (port of the ConduitWindow class of
    /// 09_Conduits.panel/00_PipesToConduits.pushbutton/script.py over
    /// lib/pymep_conduit.xaml): the conduit type, the standard its sizes
    /// live on, whether missing sizes are created and the conduit thickness.
    /// </summary>
    public partial class ConduitWindow : Window
    {
        /// <summary>What the dialog hands back (the Python's self.result dict).</summary>
        public sealed class Choice
        {
            public string Type;
            public string Std;          // null when no standard is picked
            public bool AddSizes;
            public double? Wall;        // null when size creation is off
        }

        private readonly IList<string> _stdKeys;
        private readonly IDictionary<string, string> _stdByName;
        private readonly IDictionary<string, List<double>> _sizesByStd;

        /// <summary>self.result: null when cancelled.</summary>
        public Choice Result { get; private set; }

        public ConduitWindow(IList<string> typeNames, string remembered, bool addSizes, double wallMm, int nSelected,
                             IList<string> stdKeys, IDictionary<string, string> stdByName,
                             IDictionary<string, List<double>> sizesByStd)
        {
            _stdKeys = stdKeys;
            _stdByName = stdByName;
            _sizesByStd = sizesByStd;
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            if (nSelected != 0)
            {
                TxtInfo.Text = Py.Fmt("{} pipe(s) selected - each straight one " +
                                      "gets a conduit on its line at its " +
                                      "size.", nSelected);
            }
            else
            {
                TxtInfo.Text = "No pipes selected yet - Create drops " +
                               "into pick mode (pick pipes, then ENTER " +
                               "or Finish).";
            }
            CmbStandard.Items.Clear();
            foreach (string k in stdKeys) CmbStandard.Items.Add(k);
            CmbType.Items.Clear();
            foreach (string n in typeNames) CmbType.Items.Add(n);
            if (!string.IsNullOrEmpty(remembered) && typeNames.Contains(remembered))
                CmbType.SelectedItem = remembered;
            else if (CmbType.Items.Count != 0)
                CmbType.SelectedIndex = 0;
            ChkAddSizes.IsChecked = addSizes;
            TxtThickness.Text = Py.Fmt("{:g}", wallMm);
            FollowType();
            Sync();
        }

        /// <summary>std_by_name.get(nm)</summary>
        private string ReportedStandard(object nm)
        {
            var key = nm as string;
            if (key == null || _stdByName == null) return null;
            return Py.Get(_stdByName, key, null);
        }

        /// <summary>Point the standard dropdown at the picked TYPE's standard.</summary>
        private void FollowType()
        {
            try
            {
                object nm = CmbType.SelectedItem;
                string key = ConduitLib.MatchStandard(_stdKeys, ReportedStandard(nm));
                if (key != null)
                    CmbStandard.SelectedItem = key;
                else if (CmbStandard.SelectedIndex < 0 && CmbStandard.Items.Count != 0)
                    CmbStandard.SelectedIndex = 0;
            }
            catch (Exception)
            {
            }
        }

        private void Sync()
        {
            try
            {
                TxtThickness.IsEnabled = ChkAddSizes.IsChecked == true;
                object nm = CmbType.SelectedItem;
                string reported = ReportedStandard(nm) ?? "";
                object key = CmbStandard.SelectedItem;
                if (Py.Truthy(key))
                {
                    List<double> sizes = Py.Get(_sizesByStd, (string)key, null);
                    int n = sizes != null ? sizes.Count : 0;
                    string extra = "";
                    if (reported.Length != 0 && ConduitLib.MatchStandard(new[] { (string)key }, reported) == null)
                        extra = Py.Fmt(" - NOTE: the type itself reports '{}'", reported);
                    TxtStandard.Text = Py.Fmt("{} size(s) defined - missing pipe sizes are created " +
                                              "HERE{}.", n, extra);
                }
                else if (reported.Length != 0)
                {
                    TxtStandard.Text = Py.Fmt("The type reports standard '{}' but the size settings " +
                                              "have no such standard - pick one above.", reported);
                }
                else
                {
                    TxtStandard.Text = "No conduit standards in this model - sizes can't be " +
                                       "created, diameters snap to what exists.";
                }
            }
            catch (Exception)
            {
                // the Python swallowed everything here - also the handlers that fire
                // during InitializeComponent, before the later controls exist
            }
        }

        private void on_type_changed(object sender, SelectionChangedEventArgs args)
        {
            FollowType();
            Sync();
        }

        private void on_std_changed(object sender, SelectionChangedEventArgs args)
        {
            Sync();
        }

        private void on_add_sizes_changed(object sender, RoutedEventArgs args)
        {
            Sync();
        }

        private void on_go(object sender, RoutedEventArgs args)
        {
            object nm = CmbType.SelectedItem;
            if (!Py.Truthy(nm))
            {
                StatusText.Text = "Pick a conduit type.";
                return;
            }
            bool add = ChkAddSizes.IsChecked == true;
            object std = CmbStandard.SelectedItem;
            if (add && !Py.Truthy(std))
            {
                StatusText.Text = "No conduit standard to create sizes " +
                                  "on - untick size creation or add a " +
                                  "standard in Electrical Settings.";
                return;
            }
            double? wall = null;
            if (add)
            {
                try
                {
                    wall = Py.Float(Py.Strip(TxtThickness.Text ?? ""));
                }
                catch (Exception)
                {
                    wall = null;
                }
                if (wall == null || wall.Value <= 0)
                {
                    StatusText.Text = "Conduit thickness must be a " +
                                      "positive number of mm.";
                    return;
                }
            }
            Result = new Choice { Type = (string)nm, Std = std as string, AddSizes = add, Wall = wall };
            Close();
        }

        private void on_cancel(object sender, RoutedEventArgs args)
        {
            Result = null;
            Close();
        }
    }
}
