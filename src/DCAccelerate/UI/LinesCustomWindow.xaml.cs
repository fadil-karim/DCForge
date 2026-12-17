using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

using P2 = (double x, double y);
using WpfLine = System.Windows.Shapes.Line;

namespace DCAccelerate.UI
{
    /// <summary>
    /// The clickable custom-slope plan window, shared by Lines to Pipes and
    /// Update Pipes: a clickable plan of the whole network. Custom lines are
    /// orange until a gradient is applied (green); the selected one is blue.
    /// Result = {line_index: slope_n} for every custom line, or null.
    /// The fit maths it draws with is LinesToPipes.FitPlan.
    /// (Port of the CustomSlopeWindow class of lib/pymep_lines_custom_ui.py;
    /// the markup is lib/pymep_lines_custom.xaml.)
    /// </summary>
    public partial class LinesCustomWindow : Window
    {
        public const string GREY = "#B0B0B0";
        public const string ORANGE = "#D97B2A";
        public const string GREEN = "#2E7D32";
        public const string BLUE = "#1565C0";

        /// <summary>{line_index: slope_n} for every custom line on OK; null when cancelled or closed.</summary>
        public Dictionary<int, double> Result { get; private set; }

        private readonly List<(P2 a, P2 b)> _lines;
        private readonly List<int> _custom;
        private readonly Dictionary<int, double> _slopes;
        private Dictionary<int, WpfLine> _shapes;
        private int? _selected;

        /// <param name="linesMm">every line of the network, [(a, b), ...] in mm</param>
        /// <param name="customIdx">the indices of the 'Slope Custom' lines</param>
        /// <param name="preset">already-known slopes {line_index: n}, or null</param>
        public LinesCustomWindow(IList<(P2 a, P2 b)> linesMm, IEnumerable<int> customIdx,
                                 IDictionary<int, double> preset = null)
        {
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            _lines = new List<(P2 a, P2 b)>(linesMm);
            _custom = new List<int>(customIdx);
            // dict(preset or {}): a fresh dict filled in the preset's order; the
            // gradients applied later are inserted after it
            _slopes = new Dictionary<int, double>();
            if (preset != null)
                foreach (var kv in preset) _slopes[kv.Key] = kv.Value;
            _shapes = new Dictionary<int, WpfLine>();
            _selected = null;
            TxtInfo.Text = Py.Fmt("{} 'Slope Custom' line(s) need a gradient. " +
                                  "Click an orange line, type its 1:n, Apply. " +
                                  "Green = done.", _custom.Count);
            UpdateStatus();
        }

        private static Brush MakeBrush(string hexStr)
        {
            return (Brush)new BrushConverter().ConvertFromString(hexStr);
        }

        private void Redraw()
        {
            CnvPlan.Children.Clear();
            _shapes = new Dictionary<int, WpfLine>();
            double w = CnvPlan.ActualWidth;
            if (w == 0.0) w = 560;                     // ActualWidth or 560
            double h = CnvPlan.ActualHeight;
            if (h == 0.0) h = 360;
            if (w < 40 || h < 40)
                return;
            var (scale, ox, oy) = LinesToPipes.FitPlan(_lines, w, h);

            double Cx(P2 p) { return p.x * scale + ox; }
            double Cy(P2 p) { return -p.y * scale + oy; }

            for (int i = 0; i < _lines.Count; i++)
            {
                P2 a = _lines[i].a, b = _lines[i].b;
                var ln = new WpfLine();
                ln.X1 = Cx(a); ln.Y1 = Cy(a);
                ln.X2 = Cx(b); ln.Y2 = Cy(b);
                if (_custom.Contains(i))
                {
                    if (_selected.HasValue && i == _selected.Value)
                    {
                        ln.Stroke = MakeBrush(BLUE);
                        ln.StrokeThickness = 6.0;
                    }
                    else if (_slopes.ContainsKey(i))
                    {
                        ln.Stroke = MakeBrush(GREEN);
                        ln.StrokeThickness = 4.0;
                    }
                    else
                    {
                        ln.Stroke = MakeBrush(ORANGE);
                        ln.StrokeThickness = 4.0;
                    }
                    ln.Cursor = Cursors.Hand;
                    ln.MouseLeftButtonDown += MakeClick(i);
                }
                else
                {
                    ln.Stroke = MakeBrush(GREY);
                    ln.StrokeThickness = 1.5;
                }
                CnvPlan.Children.Add(ln);
                _shapes[i] = ln;
            }
        }

        private MouseButtonEventHandler MakeClick(int index)
        {
            return (sender, args) => Select(index);
        }

        private void Select(int index)
        {
            _selected = index;
            P2 a = _lines[index].a, b = _lines[index].b;
            double length = Py.Hypot(b.x - a.x, b.y - a.y) / 1000.0;
            double got;
            bool has = _slopes.TryGetValue(index, out got) && got != 0.0;   // "if got"
            TxtCurrent.Text = Py.Fmt(
                "Custom line - {:.1f} m long{}",
                length,
                has ? Py.Fmt(" - currently 1:{:g}", got) : "");
            if (has)
                TxtCustomSlope.Text = Py.Fmt("{:g}", got);
            try
            {
                TxtCustomSlope.Focus();
                TxtCustomSlope.SelectAll();
            }
            catch (Exception) { }
            Redraw();
        }

        private int? NextPending()
        {
            foreach (int i in _custom)
            {
                if (!_slopes.ContainsKey(i))
                    return i;
            }
            return null;
        }

        private void UpdateStatus()
        {
            int left = _custom.FindAll(i => !_slopes.ContainsKey(i)).Count;
            if (left > 0)
                StatusText.Text = Py.Fmt("{} line(s) still need a gradient.", left);
            else
                StatusText.Text = "";
        }

        private void on_canvas_size(object sender, SizeChangedEventArgs args)
        {
            if (_lines == null) return;        // fired before the constructor finished
            Redraw();
            if (!_selected.HasValue)
            {
                int? nxt = NextPending();
                if (nxt.HasValue)
                    Select(nxt.Value);
            }
        }

        private void on_apply(object sender, RoutedEventArgs args)
        {
            if (!_selected.HasValue)
            {
                StatusText.Text = "Click a line in the plan first.";
                return;
            }
            double n;
            try
            {
                n = Py.Float(TxtCustomSlope.Text);
                if (n <= 0)
                    throw new ValueError("");
            }
            catch (Exception)
            {
                StatusText.Text = "The gradient must be a positive 1:n.";
                return;
            }
            _slopes[_selected.Value] = n;
            _selected = null;
            TxtCustomSlope.Text = "";
            int? nxt = NextPending();
            if (nxt.HasValue)
                Select(nxt.Value);
            else
            {
                TxtCurrent.Text = "All custom lines have a gradient.";
                Redraw();
            }
            UpdateStatus();
        }

        private void on_ok(object sender, RoutedEventArgs args)
        {
            var left = _custom.FindAll(i => !_slopes.ContainsKey(i));
            if (left.Count > 0)
            {
                StatusText.Text = Py.Fmt("{} line(s) still need a gradient - " +
                                         "click the orange ones.", left.Count);
                return;
            }
            // dict(self._slopes): a fresh dict filled in _slopes' IronPython iteration order
            Result = LinesToPipes.IpyOrdered(LinesToPipes.IpyOrdered(_slopes));
            Close();
        }

        private void on_cancel(object sender, RoutedEventArgs args)
        {
            Result = null;
            Close();
        }
    }
}
