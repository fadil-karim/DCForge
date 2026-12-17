using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;
using CS = DCAccelerate.Lib.ChamberSections;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Port of tests/test_chamber_sections.py, one test per Python test: the
    /// pure helpers behind the chamber dialogs - remembered settings, the mm
    /// field parser, the family-type search filter, the scope box rules and
    /// the dimension rules and sets. The Python test classes are the name
    /// prefixes here.
    /// </summary>
    public class ChamberSectionsTests
    {
        // dicts compare like Python's: by content, key order aside
        internal static string J(object value)
        {
            return Json.Dumps(value, sortKeys: true);
        }

        internal static void AssertSame(object expected, object actual)
        {
            Assert.Equal(J(expected), J(actual));
        }

        // assertAlmostEqual(a, b, places): round(a - b, places) == 0
        internal static void AlmostEqual(double expected, double actual, int places = 7)
        {
            Assert.True(Math.Abs(expected - actual) < 0.5 * Math.Pow(10.0, -places),
                        "expected " + Py.Repr(expected) + ", got " + Py.Repr(actual));
        }

        private static long[] Nums(JObj parsed)
        {
            return ((JArr)parsed["nums"]).Select(n => (long)n).ToArray();
        }

        private static string[] Kinds(object rules)
        {
            return ((JArr)rules).Select(r => (string)((JObj)r)["kind"]).ToArray();
        }

        private static string[] Texts(object list)
        {
            return ((JArr)list).Select(c => (string)c).ToArray();
        }

        // ------------------------------------------------------------------
        // class SectionSettings
        // ------------------------------------------------------------------

        [Fact]
        public void SectionSettings_defaults_when_empty()
        {
            JObj s = CS.SectionSettings(new JObj());
            Assert.Equal(1500.0, s["offset"]);
            Assert.Equal(3000.0, s["height"]);
            Assert.Equal(3000.0, s["depth"]);
            Assert.Equal("", s["type"]);
            AssertSame(new JObj(), s["side_types"]);
            Assert.True((bool)s["same"]);
            Assert.True((bool)s["cut_only"]);
        }

        [Fact]
        public void SectionSettings_none_settings()
        {
            Assert.Equal(1500.0, CS.SectionSettings(null)["offset"]);
        }

        [Fact]
        public void SectionSettings_remembered_values()
        {
            JObj s = CS.SectionSettings(new JObj
            {
                { CS.SETTINGS_SECTION_OFFSET, 1200L },
                { CS.SETTINGS_SECTION_HEIGHT, "2500" },
                { CS.SETTINGS_SECTION_DEPTH, 4000.5 },
                { CS.SETTINGS_SECTION_TYPE, "Building Section" },
                { CS.SETTINGS_SECTION_SIDE_TYPES, new JObj { { "a", "Side A type" }, { "B", "Side B type" } } },
                { CS.SETTINGS_SECTION_SAME_TYPE, false },
                { CS.SETTINGS_SECTION_CUT_ONLY, false },
            });
            Assert.Equal(1200.0, s["offset"]);
            Assert.Equal(2500.0, s["height"]);
            Assert.Equal(4000.5, s["depth"]);
            Assert.Equal("Building Section", s["type"]);
            AssertSame(new JObj { { "A", "Side A type" }, { "B", "Side B type" } }, s["side_types"]);
            Assert.False((bool)s["same"]);
            Assert.False((bool)s["cut_only"]);
        }

        [Fact]
        public void SectionSettings_broken_values_fall_back()
        {
            JObj s = CS.SectionSettings(new JObj
            {
                { CS.SETTINGS_SECTION_OFFSET, null },
                { CS.SETTINGS_SECTION_HEIGHT, "tall" },
                { CS.SETTINGS_SECTION_DEPTH, -5L },
                { CS.SETTINGS_SECTION_SIDE_TYPES, new JArr { "not", "a", "dict" } },
                { CS.SETTINGS_SECTION_TYPE, null },
            });
            Assert.Equal(1500.0, s["offset"]);
            Assert.Equal(3000.0, s["height"]);
            Assert.Equal(3000.0, s["depth"]);
            AssertSame(new JObj(), s["side_types"]);
            Assert.Equal("", s["type"]);
        }

        // ------------------------------------------------------------------
        // class ChamberKey
        // ------------------------------------------------------------------

        [Fact]
        public void ChamberKey_key_is_the_whole_mark()
        {
            Assert.Equal("LV1/Z1", CS.ChamberKey("LV1/Z1"));
            Assert.Equal("LV12/Z3", CS.ChamberKey(" LV12/Z3 "));
            Assert.Equal("MH-7", CS.ChamberKey("MH-7"));
            Assert.Equal("", CS.ChamberKey(""));
            Assert.Equal("", CS.ChamberKey(null));
        }

        // ------------------------------------------------------------------
        // class BoxBottom
        // chamber from -3 to -1, plan cut plane at +1.2, margins 0.5 / 0.3
        // ------------------------------------------------------------------

        [Fact]
        public void BoxBottom_tall_seed_wraps_the_chamber()
        {
            var r = CS.BoxBottom(-3.0, 6.0, 1.2, 0.5, 0.3);
            AlmostEqual(-3.5, r.bottom);
            Assert.True(r.reaches);
            Assert.True(r.bottom + 6.0 >= 1.2 + 0.3);
        }

        [Fact]
        public void BoxBottom_short_seed_sits_as_low_as_the_plane_allows()
        {
            var r = CS.BoxBottom(-3.0, 3.0, 1.2, 0.5, 0.3);
            AlmostEqual(-1.5, r.bottom);
            Assert.False(r.reaches);
            AlmostEqual(1.5, r.bottom + 3.0);
        }

        [Fact]
        public void BoxBottom_exact_fit()
        {
            var r = CS.BoxBottom(-3.0, 5.0, 1.2, 0.5, 0.3);
            AlmostEqual(-3.5, r.bottom);
            Assert.True(r.reaches);
        }

        [Fact]
        public void BoxBottom_chamber_above_the_plane_keeps_the_plane_inside()
        {
            var r = CS.BoxBottom(5.0, 4.0, 1.2, 0.5, 0.3);
            AlmostEqual(0.9, r.bottom);
            Assert.True(r.reaches);
        }

        // ------------------------------------------------------------------
        // class UprightRotation
        // ------------------------------------------------------------------

        private static double Deg(double chamberDeg, double refDeg = 0.0)
        {
            return Py.Degrees(CS.UprightRotation(Py.Radians(chamberDeg), Py.Radians(refDeg)));
        }

        [Fact]
        public void UprightRotation_project_north()
        {
            AlmostEqual(0.0, Deg(0));
            AlmostEqual(10.0, Deg(10));
            AlmostEqual(-30.0, Deg(-30));
            // a chamber turned 80 deg: its +X face is nearly north - use it
            AlmostEqual(-10.0, Deg(80));
            AlmostEqual(0.0, Deg(90));
            AlmostEqual(-10.0, Deg(170));
            AlmostEqual(-10.0, Deg(-100));
            AlmostEqual(40.0, Deg(360 + 40));
        }

        [Fact]
        public void UprightRotation_true_north_reference_picks_a_different_face()
        {
            // project north: the 130 deg face is nearest up -> box at +40
            AlmostEqual(40.0, Deg(40, 0.0));
            // true north 15.25 deg clockwise (344.75): the 40 deg face is
            // nearer that 'up' -> box at -50
            AlmostEqual(-50.0, Deg(40, -15.25));
            AlmostEqual(-10.0, Deg(80, -15.25));
        }

        [Fact]
        public void UprightRotation_result_always_aligned_to_the_chamber()
        {
            for (int c = -180; c < 181; c += 7)
            {
                foreach (double reference in new[] { 0.0, -15.25, 30.0 })
                {
                    double phi = Deg(c, reference);
                    AlmostEqual(0.0, ((phi - c) + 3600.0) % 90.0, 6);
                    Assert.True(Math.Abs(phi - reference) <= 45.0 + 1e-9);
                }
            }
        }

        [Fact]
        public void UprightRotation_wrap_angle()
        {
            AlmostEqual(Py.Radians(10), CS.WrapAngle(Py.Radians(100), Math.PI / 2));
            AlmostEqual(Py.Radians(40), CS.WrapAngle(Py.Radians(-50), Math.PI / 2));
            AlmostEqual(Py.Radians(45), CS.WrapAngle(Py.Radians(45), Math.PI / 2));
            AlmostEqual(Py.Radians(45), CS.WrapAngle(Py.Radians(-45), Math.PI / 2));
        }

        // ------------------------------------------------------------------
        // class Pipeline
        // ------------------------------------------------------------------

        [Fact]
        public void Pipeline_settings()
        {
            JObj s = CS.PipelineSettings(new JObj());
            Assert.Equal("P{n}", s["number"]);
            Assert.Equal("CHAMBERS SHEET {n}", s["name"]);
            Assert.Equal(1L, s["start"]);
            Assert.Equal(2L, s["per_sheet"]);
            Assert.Equal("", s["titleblock"]);
            Assert.True((bool)s["dims"]);
            s = CS.PipelineSettings(new JObj
            {
                { CS.SETTINGS_PIPE_NUMBER, "LV_Z2_P{n}" },
                { CS.SETTINGS_PIPE_START, "7" },
                { CS.SETTINGS_PIPE_PER_SHEET, 0L },
                { CS.SETTINGS_PIPE_DIMS, false },
            });
            Assert.Equal("LV_Z2_P{n}", s["number"]);
            Assert.Equal(7L, s["start"]);
            Assert.Equal(2L, s["per_sheet"]);
            Assert.False((bool)s["dims"]);
        }

        [Fact]
        public void Pipeline_sheet_text()
        {
            Assert.Equal("LV_Z2_P3", CS.SheetText("LV_Z2_P{n}", 3));
            Assert.Equal("S03", CS.SheetText("S{nn}", 3));
            Assert.Equal("S012", CS.SheetText("S{nnn}", 12));
            Assert.Equal("ZONE 2 SHEET 4", CS.SheetText("ZONE 2 SHEET", 4));
            Assert.Equal("1", CS.SheetText("", 1));
            Assert.Equal("2-2", CS.SheetText("{n}-{n}", 2));
        }

        private static string Show<T>(List<List<T>> runs)
        {
            return string.Join(" | ", runs.Select(r => string.Join(",", r)));
        }

        [Fact]
        public void Pipeline_chunks()
        {
            Assert.Equal("1,2 | 3,4 | 5", Show(CS.Chunks(new[] { 1, 2, 3, 4, 5 }, 2)));
            Assert.Equal("1,2", Show(CS.Chunks(new[] { 1, 2 }, 5)));
            Assert.Empty(CS.Chunks(new int[0], 3));
            Assert.Equal("1 | 2 | 3", Show(CS.Chunks(new[] { 1, 2, 3 }, 0)));
        }

        // ------------------------------------------------------------------
        // class ZPlanes
        // ------------------------------------------------------------------

        [Fact]
        public void ZPlanes_numbers()
        {
            Assert.Equal(1L, CS.ZPlaneNumber("z1"));
            Assert.Equal(5L, CS.ZPlaneNumber("Z5"));
            Assert.Equal(12L, CS.ZPlaneNumber("z12"));
            Assert.Equal(3L, CS.ZPlaneNumber(" z 3 "));
            Assert.Equal(5L, CS.ZPlaneNumber("z05"));
            foreach (string bad in new[] { null, "", "z", "zz1", "z1a", "x1", "Left", "EXT_RIGHT", "z-1" })
                Assert.Null(CS.ZPlaneNumber(bad));
        }

        [Fact]
        public void ZPlanes_order()
        {
            Assert.Equal(new[] { "z1", "z2", "z3", "Z10" }, CS.ZPlaneOrder(new[] { "z3", "Left", "z1", "Z10", "z2" }));
            Assert.Equal(new[] { "z01" }, CS.ZPlaneOrder(new[] { "z01", "z1" }));
            Assert.Empty(CS.ZPlaneOrder(new string[0]));
        }

        [Fact]
        public void ZPlanes_setting()
        {
            Assert.True((bool)CS.DimSettings(new JObj())["z_planes"]);
            Assert.False((bool)CS.DimSettings(new JObj { { CS.SETTINGS_DIM_Z_PLANES, false } })["z_planes"]);
            Assert.Equal(CS.Z_CHAIN, CS.DimSettings(new JObj())["z_mode"]);
            Assert.Equal(CS.Z_DIRECT, CS.DimSettings(new JObj { { CS.SETTINGS_DIM_Z_MODE, CS.Z_DIRECT } })["z_mode"]);
            Assert.Equal(CS.Z_CHAIN, CS.DimSettings(new JObj { { CS.SETTINGS_DIM_Z_MODE, "odd" } })["z_mode"]);
            Assert.True((bool)CS.DimSettings(new JObj())["z_skip"]);
            Assert.False((bool)CS.DimSettings(new JObj { { CS.SETTINGS_DIM_Z_SKIP, false } })["z_skip"]);
        }

        // ------------------------------------------------------------------
        // class PlaneRules
        // ------------------------------------------------------------------

        [Fact]
        public void PlaneRules_plane_number_per_axis()
        {
            Assert.Equal(3L, CS.PlaneNumber("x3", "x"));
            Assert.Equal(2L, CS.PlaneNumber("Y02", "y"));
            Assert.Equal(5L, CS.PlaneNumber("z 5", "Z"));
            Assert.Null(CS.PlaneNumber("x3", "y"));
            Assert.Null(CS.PlaneNumber("Left", "x"));
            Assert.Null(CS.PlaneNumber("", "x"));
        }

        [Fact]
        public void PlaneRules_parse_spec()
        {
            Assert.Equal("all", CS.ParsePlaneSpec("all")["kind"]);
            Assert.Equal("all", CS.ParsePlaneSpec("")["kind"]);
            AssertSame(new JObj { { "kind", "from" }, { "start", 1L }, { "nums", new JArr() } }, CS.ParsePlaneSpec("1-"));
            Assert.Equal(new long[] { 1, 2, 3, 4, 5 }, Nums(CS.ParsePlaneSpec("1-5")));
            Assert.Equal(new long[] { 5, 4, 3 }, Nums(CS.ParsePlaneSpec("5-3")));
            Assert.Equal(new long[] { 2, 3, 5 }, Nums(CS.ParsePlaneSpec("2,3,5")));
            Assert.Equal(new long[] { 2, 3, 5 }, Nums(CS.ParsePlaneSpec("2; 3 5")));
            Assert.Equal(new long[] { 1, 2, 3, 5 }, Nums(CS.ParsePlaneSpec("1-3,5,3")));
            foreach (string bad in new[] { "a", "1-b", "1,,x", "-", "1--3" })
                Assert.Null(CS.ParsePlaneSpec(bad));
        }

        [Fact]
        public void PlaneRules_wanted_numbers()
        {
            var have = new long[] { 5, 2, 3, 7 };
            Assert.Equal(new long[] { 2, 3, 5, 7 }, CS.WantedNumbers(CS.ParsePlaneSpec("all"), have));
            Assert.Equal(new long[] { 3, 5, 7 }, CS.WantedNumbers(CS.ParsePlaneSpec("3-"), have));
            Assert.Equal(new long[] { 1, 2, 3, 4, 5 }, CS.WantedNumbers(CS.ParsePlaneSpec("1-5"), have));
            Assert.Empty(CS.WantedNumbers(null, have));
        }

        [Fact]
        public void PlaneRules_normalise_and_label()
        {
            JObj r = CS.NormaliseRule(new JObj { { "axis", "Z" }, { "spec", " 1-5 " }, { "mode", "odd" } });
            AssertSame(new JObj
            {
                { "kind", CS.RULE_PLANES }, { "axis", "z" }, { "spec", "1-5" }, { "mode", CS.Z_CHAIN },
                { "skip", true }, { "inside", true },
            }, r);
            Assert.Equal("z  1-5  chain  (skip missing)  (inside the outline)", CS.RuleLabel(r));
            Assert.Equal("x  all  direct  (all or nothing)", CS.RuleLabel(new JObj
            {
                { "axis", "x" }, { "spec", "all" }, { "mode", CS.Z_DIRECT }, { "skip", false }, { "inside", false },
            }));
            Assert.Null(CS.NormaliseRule(new JObj { { "axis", "w" }, { "spec", "1-5" } }));
            Assert.Null(CS.NormaliseRule(new JObj { { "axis", "x" }, { "spec", "a-b" } }));
            Assert.Null(CS.NormaliseRule("nope"));
            Assert.Null(CS.NormaliseRule(new JObj { { "kind", "odd" }, { "axis", "z" } }));
            Assert.Equal("(invalid rule)", CS.RuleLabel("nope"));
        }

        [Fact]
        public void PlaneRules_pipes_rule()
        {
            JObj r = CS.PipesRule();
            AssertSame(new JObj
            {
                { "kind", CS.RULE_PIPES }, { "cats", new JArr { "pipe", "conduit", "duct" } },
                { "cols", true }, { "rows", true }, { "setout", false }, { "across", "" }, { "up", "" },
            }, r);
            Assert.Equal("pipes + conduits + ducts  centrelines: columns above + rows left", CS.RuleLabel(r));
            // categories come back in the fixed order, unknown ones dropped
            r = CS.NormaliseRule(new JObj
            {
                { "kind", "PIPES" }, { "cats", new JArr { "Duct", "pipe", "x" } }, { "rows", false },
            });
            Assert.Equal(new[] { "pipe", "duct" }, Texts(r["cats"]));
            Assert.Equal("pipes + ducts  centrelines: columns above", CS.RuleLabel(r));
            Assert.Equal(new[] { "conduit" },
                         Texts(CS.NormaliseRule(new JObj { { "kind", "pipes" }, { "cats", "conduit" } })["cats"]));
            // nothing to draw -> not a rule
            Assert.Null(CS.PipesRule(cats: new JArr { "nope" }));
            Assert.Null(CS.PipesRule(cols: false, rows: false));
            // a pipes rule has no plane fields
            Assert.False(CS.PipesRule().ContainsKey("axis"));
        }

        [Fact]
        public void PlaneRules_setting_out()
        {
            Assert.Equal(new[] { ("x", 1L), ("y", 1L), ("z", 12L) }, CS.ParsePlaneNames(" X1, y1 ;z12 "));
            Assert.Empty(CS.ParsePlaneNames(""));
            Assert.Empty(CS.ParsePlaneNames(null));
            Assert.Null(CS.ParsePlaneNames("x1, wall"));
            Assert.Null(CS.ParsePlaneNames("x"));
            Assert.Equal("x1, y1", CS.PlaneNamesText(new[] { ("x", 1L), ("y", 1L) }));
            JObj r = CS.PipesRule(setout: true, across: "X1 y1", up: "z1");
            Assert.True((bool)r["setout"]);
            Assert.Equal("x1, y1", r["across"]);
            Assert.Equal("z1", r["up"]);
            Assert.Equal("pipes + conduits + ducts  centrelines: columns " +
                         "above + rows left + setting-out from x1, y1 / z1", CS.RuleLabel(r));
            // setting-out alone is enough to keep the rule
            r = CS.PipesRule(cols: false, rows: false, setout: true, up: "z1");
            Assert.Equal("z1", r["up"]);
            Assert.Equal("pipes + conduits + ducts  " +
                         "centrelines: setting-out from z1", CS.RuleLabel(r));
            // ticked with no planes, or bad text, means no setting-out
            Assert.False((bool)CS.PipesRule(setout: true)["setout"]);
            Assert.False((bool)CS.PipesRule(setout: true, across: "wall")["setout"]);
            // planes typed but the tick off are dropped
            r = CS.PipesRule(across: "x1");
            Assert.False((bool)r["setout"]);
            Assert.Equal("", r["across"]);
        }

        [Fact]
        public void PlaneRules_rules_settings_and_migration()
        {
            // nothing saved: the z string only - no centreline rule by default
            AssertSame(new JArr
            {
                new JObj
                {
                    { "kind", CS.RULE_PLANES }, { "axis", "z" }, { "spec", "1-" }, { "mode", CS.Z_CHAIN },
                    { "skip", true }, { "inside", true },
                },
            }, CS.DimRules(new JObj()));
            Assert.Empty(CS.DimRules(new JObj { { CS.SETTINGS_DIM_Z_PLANES, false } }));
            Assert.Equal(CS.Z_DIRECT,
                         ((JObj)CS.DimRules(new JObj { { CS.SETTINGS_DIM_Z_MODE, CS.Z_DIRECT } })[0])["mode"]);
            var saved = new JObj
            {
                {
                    CS.SETTINGS_DIM_RULES, new JArr
                    {
                        new JObj { { "axis", "x" }, { "spec", "2,3,5" }, { "mode", "chain" }, { "skip", false } },
                        new JObj { { "axis", "q" }, { "spec", "1-2" } },
                        "junk",
                    }
                },
            };
            AssertSame(new JArr
            {
                new JObj
                {
                    { "kind", CS.RULE_PLANES }, { "axis", "x" }, { "spec", "2,3,5" }, { "mode", CS.Z_CHAIN },
                    { "skip", false }, { "inside", true },
                },
            }, CS.DimRules(saved));
            // a saved centreline rule rides along with the plane rules
            saved = new JObj
            {
                {
                    CS.SETTINGS_DIM_RULES, new JArr
                    {
                        new JObj { { "kind", "pipes" }, { "cats", new JArr { "pipe" } } },
                        new JObj { { "axis", "z" }, { "spec", "1-" } },
                    }
                },
            };
            Assert.Equal(new[] { CS.RULE_PIPES, CS.RULE_PLANES }, Kinds(CS.DimRules(saved)));
        }

        [Fact]
        public void PlaneRules_positions_from_segments()
        {
            Func<(double x, double y, double z), double> up = p => p.z;
            // three refs at z = 0, 1.5, 5 -> segments (0-1.5) and (1.5-5)
            var origins = new[] { (0.0, 0.0, 0.75), (0.0, 0.0, 3.25) };
            var values = new[] { 1.5, 3.5 };
            Assert.Equal(new[] { 0.0, 1.5, 5.0 }, CS.PositionsFromSegments(origins, values, (0.0, 0.0, 1.0), up));
            // a single-segment (two-reference) dimension
            Assert.Equal(new[] { 0.0, 4.0 },
                         CS.PositionsFromSegments(new[] { (0.0, 0.0, 2.0) }, new[] { 4.0 }, (0.0, 0.0, 1.0), up));
            // the line drawn the other way round still gives the same points
            Assert.Equal(new[] { 0.0, 1.5, 5.0 },
                         Py.Sorted(CS.PositionsFromSegments(new[] { (0.0, 0.0, 3.25), (0.0, 0.0, 0.75) },
                                                            new[] { 3.5, 1.5 }, (0.0, 0.0, -1.0), up)));
            // segments listed against the line's direction (references given
            // top down) are put in order along it first
            Assert.Equal(new[] { 0.0, 1.5, 5.0 },
                         CS.PositionsFromSegments(new[] { (0.0, 0.0, 3.25), (0.0, 0.0, 0.75) },
                                                  new[] { 3.5, 1.5 }, (0.0, 0.0, 1.0), up));
            Assert.Equal(new[] { 0.0, 1.0, 2.0, 4.0 },
                         CS.PositionsFromSegments(new[] { (0.0, 0.0, 1.5), (0.0, 0.0, 3.0), (0.0, 0.0, 0.5) },
                                                  new[] { 1.0, 2.0, 1.0 }, (0.0, 0.0, 1.0), up));
            // a horizontal string, read across the view; a missing length is 0
            Func<(double x, double y, double z), double> across = p => -p.y;
            Assert.Equal(new[] { 3.0, 1.0, 0.0 },
                         CS.PositionsFromSegments(new[] { (7.0, -2.0, 1.0), (7.0, -0.5, 1.0) },
                                                  new[] { 2.0, 1.0 }, (0.0, 1.0, 0.0), across));
            Assert.Equal(new[] { 2.0, 2.0 },
                         CS.PositionsFromSegments(new[] { (0.0, 0.0, 2.0) }, new double?[] { null },
                                                  (0.0, 0.0, 1.0), up));
        }

        [Fact]
        public void PlaneRules_outside_span()
        {
            Assert.Equal(new[] { 2 }, CS.OutsideSpan(new[] { 0.0, 1.5, 5.0 }, 0.0, 4.0));
            Assert.Equal(new[] { 0, 2 }, CS.OutsideSpan(new[] { 5.0, 1.5, -1.0 }, 0.0, 4.0));
            Assert.Empty(CS.OutsideSpan(new[] { 0.0, 4.1 }, 0.0, 4.0, tol: 0.2));
            Assert.Empty(CS.OutsideSpan(new double[0], 0.0, 4.0));
        }

        // ------------------------------------------------------------------
        // class StringOffset
        // Dimension strings sit a paper distance off the chamber, scaled.
        // ------------------------------------------------------------------

        [Fact]
        public void StringOffset_offsets_follow_the_scale()
        {
            Assert.Equal(200.0, CS.StringOffsetMm(20L, 0L));
            Assert.Equal(340.0, CS.StringOffsetMm(20L, 1L));
            Assert.Equal(480.0, CS.StringOffsetMm(20L, 2L));
            Assert.Equal(500.0, CS.StringOffsetMm(50L, 0L));
            Assert.Equal(1550.0, CS.StringOffsetMm(50L, 3L));
            // plain ints (a view's Scale, a loop counter) count the same
            Assert.Equal(1550.0, CS.StringOffsetMm(50, 3));
        }

        [Fact]
        public void StringOffset_bad_input()
        {
            Assert.Equal(10.0, CS.StringOffsetMm(null, 0L));
            Assert.Equal(10.0, CS.StringOffsetMm(0L, 0L));
            Assert.Equal(200.0, CS.StringOffsetMm(20L, -3L));
            Assert.Equal(200.0, CS.StringOffsetMm(20L, null));
            Assert.Equal(100.0, CS.StringOffsetMm(20L, 0L, gap: 5, step: 4));
        }

        // ------------------------------------------------------------------
        // class DimSets
        // Named sets of dimensions: saved, listed, matched and removed.
        // ------------------------------------------------------------------

        private static JObj RZ()
        {
            return new JObj
            {
                { "axis", "z" }, { "spec", "1-5" }, { "mode", CS.Z_CHAIN }, { "skip", true }, { "inside", true },
            };
        }

        private static JObj RX()
        {
            return new JObj
            {
                { "axis", "x" }, { "spec", "all" }, { "mode", CS.Z_DIRECT }, { "skip", false }, { "inside", false },
            };
        }

        [Fact]
        public void DimSets_normalise_and_clean_name()
        {
            Assert.Null(CS.NormaliseDimSet(null));
            Assert.Null(CS.NormaliseDimSet(new JArr { 1L }));
            JObj got = CS.NormaliseDimSet(new JObj { { "rules", new JArr { RZ(), new JObj { { "axis", "q" } } } } });
            AssertSame(new JObj { { "rules", new JArr { CS.NormaliseRule(RZ()) } } }, got);
            AssertSame(new JObj { { "rules", new JArr() } }, CS.NormaliseDimSet(new JObj()));
            Assert.Equal("Levels only", CS.CleanSetName("  Levels\n only "));
            Assert.Equal("", CS.CleanSetName(null));
        }

        [Fact]
        public void DimSets_old_pipe_tick_becomes_a_rule()
        {
            // sets saved while the pipe strings were a separate tick
            JObj got = CS.NormaliseDimSet(new JObj { { "pipes", true }, { "rules", new JArr { RZ() } } });
            Assert.Equal(new[] { CS.RULE_PIPES, CS.RULE_PLANES }, Kinds(got["rules"]));
            AssertSame(CS.PipesRule(), ((JArr)got["rules"])[0]);
            got = CS.NormaliseDimSet(new JObj { { "pipes", false }, { "rules", new JArr { RZ() } } });
            Assert.Equal(new[] { CS.RULE_PLANES }, Kinds(got["rules"]));
            // not doubled when a centreline rule is already in the list
            got = CS.NormaliseDimSet(new JObj
            {
                { "pipes", true }, { "rules", new JArr { CS.PipesRule(cats: new JArr { "duct" }) } },
            });
            Assert.Single((JArr)got["rules"]);
            Assert.Equal(new[] { "duct" }, Texts(((JObj)((JArr)got["rules"])[0])["cats"]));
        }

        [Fact]
        public void DimSets_dim_sets_cleaned_and_ordered()
        {
            var settings = new JObj
            {
                {
                    CS.SETTINGS_DIM_SETS, new JObj
                    {
                        { "b set", new JObj { { "rules", new JArr { RZ() } } } },
                        { "A set", new JObj { { "rules", new JArr() } } },
                        { "   ", new JObj { { "rules", new JArr() } } },
                        { "broken", "not a set" },
                    }
                },
            };
            JObj sets = CS.DimSets(settings);
            Assert.Equal(new[] { "A set", "b set" }, Py.Sorted(sets.Keys));
            Assert.Equal(new[] { "A set", "b set" }, CS.DimSetNames(sets));
            Assert.Empty(CS.DimSets(new JObj()));
            Assert.Empty(CS.DimSets(new JObj { { CS.SETTINGS_DIM_SETS, new JArr() } }));
        }

        [Fact]
        public void DimSets_store_replace_and_drop()
        {
            var settings = new JObj();
            Assert.Equal(((string)null, false), CS.StoreDimSet(settings, "  ", new JArr()));
            Assert.False(settings.ContainsKey(CS.SETTINGS_DIM_SETS));
            Assert.Equal(("Levels", false), CS.StoreDimSet(settings, " Levels ", new JArr { RZ() }));
            Assert.Equal(("Levels", true), CS.StoreDimSet(settings, "Levels", new JArr { CS.PipesRule(), RZ(), RX() }));
            JObj sets = CS.DimSets(settings);
            Assert.Equal(new[] { CS.RULE_PIPES, CS.RULE_PLANES, CS.RULE_PLANES },
                         Kinds(((JObj)sets["Levels"])["rules"]));
            // what is stored is plain dicts / lists (JSON friendly), no tick
            var raw = (JObj)((JObj)settings[CS.SETTINGS_DIM_SETS])["Levels"];
            Assert.Equal(new[] { "rules" }, Py.Sorted(raw.Keys));
            Assert.IsType<JObj>(((JArr)raw["rules"])[0]);
            Assert.True(CS.DropDimSet(settings, "Levels"));
            Assert.False(CS.DropDimSet(settings, "Levels"));
            Assert.Empty(CS.DimSets(settings));
        }

        [Fact]
        public void DimSets_matching_set()
        {
            var settings = new JObj();
            CS.StoreDimSet(settings, "Levels", new JArr { RZ() });
            CS.StoreDimSet(settings, "Plan", new JArr { CS.PipesRule(), RX() });
            JObj sets = CS.DimSets(settings);
            Assert.Equal("Levels", CS.MatchingDimSet(sets, new JArr { CS.NormaliseRule(RZ()) }));
            Assert.Equal("Plan", CS.MatchingDimSet(sets, new JArr { CS.PipesRule(), RX() }));
            // rule order matters; an extra rule is no match
            Assert.Null(CS.MatchingDimSet(sets, new JArr { RX(), CS.PipesRule() }));
            Assert.Null(CS.MatchingDimSet(sets, new JArr { RZ(), RX() }));
            Assert.Null(CS.MatchingDimSet(new JObj(), new JArr()));
            Assert.True(CS.SameDimSet(new JObj { { "rules", new JArr { RZ() } } },
                                      new JObj { { "rules", new JArr { CS.NormaliseRule(RZ()) } } }));
            Assert.False(CS.SameDimSet(null, new JObj { { "rules", new JArr() } }));
        }

        // ------------------------------------------------------------------
        // class DimSettings
        // ------------------------------------------------------------------

        [Fact]
        public void DimSettings_remembered_and_default()
        {
            Assert.Equal("RHD_2.5", CS.DimSettings(new JObj())["dim_type"]);
            Assert.Equal("RHD_2.5", CS.DimSettings(null)["dim_type"]);
            Assert.Equal("Linear - 2.5mm",
                         CS.DimSettings(new JObj { { CS.SETTINGS_DIM_TYPE, "Linear - 2.5mm" } })["dim_type"]);
        }

        [Fact]
        public void DimSettings_pick_dim_type_name()
        {
            var names = new[] { "Linear - 2.5mm", "rhd_2.5", "Arial 3mm" };
            Assert.Equal("rhd_2.5", CS.PickDimTypeName(names));
            Assert.Equal("Arial 3mm", CS.PickDimTypeName(names, "Arial 3mm"));
            Assert.Equal("rhd_2.5", CS.PickDimTypeName(names, "gone"));
            Assert.Equal("A", CS.PickDimTypeName(new[] { "A", "B" }));
            Assert.Null(CS.PickDimTypeName(new string[0]));
        }

        // ------------------------------------------------------------------
        // class Sizing
        // ------------------------------------------------------------------

        [Fact]
        public void Sizing_size_settings_defaults()
        {
            JObj s = CS.SizeSettings(new JObj());
            Assert.Equal(CS.SIZE_FIXED, s["mode"]);
            Assert.Equal("Width", s["px"]);
            Assert.Equal("Length", s["py"]);
            Assert.Equal("Height", s["ph"]);
            Assert.Equal(500.0, s["clear"]);
            Assert.Equal(CS.SIZE_FIXED, CS.SizeSettings(null)["mode"]);
        }

        [Fact]
        public void Sizing_size_settings_remembered()
        {
            JObj s = CS.SizeSettings(new JObj
            {
                { CS.SETTINGS_SIZE_MODE, CS.SIZE_PARAMS },
                { CS.SETTINGS_SIZE_PARAM_X, "W" },
                { CS.SETTINGS_SIZE_PARAM_Y, "L" },
                { CS.SETTINGS_SIZE_PARAM_H, "H" },
                { CS.SETTINGS_SIZE_CLEAR, 250L },
            });
            Assert.Equal(CS.SIZE_PARAMS, s["mode"]);
            Assert.Equal("W", s["px"]);
            Assert.Equal("L", s["py"]);
            Assert.Equal("H", s["ph"]);
            Assert.Equal(250.0, s["clear"]);
            Assert.Equal(0.0, CS.SizeSettings(new JObj { { CS.SETTINGS_SIZE_CLEAR, 0L } })["clear"]);
            Assert.Equal(CS.SIZE_FIXED, CS.SizeSettings(new JObj { { CS.SETTINGS_SIZE_MODE, "odd" } })["mode"]);
        }

        [Fact]
        public void Sizing_section_box_from_dims()
        {
            // chamber 2000 along X, 1200 along Y, 1800 high, 500 clear
            Assert.Equal((1500.0, 1100.0, 1400.0, 3000.0), CS.SectionBoxFromDims(0, 2000, 1200, 1800, 500));
            Assert.Equal((1100.0, 1500.0, 1400.0, 2200.0), CS.SectionBoxFromDims(1, 2000, 1200, 1800, 500));
            Assert.Equal(CS.SectionBoxFromDims(0, 2000, 1200, 1800, 500), CS.SectionBoxFromDims(2, 2000, 1200, 1800, 500));
            Assert.Equal(CS.SectionBoxFromDims(1, 2000, 1200, 1800, 500), CS.SectionBoxFromDims(3, 2000, 1200, 1800, 500));
        }

        [Fact]
        public void Sizing_plan_crop_from_dims()
        {
            Assert.Equal((1500.0, 1100.0), CS.PlanCropFromDims(2000, 1200, 500));
            Assert.Equal((1000.0, 600.0), CS.PlanCropFromDims(2000, 1200, 0));
        }

        // ------------------------------------------------------------------
        // class PlansSettings
        // ------------------------------------------------------------------

        [Fact]
        public void PlansSettings_defaults_and_remembered()
        {
            JObj s = CS.PlansSettings(new JObj());
            Assert.Equal(CS.PLANS_TEMPLATE_ACTIVE, s["template"]);
            Assert.Equal("", s["seed"]);
            Assert.Equal(CS.EXTENTS_CROP, s["extents"]);
            Assert.Equal(3000.0, s["width"]);
            Assert.Equal(3000.0, s["depth"]);
            Assert.Equal("", s["workset"]);
            Assert.Equal("Shared Levels and Grids",
                         CS.PlansSettings(new JObj { { CS.SETTINGS_PLANS_WORKSET, "Shared Levels and Grids" } })["workset"]);
            s = CS.PlansSettings(new JObj
            {
                { CS.SETTINGS_PLANS_EXTENTS, CS.EXTENTS_SCOPE },
                { CS.SETTINGS_PLANS_WIDTH, 2500L },
                { CS.SETTINGS_PLANS_DEPTH, "bad" },
            });
            Assert.Equal(CS.EXTENTS_SCOPE, s["extents"]);
            Assert.Equal(2500.0, s["width"]);
            Assert.Equal(3000.0, s["depth"]);
            s = CS.PlansSettings(new JObj
            {
                { CS.SETTINGS_PLANS_TEMPLATE, "CHAMBER PLAN" },
                { CS.SETTINGS_PLANS_SEED, "sample_scope_box" },
            });
            Assert.Equal("CHAMBER PLAN", s["template"]);
            Assert.Equal("sample_scope_box", s["seed"]);
            Assert.Equal(CS.PLANS_TEMPLATE_ACTIVE, CS.PlansSettings(null)["template"]);
        }

        [Fact]
        public void PlansSettings_pick_seed_name()
        {
            var names = new[] { "LV1/Z1", "Sample_Scope_Box", "LV2/Z1" };
            Assert.Equal("Sample_Scope_Box", CS.PickSeedName(names));
            Assert.Equal("LV2/Z1", CS.PickSeedName(names, "LV2/Z1"));
            Assert.Equal("Sample_Scope_Box", CS.PickSeedName(names, "gone"));
            Assert.Equal("only", CS.PickSeedName(new[] { "only" }));
            Assert.Null(CS.PickSeedName(new[] { "a", "b" }));
            Assert.Null(CS.PickSeedName(new string[0]));
        }

        // ------------------------------------------------------------------
        // class ParseMm
        // ------------------------------------------------------------------

        [Fact]
        public void ParseMm_plain_numbers()
        {
            Assert.Equal(1500.0, CS.ParseMm("1500"));
            Assert.Equal(1234.5, CS.ParseMm(" 1234.5 "));
        }

        [Fact]
        public void ParseMm_suffix_and_comma()
        {
            Assert.Equal(1500.0, CS.ParseMm("1500 mm"));
            Assert.Equal(1500.0, CS.ParseMm("1500MM"));
            Assert.Equal(1234.5, CS.ParseMm("1234,5"));
        }

        [Fact]
        public void ParseMm_rejects()
        {
            foreach (string bad in new[] { null, "", "   ", "abc", "0", "-100", "mm", "1e400" })
                Assert.Null(CS.ParseMm(bad));
        }

        // ------------------------------------------------------------------
        // class MmText
        // ------------------------------------------------------------------

        [Fact]
        public void MmText_trims()
        {
            Assert.Equal("1500", CS.MmText(1500.0));
            Assert.Equal("1234.5", CS.MmText(1234.5));
            Assert.Equal("", CS.MmText("x"));
            // IronPython 2.7.12's {:g}
            Assert.Equal("0.00001", CS.MmText(0.00001));
            Assert.Equal("1.23457e+06", CS.MmText(1234567.0));
            Assert.Equal("0", CS.MmText(2.5e-7));
            Assert.Equal("100000", CS.MmText(100000.0));
            Assert.Equal("1e+06", CS.MmText(1000000.0));
        }

        // ------------------------------------------------------------------
        // class FilterLabels
        // ------------------------------------------------------------------

        private static readonly string[] LABELS =
        {
            "GEM_Vault : 1200x1200   (3 placed)",
            "GEM_Vault : 1800x1800   (1 placed)",
            "MAN_Manhole : DN1200   (7 placed)",
        };

        [Fact]
        public void FilterLabels_empty_keeps_all()
        {
            Assert.Equal(new[] { 0, 1, 2 }, CS.FilterLabels(LABELS, ""));
            Assert.Equal(new[] { 0, 1, 2 }, CS.FilterLabels(LABELS, null));
        }

        [Fact]
        public void FilterLabels_case_insensitive_words()
        {
            Assert.Equal(new[] { 0, 1 }, CS.FilterLabels(LABELS, "vault"));
            Assert.Equal(new[] { 1 }, CS.FilterLabels(LABELS, "VAULT 1800"));
            Assert.Equal(new[] { 0, 2 }, CS.FilterLabels(LABELS, "1200"));
            Assert.Empty(CS.FilterLabels(LABELS, "nothing"));
        }

        [Fact]
        public void FilterLabels_none_label()
        {
            Assert.Equal(new[] { 1 }, CS.FilterLabels(new[] { null, "abc" }, "ab"));
        }

        // ------------------------------------------------------------------
        // added: differential checks, expected values printed by the Python
        // original (json.dumps / repr of its results)
        // ------------------------------------------------------------------

        [Theory]
        [InlineData("", "{\"kind\": \"all\", \"start\": null, \"nums\": []}")]
        [InlineData("ALL", "{\"kind\": \"all\", \"start\": null, \"nums\": []}")]
        [InlineData(" 3 - ", "{\"kind\": \"from\", \"start\": 3, \"nums\": []}")]
        [InlineData("5-2", "{\"kind\": \"exact\", \"start\": null, \"nums\": [5, 4, 3, 2]}")]
        [InlineData("1-3,5;5 7", "{\"kind\": \"exact\", \"start\": null, \"nums\": [1, 2, 3, 5, 7]}")]
        [InlineData("2,x", "null")]
        [InlineData("0-0", "{\"kind\": \"exact\", \"start\": null, \"nums\": [0]}")]
        [InlineData(",,", "null")]
        [InlineData("1 -", "{\"kind\": \"from\", \"start\": 1, \"nums\": []}")]
        [InlineData("07, 7", "{\"kind\": \"exact\", \"start\": null, \"nums\": [7]}")]
        public void Diff_parse_plane_spec(string spec, string expected)
        {
            Assert.Equal(expected, Json.Dumps(CS.ParsePlaneSpec(spec)));
        }

        [Theory]
        [InlineData(0.0, 0.0, 0.0)]
        [InlineData(0.7853981633974483, 0.7853981633974483, 0.7853981633974483)]
        [InlineData(0.8, -0.7707963267948965, 0.8)]
        [InlineData(-0.8, 0.7707963267948965, 0.7707963267948965)]
        [InlineData(3.0, -0.14159265358979312, -0.14159265358979295)]
        [InlineData(-3.0, 0.14159265358979312, 0.14159265358979328)]
        [InlineData(7.5, -0.3539816339744828, -0.3539816339744826)]
        public void Diff_upright_rotation(double angle, double north, double tilted)
        {
            Assert.Equal(north, CS.UprightRotation(angle));
            Assert.Equal(tilted, CS.UprightRotation(angle, 0.3));
        }

        [Fact]
        public void Diff_normalise_rule_and_label()
        {
            var a = new JObj
            {
                { "kind", "pipes" }, { "cats", "Conduit" }, { "cols", 0L }, { "rows", 0L }, { "setout", 1L },
                { "across", "X01 , y2" }, { "up", "z1" },
            };
            Assert.Equal("{\"kind\": \"pipes\", \"cats\": [\"conduit\"], \"cols\": false, \"rows\": false, \"setout\": true, \"across\": \"x1, y2\", \"up\": \"z1\"}",
                         Json.Dumps(CS.NormaliseRule(a)));
            Assert.Equal("conduits  centrelines: setting-out from x1, y2 / z1", CS.RuleLabel(a));
            var b = new JObj { { "axis", " Y " }, { "spec", null }, { "mode", "direct" }, { "skip", 0L } };
            Assert.Equal("{\"kind\": \"planes\", \"axis\": \"y\", \"spec\": \"all\", \"mode\": \"direct\", \"skip\": false, \"inside\": true}",
                         Json.Dumps(CS.NormaliseRule(b)));
            Assert.Equal("y  all  direct  (all or nothing)  (inside the outline)", CS.RuleLabel(b));
            var c = new JObj { { "kind", "pipes" }, { "cats", new JArr { "duct", "pipe" } }, { "rows", false } };
            Assert.Equal("{\"kind\": \"pipes\", \"cats\": [\"pipe\", \"duct\"], \"cols\": true, \"rows\": false, \"setout\": false, \"across\": \"\", \"up\": \"\"}",
                         Json.Dumps(CS.NormaliseRule(c)));
            Assert.Equal("pipes + ducts  centrelines: columns above", CS.RuleLabel(c));
        }

        [Fact]
        public void Diff_sheet_text()
        {
            Assert.Equal("S-07/007", CS.SheetText("S-{nn}/{nnn}", 7));
            Assert.Equal("3", CS.SheetText("  ", 3));
            Assert.Equal("12", CS.SheetText(null, 12));
        }
    }
}
