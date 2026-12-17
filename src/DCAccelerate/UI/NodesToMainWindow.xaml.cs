using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

using Element = Autodesk.Revit.DB.Element;
using ElementId = Autodesk.Revit.DB.ElementId;
using FamilyInstance = Autodesk.Revit.DB.FamilyInstance;

namespace DCAccelerate.UI
{
    /// <summary>
    /// The Connect Inflow to Collector dialog (port of the NodesWindow class in
    /// 07_PipeNetworks.panel/03_ConnectInflow.pushbutton/script.py, XAML
    /// lib/pymep_nodes_to_main.xaml). The script's module globals it read
    /// (the node rows, the selected nodes, the forced main, the candidate
    /// pipes' worksets, the type options, the settings) are handed in.
    /// </summary>
    public partial class NodesToMainWindow : Window
    {
        /// <summary>The forced collector pipe (null = aim mode) as the dialog sees it.</summary>
        public sealed class MainInfo
        {
            public string Name { get; set; }
            public double DiaFt { get; set; }
            /// <summary>main_gradient(a, b): null when level.</summary>
            public double? CurGrad { get; set; }
        }

        /// <summary>self.result (the Python dict's keys as properties).</summary>
        public sealed class NodesResult
        {
            /// <summary>The picked type row; null in selection mode.</summary>
            public ConnectFixtures.NodeRow Row { get; set; }
            /// <summary>"" = any workset.</summary>
            public string PipesWorkset { get; set; }
            /// <summary>"" = any workset.</summary>
            public string NodeWorkset { get; set; }
            public double Slope { get; set; }
            /// <summary>"auto" | "conn" | "param".</summary>
            public string DiaMode { get; set; }
            public string DiaParam { get; set; }
            public double? FixedDia { get; set; }
            public double? MainDia { get; set; }
            public double? InvertM { get; set; }
            /// <summary>(name, id) or null = same as the main.</summary>
            public (string name, ElementId id)? PipeType { get; set; }
            /// <summary>(name, id) or null = same as the main.</summary>
            public (string name, ElementId id)? SysType { get; set; }
            public double? MainSlope { get; set; }
            /// <summary>"high" | "low".</summary>
            public string MainKeep { get; set; }
        }

        private readonly List<ConnectFixtures.NodeRow> _rows;
        private readonly List<FamilyInstance> _selNodes;
        private readonly MainInfo _main;
        private readonly List<(string name, ElementId id)> _ptOpts;
        private readonly List<(string name, ElementId id)> _stOpts;
        private readonly JObj _settings;

        private List<ConnectFixtures.NodeRow> _shown = new List<ConnectFixtures.NodeRow>();   // the rows currently in CmbType
        private List<(string mode, string name)> _diaOpts = new List<(string mode, string name)>();   // per CmbDiaParam entry
        private bool _loading = true;

        /// <summary>self.result: null when cancelled / closed.</summary>
        public NodesResult Result { get; private set; }

