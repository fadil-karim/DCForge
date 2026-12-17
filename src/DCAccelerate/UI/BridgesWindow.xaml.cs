using System;
using System.Collections.Generic;
using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.UI
{
    /// <summary>
    /// The Bridges list dialog (port of the BridgeListWindow class of
    /// lib/pymep_bridge_dialog.py over lib/pymep_bridges.xaml), shared by
    /// Bridge Builder, Update Bridges and Delete Bridges: a grid of the bridges
    /// tracked in the model with their posts, member count, last build and
    /// whether their posts have moved.
    ///
    /// mode "edit": pick a bridge to edit or delete, or ask for a new one;
    /// mode "update": tick the bridges to update;
    /// mode "delete": tick the bridges to delete or forget.
    /// </summary>
    public partial class BridgesWindow : Window
    {
        private readonly string _mode;
        private readonly DataTable _table;

        /// <summary>self.result: null when cancelled.</summary>
        public BridgeDialog.Choice Result { get; private set; }

        public BridgesWindow(IList<BridgeRevit.BridgeRow> rows, string mode, string intro, string hint)
        {
            InitializeComponent();
            Wpf.Setup(this);
            _mode = mode;
            Result = null;
            var table = new DataTable("bridges");
            table.Columns.Add("Pick", typeof(bool));
            table.Columns.Add("Name", typeof(string));
            table.Columns.Add("Posts", typeof(string));
            table.Columns.Add("Members", typeof(int));
            table.Columns.Add("Updated", typeof(string));
            table.Columns.Add("Status", typeof(string));
            foreach (BridgeRevit.BridgeRow r in rows)
            {
                DataRow row = table.NewRow();
                row["Pick"] = r.Checked;
                row["Name"] = Py.Fmt("{0}", r.Name ?? "");
                row["Posts"] = Py.Fmt("{0}", r.Posts ?? "");
                row["Members"] = r.Members;
                row["Updated"] = Py.Fmt("{0}", r.Updated);     // a stored null shows "None", as u"{0}".format(None)
                // the status can name the product ("layout updated in pyMEP")
                row["Status"] = Brand.Text(Py.Fmt("{0}", r.Status ?? ""));
                table.Rows.Add(row);
            }
            _table = table;
            GridBridges.ItemsSource = table.DefaultView;
            TxtIntro.Text = Brand.Text(intro);
            TxtHint.Text = Brand.Text(hint);
            bool edit = mode == "edit";
            bool delete = mode == "delete";

            Title = Brand.Text(mode == "edit" ? "Bridge Builder" : mode == "update" ? "Update Bridges" : "Delete Bridges");
            ColPick.Visibility = Show(!edit);
            BtnNew.Visibility = Show(edit);
            BtnEdit.Visibility = Show(edit);
            BtnDelete.Visibility = Show(edit);
            BtnUpdate.Visibility = Show(mode == "update");
            BtnForget.Visibility = Show(delete);
            BtnDeleteTicked.Visibility = Show(delete);
            (mode == "edit" ? BtnEdit : mode == "update" ? BtnUpdate : BtnDeleteTicked).IsDefault = true;
            if (rows.Count > 0 && edit)
                GridBridges.SelectedIndex = 0;
        }

        private static Visibility Show(bool on)
        {
            return on ? Visibility.Visible : Visibility.Collapsed;
        }

        private string SelectedName()
        {
            object item = GridBridges.SelectedItem;
            if (item == null)
                return null;
            try
            {
                return Py.Fmt("{0}", ((DataRowView)item)["Name"]);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private void on_new(object sender, RoutedEventArgs args)
        {
            Result = new BridgeDialog.Choice("new", null, null);
            Close();
        }

        private void on_edit(object sender, RoutedEventArgs args)
        {
            string name = SelectedName();
            if (name == null)
            {
                Forms.Alert("Pick a bridge in the list first, or build a new one.");
                return;
            }
            Result = new BridgeDialog.Choice("edit", name, null);
            Close();
        }

        private void on_row_double_click(object sender, MouseButtonEventArgs args)
        {
            if (_mode == "edit")
                on_edit(sender, args);
        }

        private List<string> Ticked()
        {
            var names = new List<string>();
            foreach (DataRow row in _table.Rows)
            {
                if ((bool)row["Pick"])
                    names.Add(Py.Fmt("{0}", row["Name"]));
            }
            return names;
        }

        private void on_update(object sender, RoutedEventArgs args)
        {
            List<string> names = Ticked();
            if (names.Count == 0)
            {
                Forms.Alert("Tick at least one bridge to update.");
                return;
            }
            Result = new BridgeDialog.Choice("update", null, names);
            Close();
        }

        private void on_delete_one(object sender, RoutedEventArgs args)
        {
            string name = SelectedName();
            if (name == null)
            {
                Forms.Alert("Pick a bridge in the list first.");
                return;
            }
            Result = new BridgeDialog.Choice("delete", null, new List<string> { name });
            Close();
        }

        private void on_delete_ticked(object sender, RoutedEventArgs args)
        {
            List<string> names = Ticked();
            if (names.Count == 0)
            {
                Forms.Alert("Tick at least one bridge to delete.");
                return;
            }
            Result = new BridgeDialog.Choice("delete", null, names);
            Close();
        }

        private void on_forget(object sender, RoutedEventArgs args)
        {
            List<string> names = Ticked();
            if (names.Count == 0)
            {
                Forms.Alert("Tick at least one bridge to forget.");
                return;
            }
            Result = new BridgeDialog.Choice("forget", null, names);
            Close();
        }

        private void on_cancel(object sender, RoutedEventArgs args)
        {
            Result = null;
            Close();
        }
    }
}
