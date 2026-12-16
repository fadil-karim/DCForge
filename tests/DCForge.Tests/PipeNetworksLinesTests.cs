using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DCForge.Core;
using DCForge.Lib;
using Xunit;

using L = DCForge.Lib.LinesToPipesLogic;
using U = DCForge.Lib.UpdatePipesLogic;

namespace DCForge.Tests
{
    /// <summary>
    /// Lines to Pipes / Update Pipes (the two Pipe Networks scripts and their
    /// shared dialog). There are no Python tests for them; the goldens in
    /// Golden/PipeNetworks were produced by IronPython 2.7 running the REAL
    /// script code: window.json - the LinesWindow class of the script driven
    /// through fake controls (identical for both scripts); record.json - the
    /// scope / sweep / record fragments of each script against fake elements.
    /// The dialog itself is WPF + Revit, so here a small simulator drives the
    /// same LinesToPipesLogic calls LinesToPipesWindow makes, step for step.
    /// </summary>
    public class PipeNetworksLinesTests
    {
        private static string GoldenDir()
        {
            return Path.Combine(FrameworkCoreTests.RepoRoot(), "tests", "DCForge.Tests", "Golden", "PipeNetworks");
        }

        private static JArr Load(string name)
        {
            return (JArr)Json.Parse(File.ReadAllText(Path.Combine(GoldenDir(), name)));
        }

        // ------------------------------------------------------------------
        // pure helpers
        // ------------------------------------------------------------------

        [Fact]
        public void SlopeBreakdown_counts_where_each_gradient_comes_from()
        {
            var got = L.SlopeBreakdown(new[] { "Pipe 1-80", "Pipe 1:150", "Slope Custom", "CUSTOM 1-80", "Pipe", null,
                                               "", "Pipe 1-0", "Pipe 1-0.5 " });
            Assert.Equal((3, 2, 4), got);
        }

        [Fact]
        public void StyleSlopes_assigns_per_line_slopes()
        {
            var (slopes, customIdx, styled, defaulted) =
                L.StyleSlopes(new[] { "Pipe 1-80", "Lines", "Slope Custom", null, "Pipe 1 - 60.5" }, 175.0);
            Assert.Equal(new[] { 0, 1, 3, 4 }, slopes.Keys.ToArray());
            Assert.Equal(80.0, slopes[0]);
            Assert.Equal(175.0, slopes[1]);
            Assert.Equal(175.0, slopes[3]);
            Assert.Equal(60.5, slopes[4]);
            Assert.Equal(new[] { 2 }, customIdx);
            Assert.Equal(2, styled);
            Assert.Equal(2, defaulted);
        }

        [Fact]
        public void FilterLines_prefix_any_and_exact()
        {
            var rows = new[] { "Pipe 1-80", "pipework", "Slope Custom", null, "Lines", "Slope 1:60" };
            Func<string, string> id = s => s;
            Assert.Equal(new[] { "Pipe 1-80", "pipework" }, L.FilterLines(rows, id, L.PREFIX_STYLES, "  PIPE "));
            Assert.Equal(new[] { "Pipe 1-80", "pipework" }, L.FilterLines(rows, id, L.SLOPE_STYLES, "pipe"));
            Assert.Equal(new[] { "Pipe 1-80", "Slope Custom", "Slope 1:60" }, L.FilterLines(rows, id, L.PREFIX_STYLES, " "));
            Assert.Equal(new[] { "Pipe 1-80", "Slope Custom", "Slope 1:60" }, L.FilterLines(rows, id, L.PREFIX_STYLES, null));
            Assert.Equal(rows, L.FilterLines(rows, id, L.ANY_STYLE, "x"));
            Assert.Equal(new[] { "Lines" }, L.FilterLines(rows, id, "Lines", "Pipe"));
        }

        [Fact]
        public void InitialStyle_and_workset_follow_the_stored_values()
        {
            var styles = new List<string> { "Lines", "Pipe 1-80" };
            Assert.Equal(L.PREFIX_STYLES, L.InitialStyle(L.SLOPE_STYLES, styles));
            Assert.Equal(L.ANY_STYLE, L.InitialStyle(L.ANY_STYLE, styles));
            Assert.Equal("Lines", L.InitialStyle("Lines", styles));
            Assert.Equal(L.PREFIX_STYLES, L.InitialStyle("Gone", styles));
            Assert.Equal(L.PREFIX_STYLES, L.InitialStyle(null, styles));
            Assert.Equal(L.PREFIX_STYLES, L.InitialStyle(12L, styles));
            Assert.Equal("Site", L.InitialWorkset("Site", new List<string> { "Site" }));
            Assert.Equal(L.ANY_WORKSET, L.InitialWorkset("Other", new List<string> { "Site" }));
            Assert.Equal(L.ANY_WORKSET, L.InitialWorkset(null, new List<string>()));
        }

