using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.UI
{
    /// <summary>
    /// The sectioned Project Data dialog (port of ProjectDataWindow in
    /// lib/pymep_project_data_ui.py, XAML from lib/pymep_project_data.xaml),
    /// DATA-DRIVEN: one GroupBox per section (its include tick, Select...
    /// button + live count + optional hint), a Tick-EVERYTHING button and -
    /// for the import flavour - the update-or-skip choice for existing items
    /// and the notices box.
    ///
    /// autoLink (optional) ties two sections together with an auto-include
    /// tick INSIDE the 'to' section's box. Result is null (cancel) or the
    /// sections' picks, the auto tick and the clash choice.
    /// </summary>
    public partial class ProjectDataWindow : Window
    {
        public ProjectDataUi.DialogResult Result { get; private set; }

        private sealed class Sec
        {
            public string Key;
            public string Header;
            public List<(string group, string label, object payload)> Items;
            public List<(string group, string label, object payload)> Picked;
            public string Hint;
            public string PickTitle;
            public TextBlock CountLabel;
            public CheckBox Tick;
            public Button Button;
        }

        private readonly ProjectDataUi.AutoLink _autoLink;
        private CheckBox _autoBox;
        private readonly List<Sec> _sections = new List<Sec>();

        /// <param name="sectionsHeader">Taken, and unused, exactly as in the Python.</param>
        public ProjectDataWindow(string title, string info, string goLabel, IEnumerable<ProjectDataUi.SectionDef> sections,
                                 string sectionsHeader, bool showClash = false, ProjectDataUi.AutoLink autoLink = null,
                                 bool autoDefault = true, IList<string> notices = null,
                                 string noticesHeader = "Cannot import cleanly right now")
        {
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            Title = Brand.Text(title);
            TxtTitle.Text = Brand.Text(title);
            TxtInfo.Text = Brand.Text(info);
            BtnGo.Content = Brand.Text(goLabel);
            ProjectDataUi.ForceOnTop(this);
            if (showClash)
            {
                try
                {
                    GrpClash.Visibility = Visibility.Visible;
                }
                catch (Exception) { }
            }
            _autoLink = autoLink;
            _autoBox = null;
            foreach (ProjectDataUi.SectionDef s in sections)
            {
                var items = s.Items.ToList();
                _sections.Add(new Sec
                {
                    Key = s.Key,
                    Header = s.Header,
                    Items = items,
                    Picked = items.ToList(),
                    Hint = s.Hint,
                    PickTitle = !string.IsNullOrEmpty(s.PickTitle) ? s.PickTitle : ProjectDataUi.DefaultPickTitle(s.Header),
                });
            }
            BuildSections(autoDefault);
            BuildNotices(notices, noticesHeader);
            MergeAuto();
            Refresh();
        }

        // ------------------------------------------------------------------
        private void BuildSections(bool autoDefault)
        {
            var every = new Button();
            every.Content = "Tick EVERYTHING (all sections, all items)";
            every.Margin = new Thickness(0, 0, 0, 12);
            every.Padding = new Thickness(10, 4, 10, 4);
            every.HorizontalAlignment = HorizontalAlignment.Left;
            every.Click += on_everything;
            PnlSections.Children.Add(every);
            foreach (Sec sec in _sections)
            {
                var box = new GroupBox();
                box.Header = sec.Header;
                box.Margin = new Thickness(0, 0, 0, 12);
                box.Padding = new Thickness(10, 8, 10, 10);
                var body = new StackPanel();
                var tick = new CheckBox();
                tick.Content = "Include this section";
                tick.Margin = new Thickness(0, 2, 0, 8);
                tick.IsChecked = sec.Items.Count > 0;
                body.Children.Add(tick);
                var row = new StackPanel();
                row.Orientation = Orientation.Horizontal;
                var btn = new Button();
                btn.Content = "Select...";
                btn.MinWidth = 150;
                btn.Padding = new Thickness(10, 4, 10, 4);
                btn.Click += MakePickHandler(sec);
                btn.IsEnabled = sec.Items.Count > 0;
                var lbl = new TextBlock();
                lbl.Margin = new Thickness(12, 4, 0, 0);
                row.Children.Add(btn);
                row.Children.Add(lbl);
                body.Children.Add(row);
                if (sec.Items.Count == 0)
                    tick.IsEnabled = false;
                tick.Checked += MakeTickHandler(sec);
                tick.Unchecked += MakeTickHandler(sec);
                if (_autoLink != null && _autoLink.To == sec.Key)
                {
                    var auto = new CheckBox();
                    auto.Content = _autoLink.Text ?? "Automatically include referenced items";
                    auto.Margin = new Thickness(0, 8, 0, 0);
                    auto.IsChecked = autoDefault;
                    auto.Checked += on_auto;
                    auto.Unchecked += on_auto;
                    body.Children.Add(auto);
                    _autoBox = auto;
                }
                if (!string.IsNullOrEmpty(sec.Hint))
                {
                    var hint = new TextBlock();
                    hint.Text = sec.Hint;
                    hint.TextWrapping = TextWrapping.Wrap;
                    hint.FontSize = 11.0;
                    hint.Margin = new Thickness(0, 4, 0, 0);
                    try
                    {
                        hint.Foreground = Brushes.Gray;
                    }
                    catch (Exception) { }
                    body.Children.Add(hint);
                }
                box.Content = body;
                PnlSections.Children.Add(box);
                sec.CountLabel = lbl;
                sec.Tick = tick;
                sec.Button = btn;
            }
        }

        private RoutedEventHandler MakeTickHandler(Sec sec)
        {
            return (sender, args) =>
            {
                try
                {
                    // the Button is set once the section is built
                    sec.Button.IsEnabled = sec.Tick.IsChecked == true && sec.Items.Count > 0;
                }
                catch (Exception) { }
            };
        }

        /// <summary>
        /// One click = the whole file: every section on, every item picked.
        /// Auto-managed filters switch to manual so 'everything' really means
        /// everything.
        /// </summary>
        private void on_everything(object sender, RoutedEventArgs args)
        {
            if (_autoBox != null)
            {
                try
                {
                    _autoBox.IsChecked = false;
                }
                catch (Exception) { }
            }
            foreach (Sec sec in _sections)
            {
                sec.Picked = sec.Items.ToList();
                if (sec.Items.Count > 0)
                {
                    sec.Tick.IsChecked = true;
                    try
                    {
                        sec.Button.IsEnabled = true;
                    }
                    catch (Exception) { }
                }
            }
            Refresh();
        }

        private void BuildNotices(IList<string> notices, string header)
        {
            if (notices == null || notices.Count == 0) return;
            var box = new GroupBox();
            box.Header = ProjectDataUi.NoticesHeader(header, notices.Count);
            box.Margin = new Thickness(0, 0, 0, 12);
            box.Padding = new Thickness(10, 8, 10, 10);
            var body = new StackPanel();
            var (lines, more) = ProjectDataUi.NoticeLines(notices);
            foreach (string line in lines)
            {
                var tb = new TextBlock();
                tb.Text = line;
                tb.TextWrapping = TextWrapping.Wrap;
                tb.FontSize = 11.0;
                tb.Margin = new Thickness(0, 2, 0, 2);
                try
                {
                    tb.Foreground = Brushes.Firebrick;
                }
                catch (Exception) { }
                body.Children.Add(tb);
            }
            if (more != null)
            {
                var moreTb = new TextBlock();
                moreTb.Text = Brand.Text(more);
                moreTb.FontSize = 11.0;
                moreTb.Margin = new Thickness(0, 4, 0, 0);
                body.Children.Add(moreTb);
            }
            box.Content = body;
            PnlSections.Children.Add(box);
        }

        private RoutedEventHandler MakePickHandler(Sec sec)
        {
            return (sender, args) =>
            {
                var ordered = ProjectDataUi.PickOrder(sec.Items);
                var win = new PickListWindow(sec.PickTitle, ordered, sec.Picked.Select(p => p.label).ToList());
                win.ShowDialog();
                if (win.Result != null)
                {
                    sec.Picked = win.Result;
                    // the section tick FOLLOWS the pick: something picked
                    // ticks it on, an emptied pick unticks it - no nagging
                    sec.Tick.IsChecked = win.Result.Count > 0;
                    if (_autoLink != null && _autoLink.From == sec.Key)
                        MergeAuto();
                }
                Refresh();
            };
        }

        private Sec Section(string key)
        {
            foreach (Sec sec in _sections)
                if (sec.Key == key) return sec;
            return null;
        }

        // ------------------------------------------------------------------
        private bool AutoOn()
        {
            return _autoBox != null && _autoBox.IsChecked == true;
        }

        /// <summary>
        /// Auto tick ON: the 'to' section is DRIVEN - its pick becomes
        /// EXACTLY the items the picked 'from' items reference (0 templates =
        /// 0 filters, never 'all'), its Select button rests. Untick auto for
        /// manual control.
        /// </summary>
        private void MergeAuto()
        {
            ProjectDataUi.AutoLink link = _autoLink;
            if (link == null) return;
            Sec dst = Section(link.To);
            if (dst == null) return;
            if (!AutoOn())
            {
                try
                {
                    dst.Button.IsEnabled = dst.Tick.IsChecked == true && dst.Items.Count > 0;
                }
                catch (Exception) { }
                return;
            }
            Sec src = Section(link.From);
            dst.Picked = ProjectDataUi.AutoPick(src != null ? src.Picked : null, link.Refs, dst.Items);
            try
            {
                dst.Tick.IsChecked = dst.Picked.Count > 0;
                dst.Button.IsEnabled = false;
            }
            catch (Exception) { }
        }

        private void on_auto(object sender, RoutedEventArgs args)
        {
            MergeAuto();
            Refresh();
        }

        // ------------------------------------------------------------------
        private void Refresh()
        {
            string autoKey = AutoOn() && _autoLink != null ? _autoLink.To : null;
            foreach (Sec sec in _sections)
            {
                try
                {
                    sec.CountLabel.Text = ProjectDataUi.CountLabel(sec.Picked.Count, sec.Items.Count,
                                                                   autoKey != null && sec.Key == autoKey);
                }
                catch (Exception) { }
            }
        }

        private void on_go(object sender, RoutedEventArgs args)
        {
            // auto ON re-asserts itself right before collecting, so
            // templates can never leave without the filters they use
            MergeAuto();
            var outSecs = new Dictionary<string, ProjectDataUi.SectionResult>();
            bool anyOn = false;
            foreach (Sec sec in _sections)
            {
                bool on = sec.Tick.IsChecked == true;
                if (on && sec.Picked.Count == 0)
                {
                    // empty selection = the section is OFF - untick it
                    // quietly instead of nagging
                    sec.Tick.IsChecked = false;
                    on = false;
                }
                anyOn = anyOn || (on && sec.Picked.Count > 0);
                outSecs[sec.Key] = new ProjectDataUi.SectionResult
                {
                    On = on,
                    Picked = on ? sec.Picked.Select(p => p.payload).ToList() : new List<object>(),
                };
            }
            if (!anyOn)
            {
                StatusText.Text = ProjectDataUi.NOTHING_TICKED;
                return;
            }
            Result = new ProjectDataUi.DialogResult
            {
                Sections = outSecs,
                Auto = _autoBox != null && _autoBox.IsChecked == true,
                Clash = RadSkip.IsChecked == true ? "skip" : "update",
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
