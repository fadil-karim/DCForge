using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using ElementId = Autodesk.Revit.DB.ElementId;
using Document = Autodesk.Revit.DB.Document;
using Autodesk.Revit.UI;
using DCAccelerate.Core;
using DCAccelerate.Lib;

namespace DCAccelerate.Framework
{
    /// <summary>
    /// pyRevit's output window, as the tools use it: print_md, print_table,
    /// linkify, update_progress, self_destruct, hide / show / close.
    ///
    /// One window per command run (Script.GetOutput()); titled with the
    /// command's name; it appears with the first print and stays open after
    /// the command ends.
    /// </summary>
    public sealed class Output
    {
        private const string SelectScheme = "dca-select:";
        private const string ShowScheme = "dca-show:";

        private readonly string _title;
        private OutputWindow _window;
        private bool _hidden;
        private DateTime _lastPump = DateTime.MinValue;

        internal Output(string title)
        {
            _title = string.IsNullOrEmpty(title) ? Brand.Name : title;
        }

        private OutputWindow Window
        {
            get
            {
                if (_window == null || _window.IsClosed) _window = new OutputWindow(Brand.Text(_title));
                return _window;
            }
        }

        private void Reveal(bool force)
        {
            OutputWindow w = Window;
            if (force) _hidden = false;
            if (_hidden) return;
            if (!w.IsVisible)
            {
                try { w.Show(); } catch (Exception) { }
            }
        }

        private void Pump(bool always = false)
        {
            if (_window == null || !_window.IsVisible) return;
            DateTime now = DateTime.UtcNow;
            if (!always && (now - _lastPump).TotalMilliseconds < 40) return;
            _lastPump = now;
            _window.ScrollToEnd();
            Wpf.DoEvents();
        }

        // -----------------------------------------------------------------
        // printing
        // -----------------------------------------------------------------

        /// <summary>output.print_md(text)</summary>
        public void PrintMd(string md)
        {
            try
            {
                Window.Append(MdRender.Blocks(Markdown.Parse(Brand.Text(md ?? "")), OnLink));
                Reveal(false);
                Pump();
            }
            catch (Exception) { }
        }

        /// <summary>
        /// output.print_table(table_data, columns, formats, title): a "###"
        /// title line, then the table. A format is a str.format pattern for
        /// its column ("{:.2f}"); cells may hold Markdown and Linkify() links.
        /// </summary>
        public void PrintTable(IEnumerable<IEnumerable<object>> tableData, IList<string> columns = null,
                               IList<string> formats = null, string title = "")
        {
            try
            {
                List<List<object>> rows = (tableData ?? Enumerable.Empty<IEnumerable<object>>())
                    .Select(r => (r ?? Enumerable.Empty<object>()).ToList()).ToList();
                int maxCol = rows.Count > 0 ? rows.Max(r => r.Count) : 0;
                if (columns != null) maxCol = Math.Max(maxCol, columns.Count);

                var table = new MdTable();
                for (int c = 0; c < maxCol; c++)
                {
                    table.Align.Add("left");
                    string head = columns != null && c < columns.Count ? columns[c] ?? "" : "";
                    table.Header.Add(Markdown.ParseInline(Brand.Text(head)));
                }
                foreach (List<object> row in rows)
                {
                    var cells = new List<List<MdInline>>();
                    for (int c = 0; c < maxCol; c++)
                    {
                        object value = c < row.Count ? row[c] : "";
                        string fmt = formats != null && c < formats.Count ? formats[c] : null;
                        string text = !string.IsNullOrEmpty(fmt) ? Py.Fmt(fmt, value) : Py.Str(value);
                        cells.Add(Markdown.ParseInline(text));
                    }
                    table.Rows.Add(cells);
                }

                var blocks = new List<MdBlock>();
                blocks.Add(new MdHeading { Level = 3, Inlines = Markdown.ParseInline(Brand.Text(title ?? "")) });
                blocks.Add(table);
                if (columns == null || columns.Count == 0) table.Header.Clear();
                Window.Append(MdRender.Blocks(blocks, OnLink));
                Reveal(false);
                Pump();
            }
            catch (Exception) { }
        }