        [Fact]
        public void CustomPreset_reads_the_remembered_slopes_in_ironpython_order()
        {
            var prev = Json.ParseObj("{\"u7\": 60, \"u0\": \"45.5\", \"u9\": 80.0}");
            var preset = L.CustomPreset(new List<int> { 0, 7, 9, 3 }, i => "u" + i, prev);
            Assert.Equal(new[] { 0, 7, 9 }, preset.Keys.ToArray());
            Assert.Equal(45.5, preset[0]);
            Assert.Equal(60.0, preset[7]);
            Assert.Equal(80.0, preset[9]);
            // keys past the 7-slot table: IronPython's slot order, not insertion order
            var big = L.CustomPreset(new List<int> { 13, 0 }, i => "k", Json.ParseObj("{\"k\": 1}"));
            Assert.Equal(new[] { 0, 13 }, big.Keys.ToArray());
        }

        // ------------------------------------------------------------------
        // the dialog, against the IronPython run of the script's LinesWindow
        // ------------------------------------------------------------------

        private sealed class FakeCombo
        {
            public readonly List<object> Items = new List<object>();
            private int _i = -1;
            public string Text = "";
            public bool IsEnabled = true;
            public double Opacity = 1.0;
            public int SelectedIndex
            {
                get { return _i; }
                set { _i = value >= -1 && value < Items.Count ? value : -1; }
            }
            public object SelectedItem
            {
                get { return _i >= 0 && _i < Items.Count ? Items[_i] : null; }
                set { _i = Items.IndexOf(value); }
            }
        }

        /// <summary>LinesToPipesWindow, step for step, with fake controls and lines.</summary>
        private sealed class WindowSim
        {
            public FakeCombo CmbStyle = new FakeCombo(), CmbWorkset = new FakeCombo(), CmbSysType = new FakeCombo(),
                CmbPipeType = new FakeCombo(), CmbSegment = new FakeCombo(), CmbDia = new FakeCombo(),
                TxtPrefix = new FakeCombo(), TxtSlope = new FakeCombo(), TxtInvert = new FakeCombo(),
                TxtInfo = new FakeCombo(), TxtCount = new FakeCombo(), LblSlope = new FakeCombo(),
                StatusText = new FakeCombo();
            public JObj Result;
            private readonly List<(string style, string ws)> _rows;
            private readonly List<string> _segs, _pts, _sts;
            private readonly JObj _settings;
            private readonly int _markers;
            private int _defaulted;

            private List<(string style, string ws)> Collect(string ws)
            {
                return _rows.Where(r => string.IsNullOrEmpty(ws) || r.ws == ws).ToList();
            }

            private List<(string style, string ws)> Gather(string style, string ws, string prefix)
            {
                return L.FilterLines(Collect(ws), r => r.style, style, prefix);
            }