        public NodesToMainWindow(List<ConnectFixtures.NodeRow> rows, List<FamilyInstance> selNodes, MainInfo main,
                                 IEnumerable<string> candWs, List<string> worksetOptions,
                                 List<(string name, ElementId id)> ptOpts, List<(string name, ElementId id)> stOpts,
                                 JObj settings)
        {
            _rows = rows;
            _selNodes = selNodes;
            _main = main;
            _ptOpts = ptOpts;
            _stOpts = stOpts;
            _settings = settings;

            InitializeComponent();
            Wpf.Setup(this);
            Result = null;
            _shown = new List<ConnectFixtures.NodeRow>();
            _diaOpts = new List<(string mode, string name)>();
            _loading = true;
            foreach ((ComboBox combo, List<(string name, ElementId id)> opts, string key) in new[]
                     {
                         (CmbPipeType, _ptOpts, ConnectInflowLogic.KEY_PIPE_TYPE),
                         (CmbSysType, _stOpts, ConnectInflowLogic.KEY_SYS_TYPE),
                     })
            {
                combo.Items.Clear();
                combo.Items.Add(ConnectInflowLogic.SAME_AS_MAIN);
                foreach (var o in opts)
                    combo.Items.Add(o.name);
                combo.SelectedIndex = 0;
                var want = _settings.Get(key) as string;    // a stored non-text value never equals a name
                for (int i = 0; i < opts.Count; i++)
                {
                    if (want != null && opts[i].name == want)
                    {
                        combo.SelectedIndex = i + 1;
                        break;
                    }
                }
            }
            TxtSlope.Text = ConnectInflowLogic.SlopeText(_settings);
            CmbPipesWorkset.Items.Clear();
            CmbPipesWorkset.Items.Add(ConnectInflowLogic.ANY_PIPES_WS);
            foreach (string w in ConnectInflowLogic.PipesWorksetItems(candWs))
                CmbPipesWorkset.Items.Add(w);
            CmbPipesWorkset.SelectedIndex = 0;
            string wantWs = SettingText(ConnectInflowLogic.KEY_PIPES_WORKSET);
            for (int i = 0; i < CmbPipesWorkset.Items.Count; i++)
            {
                if (Py.Str(CmbPipesWorkset.Items[i]) == wantWs)
                {
                    CmbPipesWorkset.SelectedIndex = i;
                    break;
                }
            }
            if (_main != null)
                CmbPipesWorkset.IsEnabled = false;
            CmbNodeWorkset.Items.Clear();
            CmbNodeWorkset.Items.Add(ConnectInflowLogic.ANY_PIPES_WS);
            foreach (string w in worksetOptions)
                CmbNodeWorkset.Items.Add(w);
            CmbNodeWorkset.SelectedIndex = 0;
            string wantNws = SettingText(ConnectInflowLogic.KEY_NODE_WORKSET);
            for (int i = 0; i < CmbNodeWorkset.Items.Count; i++)
            {
                if (Py.Str(CmbNodeWorkset.Items[i]) == wantNws)
                {
                    CmbNodeWorkset.SelectedIndex = i;
                    break;
                }
            }
            if (_selNodes.Count > 0)
            {
                // nodes chosen by hand - the workset filter is moot
                CmbNodeWorkset.IsEnabled = false;
            }
            if (_main != null)
            {
                TxtMainDia.Text = ConnectInflowLogic.MainDiaText(_main.DiaFt);
                TxtInfo.Text = ConnectInflowLogic.MainInfoText(_main.Name, _main.DiaFt);
                (string slope, string hint) = ConnectInflowLogic.MainSlopeTexts(_main.CurGrad, _settings);
                TxtMainSlope.Text = slope;
                TxtMainHint.Text = hint;
            }
            else
            {
                // aim mode - the main options only mean something when ONE
                // collector is forced by selection
                TxtInfo.Text = ConnectInflowLogic.AIM_INFO;
                TxtMainDia.Text = "";
                foreach (Control c in new Control[] { TxtMainDia, ChkRegrade, TxtMainSlope, RadMainUpper, RadMainLower })
                    c.IsEnabled = false;
                TxtMainHint.Text = ConnectInflowLogic.AIM_HINT;
            }
            object keep = _settings.ContainsKey(ConnectInflowLogic.KEY_MAIN_KEEP)
                ? _settings[ConnectInflowLogic.KEY_MAIN_KEEP] : "low";
            if (keep as string == "high")
                RadMainUpper.IsChecked = true;

            if (_selNodes.Count > 0)
            {
                // nodes chosen BY SELECTION: the family cascade is moot
                _loading = false;
                foreach (Control c in new Control[] { CmbCat, CmbFam, TxtSearch })
                    c.IsEnabled = false;
                CmbType.Items.Clear();
                CmbType.Items.Add(ConnectInflowLogic.SelectionTypeItem(_selNodes.Count));
                CmbType.SelectedIndex = 0;
                CmbType.IsEnabled = false;
                StatusText.Text = ConnectInflowLogic.SelectionStatus(_selNodes.Count);
                FillDiaParams();
                return;
            }

            CmbCat.Items.Clear();
            foreach (string c in ConnectFixtures.NodeCategories(_rows))
                CmbCat.Items.Add(c);
            // restore the last-used category > family > type when it is still
            // in the model, else start at the top of each list
            var wantLabel = _settings.Get(ConnectInflowLogic.KEY_LABEL) as string;
            ConnectFixtures.NodeRow prev = null;
            foreach (ConnectFixtures.NodeRow r in _rows)
            {
                if (wantLabel != null && r.Label == wantLabel)
                {
                    prev = r;
                    break;
                }
            }
            _loading = false;
            CmbCat.SelectedItem = prev != null ? prev.Cat
                : (CmbCat.Items.Count != 0 ? CmbCat.Items[0] : null);
            if (prev != null)
            {
                CmbFam.SelectedItem = prev.Fam;
                for (int i = 0; i < _shown.Count; i++)
                {
                    if (_shown[i].Label == prev.Label)
                    {
                        CmbType.SelectedIndex = i;
                        break;
                    }
                }
            }
        }

