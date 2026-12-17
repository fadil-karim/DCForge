using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

using Document = Autodesk.Revit.DB.Document;
using Element = Autodesk.Revit.DB.Element;
using ElementId = Autodesk.Revit.DB.ElementId;
using PipeSegment = Autodesk.Revit.DB.Plumbing.PipeSegment;
using P2 = (double x, double y);

namespace DCAccelerate.UI
{
    /// <summary>
    /// The Lines to Pipes dialog (lib/pymep_lines_to_pipes.xaml), driven by
    /// the LinesWindow class that Lines to Pipes and Update Pipes each carry
    /// - byte-identical in both scripts, so one window class here. It reads
    /// the module-level values of its script (styles, worksets, the type
    /// options, the settings, the Invert Level markers found at start-up),
    /// which are passed in.
    /// </summary>
    public partial class LinesToPipesWindow : Window
    {
        /// <summary>The dialog's choices (the Python's result dict).</summary>
        public sealed class Options
        {
            public string Style { get; set; }
            /// <summary>null = any workset.</summary>
            public string Workset { get; set; }
            public double DiaMm { get; set; }
            public string Prefix { get; set; }
            public double SlopeN { get; set; }
            public double InvertM { get; set; }
            public (string name, ElementId id) PipeType { get; set; }
            public bool AutoType { get; set; }
            /// <summary>null = from the pipe type.</summary>
            public (string name, PipeSegment seg)? Segment { get; set; }
            public (string name, ElementId id) SysType { get; set; }
        }

        /// <summary>The choices on Create; null when cancelled or closed.</summary>
        public Options Result { get; private set; }

        private readonly Document _doc;
        private readonly List<string> _styles;
        private readonly List<string> _worksets;
        private readonly List<(string name, ElementId id)> _ptOpts;
        private readonly List<(string name, ElementId id)> _stOpts;
        private readonly List<(string name, PipeSegment seg)> _segOpts;
        private readonly JObj _settings;
        private readonly int _markers;
        private bool _loading = true;
        private int _defaulted;

        /// <summary>
        /// gather_lines: the lines the current filter selects -
        /// collect_lines(doc, None, workset) narrowed by the style choice
        /// (see LinesToPipesLogic.FilterLines).
        /// </summary>
        public static List<(Element el, P2 a, P2 b, string style)> GatherLines(Document doc, string styleSel,
                                                                              string workset, string prefix = null)
        {
            var rows = LinesToPipes.CollectLines(doc, null, workset);
            return LinesToPipesLogic.FilterLines(rows, r => r.style, styleSel, prefix);
        }