        /// <summary>
        /// output.linkify(element_id): text to drop into a print_md line or a
        /// table cell - shown as the id; a click selects the element.
        /// </summary>
        public string Linkify(ElementId id, string title = null)
        {
            if (id == null) return "";
            return Linkify(new[] { id }, title);
        }

        /// <summary>output.linkify([ids]): one link that selects all of them.</summary>
        public string Linkify(IEnumerable<ElementId> ids, string title = null)
        {
            List<long> values = (ids ?? Enumerable.Empty<ElementId>()).Where(i => i != null).Select(RevitUtil.IdValue).ToList();
            if (values.Count == 0) return "";
            string joined = string.Join(",", values.Select(v => v.ToString(Py.Inv)));
            string text = title ?? string.Join(", ", values.Select(v => v.ToString(Py.Inv)));
            // square brackets and backslashes would end the link text early
            text = text.Replace("\\", "\\\\").Replace("[", "\\[").Replace("]", "\\]");
            return "[" + text + "](" + SelectScheme + joined + ")";
        }

        private static void OnLink(string href)
        {
            if (string.IsNullOrEmpty(href)) return;
            bool show = href.StartsWith(ShowScheme, StringComparison.Ordinal);
            if (show || href.StartsWith(SelectScheme, StringComparison.Ordinal))
            {
                string list = href.Substring(href.IndexOf(':') + 1);
                var ids = new List<long>();
                foreach (string part in list.Split(','))
                {
                    long v;
                    if (long.TryParse(part.Trim(), System.Globalization.NumberStyles.Integer, Py.Inv, out v)) ids.Add(v);
                }
                ElementSelector.Request(ids, show);
                return;
            }
            Shell.Open(href);
        }

        /// <summary>An unhandled error: shown in red with its stack, and the window comes up even when hidden.</summary>
        public void ReportError(Exception ex)
        {
            try
            {
                Window.Append(MdRender.Error(Brand.Text(_title), ex));
                Reveal(true);
                Pump(true);
            }
            catch (Exception) { }
        }

        // -----------------------------------------------------------------
        // window control
        // -----------------------------------------------------------------

        /// <summary>output.update_progress(cur_value, max_value): the thin bar under the title.</summary>
        public void UpdateProgress(double curValue, double maxValue)
        {
            try
            {
                Window.SetProgress(maxValue > 0 ? curValue / maxValue : 0.0);
                Pump(true);
            }
            catch (Exception) { }
        }

        /// <summary>output.self_destruct(seconds): close the window that many seconds from now.</summary>
        public void SelfDestruct(int seconds)
        {
            try { Window.CloseAfter(seconds); } catch (Exception) { }
        }

        /// <summary>output.hide(): keep the window off screen (what is printed is still collected).</summary>
        public void Hide()
        {
            _hidden = true;
            try { if (_window != null && _window.IsVisible) _window.Hide(); } catch (Exception) { }
        }

        /// <summary>output.show(): bring the window (back) up.</summary>
        public void Show()
        {
            try { Reveal(true); Pump(true); } catch (Exception) { }
        }

        /// <summary>output.close()</summary>
        public void Close()
        {
            try { if (_window != null) _window.Close(); } catch (Exception) { }
            _window = null;
        }

        /// <summary>output.set_title(text)</summary>
        public void SetTitle(string title)
        {
            try { Window.SetTitle(Brand.Text(title ?? "")); } catch (Exception) { }
        }
    }

    /// <summary>Selecting elements from a link click: done inside a Revit external event.</summary>
    internal sealed class ElementSelector : IExternalEventHandler
    {
        private static ElementSelector _handler;
        private static ExternalEvent _event;
        private List<long> _ids = new List<long>();
        private bool _show;

        /// <summary>Create the external event. Has to run inside a Revit API call (a command, startup).</summary>
        internal static void Prepare()
        {
            if (_event != null) return;
            try
            {
                _handler = new ElementSelector();
                _event = ExternalEvent.Create(_handler);
            }
            catch (Exception) { _event = null; }
        }

        internal static void Request(List<long> ids, bool show)
        {
            if (_event == null || _handler == null || ids == null || ids.Count == 0) return;
            _handler._ids = ids;
            _handler._show = show;
            try { _event.Raise(); } catch (Exception) { }
        }