        // settings.get(key) or "" - compared with str() of a combo entry
        private string SettingText(string key)
        {
            object v = _settings.Get(key);
            if (!Py.Truthy(v)) return "";
            return v as string;      // a non-text value never equals an entry's text
        }

        // ---- cascade ----------------------------------------------------------

        private void FillFams()
        {
            object cat = CmbCat.SelectedItem;
            CmbFam.Items.Clear();
            if (cat == null)
                return;
            foreach (string f in ConnectFixtures.NodeFamilies(_rows, Py.Str(cat)))
                CmbFam.Items.Add(f);
            if (CmbFam.Items.Count != 0)
                CmbFam.SelectedIndex = 0;
        }

        private void FillTypes()
        {
            object cat = CmbCat.SelectedItem, fam = CmbFam.SelectedItem;
            ShowRows(cat != null && fam != null
                ? ConnectFixtures.NodeTypesIn(_rows, Py.Str(cat), Py.Str(fam))
                : new List<ConnectFixtures.NodeRow>());
        }

        private void ShowRows(IEnumerable<ConnectFixtures.NodeRow> shown)
        {
            _shown = new List<ConnectFixtures.NodeRow>(shown);
            CmbType.Items.Clear();
            foreach (ConnectFixtures.NodeRow r in _shown)
                CmbType.Items.Add(ConnectInflowLogic.RowLabel(r.Type, r.Insts.Count, r.Todo.Count));
            if (CmbType.Items.Count != 0)
                CmbType.SelectedIndex = 0;
            FillDiaParams();
        }

        /// <summary>
        /// The diameter-source list for the currently selected type (or the
        /// first SELECTED node): the outlet connector (when the family has
        /// one) plus every numeric parameter with a sample value.
        /// </summary>
        private void FillDiaParams()
        {
            _diaOpts = new List<(string mode, string name)>();
            CmbDiaParam.Items.Clear();
            Element probe;
            if (_selNodes.Count > 0)
            {
                probe = _selNodes[0];
            }
            else
            {
                int i = CmbType.SelectedIndex;
                if (i < 0 || i >= _shown.Count)
                    return;
                List<FamilyInstance> insts = _shown[i].Insts;
                probe = insts.Count != 0 ? insts[0] : null;
            }
            if (probe == null)
                return;
            (_, double? connDia) = ConnectFixtures.FixtureOutletInfo(probe);
            if (connDia != null && connDia.Value != 0.0)
            {
                _diaOpts.Add(("conn", null));
                CmbDiaParam.Items.Add(ConnectInflowLogic.ConnOptionText(connDia.Value));
            }
            foreach ((string nm, double? sample) in ConnectFixtures.NodeDiaParamOptions(probe))
            {
                _diaOpts.Add(("param", nm));
                CmbDiaParam.Items.Add(ConnectInflowLogic.ParamOptionText(nm, sample));
            }
            // preselect: remembered choice, else the connector, else the
            // first DIA-style name
            int idx = ConnectInflowLogic.DiaParamIndex(_diaOpts, _settings.Get(ConnectInflowLogic.KEY_DIA_PARAM));
            if (CmbDiaParam.Items.Count != 0)
                CmbDiaParam.SelectedIndex = idx;
        }

        private void on_type_changed(object sender, SelectionChangedEventArgs args)
        {
            if (_loading || CmbDiaParam == null)
                return;
            FillDiaParams();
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
                bool on = ChkRegrade.IsChecked == true;
                TxtMainSlope.IsEnabled = on;
                RadMainUpper.IsEnabled = on;
                RadMainLower.IsEnabled = on;
            }
            catch (Exception) { }
        }