        /// <param name="markers">how many Invert Level markers the script found at start-up</param>
        public LinesToPipesWindow(Document doc, List<string> styles, List<string> worksets,
                                  List<(string name, ElementId id)> ptOpts, List<(string name, ElementId id)> stOpts,
                                  List<(string name, PipeSegment seg)> segOpts, JObj settings, int markers)
        {
            _doc = doc;
            _styles = styles;
            _worksets = worksets;
            _ptOpts = ptOpts;
            _stOpts = stOpts;
            _segOpts = segOpts;
            _settings = settings;
            _markers = markers;
            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            _loading = true;

            CmbStyle.Items.Clear();
            CmbStyle.Items.Add(LinesToPipesLogic.PREFIX_STYLES);
            CmbStyle.Items.Add(LinesToPipesLogic.ANY_STYLE);
            foreach (string nm in _styles)
                CmbStyle.Items.Add(nm);
            CmbWorkset.Items.Clear();
            CmbWorkset.Items.Add(LinesToPipesLogic.ANY_WORKSET);
            foreach (string nm in _worksets)
                CmbWorkset.Items.Add(nm);
            CmbSysType.Items.Clear();
            foreach (var (nm, _) in _stOpts)
                CmbSysType.Items.Add(nm);
            CmbSysType.SelectedIndex = 0;
            object want = _settings.Get("lines_sys_type");
            for (int i = 0; i < _stOpts.Count; i++)
            {
                if (Equals(_stOpts[i].name, want))
                {
                    CmbSysType.SelectedIndex = i;
                    break;
                }
            }

            CmbPipeType.Items.Clear();
            CmbPipeType.Items.Add(LinesToPipesLogic.AUTO_TYPE);
            foreach (var (nm, _) in _ptOpts)
                CmbPipeType.Items.Add(nm);
            CmbPipeType.SelectedIndex = 0;
            want = _settings.Get("lines_pipe_type");
            for (int i = 0; i < _ptOpts.Count; i++)
            {
                if (Equals(_ptOpts[i].name, want))
                {
                    CmbPipeType.SelectedIndex = i + 1;
                    break;
                }
            }

            CmbSegment.Items.Clear();
            CmbSegment.Items.Add(LinesToPipesLogic.NO_SEGMENT);
            foreach (var (nm, _) in _segOpts)
                CmbSegment.Items.Add(nm);
            CmbSegment.SelectedIndex = 0;
            want = _settings.Get("lines_segment");
            for (int i = 0; i < _segOpts.Count; i++)
            {
                if (Equals(_segOpts[i].name, want))
                {
                    CmbSegment.SelectedIndex = i + 1;
                    break;
                }
            }

            // settings.get("lines_prefix", "Pipe") or "Pipe"
            object pfxStored = _settings.Get("lines_prefix", "Pipe");
            TxtPrefix.Text = Py.Truthy(pfxStored) ? Py.Str(pfxStored) : "Pipe";
            CmbStyle.SelectedItem = LinesToPipesLogic.InitialStyle(_settings.Get("lines_style"), _styles);
            CmbWorkset.SelectedItem = LinesToPipesLogic.InitialWorkset(_settings.Get("lines_workset"), _worksets);

            // the model may have changed since last run - when the
            // remembered filters find nothing, relax them instead of
            // opening on a stale zero
            var (style, ws) = Filters();
            string pfx = Prefix();
            var (relaxStyle, anyWs) = LinesToPipesLogic.RelaxFilters(
                style, ws, (s, w) => GatherLines(_doc, s, w, pfx).Count > 0);
            if (relaxStyle != null)
                CmbStyle.SelectedItem = relaxStyle;
            if (anyWs)
                CmbWorkset.SelectedItem = LinesToPipesLogic.ANY_WORKSET;
            FillSizes();
            CmbDia.Text = Py.Fmt("{:g}", Py.Float(_settings.Get("lines_dia_mm", 150.0)));
            TxtSlope.Text = Py.Fmt("{:g}", Py.Float(_settings.Get("lines_slope", 200.0)));
            if (_markers > 0)
            {
                TxtInvert.Text = Py.Fmt("(from {} Invert Level node(s))", _markers);
                TxtInvert.IsEnabled = false;
            }
            else
            {
                TxtInvert.Text = Py.Fmt("{:g}", Py.Float(_settings.Get("lines_invert_m", 0.0)));
            }
            TxtInfo.Text = "Model lines -> graded pipes";
            _loading = false;
            RefreshCount();
        }

        /// <summary>_segment: (name, PipeSegment) of the chosen segment, or null.</summary>
        private (string name, PipeSegment seg)? Segment()
        {
            int i = CmbSegment.SelectedIndex;
            if (i <= 0 || i > _segOpts.Count)
                return null;
            return _segOpts[i - 1];
        }

        /// <summary>The diameter dropdown carries the chosen segment's catalogued sizes.</summary>
        private void FillSizes()
        {
            string keep = CmbDia.Text;
            CmbDia.Items.Clear();
            var seg = Segment();
            List<double> sizes = seg.HasValue ? PipeSizes.ExistingSegmentSizesMm(seg.Value.seg) : new List<double>();
            foreach (double mm in sizes)
                CmbDia.Items.Add(Py.Fmt("{:g}", mm));
            if (!string.IsNullOrEmpty(keep))
                CmbDia.Text = keep;
        }

        private void on_segment_changed(object sender, RoutedEventArgs args)
        {
            if (_loading)
                return;
            FillSizes();
        }