        public void Execute(UIApplication app)
        {
            try
            {
                UIDocument uidoc = app.ActiveUIDocument;
                if (uidoc == null) return;
                Document doc = uidoc.Document;
                List<ElementId> ids = _ids.Select(v => RevitUtil.MakeId(v)).Where(id => doc.GetElement(id) != null).ToList();
                if (ids.Count == 0) return;
                uidoc.Selection.SetElementIds(ids);
                if (_show) uidoc.ShowElements(ids);
            }
            catch (Exception) { }
        }

        public string GetName() { return Brand.Name + " select elements"; }
    }

    /// <summary>The output window itself: a dark caption bar over a scrolling document.</summary>
    public partial class OutputWindow : Window
    {
        private DispatcherTimer _timer;
        private bool _scrollQueued;

        public bool IsClosed { get; private set; }

        public OutputWindow(string title)
        {
            InitializeComponent();
            Wpf.Setup(this, handleEsc: false, track: false);     // stays open after its command ends
            SetTitle(title);
            Closed += (s, e) =>
            {
                IsClosed = true;
                if (_timer != null) _timer.Stop();
            };
        }

        public void SetTitle(string title)
        {
            Title = title ?? "";
            title_tb.Text = Title;
        }

        public void Append(IEnumerable<Block> blocks)
        {
            foreach (Block b in blocks) document.Blocks.Add(b);
            if (_scrollQueued) return;
            _scrollQueued = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                _scrollQueued = false;
                ScrollToEnd();
            }));
        }

        public void ScrollToEnd()
        {
            try
            {
                ScrollViewer sv = FindScrollViewer(viewer);
                if (sv != null) sv.ScrollToEnd();
            }
            catch (Exception) { }
        }

        private static ScrollViewer FindScrollViewer(DependencyObject root)
        {
            if (root == null) return null;
            var sv = root as ScrollViewer;
            if (sv != null) return sv;
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                ScrollViewer found = FindScrollViewer(VisualTreeHelper.GetChild(root, i));
                if (found != null) return found;
            }
            return null;
        }

        public void SetProgress(double fraction)
        {
            progress_pb.Visibility = Visibility.Visible;
            progress_pb.Value = Math.Max(0.0, Math.Min(1.0, fraction));
        }

        public void CloseAfter(int seconds)
        {
            if (_timer != null) _timer.Stop();
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Max(0, seconds)) };
            _timer.Tick += (s, e) =>
            {
                _timer.Stop();
                try { Close(); } catch (Exception) { }
            };
            _timer.Start();
        }

        private void window_state_changed(object sender, EventArgs e)
        {
            // a maximised chrome-less window overhangs the screen by its resize border
            if (WindowState == WindowState.Maximized)
            {
                Thickness t = SystemParameters.WindowResizeBorderThickness;
                frame.Margin = new Thickness(t.Left + 4, t.Top + 4, t.Right + 4, t.Bottom + 4);
            }
            else frame.Margin = new Thickness(0);
        }

        private void copy_all(object sender, RoutedEventArgs e)
        {
            try
            {
                var range = new TextRange(document.ContentStart, document.ContentEnd);
                Clipboard.SetText(range.Text);
            }
            catch (Exception) { }
        }

        private void minimize_window(object sender, RoutedEventArgs e) { WindowState = WindowState.Minimized; }

        private void maximize_window(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        private void close_window(object sender, RoutedEventArgs e) { Close(); }
    }

    /// <summary>Parsed Markdown as WPF document blocks.</summary>
    internal static class MdRender
    {
        private static readonly FontFamily Mono = new FontFamily("Consolas, Courier New");
        private static readonly Brush CodeBack = Frozen("#F2F4F5");
        private static readonly Brush RuleBrush = Frozen("#D5DBDF");
        private static readonly Brush Muted = Frozen("#5F6B73");
        private static readonly Brush LinkBrush = Frozen("#1F6FB2");
        private static readonly Brush ElementBack = Frozen("#EEF3F7");
        private static readonly Brush ErrorBrush = Frozen("#B3261E");
        private static readonly Brush HeadBack = Frozen("#F2F4F5");
        private static readonly double[] HeadingSize = { 24, 20, 17, 15, 13, 12 };

        private static Brush Frozen(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        public static List<Block> Blocks(IEnumerable<MdBlock> blocks, Action<string> onLink)
        {
            var result = new List<Block>();
            foreach (MdBlock b in blocks)
            {
                Block made = Make(b, onLink);
                if (made != null) result.Add(made);
            }
            return result;
        }

        private static Block Make(MdBlock block, Action<string> onLink)
        {
            var heading = block as MdHeading;
            if (heading != null)
            {
                int level = Math.Max(1, Math.Min(6, heading.Level));
                var p = new Paragraph { FontSize = HeadingSize[level - 1], FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, level <= 2 ? 14 : 10, 0, 4) };
                AddInlines(p.Inlines, heading.Inlines, onLink);
                return p;
            }
            var para = block as MdParagraph;
            if (para != null)
            {
                var p = new Paragraph { Margin = new Thickness(0, 3, 0, 3) };
                AddInlines(p.Inlines, para.Inlines, onLink);
                return p;
            }
            var code = block as MdCodeBlock;
            if (code != null)
            {
                var p = new Paragraph { FontFamily = Mono, FontSize = 12, Background = CodeBack, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 4, 0, 4) };
                string[] lines = code.Text.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    if (i > 0) p.Inlines.Add(new LineBreak());
                    p.Inlines.Add(new Run(lines[i]));
                }
                return p;
            }
            if (block is MdRule)
            {
                return new BlockUIContainer(new Border { Height = 1, Background = RuleBrush, SnapsToDevicePixels = true }) { Margin = new Thickness(0, 8, 0, 8) };
            }
            var list = block as MdList;
            if (list != null)
            {
                var l = new System.Windows.Documents.List
                {
                    MarkerStyle = list.Ordered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
                    Margin = new Thickness(0, 2, 0, 2),
                    Padding = new Thickness(22, 0, 0, 0),
                };
                foreach (List<MdBlock> item in list.Items)
                {
                    var li = new ListItem();
                    foreach (Block b in Blocks(item, onLink))
                    {
                        var ip = b as Paragraph;
                        if (ip != null) ip.Margin = new Thickness(0, 1, 0, 1);
                        li.Blocks.Add(b);
                    }
                    if (li.Blocks.Count == 0) li.Blocks.Add(new Paragraph());
                    l.ListItems.Add(li);
                }
                return l;
            }
            var quote = block as MdQuote;
            if (quote != null)
            {
                var s = new Section { BorderBrush = RuleBrush, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(10, 0, 0, 0), Margin = new Thickness(0, 4, 0, 4), Foreground = Muted };
                foreach (Block b in Blocks(quote.Blocks, onLink)) s.Blocks.Add(b);
                return s;
            }
            var table = block as MdTable;
            if (table != null) return MakeTable(table, onLink);
            return null;
        }

        private static Block MakeTable(MdTable table, Action<string> onLink)
        {
            int cols = Math.Max(table.Header.Count, table.Rows.Count > 0 ? table.Rows.Max(r => r.Count) : 0);
            if (cols == 0) return null;
            var t = new Table { CellSpacing = 0, BorderBrush = RuleBrush, BorderThickness = new Thickness(1, 1, 0, 0), Margin = new Thickness(0, 4, 0, 8) };

            // a FlowDocument table cannot size its columns to their content:
            // share the width out by how much text each column holds
            for (int c = 0; c < cols; c++)
            {
                int longest = c < table.Header.Count ? Markdown.PlainText(table.Header[c]).Length : 0;
                foreach (List<List<MdInline>> row in table.Rows)
                    if (c < row.Count) longest = Math.Max(longest, Markdown.PlainText(row[c]).Length);
                t.Columns.Add(new TableColumn { Width = new GridLength(Math.Max(4, Math.Min(60, longest)) + 2, GridUnitType.Star) });
            }

            var group = new TableRowGroup();
            if (table.Header.Count > 0)
            {
                var head = new TableRow { Background = HeadBack, FontWeight = FontWeights.SemiBold };
                for (int c = 0; c < cols; c++)
                    head.Cells.Add(Cell(c < table.Header.Count ? table.Header[c] : null, Align(table, c), onLink));
                group.Rows.Add(head);
            }
            foreach (List<List<MdInline>> row in table.Rows)
            {
                var tr = new TableRow();
                for (int c = 0; c < cols; c++)
                    tr.Cells.Add(Cell(c < row.Count ? row[c] : null, Align(table, c), onLink));
                group.Rows.Add(tr);
            }
            t.RowGroups.Add(group);
            return t;
        }

        private static TextAlignment Align(MdTable table, int col)
        {
            string a = col < table.Align.Count ? table.Align[col] : "";
            return a == "right" ? TextAlignment.Right : a == "center" ? TextAlignment.Center : TextAlignment.Left;
        }

        private static TableCell Cell(List<MdInline> inlines, TextAlignment align, Action<string> onLink)
        {
            var p = new Paragraph { Margin = new Thickness(0), TextAlignment = align };
            if (inlines != null) AddInlines(p.Inlines, inlines, onLink);
            return new TableCell(p) { BorderBrush = RuleBrush, BorderThickness = new Thickness(0, 0, 1, 1), Padding = new Thickness(6, 3, 6, 3) };
        }

        private static void AddInlines(InlineCollection target, IEnumerable<MdInline> nodes, Action<string> onLink)
        {
            foreach (MdInline node in nodes)
            {
                switch (node.Kind)
                {
                    case MdKind.Text:
                        target.Add(new Run(node.Text.Replace('\n', ' ')));
                        break;
                    case MdKind.Code:
                        target.Add(new Run(node.Text) { FontFamily = Mono, Background = CodeBack });
                        break;
                    case MdKind.Break:
                        target.Add(new LineBreak());
                        break;
                    case MdKind.Strong:
                        var bold = new Bold();
                        AddInlines(bold.Inlines, node.Children, onLink);
                        target.Add(bold);
                        break;
                    case MdKind.Em:
                        var italic = new Italic();
                        AddInlines(italic.Inlines, node.Children, onLink);
                        target.Add(italic);
                        break;
                    case MdKind.Link:
                        AddLink(target, node, onLink);
                        break;
                }
            }
        }

        private static void AddLink(InlineCollection target, MdInline node, Action<string> onLink)
        {
            string href = node.Href ?? "";
            bool element = href.StartsWith("dca-select:", StringComparison.Ordinal);
            var link = new Hyperlink { Foreground = LinkBrush, ToolTip = element ? "Click to select the element" : href };
            if (element)
            {
                link.Background = ElementBack;
                link.TextDecorations = null;
            }
            AddInlines(link.Inlines, node.Children, onLink);
            if (link.Inlines.Count == 0) link.Inlines.Add(new Run(href));
            link.Click += (s, e) => { if (onLink != null) onLink(href); };
            target.Add(link);
            if (element)
            {
                // the little "find it" companion: select AND zoom to the element
                string showHref = "dca-show:" + href.Substring("dca-select:".Length);
                var show = new Hyperlink(new Run(" ⌖")) { Foreground = Muted, TextDecorations = null, ToolTip = "Click to select and zoom to the element" };
                show.Click += (s, e) => { if (onLink != null) onLink(showHref); };
                target.Add(show);
            }
        }

        public static List<Block> Error(string title, Exception ex)
        {
            var result = new List<Block>();
            var head = new Paragraph { Margin = new Thickness(0, 8, 0, 3), Foreground = ErrorBrush, FontWeight = FontWeights.SemiBold };
            head.Inlines.Add(new Run(title + " stopped on an error"));
            result.Add(head);
            var msg = new Paragraph { Margin = new Thickness(0, 0, 0, 3), Foreground = ErrorBrush };
            msg.Inlines.Add(new Run(ex.GetType().Name + ": " + ex.Message));
            result.Add(msg);
            var stack = new Paragraph { FontFamily = Mono, FontSize = 12, Background = CodeBack, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 4, 0, 4) };
            string[] lines = (ex.ToString() ?? "").Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) stack.Inlines.Add(new LineBreak());
                stack.Inlines.Add(new Run(lines[i]));
            }
            result.Add(stack);
            return result;
        }
    }
}