            public WindowSim(JObj sc)
            {
                _rows = sc.GetArr("rows").Cast<JArr>().Select(r => ((string)r[0], (string)r[1])).ToList();
                var styles = sc.GetArr("styles").Cast<string>().ToList();
                var worksets = sc.GetArr("worksets").Cast<string>().ToList();
                _pts = sc.GetArr("pt").Cast<string>().ToList();
                _sts = sc.GetArr("st").Cast<string>().ToList();
                _segs = sc.GetArr("seg").Cast<string>().ToList();
                _settings = sc.GetObj("settings");
                _markers = sc.GetInt("markers");

                CmbStyle.Items.Add(L.PREFIX_STYLES);
                CmbStyle.Items.Add(L.ANY_STYLE);
                CmbStyle.Items.AddRange(styles);
                CmbWorkset.Items.Add(L.ANY_WORKSET);
                CmbWorkset.Items.AddRange(worksets);
                CmbSysType.Items.AddRange(_sts);
                CmbSysType.SelectedIndex = 0;
                object want = _settings.Get("lines_sys_type");
                for (int i = 0; i < _sts.Count; i++)
                    if (Equals(_sts[i], want)) { CmbSysType.SelectedIndex = i; break; }
                CmbPipeType.Items.Add(L.AUTO_TYPE);
                CmbPipeType.Items.AddRange(_pts);
                CmbPipeType.SelectedIndex = 0;
                want = _settings.Get("lines_pipe_type");
                for (int i = 0; i < _pts.Count; i++)
                    if (Equals(_pts[i], want)) { CmbPipeType.SelectedIndex = i + 1; break; }
                CmbSegment.Items.Add(L.NO_SEGMENT);
                CmbSegment.Items.AddRange(_segs);
                CmbSegment.SelectedIndex = 0;
                want = _settings.Get("lines_segment");
                for (int i = 0; i < _segs.Count; i++)
                    if (Equals(_segs[i], want)) { CmbSegment.SelectedIndex = i + 1; break; }

                object pfxStored = _settings.Get("lines_prefix", "Pipe");
                TxtPrefix.Text = Py.Truthy(pfxStored) ? Py.Str(pfxStored) : "Pipe";
                CmbStyle.SelectedItem = L.InitialStyle(_settings.Get("lines_style"), styles);
                CmbWorkset.SelectedItem = L.InitialWorkset(_settings.Get("lines_workset"), worksets);
                var (style, ws) = Filters();
                string pfx = TxtPrefix.Text;
                var (relaxStyle, anyWs) = L.RelaxFilters(style, ws, (s, w) => Gather(s, w, pfx).Count > 0);
                if (relaxStyle != null) CmbStyle.SelectedItem = relaxStyle;
                if (anyWs) CmbWorkset.SelectedItem = L.ANY_WORKSET;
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
                RefreshCount();
            }

            private string Segment()
            {
                int i = CmbSegment.SelectedIndex;
                return i <= 0 || i > _segs.Count ? null : _segs[i - 1];
            }

            private void FillSizes()
            {
                string keep = CmbDia.Text;
                CmbDia.Items.Clear();
                if (Segment() != null)
                    foreach (double mm in new[] { 100.0, 150.0, 225.0 })
                        CmbDia.Items.Add(Py.Fmt("{:g}", mm));
                if (!string.IsNullOrEmpty(keep)) CmbDia.Text = keep;
            }

            private (string style, string ws) Filters()
            {
                object style = CmbStyle.SelectedItem;
                object ws = CmbWorkset.SelectedItem;
                return (style != null ? Py.Str(style) : L.PREFIX_STYLES,
                        ws == null || Equals(ws, L.ANY_WORKSET) ? null : Py.Str(ws));
            }

            public void RefreshCount()
            {
                var (style, ws) = Filters();
                var rows = Gather(style, ws, TxtPrefix.Text);
                int n = rows.Count;
                if (n > 0)
                {
                    var (styled, custom, defaulted) = L.SlopeBreakdown(rows.Select(r => r.style));
                    TxtCount.Text = L.CountText(n, styled, custom, defaulted);
                    TxtSlope.IsEnabled = defaulted > 0;
                    LblSlope.Opacity = defaulted != 0 ? 1.0 : 0.45;
                    _defaulted = defaulted;
                    return;
                }
                _defaulted = 0;
                if (!string.IsNullOrEmpty(ws) && Gather(style, null, TxtPrefix.Text).Count > 0)
                    TxtCount.Text = L.WrongWorksetText(Gather(style, null, TxtPrefix.Text).Select(r => r.ws), ws);
                else if (style != L.ANY_STYLE && style != L.SLOPE_STYLES && Collect(ws).Count > 0)
                    TxtCount.Text = L.WrongStyleText(style);
                else
                    TxtCount.Text = L.NO_LINES_TEXT;
            }

