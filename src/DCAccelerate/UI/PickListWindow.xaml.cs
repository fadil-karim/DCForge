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
    /// Grouped multi-select picker whose tick state lives OUTSIDE the list:
    /// switching the group filter or typing in the search box only changes
    /// what is VISIBLE - ticks made in any group survive until OK / Cancel
    /// (port of PickListWindow in lib/pymep_project_data_ui.py, XAML from
    /// lib/pymep_pick_list.xaml). items: [(group, label, payload)];
    /// checkedLabels seeds the ticks (null = all). Result: the picked items in
    /// the input order, or null on cancel.
    /// </summary>
    public partial class PickListWindow : Window
    {
        public List<(string group, string label, object payload)> Result { get; private set; }

        private readonly List<(string group, string label, object payload)> _items;
        private readonly List<bool> _state;
        private List<(CheckBox box, int index)> _boxes = new List<(CheckBox box, int index)>();   // currently visible

        public PickListWindow(string title, IEnumerable<(string group, string label, object payload)> items,
                              IEnumerable<string> checkedLabels = null)
        {
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            Title = Brand.Text(title);
            TxtTitle.Text = Brand.Text(title);
            ProjectDataUi.ForceOnTop(this);
            _items = items.ToList();
            _state = ProjectDataUi.InitialTicks(_items, checkedLabels);
            List<string> groups = ProjectDataUi.Groups(_items);
            CmbGroup.Items.Clear();
            foreach (string entry in ProjectDataUi.GroupEntries(_items))
                CmbGroup.Items.Add(entry);
            CmbGroup.SelectedIndex = 0;      // on_group rebuilds once here already, as in the Python
            try
            {
                if (groups.Count == 0)
                    CmbGroup.Visibility = Visibility.Collapsed;
            }
            catch (Exception) { }
            Rebuild();
        }

        // ------------------------------------------------------------------
        private string CurrentGroup()
        {
            int idx = CmbGroup.SelectedIndex;
            if (idx <= 0) return null;
            string label = Py.Str(CmbGroup.Items[idx]);
            return ProjectDataUi.GroupOfEntry(label);
        }

        private List<int> VisibleIndexes()
        {
            string group = CurrentGroup();
            string text = "";
            try
            {
                text = TxtSearch.Text ?? "";
            }
            catch (Exception) { }
            return ProjectDataUi.VisibleIndexes(_items, group, text);
        }

        private void Rebuild()
        {
            if (_items == null || _state == null || PnlItems == null) return;   // handlers firing while the XAML loads
            PnlItems.Children.Clear();
            _boxes = new List<(CheckBox box, int index)>();
            foreach (int i in VisibleIndexes())
            {
                string label = _items[i].label;
                var cb = new CheckBox();
                cb.Content = label;
                cb.IsChecked = _state[i];
                cb.Margin = new Thickness(0, 3, 0, 3);
                cb.Checked += OnBox;
                cb.Unchecked += OnBox;
                cb.Tag = i;
                PnlItems.Children.Add(cb);
                _boxes.Add((cb, i));
            }
            RefreshCount();
        }

        private void OnBox(object sender, RoutedEventArgs args)
        {
            try
            {
                var cb = (CheckBox)sender;
                _state[(int)cb.Tag] = cb.IsChecked == true;
            }
            catch (Exception) { }
            RefreshCount();
        }

        private void RefreshCount()
        {
            try
            {
                TxtCount.Text = ProjectDataUi.TickedText(_state);
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------------
        private void on_group(object sender, SelectionChangedEventArgs args)
        {
            Rebuild();
        }

        private void on_search(object sender, TextChangedEventArgs args)
        {
            Rebuild();
        }

        private void on_all(object sender, RoutedEventArgs args)
        {
            foreach (var (cb, _) in _boxes)
                cb.IsChecked = true;          // handler updates state
        }

        private void on_none(object sender, RoutedEventArgs args)
        {
            foreach (var (cb, _) in _boxes)
                cb.IsChecked = false;
        }

        private void on_ok(object sender, RoutedEventArgs args)
        {
            var res = new List<(string group, string label, object payload)>();
            for (int i = 0; i < _items.Count; i++)
                if (_state[i]) res.Add(_items[i]);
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
