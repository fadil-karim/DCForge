using System.Collections.Generic;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The pure helpers of Gully to MH and Connect Fixtures. Expected texts
    /// come from the scripts' own expressions run under IronPython 2.7
    /// (the format strings copied verbatim into a scratch script).
    /// </summary>
    public class GullyFixturesLogicTests
    {
        private sealed class FakeEl
        {
            public string Name;
            public bool Manhole, Connector, Gully;
            public FakeEl(string name, bool manhole = false, bool connector = false, bool gully = false)
            {
                Name = name; Manhole = manhole; Connector = connector; Gully = gully;
            }
        }

        private static GullyToManholeLogic.ModeResult<FakeEl> Split(params FakeEl[] sel)
        {
            return GullyToManholeLogic.SplitSelection(sel, e => e.Manhole, e => e.Connector, e => e.Gully);
        }

        private static string Single(FakeEl e)
        {
            return GullyToManholeLogic.SingleMode(e, x => x.Manhole, x => x.Connector, x => x.Gully);
        }

        // ---- _ask_num ----------------------------------------------------------

        [Fact]
        public void AskDefaultText_MatchesStrOfStoredOrDefault()
        {
            Assert.Equal("300", GullyToManholeLogic.AskDefaultText(new JObj(), "k", 300));
            Assert.Equal("300.0", GullyToManholeLogic.AskDefaultText(Json.ParseObj("{\"k\": 300.0}"), "k", 300));
            Assert.Equal("12.5", GullyToManholeLogic.AskDefaultText(Json.ParseObj("{\"k\": 12.5}"), "k", 0));
            Assert.Equal("50", GullyToManholeLogic.AskDefaultText(Json.ParseObj("{\"k\": 50}"), "k", 0));
            var s = new JObj();
            s["k"] = 0.1 + 0.2;
            Assert.Equal("0.3", GullyToManholeLogic.AskDefaultText(s, "k", 0));
            // str() of a float keeps 12 significant digits in IronPython 2.7.12
            Assert.Equal("1234567.89100", GullyToManholeLogic.AskDefaultText(Json.ParseObj("{\"k\": 1234567.891}"), "k", 0));
        }

        [Theory]
        [InlineData("", 300.0, false)]
        [InlineData("   ", 300.0, false)]
        [InlineData("abc", 300.0, true)]
        [InlineData("12", 12.0, false)]
        [InlineData(" 7.5 ", 7.5, false)]
        [InlineData("1e2", 100.0, false)]
        [InlineData("-3", -3.0, false)]
        [InlineData("1,5", 300.0, true)]
        [InlineData("+.5", 0.5, false)]
        public void ParseAnswer_MatchesFloatWithBlankFallback(string ans, double expected, bool bad)
        {
            bool notANumber;
            double v = GullyToManholeLogic.ParseAnswer(ans, 300, out notANumber);
            Assert.Equal(expected, v);
            Assert.Equal(bad, notANumber);
        }

        [Fact]
        public void BadNumberMessage_ShowsTheIntBlank()
        {
            Assert.Equal("'abc' isn't a number - using 300.", GullyToManholeLogic.BadNumberMessage("abc", 300));
        }

        // ---- mode -------------------------------------------------------------

        [Fact]
        public void Split_OneManholeTwoGullies_IsMulti()
        {
            var mh = new FakeEl("mh", manhole: true);
            var g1 = new FakeEl("g1", connector: true);
            var g2 = new FakeEl("g2", gully: true);
            var other = new FakeEl("other");
            var r = Split(g1, mh, other, g2);
            Assert.Equal("multi", r.Mode);
            Assert.Same(mh, r.Manhole);
            Assert.Equal(new[] { g1, g2 }, r.Gullies);
            Assert.Null(r.Gully);
        }

        [Fact]
        public void Split_OneManholeOneGully_IsBoth()
        {
            var mh = new FakeEl("mh", manhole: true);
            var g1 = new FakeEl("g1", connector: true);
            var r = Split(mh, g1);
            Assert.Equal("both", r.Mode);
            Assert.Same(mh, r.Manhole);
            Assert.Same(g1, r.Gully);
        }

        [Fact]
        public void Split_ManholeWithConnector_IsNotACandidate()
        {
            // looks like a manhole but has a pipe outlet -> it's a gully, no manhole left
            var a = new FakeEl("a", manhole: true, connector: true);
            var g = new FakeEl("g", connector: true);
            var r = Split(a, g);
            Assert.Null(r.Mode);
            Assert.Null(r.Manhole);
        }

        [Fact]
        public void Split_TwoManholeCandidates_LeavesModeOpen()
        {
            var r = Split(new FakeEl("m1", manhole: true), new FakeEl("m2", manhole: true),
                          new FakeEl("g", connector: true));
            Assert.Null(r.Mode);
            Assert.Empty(r.Gullies);
        }

        [Fact]
        public void Split_ManholeAndNoGullies_LeavesModeOpen()
        {
            var r = Split(new FakeEl("m1", manhole: true), new FakeEl("x"));
            Assert.Null(r.Mode);
            Assert.Empty(r.Gullies);
        }

        [Fact]
        public void SingleMode_GullyFirstThenManholeElseAsk()
        {
            Assert.Equal("gully", Single(new FakeEl("a", connector: true, manhole: true)));
            Assert.Equal("gully", Single(new FakeEl("a", gully: true)));
            Assert.Equal("manhole", Single(new FakeEl("a", manhole: true)));
            Assert.Null(Single(new FakeEl("a")));
        }

        [Fact]
        public void MultiSummary_MatchesScript()
        {
            Assert.Equal("Connected 3 of 3 gullies into MH 1.\n\nSee the output window for the levels and sizes used.",
                         GullyToManholeLogic.MultiSummary(3, 3, "MH 1", 0));
            Assert.Equal("Connected 1 of 3 gullies into MH 1.\n2 failed - see the output.\n\n" +
                         "See the output window for the levels and sizes used.",
                         GullyToManholeLogic.MultiSummary(1, 3, "MH 1", 2));
        }

        // ---- Connect Fixtures ---------------------------------------------------

        [Fact]
        public void DefaultDia_StoredOrOutletOr100()
        {
            Assert.Equal(150.0, ConnectFixturesLogic.DefaultDia(Json.ParseObj("{\"fixture_branch_dia_mm\": 150.0}"), 50.0));
            Assert.Equal(50.0, ConnectFixturesLogic.DefaultDia(Json.ParseObj("{\"fixture_branch_dia_mm\": 0}"), 50.0));
            Assert.Equal(50.0, ConnectFixturesLogic.DefaultDia(Json.ParseObj("{\"fixture_branch_dia_mm\": null}"), 50.0));
            Assert.Equal(100.0, ConnectFixturesLogic.DefaultDia(new JObj(), null));
            Assert.Equal(100.0, ConnectFixturesLogic.DefaultDia(new JObj(), 0.0));
            Assert.Equal("125", ConnectFixturesLogic.DefaultDia(Json.ParseObj("{\"fixture_branch_dia_mm\": \"125\"}"), 50.0));
            Assert.Equal(100.0, ConnectFixturesLogic.DefaultSlope(new JObj()));
            Assert.Equal(40.0, Py.Float(ConnectFixturesLogic.DefaultSlope(Json.ParseObj("{\"fixture_branch_slope\": 40}"))));
        }

        [Fact]
        public void DialogTexts_MatchScript()
        {
            Assert.Equal("3 fixture(s) -> main 'Pipe Types : PVC' (152 mm), tee junctions",
                         ConnectFixturesLogic.InfoText(3, "Pipe Types : PVC", 0.5));
            Assert.Equal("100", ConnectFixturesLogic.DiaText(100.0));
            Assert.Equal("110", ConnectFixturesLogic.DiaText(110.0));
            Assert.Equal("150", ConnectFixturesLogic.DiaText(150.0));
            Assert.Equal("100", ConnectFixturesLogic.SlopeText(100.0));
            Assert.Equal("80.5", ConnectFixturesLogic.SlopeText(80.5));
            Assert.Equal("1e+06", ConnectFixturesLogic.SlopeText(1000000.0));
            Assert.Equal("12.346", ConnectFixturesLogic.InvertText(12.3456));
            Assert.Equal("-0.789", ConnectFixturesLogic.InvertText(-0.7891));
            Assert.Equal("3.000", ConnectFixturesLogic.InvertText(3.0));

            var t1 = ConnectFixturesLogic.MainSlopeTexts(57.4, 100.0);
            Assert.Equal("57", t1.slope);
            Assert.Equal("The main currently falls at about 1:57. Tick to re-grade it at the ratio above BEFORE " +
                         "the branches are drawn - its low end stays put, the high end moves.", t1.hint);
            var t2 = ConnectFixturesLogic.MainSlopeTexts(249.6, 1000000.0);
            Assert.Equal("250", t2.slope);
            var t3 = ConnectFixturesLogic.MainSlopeTexts(null, 80.5);
            Assert.Equal("80.5", t3.slope);
            Assert.Equal("The main is currently LEVEL. Tick to re-grade it at the ratio above before the branches " +
                         "are drawn - its low end stays put, the high end moves.", t3.hint);
        }

        [Fact]
        public void LogLines_MatchScript()
        {
            Assert.Equal("Main: **Pipe Types : PVC** (100 mm), fixtures: **4**",
                         ConnectFixturesLogic.MainLine("Pipe Types : PVC", 0.328084, 4));
            Assert.Equal("Branch dia **110 mm**, slope **1:40**, upstream invert: keep current (meet the main as it lies)",
                         ConnectFixturesLogic.SettingsLine(new ConnectFixturesLogic.Inputs { DiaMm = 110.0, Slope = 40.0 }));
            Assert.Equal("Branch dia **100 mm**, slope **1:62.5**, upstream invert: **12.346 m** (fixed)",
                         ConnectFixturesLogic.SettingsLine(new ConnectFixturesLogic.Inputs
                         {
                             DiaMm = 99.6, Slope = 62.5, InvertM = 12.3456
                         }));
            Assert.Equal(new List<string> { "- Fixtures connected: **2** (tee junctions; the main is now 3 segment(s))" },
                         ConnectFixturesLogic.SummaryLines(2, 3, 0, 0));
            Assert.Equal(new List<string>
            {
                "- Fixtures connected: **1** (tee junctions; the main is now 2 segment(s))",
                "- Fitting notes: **2** (see above - a takeoff fallback or a join to finish by hand)",
                "- Failed (nothing created for them): **1**",
            }, ConnectFixturesLogic.SummaryLines(1, 2, 2, 1));
        }

        [Fact]
        public void Validate_AcceptsPositiveNumbers()
        {
            string err;
            var r = ConnectFixturesLogic.Validate("110", " 40 ", false, "x", true, "x", out err);
            Assert.Null(err);
            Assert.Equal(110.0, r.DiaMm);
            Assert.Equal(40.0, r.Slope);
            Assert.Null(r.InvertM);
            Assert.Null(r.MainSlope);

            r = ConnectFixturesLogic.Validate("100", "80", true, "120", false, "-1.25", out err);
            Assert.Null(err);
            Assert.Equal(120.0, r.MainSlope);
            Assert.Equal(-1.25, r.InvertM);
        }

        [Theory]
        [InlineData("0", "40", false, "", true, "", ConnectFixturesLogic.ERR_DIA_SLOPE)]
        [InlineData("100", "-1", false, "", true, "", ConnectFixturesLogic.ERR_DIA_SLOPE)]
        [InlineData("abc", "40", false, "", true, "", ConnectFixturesLogic.ERR_DIA_SLOPE)]
        [InlineData("100", "", false, "", true, "", ConnectFixturesLogic.ERR_DIA_SLOPE)]
        [InlineData("100", "40", true, "0", true, "", ConnectFixturesLogic.ERR_MAIN_SLOPE)]
        [InlineData("100", "40", true, "abc", true, "", ConnectFixturesLogic.ERR_MAIN_SLOPE)]
        [InlineData("100", "40", false, "abc", false, "x", ConnectFixturesLogic.ERR_INVERT)]
        [InlineData("100", "40", true, "50", false, "", ConnectFixturesLogic.ERR_INVERT)]
        public void Validate_RejectsWithTheScriptsMessage(string dia, string slope, bool regrade, string mainSlope,
                                                         bool keep, string inv, string expected)
        {
            string err;
            Assert.Null(ConnectFixturesLogic.Validate(dia, slope, regrade, mainSlope, keep, inv, out err));
            Assert.Equal(expected, err);
        }

        [Fact]
        public void Validate_Messages_AreTheScripts()
        {
            Assert.Equal("Diameter and slope must be positive numbers.", ConnectFixturesLogic.ERR_DIA_SLOPE);
            Assert.Equal("The main's slope must be a positive number (the n of 1:n).", ConnectFixturesLogic.ERR_MAIN_SLOPE);
            Assert.Equal("Type the upstream invert level in metres, or tick 'keep it where it currently is'.",
                         ConnectFixturesLogic.ERR_INVERT);
        }

        [Fact]
        public void NearestIndex_FirstStrictMinimum_SkipsUnreadable()
        {
            Assert.Equal(0, ConnectFixturesLogic.NearestIndex(new double?[] { 5.0 }));
            Assert.Equal(1, ConnectFixturesLogic.NearestIndex(new double?[] { 5.0, 2.0, 2.0, 3.0 }));
            Assert.Equal(2, ConnectFixturesLogic.NearestIndex(new double?[] { null, 4.0, 1.0 }));
            Assert.Equal(0, ConnectFixturesLogic.NearestIndex(new double?[] { null, null }));
            Assert.Equal(1, ConnectFixturesLogic.NearestIndex(new double?[] { null, 7.0 }));
        }
    }
}