            public void Create()
            {
                double dia, invert;
                try
                {
                    dia = Py.Float(CmbDia.Text);
                    invert = _markers > 0 ? 0.0 : Py.Float(TxtInvert.Text);
                    if (dia <= 0) throw new ValueError("");
                }
                catch (Exception)
                {
                    StatusText.Text = "The diameter must be a positive number; the invert is in metres.";
                    return;
                }
                object stored = _settings.Get("lines_slope", 200.0);
                double slope = Py.Float(Py.Truthy(stored) ? stored : 200.0);
                if (_defaulted != 0)
                {
                    try
                    {
                        slope = Py.Float(TxtSlope.Text);
                        if (slope <= 0) throw new ValueError("");
                    }
                    catch (Exception)
                    {
                        StatusText.Text = Py.Fmt("{} line(s) have no slope in their style name - give them a " +
                                                 "positive default gradient.", _defaulted);
                        return;
                    }
                }
                var (style, ws) = Filters();
                if (Gather(style, ws, TxtPrefix.Text).Count == 0)
                {
                    StatusText.Text = "No straight model lines match.";
                    return;
                }
                int iPt = CmbPipeType.SelectedIndex;
                Result = new JObj
                {
                    { "style", style }, { "workset", ws }, { "dia_mm", dia }, { "prefix", TxtPrefix.Text },
                    { "slope_n", slope }, { "invert_m", invert },
                    { "pipe_type", iPt > 0 ? _pts[iPt - 1] : _pts[0] }, { "auto_type", iPt == 0 },
                    { "segment", Segment() }, { "sys_type", Py.At(_sts, CmbSysType.SelectedIndex) },
                };
            }

            public void Check(JObj want, string where)
            {
                Assert.True(Equals(want.Get("style"), CmbStyle.SelectedItem), where + " style");
                Assert.True(Equals(want.Get("ws"), CmbWorkset.SelectedItem), where + " ws");
                Assert.Equal(want.GetStr("count"), TxtCount.Text);
                Assert.Equal(want.GetBool("slope_en"), TxtSlope.IsEnabled);
                Assert.Equal(want.GetDouble("opacity"), LblSlope.Opacity);
                Assert.Equal(want.GetStr("dia"), CmbDia.Text);
                Assert.Equal(want.GetArr("dia_items").Cast<string>().ToList(), CmbDia.Items.Cast<string>().ToList());
                Assert.Equal(want.GetStr("slope"), TxtSlope.Text);
                Assert.Equal(want.GetStr("invert"), TxtInvert.Text);
                Assert.Equal(want.GetBool("invert_en"), TxtInvert.IsEnabled);
                Assert.Equal(want.GetStr("prefix"), TxtPrefix.Text);
                Assert.Equal(want.GetInt("sys_i"), CmbSysType.SelectedIndex);
                Assert.Equal(want.GetInt("pt_i"), CmbPipeType.SelectedIndex);
                Assert.Equal(want.GetInt("seg_i"), CmbSegment.SelectedIndex);
                Assert.Equal(want.GetStr("status"), StatusText.Text);
            }
        }

        public static IEnumerable<object[]> WindowCases()
        {
            int n = Load("window.json").Count;
            for (int i = 0; i < n; i++) yield return new object[] { i };
        }

        [Theory]
        [MemberData(nameof(WindowCases))]
        public void Dialog_matches_the_ironpython_run(int index)
        {
            var c = (JObj)Load("window.json")[index];
            JObj sc = c.GetObj("in");
            JObj gold = c.GetObj("out");
            var w = new WindowSim(sc);
            w.Check(gold.GetObj("init"), "init");
            JArr steps = sc.GetArr("steps");
            JArr wants = gold.GetArr("steps");
            for (int k = 0; k < steps.Count; k++)
            {
                var step = (JArr)steps[k];
                string kind = (string)step[0];
                if (kind == "style") { w.CmbStyle.SelectedItem = step[1]; w.RefreshCount(); }
                else if (kind == "ws") { w.CmbWorkset.SelectedItem = step[1]; w.RefreshCount(); }
                else if (kind == "prefix") { w.TxtPrefix.Text = (string)step[1]; w.RefreshCount(); }
                else
                {
                    w.CmbDia.Text = (string)step[1];
                    w.TxtSlope.Text = (string)step[2];
                    if (step[3] != null) w.TxtInvert.Text = (string)step[3];
                    w.StatusText.Text = "";
                    w.Result = null;
                    w.Create();
                }
                var want = (JObj)wants[k];
                w.Check(want, "step " + k);
                if (kind == "create")
                {
                    object wr = want.Get("result");
                    if (wr == null) Assert.Null(w.Result);
                    else Assert.Equal(Json.Dumps(wr, sortKeys: true), Json.Dumps(w.Result, sortKeys: true));
                }
            }
        }

