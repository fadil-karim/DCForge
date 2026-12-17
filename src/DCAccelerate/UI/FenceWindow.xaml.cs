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
    /// The Place New Fence dialog (port of FenceWindow in
    /// 03_Fencing.panel/01_PlaceNewFence.pushbutton/script.py, XAML
    /// lib/pymep_fence.xaml): configuration + justification; the config
    /// carries the post and foundation families, spacing, endpoints and
    /// rotation.
    /// </summary>
    public partial class FenceWindow : Window
    {
        private readonly IDictionary<string, object> _settings;

        /// <summary>The dialog's result dict (the Python's self.result); null = cancelled.</summary>
        public JObj Result { get; private set; }

        public FenceWindow(IDictionary<string, object> settings, string infoText)
        {
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            _settings = settings;
            TxtInfo.Text = infoText;
            object just = Py.Get(settings, Fence.SETTINGS_JUSTIFY, (object)Fence.JUSTIFY_START);
            if (Equals(just, Fence.JUSTIFY_CENTRE))
                RadJustCentre.IsChecked = true;
            else if (Equals(just, Fence.JUSTIFY_END))
                RadJustEnd.IsChecked = true;
            else
                RadJustStart.IsChecked = true;
            FillConfigs(Py.Get(settings, Fence.SETTINGS_LAST));
        }

        private void FillConfigs(object want)
        {
            JObj cfgs = Fence.GetConfigs(_settings);
            CmbConfig.Items.Clear();
            List<string> names = PlaceNewFenceLogic.ConfigNames(cfgs);
            foreach (string n in names) CmbConfig.Items.Add(n);
            CmbConfig.SelectedIndex = PlaceNewFenceLogic.PickIndex(names, cfgs, want);
        }

        /// <summary>str(self.CmbConfig.SelectedItem or "")</summary>
        private string SelectedName()
        {
            object item = CmbConfig.SelectedItem;
            return item == null ? "" : Py.Str(item);
        }

        private void on_config_pick(object sender, SelectionChangedEventArgs args)
        {
            if (_settings == null || TxtCfgSummary == null || StatusText == null) return;   // still loading
            try
            {
                object cfgObj = Py.Get(Fence.GetConfigs(_settings), SelectedName());
                if (cfgObj == null) return;
                TxtCfgSummary.Text = PlaceNewFenceLogic.ConfigSummary((JObj)cfgObj);
                StatusText.Text = "";
            }
            catch (Exception) { }
        }

        private string Justify()
        {
            if (RadJustCentre.IsChecked == true) return Fence.JUSTIFY_CENTRE;
            if (RadJustEnd.IsChecked == true) return Fence.JUSTIFY_END;
            return Fence.JUSTIFY_START;
        }

        private void on_go(object sender, RoutedEventArgs args)
        {
            if (_settings == null) return;   // still loading
            object cfgObj = Py.Get(Fence.GetConfigs(_settings), SelectedName());
            if (cfgObj == null)
            {
                StatusText.Text = PlaceNewFenceLogic.PICK_CONFIG;
                return;
            }
            var cfg = (JObj)cfgObj;
            if (!Fence.PlacesSomething(cfg))
            {
                StatusText.Text = PlaceNewFenceLogic.PLACES_NOTHING;
                return;
            }
            Result = PlaceNewFenceLogic.DialogResult(cfg, Justify(), SelectedName());
            Close();
        }

        private void on_cancel(object sender, RoutedEventArgs args)
        {
            Result = null;
            Close();
        }
    }
}
