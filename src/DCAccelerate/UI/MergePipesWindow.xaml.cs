using System;
using System.Collections.Generic;
using System.Windows;
using DCAccelerate.Core;
using DCAccelerate.Framework;

namespace DCAccelerate.UI
{
    /// <summary>
    /// The Merge Pipes settings window (MergeWindow of
    /// 02_MergePipes.pushbutton/script.py, XAML pymep_merge_pipes.xaml):
    /// slope 1:n + which end's level stays as is + the merged pipe's workset.
    /// Modal after a pre-selection; MODELESS and parked just under the ribbon
    /// while pick mode runs, so the settings sit next to Finish / Cancel.
    /// </summary>
    public partial class MergePipesWindow : Window
    {
        /// <summary>The dialog's values: {"slope", "keep", "workset"}.</summary>
        public sealed class Values
        {
            /// <summary>The n of 1:n, or null when re-grading is off.</summary>
            public double? Slope { get; set; }
            /// <summary>"top" or "bottom".</summary>
            public string Keep { get; set; }
            /// <summary>The workset entry picked (WS_ACTIVE, WS_KEEP or a workset name).</summary>
            public string Workset { get; set; }
        }

        private readonly string _wsActive;

        /// <summary>The values Merge was clicked with; null when cancelled.</summary>
        public Values Result { get; private set; }

        /// <param name="infoText">the line under the heading</param>
        /// <param name="settings">the pyMEP settings (merge_* keys are read)</param>
        /// <param name="wsNames">the user worksets, as workset_options gives them</param>
        /// <param name="wsActive">the "(my active workset)" entry</param>
        /// <param name="wsKeep">the "(keep from the merged pipes)" entry</param>
        /// <param name="modeless">parked under the ribbon, without its own buttons</param>
        public MergePipesWindow(string infoText, JObj settings, IList<string> wsNames,
                                string wsActive, string wsKeep, bool modeless = false)
        {
            InitializeComponent();
            Wpf.Setup(this);
            _wsActive = wsActive;
            Result = null;
            TxtInfo.Text = Brand.Text(infoText);
            ChkSlope.IsChecked = Py.Truthy(settings.Get("merge_slope_on", true));
            TxtSlope.Text = Py.Fmt("{:g}", Py.Float(settings.Get("merge_slope", 150.0)));
            if (Equals(settings.Get("merge_keep_end", "bottom"), "top"))
                RadTop.IsChecked = true;
            else
                RadBottom.IsChecked = true;
            CmbWorkset.Items.Clear();
            CmbWorkset.Items.Add(wsActive);
            CmbWorkset.Items.Add(wsKeep);
            foreach (string w in wsNames)
                CmbWorkset.Items.Add(w);
            CmbWorkset.SelectedIndex = 0;
            object stored = settings.Get("merge_workset");
            object wantWs = Py.Truthy(stored) ? stored : wsActive;
            for (int i = 0; i < CmbWorkset.Items.Count; i++)
            {
                if (Equals(Py.Str(CmbWorkset.Items[i]), wantWs))
                {
                    CmbWorkset.SelectedIndex = i;
                    break;
                }
            }
            on_slope(null, null);
            if (modeless)
            {
                // park it top-centre, under the ribbon, above Revit; the
                // options bar's Finish/Cancel drive the flow, so the
                // window's own buttons go away
                try
                {
                    WindowStartupLocation = WindowStartupLocation.Manual;
                    Left = (SystemParameters.PrimaryScreenWidth - Width) / 2.0;
                    Top = 150.0;
                    Topmost = true;
                    BtnMerge.Visibility = Visibility.Collapsed;
                    BtnCancel.Visibility = Visibility.Collapsed;
                }
                catch (Exception) { }
            }
        }

        /// <summary>
        /// The dialog's current values, or null when the slope text is not a
        /// positive number.
        /// </summary>
        public Values ReadValues()
        {
            double? slope = null;
            if (ChkSlope.IsChecked == true)
            {
                double v;
                if (!Py.TryFloat(TxtSlope.Text, out v))
                    return null;
                if (v <= 0)
                    return null;
                slope = v;
            }
            object sel = CmbWorkset.SelectedItem;
            return new Values
            {
                Slope = slope,
                Keep = RadTop.IsChecked == true ? "top" : "bottom",
                Workset = Py.Str(Py.Truthy(sel) ? sel : _wsActive),
            };
        }

        private void on_slope(object sender, RoutedEventArgs args)
        {
            try
            {
                bool on = ChkSlope.IsChecked == true;
                TxtSlope.IsEnabled = on;
                RadTop.IsEnabled = on;
                RadBottom.IsEnabled = on;
            }
            catch (Exception) { }
        }

        private void on_merge(object sender, RoutedEventArgs args)
        {
            Values v = ReadValues();
            if (v == null)
            {
                StatusText.Text = Brand.Text("The slope must be a positive " +
                                             "number (the n of 1:n).");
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