        // ------------------------------------------------------------------
        // the build record and the update scope, against the IronPython run
        // ------------------------------------------------------------------

        public static IEnumerable<object[]> RecordCases()
        {
            int n = Load("record.json").Count;
            for (int i = 0; i < n; i++) yield return new object[] { i };
        }

        // the fake elements of the harness: "DEAD" raises on UniqueId
        private static bool Alive(object uid, out string s)
        {
            s = uid as string;
            return s != null && s != "DEAD";
        }

        private static (List<(string, List<string>)> built, List<(string, List<string>)> fittings, List<string> kept)
            Results(JObj c, List<string> lineUids)
        {
            var built = new List<(string, List<string>)>();
            foreach (JArr kv in c.GetArr("pieces"))
            {
                var got = new List<string>();
                foreach (object u in (JArr)kv[1])
                    if (Alive(u, out string s)) got.Add(s);
                built.Add((lineUids[(int)(long)kv[0]], got));
            }
            var fittings = new List<(string, List<string>)>();
            foreach (JArr f in c.GetArr("fittings"))
                if (Alive(f[0], out string fs))
                    fittings.Add((fs, ((JArr)f[1]).Select(i => lineUids[(int)(long)i]).ToList()));
            var kept = new List<string>();
            foreach (object u in c.GetArr("reused"))
                if (Alive(u, out string s)) kept.Add(s);
            return (built, fittings, kept);
        }

        private static string RecordText(JObj c, JObj linePipes, JObj fittingLines, List<string> lineUids)
        {
            JObj o = c.GetObj("opt");
            var custom = new JObj();
            var slopes = c.GetArr("slopes").Cast<JArr>().ToDictionary(kv => (int)(long)kv[0], kv => Py.Float(kv[1]));
            foreach (object i in c.GetArr("custom_idx"))
                if (slopes.ContainsKey((int)(long)i)) custom[lineUids[(int)(long)i]] = slopes[(int)(long)i];
            JArr pick = c.GetArr("pick");
            JObj rec = L.MakeRecord(linePipes, fittingLines, o.GetStr("style"), o.GetStr("workset"),
                                    o.GetDouble("dia_mm"), o.GetDouble("invert_m"), o.GetDouble("slope_n"),
                                    o.GetStr("pipe_type"), o.GetBool("auto_type"), o.GetStr("sys_type"),
                                    o.GetStr("segment"), (Py.Float(pick[0]), Py.Float(pick[1])), o.GetStr("prefix"),
                                    c.GetInt("markers") > 0, custom, L.RecordUids(linePipes), "now");
            rec.Remove("when");
            return Json.Dumps(rec, indent: 2, sortKeys: true);
        }

        // IronPython 2.7's json writes ", " before each newline when indenting; Json.Dumps writes ","
        private static string NoTrailingSpaces(string s)
        {
            return string.Join("\n", s.Replace("\r\n", "\n").Split('\n').Select(x => x.TrimEnd(' ')));
        }

        [Theory]
        [MemberData(nameof(RecordCases))]
        public void LinesToPipes_record_matches_the_ironpython_run(int index)
        {
            var c = (JObj)Load("record.json")[index];
            JObj sc = c.GetObj("in");
            JObj gold = c.GetObj("ltp");
            JObj prev = sc.GetObj("prev");
            var lineUids = sc.GetArr("lines").Cast<string>().ToList();
            var (built, fittings, _) = Results(sc, lineUids);
            JObj linePipes = L.MergeLinePipes(L.RecordObj(prev, "line_pipes"), built);
            JObj fittingLines = L.MergeFittingLines(L.RecordObj(prev, "fitting_lines"), fittings);
            var log = new List<string>
            {
                Py.Fmt("Build recorded ({} element(s)) - the next run updates these pipes in place.",
                       L.RecordUids(linePipes).Count),
            };
            Assert.Equal(gold.GetArr("log").Cast<string>().ToList(), log);
            Assert.Equal(NoTrailingSpaces(gold.GetStr("record")), RecordText(sc, linePipes, fittingLines, lineUids));
        }