        private (string style, string ws) Filters()
        {
            object style = CmbStyle.SelectedItem;
            object ws = CmbWorkset.SelectedItem;
            return (style != null ? Py.Str(style) : LinesToPipesLogic.PREFIX_STYLES,
                    ws == null || Equals(ws, LinesToPipesLogic.ANY_WORKSET) ? null : Py.Str(ws));
        }

        private string Prefix()
        {
            try
            {
                return TxtPrefix.Text;
            }
            catch (Exception)
            {
                return "Pipe";
            }
        }

        private void RefreshCount()
        {
            var (style, ws) = Filters();
            var rows = GatherLines(_doc, style, ws, Prefix());
            int n = rows.Count;
            if (n > 0)
            {
                var (styled, custom, defaulted) = LinesToPipesLogic.SlopeBreakdown(rows.Select(r => r.style));
                TxtCount.Text = LinesToPipesLogic.CountText(n, styled, custom, defaulted);
                // the default gradient only matters when something uses it
                TxtSlope.IsEnabled = defaulted > 0;
                LblSlope.Opacity = defaulted != 0 ? 1.0 : 0.45;
                _defaulted = defaulted;
                return;
            }
            _defaulted = 0;
            // nothing matches - say WHY, and WHERE the lines actually are
            if (!string.IsNullOrEmpty(ws) && GatherLines(_doc, style, null, Prefix()).Count > 0)
            {
                var homes = GatherLines(_doc, style, null, Prefix())
                    .Select(r => LinesToPipes.WorksetName(_doc, r.el));
                TxtCount.Text = LinesToPipesLogic.WrongWorksetText(homes, ws);
            }
            else if (style != LinesToPipesLogic.ANY_STYLE && style != LinesToPipesLogic.SLOPE_STYLES &&
                     LinesToPipes.CollectLines(_doc, null, ws).Count > 0)
            {
                TxtCount.Text = LinesToPipesLogic.WrongStyleText(style);
            }
            else
            {
                TxtCount.Text = LinesToPipesLogic.NO_LINES_TEXT;
            }
        }

        private void on_filter_changed(object sender, RoutedEventArgs args)
        {
            if (_loading)
                return;
            RefreshCount();
        }

        private void on_create(object sender, RoutedEventArgs args)
        {
            double dia, invert;
            try
            {
                dia = Py.Float(CmbDia.Text);
                invert = _markers > 0 ? 0.0 : Py.Float(TxtInvert.Text);
                if (dia <= 0)
                    throw new ValueError("");
            }
            catch (Exception)
            {
                StatusText.Text = "The diameter must be a positive number; the invert is in metres.";
                return;
            }
            // the default gradient is only validated when a line will use it
            object stored = _settings.Get("lines_slope", 200.0);
            double slope = Py.Float(Py.Truthy(stored) ? stored : 200.0);
            if (_defaulted != 0)
            {
                try
                {
                    slope = Py.Float(TxtSlope.Text);
                    if (slope <= 0)
                        throw new ValueError("");
                }
                catch (Exception)
                {
                    StatusText.Text = Py.Fmt("{} line(s) have no slope in their style name - give them a " +
                                             "positive default gradient.", _defaulted);
                    return;
                }
            }
            var (style, ws) = Filters();
            if (GatherLines(_doc, style, ws, Prefix()).Count == 0)
            {
                StatusText.Text = "No straight model lines match.";
                return;
            }
            int iPt = CmbPipeType.SelectedIndex;
            int iSt = CmbSysType.SelectedIndex;
            var seg = Segment();
            Result = new Options
            {
                Style = style,
                Workset = ws,
                DiaMm = dia,
                Prefix = Prefix(),
                SlopeN = slope,
                InvertM = invert,
                PipeType = iPt > 0 ? _ptOpts[iPt - 1] : _ptOpts[0],
                AutoType = iPt == 0,
                Segment = seg,
                SysType = Py.At(_stOpts, iSt),            // _st_opts[i_st] (a Python index: -1 is the last)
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
