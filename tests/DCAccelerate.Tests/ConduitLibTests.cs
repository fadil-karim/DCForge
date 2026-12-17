using System.Collections.Generic;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The Pipes to Conduits pure half: the conduit-size matching maths -
    /// which pipe sizes the standard is missing, and which available nominal
    /// a conduit takes. Ports tests/test_conduit.py one to one, then adds
    /// checks whose expected values were produced by running
    /// lib/pymep_conduit.py.
    /// </summary>
    public class ConduitLibTests
    {
        // ---------------------------------------------------------------
        // BendRadiusFor - the bend radius of a created conduit size
        // ---------------------------------------------------------------

        [Fact]
        public void BendRadius_scales_the_nearest_outer_diameter()
        {
            var existing = new[] { (20.0, 120.0), (25.0, 150.0), (50.0, 400.0) };
            Assert.Equal(150.0 * 32.0 / 25.0, ConduitLib.BendRadiusFor(existing, 32.0));
            Assert.Equal(400.0 * 63.0 / 50.0, ConduitLib.BendRadiusFor(existing, 63.0));
            Assert.Equal(120.0 * 16.0 / 20.0, ConduitLib.BendRadiusFor(existing, 16.0));
        }

        [Fact]
        public void BendRadius_tie_goes_to_the_smaller_size()
        {
            Assert.Equal(160.0 * 30.0 / 20.0, ConduitLib.BendRadiusFor(new[] { (40.0, 300.0), (20.0, 160.0) }, 30.0));
            Assert.Equal(160.0 * 30.0 / 20.0, ConduitLib.BendRadiusFor(new[] { (20.0, 160.0), (40.0, 300.0) }, 30.0));
        }

        [Fact]
        public void BendRadius_same_outer_twice_keeps_the_first()
        {
            Assert.Equal(100.0, ConduitLib.BendRadiusFor(new[] { (25.0, 100.0), (25.0, 200.0) }, 25.0));
        }

        [Fact]
        public void BendRadius_ignores_sizes_without_outer_or_bend()
        {
            var existing = new[] { (32.0, 0.0), (31.0, -5.0), (0.0, 50.0), (double.NaN, 50.0), (32.0, double.NaN), (50.0, 300.0) };
            Assert.Equal(300.0 * 32.0 / 50.0, ConduitLib.BendRadiusFor(existing, 32.0));
        }

        [Fact]
        public void BendRadius_defaults_to_six_outer_diameters()
        {
            Assert.Equal(6.0 * 32.0, ConduitLib.BendRadiusFor(new (double, double)[0], 32.0));
            Assert.Equal(6.0 * 32.0, ConduitLib.BendRadiusFor(new[] { (25.0, 0.0), (0.0, 150.0) }, 32.0));
            Assert.Equal(6.0, ConduitLib.BEND_RADIUS_FACTOR);
        }

        [Fact]
        public void BendRadius_exact_outer_keeps_its_bend()
        {
            Assert.Equal(150.0, ConduitLib.BendRadiusFor(new[] { (20.0, 120.0), (25.0, 150.0) }, 25.0));
        }

        // ---------------------------------------------------------------
        // class NearestSize
        // ---------------------------------------------------------------

        [Fact]
        public void NearestSize_empty_is_none()
        {
            Assert.Null(ConduitLib.NearestSize(new double[0], 110.0));
        }

        [Fact]
        public void NearestSize_picks_closest()
        {
            Assert.Equal(103.0, ConduitLib.NearestSize(new[] { 16.0, 21.0, 27.0, 103.0 }, 110.0));
            Assert.Equal(21.0, ConduitLib.NearestSize(new[] { 16.0, 21.0, 27.0 }, 20.0));
        }

        [Fact]
        public void NearestSize_tie_goes_first()
        {
            Assert.Equal(100.0, ConduitLib.NearestSize(new[] { 100.0, 120.0 }, 110.0));
        }

        // ---------------------------------------------------------------
        // class MissingSizes
        // ---------------------------------------------------------------

        [Fact]
        public void MissingSizes_all_present_within_tol()
        {
            Assert.Empty(ConduitLib.MissingSizes(new[] { 110.0, 160.0 }, new[] { 110.05, 160.0 }));
        }

        [Fact]
        public void MissingSizes_missing_sorted_and_deduped()
        {
            Assert.Equal(new[] { 110.0, 160.0 },
                         ConduitLib.MissingSizes(new[] { 21.0 }, new[] { 110.0, 160.0, 110.0, 21.0 }));
        }

        [Fact]
        public void MissingSizes_empty_available_wants_everything()
        {
            Assert.Equal(new[] { 50.0, 63.0 }, ConduitLib.MissingSizes(new double[0], new[] { 63.0, 50.0 }));
        }

        // ---------------------------------------------------------------
        // class PickSize
        // ---------------------------------------------------------------

        [Fact]
        public void PickSize_exact_within_tolerance()
        {
            (double? use, bool exact) = ConduitLib.PickSize(new[] { 110.0, 160.0 }, 110.05);
            Assert.Equal(110.0, use);
            Assert.True(exact);
        }

        [Fact]
        public void PickSize_snaps_to_nearest_when_missing()
        {
            (double? use, bool exact) = ConduitLib.PickSize(new[] { 103.0, 155.0 }, 110.0);
            Assert.Equal(103.0, use);
            Assert.False(exact);
        }

        [Fact]
        public void PickSize_nothing_available()
        {
            Assert.Equal(((double?)null, false), ConduitLib.PickSize(new double[0], 110.0));
        }

        // ---------------------------------------------------------------
        // class SettingsKeys
        // ---------------------------------------------------------------

        [Fact]
        public void SettingsKeys_key_names()
        {
            // the command and any future settings UI must agree on these
            Assert.Equal("conduit_type_name", ConduitLib.SETTINGS_CONDUIT_TYPE);
            Assert.Equal("conduit_add_sizes", ConduitLib.SETTINGS_CONDUIT_ADD_SIZES);
            Assert.Equal("conduit_wall_mm", ConduitLib.SETTINGS_CONDUIT_WALL);
            Assert.True(ConduitLib.SIZE_TOL_MM > 0.0);
        }

        // ---------------------------------------------------------------
        // class ConduitSettings
        // ---------------------------------------------------------------

        [Fact]
        public void ConduitSettings_defaults()
        {
            (string name, bool add, double wall) = ConduitLib.ConduitSettings(new JObj());
            Assert.Equal("", name);
            Assert.True(add);                        // size creation on by default
            Assert.Equal(ConduitLib.DEFAULT_WALL_MM, wall);
        }

        [Fact]
        public void ConduitSettings_remembered_values()
        {
            var s = new JObj
            {
                { "conduit_type_name", "Conduit with Fittings" },
                { "conduit_add_sizes", false }, { "conduit_wall_mm", 3.5 },
            };
            Assert.Equal(("Conduit with Fittings", false, 3.5), ConduitLib.ConduitSettings(s));
        }

        [Fact]
        public void ConduitSettings_bad_wall_falls_back()
        {
            foreach (object bad in new object[] { "abc", -1.0, 0.0, null })
            {
                double wall = ConduitLib.ConduitSettings(new JObj { { "conduit_wall_mm", bad } }).WallMm;
                Assert.Equal(ConduitLib.DEFAULT_WALL_MM, wall);
            }
        }

        // ---------------------------------------------------------------
        // class MatchStandard
        // ---------------------------------------------------------------

        private static readonly string[] KEYS = { "EMT", "IMC", "Rigid Nonmetallic Conduit (RNC Sch 40)" };

        [Fact]
        public void MatchStandard_exact_match()
        {
            Assert.Equal("EMT", ConduitLib.MatchStandard(KEYS, "EMT"));
        }

        [Fact]
        public void MatchStandard_case_and_whitespace_tolerant()
        {
            Assert.Equal("EMT", ConduitLib.MatchStandard(KEYS, " emt "));
            Assert.Equal("Rigid Nonmetallic Conduit (RNC Sch 40)",
                         ConduitLib.MatchStandard(KEYS, "rigid nonmetallic conduit (rnc sch 40)"));
        }

        [Fact]
        public void MatchStandard_no_match_and_empty()
        {
            Assert.Null(ConduitLib.MatchStandard(KEYS, "BS 4568"));
            Assert.Null(ConduitLib.MatchStandard(KEYS, ""));
            Assert.Null(ConduitLib.MatchStandard(KEYS, null));
            Assert.Null(ConduitLib.MatchStandard(new string[0], "EMT"));
        }

        // ---------------------------------------------------------------
        // class InnerFromTrade
        // ---------------------------------------------------------------

        [Fact]
        public void InnerFromTrade_trade_minus_twice_the_wall()
        {
            // trade = outer = 110; 2 mm wall -> inner 106
            Assert.Equal(106.0, ConduitLib.InnerFromTrade(110.0, 2.0), 7);
        }

        [Fact]
        public void InnerFromTrade_overthick_wall_floors_at_a_tenth()
        {
            // a 60 mm wall on a 110 trade would invert the size
            Assert.Equal(11.0, ConduitLib.InnerFromTrade(110.0, 60.0), 7);
        }

        [Fact]
        public void InnerFromTrade_floor_boundary()
        {
            // inner exactly at the floor passes through
            Assert.Equal(10.0, ConduitLib.InnerFromTrade(100.0, 45.0), 7);
        }

        // ---------------------------------------------------------------
        // beyond the Python tests: values from pymep_conduit.py
        // ---------------------------------------------------------------

        private static (string, bool, double) Settings(string key, object value)
        {
            return ConduitLib.ConduitSettings(new JObj { { key, value } });
        }

        [Fact]
        public void Conduit_settings_match_python()
        {
            // the thickness: a number however it was stored, else the default
            Assert.Equal(("", true, 3.25), Settings("conduit_wall_mm", "3.25"));
            Assert.Equal(("", true, 4.0), Settings("conduit_wall_mm", " 4 "));
            Assert.Equal(("", true, 5.0), Settings("conduit_wall_mm", 5L));
            Assert.Equal(("", true, 1.0), Settings("conduit_wall_mm", true));
            Assert.Equal(("", true, 2.0), Settings("conduit_wall_mm", new JArr { 1L }));
            Assert.Equal(("", true, 10.0), Settings("conduit_wall_mm", "1e1"));
            Assert.Equal(("", true, 2.0), Settings("conduit_wall_mm", "-2"));
            Assert.Equal(("", true, 2.0), Settings("conduit_wall_mm", ""));
            // the type name: str() of whatever is there, "" for nothing
            Assert.Equal(("", true, 2.0), Settings("conduit_type_name", null));
            Assert.Equal(("12", true, 2.0), Settings("conduit_type_name", 12L));
            Assert.Equal(("", true, 2.0), Settings("conduit_type_name", ""));
            Assert.Equal(("R\u00f6hre", true, 2.0), Settings("conduit_type_name", "R\u00f6hre"));
            // size creation: on unless the stored value is false-like
            Assert.Equal(("", false, 2.0), Settings("conduit_add_sizes", null));
            Assert.Equal(("", false, 2.0), Settings("conduit_add_sizes", 0L));
            Assert.Equal(("", true, 2.0), Settings("conduit_add_sizes", 1L));
            Assert.Equal(("", false, 2.0), Settings("conduit_add_sizes", ""));
            Assert.Equal(("", true, 2.0), Settings("conduit_add_sizes", "no"));
            Assert.Equal(("EMT", true, 0.5), ConduitLib.ConduitSettings(new JObj
            {
                { "conduit_add_sizes", true }, { "conduit_wall_mm", 0.5 }, { "conduit_type_name", "EMT" }, { "other", 1L },
            }));
        }

        [Fact]
        public void Conduit_settings_read_a_settings_file_as_json_gives_it()
        {
            JObj s = Json.ParseObj("{\"conduit_type_name\": \"EMT\", \"conduit_add_sizes\": false, \"conduit_wall_mm\": 3}");
            Assert.Equal(("EMT", false, 3.0), ConduitLib.ConduitSettings(s));
            // a plain dictionary works as well as a JObj
            var d = new Dictionary<string, object> { { "conduit_wall_mm", 1.5 } };
            Assert.Equal(("", true, 1.5), ConduitLib.ConduitSettings(d));
        }

        [Fact]
        public void Match_standard_matches_python()
        {
            string[] keys = { "EMT", "IMC", "Rigid Nonmetallic Conduit (RNC Sch 40)", " padded ", "emt" };
            Assert.Equal("EMT", ConduitLib.MatchStandard(keys, "EMT"));
            Assert.Equal("emt", ConduitLib.MatchStandard(keys, " emt "));       // exact (after the strip) beats case-blind
            Assert.Null(ConduitLib.MatchStandard(keys, "   "));
            Assert.Equal("IMC", ConduitLib.MatchStandard(keys, "IMC "));
            Assert.Equal(" padded ", ConduitLib.MatchStandard(keys, "padded"));
            Assert.Equal(" padded ", ConduitLib.MatchStandard(keys, " padded "));
            Assert.Equal("EMT", ConduitLib.MatchStandard(keys, "Emt"));         // the first case-blind match
            Assert.Equal("emt", ConduitLib.MatchStandard(keys, "emt"));
            Assert.Equal("IMC", ConduitLib.MatchStandard(keys, "imc"));
            Assert.Equal("Emt", ConduitLib.MatchStandard(new[] { "Emt", "eMT" }, "EMT"));
        }

        [Fact]
        public void Inner_from_trade_matches_python()
        {
            Assert.Equal(106.0, ConduitLib.InnerFromTrade(110.0, 2.0));
            Assert.Equal(11.0, ConduitLib.InnerFromTrade(110.0, 60.0));
            Assert.Equal(10.0, ConduitLib.InnerFromTrade(100.0, 45.0));
            Assert.Equal(16.0, ConduitLib.InnerFromTrade(20.0, 2.0));
            Assert.Equal(13.0, ConduitLib.InnerFromTrade(16.0, 1.5));
            Assert.Equal(5.0, ConduitLib.InnerFromTrade(50.0, 22.5));
            Assert.Equal(5.0, ConduitLib.InnerFromTrade(50.0, 22.6));
            Assert.Equal(63.0, ConduitLib.InnerFromTrade(63.0, 0.0));
            Assert.Equal(141.0, ConduitLib.InnerFromTrade(160.0, 9.5));
            Assert.Equal(3.2, ConduitLib.InnerFromTrade(32.0, 16.0));
            Assert.Equal(19.0, ConduitLib.InnerFromTrade(25.0, 3.0));
        }

        [Fact]
        public void Nearest_size_matches_python()
        {
            Assert.Equal(120.0, ConduitLib.NearestSize(new[] { 120.0, 100.0 }, 110.0));
            Assert.Equal(5.0, ConduitLib.NearestSize(new[] { 5.0 }, -3.0));
            Assert.Equal(10.0, ConduitLib.NearestSize(new[] { 10.0, 10.0, 11.0 }, 10.4));
            Assert.Equal(21.0, ConduitLib.NearestSize(new[] { 21.0, 16.0, 27.0 }, 18.5));
        }

        [Fact]
        public void Missing_sizes_match_python()
        {
            // 110.1 and 109.9 are within the tenth of a millimetre (as floats), 110.11 and 109.89 are not
            Assert.Equal(new[] { 109.89, 110.11 },
                         ConduitLib.MissingSizes(new[] { 110.0 }, new[] { 110.1, 110.11, 109.9, 109.89 }));
            Assert.Empty(ConduitLib.MissingSizes(new[] { 110.0 }, new double[0]));
            Assert.Equal(new[] { 22.5, 25.6 }, ConduitLib.MissingSizes(new[] { 20.0, 25.0 }, new[] { 20.4, 25.6, 22.5 }, 0.5));
            Assert.Equal(new[] { 20.4, 22.5, 25.6 }, ConduitLib.MissingSizes(new[] { 20.0, 25.0 }, new[] { 20.4, 25.6, 22.5 }, 0.0));
            Assert.Empty(ConduitLib.MissingSizes(new[] { 20.0, 25.0 }, new[] { 25.0, 20.0, 25.0 }, 0.0));
        }

        [Fact]
        public void Pick_size_matches_python()
        {
            Assert.Equal(((double?)109.95, true), ConduitLib.PickSize(new[] { 109.95, 110.0 }, 110.0));    // the first within tolerance
            Assert.Equal(((double?)109.9, true), ConduitLib.PickSize(new[] { 110.2, 109.9 }, 110.0));
            Assert.Equal(((double?)109.85, false), ConduitLib.PickSize(new[] { 110.2, 109.85 }, 110.0));
            Assert.Equal(((double?)20.0, false), ConduitLib.PickSize(new[] { 20.0, 25.0 }, 22.5));
            Assert.Equal(((double?)20.0, true), ConduitLib.PickSize(new[] { 20.0, 25.0 }, 22.5, 2.5));
            Assert.Equal(((double?)25.0, true), ConduitLib.PickSize(new[] { 25.0, 20.0 }, 22.5, 2.5));
        }

        [Fact]
        public void Defaults()
        {
            Assert.Equal(0.1, ConduitLib.SIZE_TOL_MM);
            Assert.Equal(2.0, ConduitLib.DEFAULT_WALL_MM);
        }
    }
}