        [Theory]
        [MemberData(nameof(RecordCases))]
        public void UpdatePipes_scope_sweep_and_record_match_the_ironpython_run(int index)
        {
            var c = (JObj)Load("record.json")[index];
            JObj sc = c.GetObj("in");
            JObj gold = c.GetObj("up");
            JObj prev = sc.GetObj("prev");
            var lineUids = sc.GetArr("lines").Cast<string>().ToList();
            var log = new List<string>();
            var deleted = new List<string>();
            int FakeDelete(List<string> uids, string label)
            {
                deleted.Add(label + " " + string.Join(",", Py.Sorted(uids)));
                return uids.Count(u => !u.StartsWith("gone", StringComparison.Ordinal));
            }

            JObj prevLinePipes = L.RecordObj(prev, "line_pipes");
            JObj prevFittingLines = L.RecordObj(prev, "fitting_lines");
            JArr prevFittingUids = L.RecordArr(prev, "fitting_uids");
            string text = null;
            var reuse = new Dictionary<int, List<string>>();
            var reusable = new List<string>();
            if (prevLinePipes.Count == 0)
            {
                log.Add("ALERT Nothing updatable is recorded for this model (or the record is from an older pyMEP) " +
                        "- run Lines to Pipes first; every build it records can then be updated here.");
            }
            else
            {
                var scope = new HashSet<string>(lineUids);
                log.Add(Py.Fmt("Scope: **{}** line(s) - **{}** recorded (updated in place), **{}** new to the " +
                               "record (created fresh).", lineUids.Count, U.InScope(prevLinePipes, scope).Count,
                               U.Fresh(scope, prevLinePipes).Count));
                for (int i = 0; i < lineUids.Count; i++)
                {
                    var pool = new List<string>();
                    foreach (object u in prevLinePipes.Get(lineUids[i]) as JArr ?? new JArr())
                    {
                        // the harness's doc.GetElement: "p..." is a Pipe, "x..." raises, else None
                        if (u is string s && s.StartsWith("p", StringComparison.Ordinal))
                        {
                            pool.Add(s);
                            if (!reusable.Contains(s)) reusable.Add(s);
                        }
                    }
                    if (pool.Count > 0) reuse[i] = pool;
                }
                var (delFits, legacyKept) = U.FittingsToDelete(prevFittingLines, prevFittingUids, scope, prevLinePipes);
                if (legacyKept)
                    log.Add("! this record predates per-line fittings - update with a filter covering ALL recorded " +
                            "lines once to upgrade it; fittings are kept this run (blocked pipes get fresh " +
                            "replacements).");
                if (delFits.Count > 0)
                    log.Add(Py.Fmt("Fittings removed in scope: **{}** - existing pipes stay and are re-graded in " +
                                   "place, so drawing tags keep their host.",
                                   FakeDelete(delFits, "remove the scope's fittings")));
                var (built, fittings, kept) = Results(sc, lineUids);
                List<string> stale = U.Stale(reusable, new HashSet<string>(kept));
                if (stale.Count > 0)
                {
                    int gone2 = FakeDelete(stale, "sweep stale pipes");
                    if (gone2 != 0) log.Add(Py.Fmt("Stale old pipe(s) swept: **{}**.", gone2));
                }
                JObj linePipes = U.MergeLinePipes(prevLinePipes, built, scope);
                JObj fittingLines = U.MergeFittingLines(prevFittingLines, delFits, fittings);
                log.Add(Py.Fmt("Build recorded ({} element(s)) - the next run updates these pipes in place.",
                               L.RecordUids(linePipes).Count));
                text = RecordText(sc, linePipes, fittingLines, lineUids);
            }

            Assert.Equal(gold.GetArr("log").Cast<string>().ToList(), log);
            Assert.Equal(gold.GetArr("deleted").Cast<JArr>()
                             .Select(d => (string)d[0] + " " + string.Join(",", ((JArr)d[1]).Cast<string>())).ToList(),
                         deleted);
            Assert.Equal(gold.GetArr("reusable").Cast<string>().ToList(), Py.Sorted(reusable));
            JObj wantReuse = gold.GetObj("reuse");
            Assert.Equal(wantReuse.Count, reuse.Count);
            foreach (var kv in reuse)
                Assert.Equal(((JArr)wantReuse[Py.Str(kv.Key)]).Cast<string>().ToList(), kv.Value);
            object wantText = gold.Get("record");
            if (wantText == null) Assert.Null(text);
            else Assert.Equal(NoTrailingSpaces((string)wantText), text);
        }
    }
}
