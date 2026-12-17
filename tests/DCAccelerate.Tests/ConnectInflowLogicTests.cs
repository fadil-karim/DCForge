using System.Collections.Generic;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// ConnectInflowLogic (Connect Inflow to Collector's pure helpers) against
    /// golden values from the original expressions of
    /// 03_ConnectInflow.pushbutton/script.py run under IronPython 2.7
    /// (generator: scratchpad/inflow/gold_inflow.py). There is no Python test
    /// for this script.
    /// </summary>
    public class ConnectInflowLogicTests
    {
        public static IEnumerable<object[]> DiaIdxCases()
        {
            var cases = new List<((string, string)[] opts, string want, int idx)>
            {
            (new (string, string)[] {}, null, 0),
            (new (string, string)[] {}, "", 0),
            (new (string, string)[] {}, "(outlet connector size)", 0),
            (new (string, string)[] {}, "A", 0),
            (new (string, string)[] {}, "DIA", 0),
            (new (string, string)[] {}, "B", 0),
            (new (string, string)[] {}, "Width", 0),
            (new (string, string)[] {}, "nothing", 0),
            (new (string, string)[] {}, "Z", 0),
            (new (string, string)[] {("conn", null)}, null, 0),
            (new (string, string)[] {("conn", null)}, "", 0),
            (new (string, string)[] {("conn", null)}, "(outlet connector size)", 0),
            (new (string, string)[] {("conn", null)}, "A", 0),
            (new (string, string)[] {("conn", null)}, "DIA", 0),
            (new (string, string)[] {("conn", null)}, "B", 0),
            (new (string, string)[] {("conn", null)}, "Width", 0),
            (new (string, string)[] {("conn", null)}, "nothing", 0),
            (new (string, string)[] {("conn", null)}, "Z", 0),
            (new (string, string)[] {("conn", null), ("param", "A"), ("param", "DIA")}, null, 0),
            (new (string, string)[] {("conn", null), ("param", "A"), ("param", "DIA")}, "", 0),
            (new (string, string)[] {("conn", null), ("param", "A"), ("param", "DIA")}, "(outlet connector size)", 0),
            (new (string, string)[] {("conn", null), ("param", "A"), ("param", "DIA")}, "A", 1),
            (new (string, string)[] {("conn", null), ("param", "A"), ("param", "DIA")}, "DIA", 2),
            (new (string, string)[] {("conn", null), ("param", "A"), ("param", "DIA")}, "B", 0),
            (new (string, string)[] {("conn", null), ("param", "A"), ("param", "DIA")}, "Width", 0),
            (new (string, string)[] {("conn", null), ("param", "A"), ("param", "DIA")}, "nothing", 0),
            (new (string, string)[] {("conn", null), ("param", "A"), ("param", "DIA")}, "Z", 0),
            (new (string, string)[] {("param", "A"), ("param", "DIA"), ("param", "Diameter")}, null, 1),
            (new (string, string)[] {("param", "A"), ("param", "DIA"), ("param", "Diameter")}, "", 1),
            (new (string, string)[] {("param", "A"), ("param", "DIA"), ("param", "Diameter")}, "(outlet connector size)", 1),
            (new (string, string)[] {("param", "A"), ("param", "DIA"), ("param", "Diameter")}, "A", 0),
            (new (string, string)[] {("param", "A"), ("param", "DIA"), ("param", "Diameter")}, "DIA", 1),
            (new (string, string)[] {("param", "A"), ("param", "DIA"), ("param", "Diameter")}, "B", 1),
            (new (string, string)[] {("param", "A"), ("param", "DIA"), ("param", "Diameter")}, "Width", 1),
            (new (string, string)[] {("param", "A"), ("param", "DIA"), ("param", "Diameter")}, "nothing", 1),
            (new (string, string)[] {("param", "A"), ("param", "DIA"), ("param", "Diameter")}, "Z", 1),
            (new (string, string)[] {("param", "Height"), ("param", "Width")}, null, 0),
            (new (string, string)[] {("param", "Height"), ("param", "Width")}, "", 0),
            (new (string, string)[] {("param", "Height"), ("param", "Width")}, "(outlet connector size)", 0),
            (new (string, string)[] {("param", "Height"), ("param", "Width")}, "A", 0),
            (new (string, string)[] {("param", "Height"), ("param", "Width")}, "DIA", 0),
            (new (string, string)[] {("param", "Height"), ("param", "Width")}, "B", 0),
            (new (string, string)[] {("param", "Height"), ("param", "Width")}, "Width", 1),
            (new (string, string)[] {("param", "Height"), ("param", "Width")}, "nothing", 0),
            (new (string, string)[] {("param", "Height"), ("param", "Width")}, "Z", 0),
            (new (string, string)[] {("param", "x"), ("param", "D"), ("param", "DIA")}, null, 2),
            (new (string, string)[] {("param", "x"), ("param", "D"), ("param", "DIA")}, "", 2),
            (new (string, string)[] {("param", "x"), ("param", "D"), ("param", "DIA")}, "(outlet connector size)", 2),
            (new (string, string)[] {("param", "x"), ("param", "D"), ("param", "DIA")}, "A", 2),
            (new (string, string)[] {("param", "x"), ("param", "D"), ("param", "DIA")}, "DIA", 2),
            (new (string, string)[] {("param", "x"), ("param", "D"), ("param", "DIA")}, "B", 2),
            (new (string, string)[] {("param", "x"), ("param", "D"), ("param", "DIA")}, "Width", 2),
            (new (string, string)[] {("param", "x"), ("param", "D"), ("param", "DIA")}, "nothing", 2),
            (new (string, string)[] {("param", "x"), ("param", "D"), ("param", "DIA")}, "Z", 2),
            (new (string, string)[] {("param", "A"), ("conn", null), ("param", "B")}, null, 0),
            (new (string, string)[] {("param", "A"), ("conn", null), ("param", "B")}, "", 0),
            (new (string, string)[] {("param", "A"), ("conn", null), ("param", "B")}, "(outlet connector size)", 1),
            (new (string, string)[] {("param", "A"), ("conn", null), ("param", "B")}, "A", 0),
            (new (string, string)[] {("param", "A"), ("conn", null), ("param", "B")}, "DIA", 0),
            (new (string, string)[] {("param", "A"), ("conn", null), ("param", "B")}, "B", 2),
            (new (string, string)[] {("param", "A"), ("conn", null), ("param", "B")}, "Width", 0),
            (new (string, string)[] {("param", "A"), ("conn", null), ("param", "B")}, "nothing", 0),
            (new (string, string)[] {("param", "A"), ("conn", null), ("param", "B")}, "Z", 0),
            (new (string, string)[] {("param", "(outlet connector size)"), ("param", "Z")}, null, 0),
            (new (string, string)[] {("param", "(outlet connector size)"), ("param", "Z")}, "", 0),
            (new (string, string)[] {("param", "(outlet connector size)"), ("param", "Z")}, "(outlet connector size)", 0),
            (new (string, string)[] {("param", "(outlet connector size)"), ("param", "Z")}, "A", 0),
            (new (string, string)[] {("param", "(outlet connector size)"), ("param", "Z")}, "DIA", 0),
            (new (string, string)[] {("param", "(outlet connector size)"), ("param", "Z")}, "B", 0),
            (new (string, string)[] {("param", "(outlet connector size)"), ("param", "Z")}, "Width", 0),
            (new (string, string)[] {("param", "(outlet connector size)"), ("param", "Z")}, "nothing", 0),
            (new (string, string)[] {("param", "(outlet connector size)"), ("param", "Z")}, "Z", 1),
            };
            foreach (var c in cases)
                yield return new object[] { c.opts, c.want, c.idx };
        }

        [Theory]
        [MemberData(nameof(DiaIdxCases))]
        public void DiaParamIndex_matches_ironpython((string, string)[] opts, string want, int idx)
        {
            var list = new List<(string mode, string name)>();
            foreach (var o in opts) list.Add(o);
            Assert.Equal(idx, ConnectInflowLogic.DiaParamIndex(list, want));
        }

        [Fact]
        public void DiaParamIndex_ignores_a_stored_non_text_value()
        {
            var opts = new List<(string mode, string name)> { ("param", "A"), ("param", "DIA") };
            Assert.Equal(1, ConnectInflowLogic.DiaParamIndex(opts, 5L));
        }

        [Fact]
        public void Validate_matches_ironpython()
        {
            var cases = new List<(string slope, bool regrade, string mslope, string fixedDia, string mainDia, double? mainDiaFt,
                                  bool keepInvert, string invert, string error, double? eSlope, double? eMainSlope,
                                  double? eFixed, double? eMainDia, double? eInvert)>
            {
            ("100", false, "", "", "", null, true, "", null, 100.0, null, null, null, null),
            (" 80 ", false, "", "", "", null, true, "", null, 80.0, null, null, null, null),
            ("0", false, "", "", "", null, true, "", "The gradient must be a positive number (the n of 1:n).", null, null, null, null, null),
            ("-5", false, "", "", "", null, true, "", "The gradient must be a positive number (the n of 1:n).", null, null, null, null, null),
            ("abc", false, "", "", "", null, true, "", "The gradient must be a positive number (the n of 1:n).", null, null, null, null, null),
            ("", false, "", "", "", null, true, "", "The gradient must be a positive number (the n of 1:n).", null, null, null, null, null),
            ("1,5", false, "", "", "", null, true, "", "The gradient must be a positive number (the n of 1:n).", null, null, null, null, null),
            ("1e2", false, "", "", "", null, true, "", null, 100.0, null, null, null, null),
            ("nan", false, "", "", "", null, true, "", null, double.NaN, null, null, null, null),
            ("inf", false, "", "", "", null, true, "", null, double.PositiveInfinity, null, null, null, null),
            ("60", true, "200", "", "", null, true, "", null, 60.0, 200.0, null, null, null),
            ("60", true, "0", "", "", null, true, "", "The main's gradient must be a positive number (the n of 1:n).", null, null, null, null, null),
            ("60", true, "x", "", "", null, true, "", "The main's gradient must be a positive number (the n of 1:n).", null, null, null, null, null),
            ("60", false, "x", "", "", null, true, "", null, 60.0, null, null, null, null),
            ("60", false, "", "150", "", null, true, "", null, 60.0, null, 150.0, null, null),
            ("60", false, "", "  ", "", null, true, "", null, 60.0, null, null, null, null),
            ("60", false, "", "-1", "", null, true, "", "Fixed dia must be a positive number of mm (or left empty).", null, null, null, null, null),
            ("60", false, "", "a", "", null, true, "", "Fixed dia must be a positive number of mm (or left empty).", null, null, null, null, null),
            ("60", false, "", "", "300", 0.98425196850393692, true, "", null, 60.0, null, null, null, null),
            ("60", false, "", "", "300.4", 0.98425196850393692, true, "", null, 60.0, null, null, null, null),
            ("60", false, "", "", "300.6", 0.98425196850393692, true, "", null, 60.0, null, null, 300.60000000000002, null),
            ("60", false, "", "", "450", 0.98425196850393692, true, "", null, 60.0, null, null, 450.0, null),
            ("60", false, "", "", "0", 0.98425196850393692, true, "", "The main's diameter must be a positive number of mm.", null, null, null, null, null),
            ("60", false, "", "", "big", 0.98425196850393692, true, "", "The main's diameter must be a positive number of mm.", null, null, null, null, null),
            ("60", false, "", "", "", null, false, "12.345", null, 60.0, null, null, null, 12.345000000000001),
            ("60", false, "", "", "", null, false, "-3", null, 60.0, null, null, null, -3.0),
            ("60", false, "", "", "", null, false, "", "Type the upstream invert level in metres, or tick 'keep it where it currently is'.", null, null, null, null, null),
            ("60", false, "", "", "", null, false, "x", "Type the upstream invert level in metres, or tick 'keep it where it currently is'.", null, null, null, null, null),
            ("60", true, "120", "110", "375", 0.98425196850393692, false, "41.5", null, 60.0, 120.0, 110.0, 375.0, 41.5),
            };
            foreach (var c in cases)
            {
                string error;
                ConnectInflowLogic.Inputs r = ConnectInflowLogic.Validate(c.slope, c.regrade, c.mslope, c.fixedDia,
                    c.mainDia, c.mainDiaFt, c.keepInvert, c.invert, out error);
                Assert.Equal(c.error, error);
                if (c.error != null)
                {
                    Assert.Null(r);
                    continue;
                }
                Ulp.Same(c.eSlope.Value, r.Slope, "slope " + c.slope);
                Same(c.eMainSlope, r.MainSlope);
                Same(c.eFixed, r.FixedDia);
                Same(c.eMainDia, r.MainDia);
                Same(c.eInvert, r.InvertM);
            }
        }

        private static void Same(double? expected, double? actual)
        {
            Assert.Equal(expected.HasValue, actual.HasValue);
            if (expected.HasValue) Ulp.Same(expected.Value, actual.Value);
        }

        private static readonly Dictionary<string, string> Texts = new Dictionary<string, string>
        {
            { "row|STORMWATER - IN|12|3", "STORMWATER - IN   (12 placed, 3 to connect)" },
            { "row|Node|0|0", "Node   (0 placed, 0 to connect)" },
            { "row|G\u00e9n|5|5", "G\u00e9n   (5 placed, 5 to connect)" },
            { "nomatch|abc", "Nothing matches 'abc'." },
            { "nomatch|x y", "Nothing matches 'x y'." },
            { "selitem|1", "(1 node(s) chosen by selection)" },
            { "selstat|1", "Connecting the 1 SELECTED node(s)." },
            { "selitem|7", "(7 node(s) chosen by selection)" },
            { "selstat|7", "Connecting the 7 SELECTED node(s)." },
            { "conn|100.0", "(outlet connector size)   (100 mm)" },
            { "conn|110.20000000000000", "(outlet connector size)   (110 mm)" },
            { "conn|159.69999999999999", "(outlet connector size)   (160 mm)" },
            { "conn|1.0", "(outlet connector size)   (1 mm)" },
            { "conn|0.40000000000000002", "(outlet connector size)   (0 mm)" },
            { "param|DIA|150.0", "DIA   (150 mm)" },
            { "param|Width|None", "Width" },
            { "param|R|37.799999999999997", "R   (38 mm)" },
            { "maindia|0.98425196850393692", "300" },
            { "maininfo|0.98425196850393692", "Main: 'Pipe 1' (300 mm), tee junctions" },
            { "maindia|0.5", "152" },
            { "maininfo|0.5", "Main: 'Pipe 1' (152 mm), tee junctions" },
            { "maindia|1.1000000000000001", "335" },
            { "maininfo|1.1000000000000001", "Main: 'Pipe 1' (335 mm), tee junctions" },
            { "maindia|0.73917322834645671", "225" },
            { "maininfo|0.73917322834645671", "Main: 'Pipe 1' (225 mm), tee junctions" },
            { "grad|100.0", "100" },
            { "gradhint|100.0", "The main currently falls at about 1:100. Tick to re-grade it BEFORE the branches are drawn - the chosen end stays put, the other moves." },
            { "grad|87.299999999999997", "87" },
            { "gradhint|87.299999999999997", "The main currently falls at about 1:87. Tick to re-grade it BEFORE the branches are drawn - the chosen end stays put, the other moves." },
            { "grad|250.59999999999999", "251" },
            { "gradhint|250.59999999999999", "The main currently falls at about 1:251. Tick to re-grade it BEFORE the branches are drawn - the chosen end stays put, the other moves." },
            { "grad|40.200000000000003", "40" },
            { "gradhint|40.200000000000003", "The main currently falls at about 1:40. Tick to re-grade it BEFORE the branches are drawn - the chosen end stays put, the other moves." },
            { "slope|100.0", "100" },
            { "slope|80", "80" },
            { "slope|66.5", "66.5" },
            { "slope|'120'", "120" },
            { "slope|'1e3'", "1000" },
            { "slope|0.001", "0.001" },
            { "slope|1234567.0", "1.23457e+06" },
        };

        [Fact]
        public void Dialog_texts_match_ironpython()
        {
            Assert.Equal(Texts["row|STORMWATER - IN|12|3"], ConnectInflowLogic.RowLabel("STORMWATER - IN", 12, 3));
            Assert.Equal(Texts["row|Node|0|0"], ConnectInflowLogic.RowLabel("Node", 0, 0));
            Assert.Equal(Texts["row|G\u00e9n|5|5"], ConnectInflowLogic.RowLabel("G\u00e9n", 5, 5));
            Assert.Equal(Texts["nomatch|abc"], ConnectInflowLogic.NoMatch("abc"));
            Assert.Equal(Texts["nomatch|x y"], ConnectInflowLogic.NoMatch("x y"));
            Assert.Equal(Texts["selitem|1"], ConnectInflowLogic.SelectionTypeItem(1));
            Assert.Equal(Texts["selstat|1"], ConnectInflowLogic.SelectionStatus(1));
            Assert.Equal(Texts["selitem|7"], ConnectInflowLogic.SelectionTypeItem(7));
            Assert.Equal(Texts["selstat|7"], ConnectInflowLogic.SelectionStatus(7));
            Assert.Equal(Texts["conn|100.0"], ConnectInflowLogic.ConnOptionText(100.0));
            Assert.Equal(Texts["conn|110.20000000000000"], ConnectInflowLogic.ConnOptionText(110.2));
            Assert.Equal(Texts["conn|159.69999999999999"], ConnectInflowLogic.ConnOptionText(159.7));
            Assert.Equal(Texts["conn|1.0"], ConnectInflowLogic.ConnOptionText(1.0));
            Assert.Equal(Texts["conn|0.40000000000000002"], ConnectInflowLogic.ConnOptionText(0.4));
            Assert.Equal(Texts["param|DIA|150.0"], ConnectInflowLogic.ParamOptionText("DIA", 150.0));
            Assert.Equal(Texts["param|Width|None"], ConnectInflowLogic.ParamOptionText("Width", null));
            Assert.Equal(Texts["param|R|37.799999999999997"], ConnectInflowLogic.ParamOptionText("R", 37.8));
            foreach (var d in new[] { ("0.98425196850393692", 300.0 / 304.8), ("0.5", 0.5),
                                      ("1.1000000000000001", 1.1), ("0.73917322834645671", 225.3 / 304.8) })
            {
                Assert.Equal(Texts["maindia|" + d.Item1], ConnectInflowLogic.MainDiaText(d.Item2));
                Assert.Equal(Texts["maininfo|" + d.Item1], ConnectInflowLogic.MainInfoText("Pipe 1", d.Item2));
            }
            var empty = new JObj();
            foreach (var g in new[] { ("100.0", 100.0), ("87.299999999999997", 87.3), ("250.59999999999999", 250.6),
                                      ("40.200000000000003", 40.2) })
            {
                (string slope, string hint) = ConnectInflowLogic.MainSlopeTexts(g.Item2, empty);
                Assert.Equal(Texts["grad|" + g.Item1], slope);
                Assert.Equal(Texts["gradhint|" + g.Item1], hint);
            }
            foreach (var s in new[] { ("100.0", (object)100.0), ("80", 80L), ("66.5", 66.5), ("'120'", "120"),
                                      ("'1e3'", "1e3"), ("0.001", 0.001), ("1234567.0", 1234567.0) })
                Assert.Equal(Texts["slope|" + s.Item1],
                             ConnectInflowLogic.SlopeText(new JObj { { ConnectInflowLogic.KEY_SLOPE, s.Item2 } }));
        }

        [Fact]
        public void Slope_text_defaults_to_100_and_a_level_main_shows_it()
        {
            Assert.Equal("100", ConnectInflowLogic.SlopeText(new JObj()));
            (string slope, string hint) = ConnectInflowLogic.MainSlopeTexts(null, new JObj { { "nodes_slope", 75.0 } });
            Assert.Equal("75", slope);
            Assert.Equal("The main is currently LEVEL. Tick to re-grade it before the branches are drawn - " +
                         "the chosen end stays put, the other moves.", hint);
            Assert.Throws<ValueError>(() => ConnectInflowLogic.SlopeText(new JObj { { "nodes_slope", "steep" } }));
        }

        [Fact]
        public void Scope_lines_match_ironpython()
        {
            var cases = new List<(string label, int ni, int nt, double slope, double? fixedDia, string mode, string param,
                                  string expected)>
            {
            ("Cat : Fam : T", 10, 4, 100.0, null, "conn", null, "**Cat : Fam : T**: 10 in scope, **4** unconnected to pipe up; gradient **1:100**; dia from **(outlet connector size)**."),
            ("Cat : Fam : T [WS]", 10, 0, 66.5, 150.0, "param", "DIA", "**Cat : Fam : T [WS]**: 10 in scope, **0** unconnected to pipe up; gradient **1:66.5**; dia from **fixed 150 mm**."),
            ("3 selected node(s)", 3, 2, 80.0, null, "param", "Width", "**3 selected node(s)**: 3 in scope, **2** unconnected to pipe up; gradient **1:80**; dia from **Width**."),
            ("x", 1, 1, 40.0, null, "auto", null, "**x**: 1 in scope, **1** unconnected to pipe up; gradient **1:40**; dia from **auto (connector, then DIA)**."),
            ("x", 1, 1, 1250.0, 99.700000000000003, "conn", null, "**x**: 1 in scope, **1** unconnected to pipe up; gradient **1:1250**; dia from **fixed 100 mm**."),
            ("y", 2, 2, 0.5, null, "param", "", "**y**: 2 in scope, **2** unconnected to pipe up; gradient **1:0.5**; dia from **auto (connector, then DIA)**."),
            };
            foreach (var c in cases)
                Assert.Equal(c.expected, ConnectInflowLogic.ScopeLine(c.label, c.ni, c.nt, c.slope, c.fixedDia,
                                                                     c.mode, c.param));
        }

        [Fact]
        public void Branch_lines_match_ironpython()
        {
            var cases = new List<(string pt, string st, double? inv, string expected)>
            {
            (null, null, null, "Branch pipe type: **same as the main**; system: **same as the main**; upstream invert: keep as lies."),
            ("PVC", "SW", 41.234600000000000, "Branch pipe type: **PVC**; system: **SW**; upstream invert: **41.235 m** (fixed)."),
            ("", null, -3.0, "Branch pipe type: ****; system: **same as the main**; upstream invert: **-3.000 m** (fixed)."),
            (null, "Storm", 0.0, "Branch pipe type: **same as the main**; system: **Storm**; upstream invert: **0.000 m** (fixed)."),
            };
            foreach (var c in cases)
                Assert.Equal(c.expected, ConnectInflowLogic.BranchLine(c.pt, c.st, c.inv));
        }

        [Fact]
        public void Summary_lines_match_ironpython()
        {
            var cases = new List<(bool main, int done, int todo, int segs, int cols, int notes, string[] missed, int failed,
                                  string[] expected)>
            {
            (true, 3, 4, 5, 1, 0, new string[0], 1, new[] {"- Nodes piped into the main: **3** of 4 in one go (tee junctions; the main is now 5 segment(s))", "- Failed / skipped: **1**"}),
            (false, 2, 9, 0, 2, 3, new[] {"N1", "N2"}, 7, new[] {"- Nodes piped: **2** of 9 in one go, each into the pipe its rotation found (2 collector network(s) touched)", "- Fitting notes: **3** (see above)", "- Nodes whose ARROW hits no collector pipe (skipped, NOT connected): **2** - N1, N2. Rotate them to face the collector (or pre-select a main pipe to force it) and run again.", "- Failed / skipped: **7**"}),
            (false, 0, 13, 0, 0, 0, new[] {"N0", "N1", "N2", "N3", "N4", "N5", "N6", "N7", "N8", "N9", "N10", "N11", "N12"}, 13, new[] {"- Nodes piped: **0** of 13 in one go, each into the pipe its rotation found (0 collector network(s) touched)", "- Nodes whose ARROW hits no collector pipe (skipped, NOT connected): **13** - N0, N1, N2, N3, N4, N5, N6, N7, N8, N9, N10, N11 .... Rotate them to face the collector (or pre-select a main pipe to force it) and run again.", "- Failed / skipped: **13**"}),
            (false, 0, 12, 0, 0, 0, new[] {"N0", "N1", "N2", "N3", "N4", "N5", "N6", "N7", "N8", "N9", "N10", "N11"}, 12, new[] {"- Nodes piped: **0** of 12 in one go, each into the pipe its rotation found (0 collector network(s) touched)", "- Nodes whose ARROW hits no collector pipe (skipped, NOT connected): **12** - N0, N1, N2, N3, N4, N5, N6, N7, N8, N9, N10, N11. Rotate them to face the collector (or pre-select a main pipe to force it) and run again.", "- Failed / skipped: **12**"}),
            (true, 0, 1, 1, 1, 0, new string[0], 0, new[] {"- Nodes piped into the main: **0** of 1 in one go (tee junctions; the main is now 1 segment(s))"}),
            };
            foreach (var c in cases)
                Assert.Equal(c.expected, ConnectInflowLogic.SummaryLines(c.main, c.done, c.todo, c.segs, c.cols, c.notes,
                                                                        c.missed, c.failed));
        }

        [Fact]
        public void Plan_length_filter_matches_ironpython()
        {
            var cases = new List<(double ax, double ay, double bx, double by, bool tooShort)>
            {
            (0.0, 0.0, 1.5, 0.0, false),
            (0.0, 0.0, 1.4999000000000000, 0.0, true),
            (1.0, 2.0, 1.8999999999999999, 3.2000000000000002, false),
            (0.0, 0.0, 0.0, 0.0, true),
            (5.0, 5.0, 5.9000000000000004, 6.2000000000000002, false),
            (0.29999999999999999, 0.10000000000000001, 1.2000000000000000, 1.3000000000000000, false),
            };
            foreach (var c in cases)
                Assert.Equal(c.tooShort, ConnectInflowLogic.TooShortInPlan((c.ax, c.ay, 9.0), (c.bx, c.by, -2.0)));
        }

        [Fact]
        public void Pipes_workset_items_match_ironpython()
        {
            var cases = new List<(string[] ws, string[] expected)>
            {
            (new[] {"B", "a", "", "B", "c"}, new[] {"a", "B", "c"}),
            (new string[0], new string[0]),
            (new[] {"", ""}, new string[0]),
            (new[] {"Zeta", "alpha", "Beta", "alpha"}, new[] {"alpha", "Beta", "Zeta"}),
            };
            foreach (var c in cases)
                Assert.Equal(c.expected, ConnectInflowLogic.PipesWorksetItems(c.ws));
        }

        [Fact]
        public void Dia_param_setting()
        {
            Assert.Equal(ConnectFixtures.CONNECTOR_DIA, ConnectInflowLogic.DiaParamSetting("conn", null));
            Assert.Equal("DIA", ConnectInflowLogic.DiaParamSetting("param", "DIA"));
            Assert.Equal("", ConnectInflowLogic.DiaParamSetting("auto", null));
        }
    }
}
