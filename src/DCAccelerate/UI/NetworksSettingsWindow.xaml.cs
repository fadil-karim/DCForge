using System.IO;
using System.Windows;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.UI
{
    /// <summary>
    /// Network Settings dialog (pymep_networks_settings.xaml, driven by
    /// 02_NetworkSettings.pushbutton/script.py): the filter word, the edits
    /// folder and the confirm-before-apply switch. <see cref="Result"/> holds
    /// the keys to save after OK; null after Cancel / close.
    /// </summary>
    public partial class NetworksSettingsWindow : Window
    {
        /// <summary>{networks_filter, networks_edits_folder, networks_confirm_apply} after OK, else null.</summary>
        public JObj Result { get; private set; }

        public NetworksSettingsWindow(string filt, string folder, bool confirm)
        {
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            TxtFilter.Text = filt;
            TxtEditsDir.Text = folder;
            ChkConfirm.IsChecked = confirm;
        }

        private void on_ok(object sender, RoutedEventArgs args)
        {
            string f = Py.Strip(TxtFilter.Text);
            if (f.Length == 0)
                f = DrainageNetworks.FILTER_DEFAULT;
            string d = Py.Strip(TxtEditsDir.Text);
            if (d.Length > 0 && !Directory.Exists(d))
            {
                Forms.Alert(Py.Fmt("The edits folder doesn't exist:\n\n{}\n\n" +
                                   "Fix the path or leave it blank for " +
                                   "Downloads.", d));
                return;
            }
            Result = new JObj
            {
                { "networks_filter", f },
                { "networks_edits_folder", d },
                { "networks_confirm_apply", ChkConfirm.IsChecked == true },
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
