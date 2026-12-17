using System;
using System.Windows;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.UI
{
    /// <summary>
    /// The Connect Fixtures dialog (port of the ConnectWindow class in
    /// 02_Modelling.panel/03_ConnectFixtures.pushbutton/script.py, XAML
    /// lib/pymep_connect_fixtures.xaml). The script's module globals it read
    /// (fixture count, main name and size, the defaults and the main's
    /// current gradient) are handed in.
    /// </summary>
    public partial class ConnectFixturesWindow : Window
    {
        /// <summary>self.result: null when cancelled / closed.</summary>
        public ConnectFixturesLogic.Inputs Result { get; private set; }

        public ConnectFixturesWindow(int fixtureCount, string mainName, double mainDiaFt, double defDia,
                                     double defSlope, double defInvert, double? curGrad)
        {
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            TxtInfo.Text = ConnectFixturesLogic.InfoText(fixtureCount, mainName, mainDiaFt);
            TxtDia.Text = ConnectFixturesLogic.DiaText(defDia);
            TxtSlope.Text = ConnectFixturesLogic.SlopeText(defSlope);
            TxtInvert.Text = ConnectFixturesLogic.InvertText(defInvert);
            (string slope, string hint) = ConnectFixturesLogic.MainSlopeTexts(curGrad, defSlope);
            TxtMainSlope.Text = slope;
            TxtMainHint.Text = hint;
        }

        private void on_auto(object sender, RoutedEventArgs args)
        {
            try
            {
                // not IsChecked: an indeterminate (None) box counts as unticked
                TxtInvert.IsEnabled = ChkAuto.IsChecked != true;
            }
            catch (Exception) { }      // also covers the fields not existing yet during InitializeComponent
        }

        private void on_regrade(object sender, RoutedEventArgs args)
        {
            try
            {
                TxtMainSlope.IsEnabled = ChkRegrade.IsChecked == true;
            }
            catch (Exception) { }
        }

        private void on_connect(object sender, RoutedEventArgs args)
        {
            string error;
            ConnectFixturesLogic.Inputs res = ConnectFixturesLogic.Validate(
                TxtDia.Text, TxtSlope.Text, ChkRegrade.IsChecked == true, TxtMainSlope.Text,
                ChkAuto.IsChecked == true, TxtInvert.Text, out error);
            if (res == null)
            {
                StatusText.Text = error;
                return;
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
