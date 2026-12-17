using System.Collections;
using System.Collections.Generic;
using System.Windows;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.UI
{
    /// <summary>
    /// The layer-classification grid of Project Setup (port of the ClassWindow
    /// class in ProjectSetup.pushbutton/script.py, XAML from assign_grid.xaml):
    /// one row per layer, classifications pre-filled automatically from the
    /// layer names, overridable per row before OK.
    /// </summary>
    public partial class AssignGridWindow : Window
    {
        /// <summary>[(layer, classification), ...] after OK; null when the window was cancelled or closed.</summary>
        public List<(string layer, string cls)> Result { get; private set; }

        public AssignGridWindow(IEnumerable<string> layers)
        {
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            CmbValue.Items.Clear();
            foreach (string c in ProjectSetupLib.PIPE_CLASSIFICATIONS)
                CmbValue.Items.Add(c);
            CmbValue.SelectedIndex = 0;
            // Hashtable rows, as in the Python: the XAML binds {Binding [layer]} / [value]
            var items = new ArrayList();
            foreach (string lay in layers)
            {
                var row = new Hashtable();
                row["layer"] = lay;
                row["value"] = ProjectSetupLib.ClassifyLayer(lay);
                items.Add(row);
            }
            LstRows.ItemsSource = items;
        }

        private void on_assign(object sender, RoutedEventArgs args)
        {
            object pick = CmbValue.SelectedItem;
            if (pick == null)
                return;
            foreach (Hashtable row in LstRows.SelectedItems)
                row["value"] = Py.Str(pick);
            LstRows.Items.Refresh();
        }

        private void on_ok(object sender, RoutedEventArgs args)
        {
            var result = new List<(string layer, string cls)>();
            foreach (Hashtable row in LstRows.ItemsSource)
                result.Add((Py.Str(row["layer"]), Py.Str(row["value"])));
            Result = result;
            Close();
        }

        private void on_cancel(object sender, RoutedEventArgs args)
        {
            Close();
        }
    }
}
