using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using DCAccelerate.Core;

namespace DCAccelerate.Framework.Dialogs
{
    /// <summary>One row of the list picker.</summary>
    public sealed class ListRow : INotifyPropertyChanged
    {
        private bool _state;

        public ListRow(object item, string name, bool state)
        {
            Item = item;
            Name = name ?? "";
            _state = state;
        }

        public object Item { get; private set; }
        public string Name { get; private set; }

        /// <summary>Ticked (multi-select lists).</summary>
        public bool State
        {
            get { return _state; }
            set
            {
                if (_state == value) return;
                _state = value;
                PropertyChangedEventHandler h = PropertyChanged;
                if (h != null) h(this, new PropertyChangedEventArgs("State"));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public override string ToString() { return Name; }
    }

    /// <summary>
    /// The list picker behind Forms.SelectFromList: a search box that filters
    /// as you type, the list (with tick boxes when several may be chosen) and
    /// the Select button.
    /// </summary>
    public partial class SelectFromListWindow : Window
    {
        private readonly List<ListRow> _rows;
        private readonly bool _multiselect;
        private bool _inCheck;

        /// <summary>The chosen rows; null when the dialog was closed without choosing.</summary>
        public List<ListRow> Response { get; private set; }

        public SelectFromListWindow(IEnumerable<ListRow> rows, string title, string buttonName, bool multiselect, int width, int height)
        {
            InitializeComponent();
            Wpf.Setup(this);
            _rows = rows.ToList();
            _multiselect = multiselect;
            Title = Brand.Text(title ?? "User Input");
            Width = width;
            Height = height;
            if (!string.IsNullOrEmpty(buttonName)) select_b.Content = Brand.Text(buttonName);
            if (multiselect)
            {
                list_lb.SelectionMode = SelectionMode.Extended;
                list_lb.ItemTemplate = (DataTemplate)Resources["CheckItem"];
                checkboxbuttons_g.Visibility = Visibility.Visible;
            }
            else
            {
                list_lb.SelectionMode = SelectionMode.Single;
                list_lb.ItemTemplate = (DataTemplate)Resources["PlainItem"];
                checkboxbuttons_g.Visibility = Visibility.Collapsed;
            }
            ListOptions(null);
            Loaded += (s, e) => search_tb.Focus();
        }

        private IEnumerable<ListRow> Listed
        {
            get { return (list_lb.ItemsSource as IEnumerable<ListRow>) ?? Enumerable.Empty<ListRow>(); }
        }

        private void ListOptions(string filter)
        {
            if (!string.IsNullOrEmpty(filter))
            {
                checkall_b.Content = "Check";
                uncheckall_b.Content = "Uncheck";
                toggleall_b.Content = "Toggle";
                list_lb.ItemsSource = new ObservableCollection<ListRow>(Fuzzy.Filter(_rows, r => r.Name, filter));
            }
            else
            {
                checkall_b.Content = "Check All";
                uncheckall_b.Content = "Uncheck All";
                toggleall_b.Content = "Toggle All";
                list_lb.ItemsSource = new ObservableCollection<ListRow>(_rows);
            }
        }

        private void search_txt_changed(object sender, TextChangedEventArgs e)
        {
            clrsearch_b.Visibility = search_tb.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            ListOptions(search_tb.Text);
        }

        private void clear_search(object sender, RoutedEventArgs e)
        {
            search_tb.Text = " ";
            search_tb.Clear();
            search_tb.Focus();
        }

        private void check_all(object sender, RoutedEventArgs e) { SetListed(r => true); }
        private void uncheck_all(object sender, RoutedEventArgs e) { SetListed(r => false); }
        private void toggle_all(object sender, RoutedEventArgs e) { SetListed(r => !r.State); }

        /// <summary>
        /// Tick state for every listed row. Guarded, so the tick boxes'
        /// own Checked/Unchecked events (which copy a tick onto the other
        /// highlighted rows) stay quiet while the buttons do their work.
        /// </summary>
        private void SetListed(Func<ListRow, bool> state)
        {
            if (_inCheck) return;
            _inCheck = true;
            try
            {
                foreach (ListRow r in Listed.ToList()) r.State = state(r);
            }
            finally { _inCheck = false; }
        }

        // ticking one of several highlighted rows ticks them all
        private void check_selected(object sender, RoutedEventArgs e) { SetSelected(true); }
        private void uncheck_selected(object sender, RoutedEventArgs e) { SetSelected(false); }

        private void SetSelected(bool state)
        {
            if (_inCheck) return;
            _inCheck = true;
            try
            {
                foreach (ListRow r in list_lb.SelectedItems.OfType<ListRow>().ToList()) r.State = state;
            }
            finally { _inCheck = false; }
        }

        private void list_double_click(object sender, MouseButtonEventArgs e)
        {
            if (_multiselect) return;
            if (list_lb.SelectedItem != null) button_select(sender, null);
        }

        private void button_select(object sender, RoutedEventArgs e)
        {
            if (_multiselect)
            {
                var selected = new HashSet<ListRow>(list_lb.SelectedItems.OfType<ListRow>());
                Response = _rows.Where(r => r.State || selected.Contains(r)).ToList();
            }
            else
            {
                var row = list_lb.SelectedItem as ListRow;
                Response = row != null ? new List<ListRow> { row } : new List<ListRow>();
            }
            Close();
        }
    }

    /// <summary>The one-line text prompt behind Forms.AskForString.</summary>
    public partial class GetValueWindow : Window
    {
        /// <summary>The text entered; null when the dialog was closed without Select.</summary>
        public string Response { get; private set; }

        public GetValueWindow(string defaultValue, string prompt, string title)
        {
            InitializeComponent();
            Wpf.Setup(this);
            if (!string.IsNullOrEmpty(title)) Title = Brand.Text(title);
            stringPrompt.Text = Brand.Text(!string.IsNullOrEmpty(prompt) ? prompt : "Enter string:");
            stringValue_tb.Text = defaultValue ?? "";
            Loaded += (s, e) =>
            {
                stringValue_tb.Focus();
                stringValue_tb.SelectAll();
            };
        }

        private void select(object sender, RoutedEventArgs e)
        {
            Response = stringValue_tb.Text;
            Close();
        }
    }

    /// <summary>
    /// The option switcher behind Forms.CommandSwitch: one button per option;
    /// typing narrows them down and Enter takes the first one left.
    /// </summary>
    public partial class CommandSwitchWindow : Window
    {
        private readonly List<string> _options;

        /// <summary>The chosen option; null when dismissed.</summary>
        public string Response { get; private set; }

        public CommandSwitchWindow(IEnumerable<string> options, string message)
        {
            InitializeComponent();
            Wpf.Setup(this);
            _options = options.ToList();
            message_label.Text = Brand.Text(message ?? "Pick a command option:");
            Rebuild("");
            PreviewKeyDown += on_key;
            Loaded += (s, e) => search_tb.Focus();
            Deactivated += (s, e) => { };
        }

        private IEnumerable<string> Matches(string filter)
        {
            if (string.IsNullOrWhiteSpace(filter)) return _options;
            return Fuzzy.Filter(_options, o => o, filter);
        }

        private void Rebuild(string filter)
        {
            button_list.Children.Clear();
            foreach (string option in Matches(filter))
            {
                var b = new Button
                {
                    Content = option,
                    Margin = new Thickness(0, 4, 6, 0),
                    Style = (Style)FindResource("DcaFlatButton"),
                    Tag = option,
                };
                b.Click += (s, e) =>
                {
                    Response = (string)((Button)s).Tag;
                    Close();
                };
                button_list.Children.Add(b);
            }
        }

        private void search_txt_changed(object sender, TextChangedEventArgs e)
        {
            Rebuild(search_tb.Text);
        }

        private void on_key(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            string first = Matches(search_tb.Text).FirstOrDefault();
            if (first == null) return;
            Response = first;
            e.Handled = true;
            Close();
        }

        private void drag_window(object sender, MouseButtonEventArgs e)
        {
            try { if (e.ButtonState == MouseButtonState.Pressed && !(e.OriginalSource is TextBox)) DragMove(); }
            catch (Exception) { }
        }
    }

    /// <summary>The slim bar along the top of the Revit window behind Forms.ProgressBar.</summary>
    public partial class ProgressBarWindow : Window
    {
        public bool Cancelled { get; private set; }

        public ProgressBarWindow(bool cancellable)
        {
            InitializeComponent();
            Wpf.Setup(this, handleEsc: false);
            cancel_b.Visibility = cancellable ? Visibility.Visible : Visibility.Collapsed;
            SourceInitialized += (s, e) => Place();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        /// <summary>Lay the bar along the top edge of the Revit window (inside the screen's work area).</summary>
        private void Place()
        {
            try
            {
                IntPtr revit = Session.MainWindowHandle;
                RECT r;
                if (revit == IntPtr.Zero || !GetWindowRect(revit, out r)) return;
                System.Drawing.Rectangle work = System.Windows.Forms.Screen.FromHandle(revit).WorkingArea;
                int left = Math.Max(r.Left, work.Left);
                int top = Math.Max(r.Top, work.Top);
                int right = Math.Min(r.Right, work.Right);
                double scale = 1.0;
                PresentationSource src = PresentationSource.FromVisual(this);
                if (src != null && src.CompositionTarget != null) scale = src.CompositionTarget.TransformToDevice.M11;
                IntPtr me = new WindowInteropHelper(this).Handle;
                const uint SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;
                SetWindowPos(me, IntPtr.Zero, left, top, Math.Max(200, right - left), (int)Math.Round(32 * scale), SWP_NOZORDER | SWP_NOACTIVATE);
            }
            catch (Exception) { }
        }

        public void SetProgress(string text, double fraction, bool indeterminate)
        {
            pbar_text.Text = text ?? "";
            double f = indeterminate ? 1.0 : Math.Max(0.0, Math.Min(1.0, fraction));
            pbar_fill.Width = Math.Max(0.0, ActualWidth * f);
        }

        private void clicked_cancel(object sender, RoutedEventArgs e)
        {
            cancel_b.Content = "Cancelling...";
            Cancelled = true;
        }
    }
}