        private void on_cat_changed(object sender, SelectionChangedEventArgs args)
        {
            if (_loading || Py.Strip(TxtSearch.Text).Length != 0)
                return;
            FillFams();
            FillTypes();
        }

        private void on_fam_changed(object sender, SelectionChangedEventArgs args)
        {
            if (_loading || Py.Strip(TxtSearch.Text).Length != 0)
                return;
            FillTypes();
        }

        // ---- search overrides the cascade --------------------------------------

        private void on_search(object sender, TextChangedEventArgs args)
        {
            if (_loading)
                return;
            string q = Py.Strip(TxtSearch.Text);
            if (q.Length == 0)
            {
                CmbCat.IsEnabled = CmbFam.IsEnabled = true;
                FillTypes();
                StatusText.Text = "";
                return;
            }
            CmbCat.IsEnabled = CmbFam.IsEnabled = false;
            List<ConnectFixtures.NodeRow> hits = ConnectFixtures.SearchNodeRows(_rows, q);
            // searching shows the FULL label so matches stay unambiguous
            _shown = new List<ConnectFixtures.NodeRow>(hits);
            CmbType.Items.Clear();
            foreach (ConnectFixtures.NodeRow r in hits)
                CmbType.Items.Add(ConnectInflowLogic.RowLabel(r.Label, r.Insts.Count, r.Todo.Count));
            if (CmbType.Items.Count != 0)
                CmbType.SelectedIndex = 0;
            StatusText.Text = hits.Count != 0 ? "" : ConnectInflowLogic.NoMatch(q);
        }

        private void on_connect(object sender, RoutedEventArgs args)
        {
            int i = CmbType.SelectedIndex;
            if (_selNodes.Count == 0 && (i < 0 || i >= _shown.Count))
            {
                StatusText.Text = ConnectInflowLogic.ERR_PICK_TYPE;
                return;
            }
            string error;
            ConnectInflowLogic.Inputs inp = ConnectInflowLogic.Validate(
                TxtSlope.Text, ChkRegrade.IsChecked == true, TxtMainSlope.Text, TxtFixedDia.Text,
                TxtMainDia.Text, _main != null ? _main.DiaFt : (double?)null,
                ChkAuto.IsChecked == true, TxtInvert.Text, out error);
            if (inp == null)
            {
                StatusText.Text = error;
                return;
            }
            int di = CmbDiaParam.SelectedIndex;
            string diaMode = "auto", diaParam = null;
            if (0 <= di && di < _diaOpts.Count)
            {
                diaMode = _diaOpts[di].mode;
                diaParam = _diaOpts[di].name;
            }
            int ptI = CmbPipeType.SelectedIndex;
            int stI = CmbSysType.SelectedIndex;
            string pipesWs = CmbPipesWorkset.SelectedItem != null
                ? Py.Str(CmbPipesWorkset.SelectedItem) : ConnectInflowLogic.ANY_PIPES_WS;
            string nodeWs = CmbNodeWorkset.SelectedItem != null
                ? Py.Str(CmbNodeWorkset.SelectedItem) : ConnectInflowLogic.ANY_PIPES_WS;
            Result = new NodesResult
            {
                Row = _selNodes.Count > 0 ? null : _shown[i],
                PipesWorkset = pipesWs == ConnectInflowLogic.ANY_PIPES_WS ? "" : pipesWs,
                NodeWorkset = nodeWs == ConnectInflowLogic.ANY_PIPES_WS ? "" : nodeWs,
                Slope = inp.Slope,
                DiaMode = diaMode,
                DiaParam = diaParam,
                FixedDia = inp.FixedDia,
                MainDia = inp.MainDia,
                InvertM = inp.InvertM,
                PipeType = ptI <= 0 ? ((string, ElementId)?)null : _ptOpts[ptI - 1],
                SysType = stI <= 0 ? ((string, ElementId)?)null : _stOpts[stI - 1],
                MainSlope = inp.MainSlope,
                MainKeep = RadMainUpper.IsChecked == true ? "high" : "low",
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
