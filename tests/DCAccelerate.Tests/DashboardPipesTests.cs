using System.Collections.Generic;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The HalfDiameterLift cases of tests/test_z_conventions.py (the part
    /// of that file that tests pymep_dashboard_pipes.placement_rows): the
    /// dashboard export's z is the INVERT (pipe bottom) while Revit pipes are
    /// CENTERLINE-defined, so both ends are lifted by half the diameter.
    /// </summary>
    public class DashboardPipesTests
    {
        private static JObj ReaderRow(object diaMm, double sz = 7.0, double ez = 6.5)
        {
            return new JObj
            {
                { "name", "Pipe - (1)" }, { "layer", "SW" }, { "is_circular", true },
                { "dia_mm", diaMm }, { "sx", 100.0 }, { "sy", 200.0 }, { "sz", sz },
                { "ex", 110.0 }, { "ey", 210.0 }, { "ez", ez },
            };
        }

        [Fact]
        public void HalfDiameterLift_test_dia_900_lifts_both_ends_450mm()
        {
            List<JObj> output = DashboardPipes.PlacementRows(new[] { ReaderRow(900.0) });
            Assert.Single(output);
            Assert.Equal(7.45, (double)output[0]["sz"], 9);
            Assert.Equal(6.95, (double)output[0]["ez"], 9);
        }

        [Fact]
        public void HalfDiameterLift_test_dia_none_and_zero_lift_nothing()
        {
            foreach (object dia in new object[] { null, 0L, 0.0 })
            {
                List<JObj> output = DashboardPipes.PlacementRows(new[] { ReaderRow(dia) });
                Assert.Equal(7.0, (double)output[0]["sz"], 9);
                Assert.Equal(6.5, (double)output[0]["ez"], 9);
            }
        }

        [Fact]
        public void HalfDiameterLift_test_plan_coordinates_untouched()
        {
            List<JObj> output = DashboardPipes.PlacementRows(new[] { ReaderRow(900.0) });
            Assert.Equal((100.0, 200.0, 110.0, 210.0),
                         ((double)output[0]["sx"], (double)output[0]["sy"],
                          (double)output[0]["ex"], (double)output[0]["ey"]));
        }

        [Fact]
        public void HalfDiameterLift_test_150_dia_lifts_75mm()
        {
            List<JObj> output = DashboardPipes.PlacementRows(new[] { ReaderRow(150.0) });
            Assert.Equal(7.075, (double)output[0]["sz"], 9);
        }

        // ---- extra checks (not in the Python files) ------------------------

        [Fact]
        public void PlacementRows_layer_filter_keeps_only_named_layers()
        {
            JObj a = ReaderRow(300.0);
            JObj b = ReaderRow(300.0);
            b["layer"] = "FW";
            List<JObj> output = DashboardPipes.PlacementRows(new[] { a, b }, layers: new[] { "FW" });
            Assert.Single(output);
            Assert.Equal("FW", output[0]["network"]);
        }

        [Fact]
        public void PlacementRows_missing_key_is_a_KeyError()
        {
            var r = new JObj { { "is_circular", true } };
            Assert.Throws<KeyError>(() => DashboardPipes.PlacementRows(new[] { r }));
        }

        [Fact]
        public void DistinctCircularSizes_counts_and_sorts()
        {
            JObj a = ReaderRow(300.04), b = ReaderRow(299.96), c = ReaderRow(150.0), d = ReaderRow(500.0);
            d["is_circular"] = false;
            List<JObj> sizes = DashboardPipes.DistinctCircularSizes(new[] { a, b, c, d });
            Assert.Equal(2, sizes.Count);
            Assert.Equal(150.0, sizes[0]["nominal_mm"]);
            Assert.Equal(1, sizes[0]["count"]);
            Assert.Equal(300.0, sizes[1]["inner_mm"]);
            Assert.Equal(2, sizes[1]["count"]);
        }

        /// <summary>
        /// The number formats the four commands put on screen, pinned to
        /// what IronPython 2.7 printed for the same values.
        /// </summary>
        [Fact]
        public void Command_formats_match_IronPython()
        {
            Assert.Equal("  150 mm   x3   ", Py.Fmt("{:>5.0f} mm   x{:<4d}", 150.0, 3));
            Assert.Equal(" 1200 mm   x12  ", Py.Fmt("{:>5.0f} mm   x{:<4d}", 1200.0, 12));
            Assert.Equal("  100 mm   x1   ", Py.Fmt("{:>5.0f} mm   x{:<4d}", 100.3, 1));
            Assert.Equal("123457 mm   x12345", Py.Fmt("{:>5.0f} mm   x{:<4d}", 123456.7, 12345));
            Assert.Equal("225", Py.Fmt("{:.0f}", 225.4));
            Assert.Equal("151", Py.Fmt("{:.0f}", 150.6));
            Assert.Equal("(internal -12.346 m).", Py.Fmt("(internal {:+.3f} m).", -12.3456));
            Assert.Equal("(internal +0.000 m).", Py.Fmt("(internal {:+.3f} m).", 0.0));
            Assert.Equal("(internal -0.000 m).", Py.Fmt("(internal {:+.3f} m).", -0.0));
            Assert.Equal("(internal +4.500 m).", Py.Fmt("(internal {:+.3f} m).", 4.5));
            Assert.Equal("E 612345.678    N 5123456.500", Py.Fmt("E {:.3f}    N {:.3f}", 612345.678, 5123456.5));
            Assert.Equal("Saved to Settings: E 530000.5  N 180000  Z 0  rot 0",
                         Py.Fmt("Saved to Settings: E {}  N {}  Z 0  rot 0", 530000.5, 180000L));
            Assert.Equal("  Cyl: 300 mm dia x 2450 mm long",
                         Py.Fmt("  {}: {:.0f} mm dia x {:.0f} mm long", "Cyl", 300.0, 2450.0));
        }
    }
}
