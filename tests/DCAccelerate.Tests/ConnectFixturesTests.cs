using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

using P3 = (double x, double y, double z);

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The fixture-to-main branch geometry (port of tests/test_connect_fixtures.py):
    ///
    ///   - AUTO (invert null): the branch end sits ON the main's centreline at
    ///     the plan-nearest point (Z interpolated along the main's own slope -
    ///     'where it currently is'), and the elbow derives back UP the 1:n
    ///     slope at the fixture's XY;
    ///   - FIXED invert: the elbow centreline sits at invert + D/2 and the far
    ///     end derives DOWN the slope;
    ///   - the plan projection clamps to the main's segment;
    ///   - the reported upstream invert is centreline minus D/2, in metres.
    /// </summary>
    public class ConnectFixturesTests
    {
        private const double FT = 304.8 / 1000.0;   // m per ft

        // assertAlmostEqual(a, b, places): round(a - b, places) == 0
        private static void AlmostEqual(double expected, double actual, int places)
        {
            Assert.True(Py.Round(actual - expected, places) == 0.0,
                        Py.Repr(actual) + " != " + Py.Repr(expected) + " within " + places + " places");
        }

        private static ConnectFixtures.BranchGeometry BranchPoints(P3 outlet, P3 a, P3 b, double? slopeN, double diaFt,
                                                                   double? invertM = null)
        {
            return ConnectFixtures.BranchPoints(outlet, a, b, slopeN, diaFt, invertM);
        }

        private static (double, double) Xy(P3 p) { return (p.x, p.y); }

        // ---------------------------------------------------------------
        // AutoInvert: invert_m=None - keep it where it currently is
        // ---------------------------------------------------------------

        [Fact]
        public void AutoInvert_end_on_sloped_main_and_bend_up_the_slope()
        {
            // main falls from z=10 at a=(0,0) to z=8 at b=(100,0); fixture at
            // (30, 40): plan-nearest point is (30, 0), main Z there = 9.4
            var out_ = BranchPoints((30.0, 40.0, 20.0), (0.0, 0.0, 10.0), (100.0, 0.0, 8.0), 100.0, 0.5);
            Assert.Equal((30.0, 0.0), Xy(out_.End));
            AlmostEqual(9.4, out_.End.z, 9);
            AlmostEqual(40.0, out_.RunXyFt, 9);
            // elbow at the fixture XY, main Z + run/slope
            Assert.Equal((30.0, 40.0), Xy(out_.Bend));
            AlmostEqual(9.4 + 40.0 / 100.0, out_.Bend.z, 9);
            AlmostEqual(20.0 - 9.8, out_.DropFt, 9);
        }

        [Fact]
        public void AutoInvert_reported_invert_is_centreline_minus_half_dia_in_m()
        {
            var out_ = BranchPoints((30.0, 40.0, 20.0), (0.0, 0.0, 10.0), (100.0, 0.0, 8.0), 100.0, 0.5);
            AlmostEqual((9.8 - 0.25) * FT, out_.UpstreamInvertM, 9);
        }

        [Fact]
        public void AutoInvert_projection_clamps_to_segment_off_the_end()
        {
            // fixture beyond the main's b end: projection clamps to b,
            // then comes IN by a fitting's worth (2 x dia here) - a tee
            // cannot split a pipe at its endpoint
            var out_ = BranchPoints((150.0, 10.0, 20.0), (0.0, 0.0, 10.0), (100.0, 0.0, 8.0), 100.0, 0.5);
            Assert.Equal((99.0, 0.0), Xy(out_.End));
            // z follows the main's own fall to the nudged point
            AlmostEqual(8.0 + 0.02, out_.End.z, 9);
        }

        [Fact]
        public void AutoInvert_fixture_directly_over_the_main()
        {
            var out_ = BranchPoints((50.0, 0.0, 20.0), (0.0, 0.0, 10.0), (100.0, 0.0, 10.0), 100.0, 0.5);
            AlmostEqual(0.0, out_.RunXyFt, 9);
            AlmostEqual(out_.End.z, out_.Bend.z, 9);
        }

        [Fact]
        public void AutoInvert_no_slope_means_level_branch()
        {
            foreach (double? n in new double?[] { 0, null })
            {
                var out_ = BranchPoints((30.0, 40.0, 20.0), (0.0, 0.0, 10.0), (100.0, 0.0, 10.0), n, 0.5);
                AlmostEqual(out_.End.z, out_.Bend.z, 9);
            }
        }

        // ---------------------------------------------------------------
        // FixedInvert: invert_m set - the elbow level is pinned, the end derives
        // ---------------------------------------------------------------

        [Fact]
        public void FixedInvert_bend_at_invert_plus_half_dia_end_down_the_slope()
        {
            double invM = 2.0;
            var out_ = BranchPoints((30.0, 40.0, 20.0), (0.0, 0.0, 10.0), (100.0, 0.0, 8.0), 100.0, 0.5,
                                    invertM: invM);
            double bendZ = invM * 1000.0 / 304.8 + 0.25;
            AlmostEqual(bendZ, out_.Bend.z, 9);
            AlmostEqual(bendZ - 40.0 / 100.0, out_.End.z, 9);
            // reported invert round-trips exactly
            AlmostEqual(invM, out_.UpstreamInvertM, 9);
        }

        [Fact]
        public void FixedInvert_end_xy_still_on_the_main()
        {
            var out_ = BranchPoints((30.0, 40.0, 20.0), (0.0, 0.0, 10.0), (100.0, 0.0, 8.0), 100.0, 0.5,
                                    invertM: 2.0);
            Assert.Equal((30.0, 0.0), Xy(out_.End));
        }

        // ---------------------------------------------------------------
        // RayHitsMain: the node's facing (rotation) aims the branch at the main
        // ---------------------------------------------------------------

        private static readonly P3 RA = (0.0, 0.0, 10.0);
        private static readonly P3 RB = (100.0, 0.0, 8.0);

        [Fact]
        public void RayHitsMain_forward_hit()
        {
            // node at (30,40) facing SE at 45 deg: the ray meets y=0 at x=70
            var hit = ConnectFixtures.RayHitsMain((30.0, 40.0, 20.0), (1.0, -1.0), RA, RB);
            Assert.NotNull(hit);
            AlmostEqual(70.0, hit.Value.x, 9);
            AlmostEqual(0.0, hit.Value.y, 9);
            AlmostEqual(0.7, hit.Value.t, 9);
        }

        [Fact]
        public void RayHitsMain_parallel_and_backwards_miss()
        {
            Assert.Null(ConnectFixtures.RayHitsMain((30.0, 40.0, 20.0), (1.0, 0.0), RA, RB));
            Assert.Null(ConnectFixtures.RayHitsMain((30.0, 40.0, 20.0), (0.0, 1.0), RA, RB));
        }

        [Fact]
        public void RayHitsMain_beyond_the_run_misses()
        {
            // facing hits y=0 way past the far end
            Assert.Null(ConnectFixtures.RayHitsMain((30.0, 40.0, 20.0), (3.0, -1.0), RA, RB));
        }

        [Fact]
        public void RayHitsMain_small_overshoot_clamps_onto_the_run()
        {
            // hits at x=101.25 (t=1.0125, inside the 5% grace) -> clamped
            var hit = ConnectFixtures.RayHitsMain((98.0, 6.5, 20.0), (0.5, -1.0), RA, RB);
            Assert.NotNull(hit);
            AlmostEqual(1.0, hit.Value.t, 9);
            AlmostEqual(100.0, hit.Value.x, 9);
        }

        // ---------------------------------------------------------------
        // AimedBranch
        // ---------------------------------------------------------------

        [Fact]
        public void AimedBranch_direction_sets_the_end()
        {
            // the 45-degree aim would meet the main at x=70; squaring the
            // last bit pulls the TEE back by the stub (1 ft perpendicular,
            // 2 x dia) to x=69, with the stub corner at (69, 1)
            var out_ = ConnectFixtures.BranchPoints((30.0, 40.0, 20.0), (0.0, 0.0, 10.0), (100.0, 0.0, 8.0),
                                                    100.0, 0.5, direction: (1.0, -1.0));
            Assert.True(out_.Aimed);
            AlmostEqual(69.0, out_.End.x, 9);
            AlmostEqual(0.0, out_.End.y, 9);
            AlmostEqual(69.0, out_.Stub.Value.x, 9);
            AlmostEqual(1.0, out_.Stub.Value.y, 9);
            // main Z at t=0.69, and the elbow back up the whole graded run
            AlmostEqual(10.0 - 1.38, out_.End.z, 9);
            double run = Py.Hypot(69.0 - 30.0, 1.0 - 40.0) + 1.0;
            AlmostEqual(run, out_.RunXyFt, 9);
            AlmostEqual(8.62 + run / 100.0, out_.Bend.z, 9);
        }

        [Fact]
        public void AimedBranch_missing_ray_falls_back_to_projection()
        {
            var out_ = ConnectFixtures.BranchPoints((30.0, 40.0, 20.0), (0.0, 0.0, 10.0), (100.0, 0.0, 8.0),
                                                    100.0, 0.5, direction: (0.0, 1.0));
            Assert.False(out_.Aimed);
            Assert.Equal((30.0, 0.0), Xy(out_.End));
        }

        // ---------------------------------------------------------------
        // SquaredStub: tees only place at ~90 deg, so an oblique aim squares
        // its last bit: elbow short of the main, then a perpendicular stub
        // ---------------------------------------------------------------

        [Fact]
        public void SquaredStub_oblique_aim_gets_a_perpendicular_stub()
        {
            var out_ = ConnectFixtures.BranchPoints((30.0, 40.0, 20.0), RA, RB, 100.0, 0.5, direction: (1.0, -1.0));
            Assert.True(out_.Aimed);
            Assert.NotNull(out_.Stub);
            double sx = out_.Stub.Value.x, sy = out_.Stub.Value.y;
            double ex = out_.End.x, ey = out_.End.y;
            // the stub runs perpendicular to the main (main is along X)
            AlmostEqual(ex, sx, 9);
            Assert.True(Math.Abs(sy - ey) > 0.9);          // a real stub
            // 4 points: outlet, elbow under it, stub corner, end
            Assert.Equal(4, out_.Points.Count);
            Assert.Equal((30.0, 40.0, 20.0), out_.Points[0]);
            Assert.Equal((ex, ey), Xy(out_.Points[out_.Points.Count - 1]));
            // the graded run keeps falling through the stub corner
            Assert.True(out_.Points[1].z > out_.Points[2].z);
            Assert.True(out_.Points[2].z > out_.Points[3].z);
        }

        [Fact]
        public void SquaredStub_square_aim_has_no_stub()
        {
            var out_ = ConnectFixtures.BranchPoints((30.0, 40.0, 20.0), RA, RB, 100.0, 0.5, direction: (0.0, -1.0));
            Assert.Null(out_.Stub);
            Assert.Equal(3, out_.Points.Count);
        }

        [Fact]
        public void SquaredStub_projection_fallback_has_no_stub()
        {
            var out_ = ConnectFixtures.BranchPoints((30.0, 40.0, 20.0), RA, RB, 100.0, 0.5);
            Assert.Null(out_.Stub);
        }

        [Fact]
        public void SquaredStub_stub_skipped_when_the_node_is_too_close()
        {
            // only ~0.6 ft of plan run: no room to square it
            var out_ = ConnectFixtures.BranchPoints((30.0, 0.5, 20.0), RA, RB, 100.0, 0.5, direction: (1.0, -1.0));
            Assert.Null(out_.Stub);
        }

        // ---------------------------------------------------------------
        // DropLast: Drop Pipe OFF - grade from the outlet, then drop onto the main
        // ---------------------------------------------------------------

        [Fact]
        public void DropLast_grade_first_then_drop()
        {
            var out_ = ConnectFixtures.BranchPoints((30.0, 40.0, 20.0), (0.0, 0.0, 10.0), (100.0, 0.0, 8.0),
                                                    100.0, 0.5, dropPipe: false);
            Assert.Equal("drop_last", out_.Mode);
            // the corner sits ABOVE the main: outlet z minus run/n
            Assert.Equal((30.0, 0.0), Xy(out_.Bend));
            AlmostEqual(20.0 - 40.0 / 100.0, out_.Bend.z, 9);
            // the end is ON the main centreline; the drop spans the gap
            AlmostEqual(9.4, out_.End.z, 9);
            AlmostEqual(19.6 - 9.4, out_.DropFt, 9);
            // upstream invert = the OUTLET (the run starts there)
            AlmostEqual((20.0 - 0.25) * FT, out_.UpstreamInvertM, 9);
        }

        [Fact]
        public void DropLast_invert_ignored_in_drop_last()
        {
            var on = ConnectFixtures.BranchPoints((30.0, 40.0, 20.0), (0.0, 0.0, 10.0), (100.0, 0.0, 8.0),
                                                  100.0, 0.5, invertM: 5.0, dropPipe: false);
            var off = ConnectFixtures.BranchPoints((30.0, 40.0, 20.0), (0.0, 0.0, 10.0), (100.0, 0.0, 8.0),
                                                   100.0, 0.5, dropPipe: false);
            Assert.Equal(off.Bend, on.Bend);
            Assert.Equal(off.End, on.End);
        }

        // ---------------------------------------------------------------
        // MainGradient
        // ---------------------------------------------------------------

        [Fact]
        public void MainGradient_reads_current_fall()
        {
            // 100 plan run, 2 fall -> 1:50
            AlmostEqual(50.0, ConnectFixtures.MainGradient((0, 0, 10.0), (100, 0, 8.0)).Value, 9);
        }

        [Fact]
        public void MainGradient_level_main_is_none()
        {
            Assert.Null(ConnectFixtures.MainGradient((0, 0, 10.0), (100, 0, 10.0)));
        }

        // ---------------------------------------------------------------
        // RegradeMain
        // ---------------------------------------------------------------

        [Fact]
        public void RegradeMain_low_end_stays_high_end_derives()
        {
            // b is the low end: it must not move; a rises to low + run/n
            var (a2, b2) = ConnectFixtures.RegradeMainEnds((0, 0, 10.0), (100, 0, 8.0), 200.0);
            Assert.Equal((100.0, 0.0, 8.0), b2);
            Assert.Equal((0.0, 0.0), Xy(a2));
            AlmostEqual(8.0 + 100.0 / 200.0, a2.z, 9);
        }

        [Fact]
        public void RegradeMain_level_main_second_end_treated_as_low()
        {
            var (a2, b2) = ConnectFixtures.RegradeMainEnds((0, 0, 10.0), (100, 0, 10.0), 100.0);
            Assert.Equal((100.0, 0.0, 10.0), b2);
            AlmostEqual(11.0, a2.z, 9);
        }

        [Fact]
        public void RegradeMain_other_end_low()
        {
            var (a2, b2) = ConnectFixtures.RegradeMainEnds((0, 0, 5.0), (100, 0, 9.0), 100.0);
            Assert.Equal((0.0, 0.0, 5.0), a2);
            AlmostEqual(6.0, b2.z, 9);
        }

        [Fact]
        public void RegradeMain_keep_high_pins_upper_end()
        {
            // keep the UPPER end (b at z=10): the lower end derives DOWN the
            // slope from it
            var (a2, b2) = ConnectFixtures.RegradeMainEnds((0, 0, 8.0), (100, 0, 10.0), 200.0, keep: "high");
            Assert.Equal((100.0, 0.0, 10.0), b2);
            Assert.Equal((0.0, 0.0), Xy(a2));
            AlmostEqual(10.0 - 0.5, a2.z, 9);
        }

        [Fact]
        public void RegradeMain_keep_high_other_orientation()
        {
            var (a2, b2) = ConnectFixtures.RegradeMainEnds((0, 0, 9.0), (100, 0, 5.0), 100.0, keep: "high");
            Assert.Equal((0.0, 0.0, 9.0), a2);
            AlmostEqual(8.0, b2.z, 9);
        }

        // ---------------------------------------------------------------
        // NodePicker: category > family > type cascade, plus the search box
        // ---------------------------------------------------------------

        private static ConnectFixtures.NodeTypeRow NRow(string cat, string fam, string typ)
        {
            return new ConnectFixtures.NodeTypeRow
            {
                Cat = cat, Fam = fam, Type = typ, Label = Py.Fmt("{} : {} : {}", cat, fam, typ),
            };
        }

        private static readonly List<ConnectFixtures.NodeTypeRow> NODE_ROWS = new List<ConnectFixtures.NodeTypeRow>
        {
            NRow("Plumbing Fixtures", "760.403.110 INDUSTRIAL DRAIN FG", "110"),
            NRow("Plumbing Fixtures", "760.403.110 INDUSTRIAL DRAIN FG", "160"),
            NRow("Plumbing Fixtures", "Gully Trapped", "Standard"),
            NRow("Generic Models", "Cylinder Chamber", "1200 dia"),
        };

        private static List<string> Types(IEnumerable<ConnectFixtures.NodeTypeRow> rows)
        {
            return rows.Select(r => r.Type).ToList();
        }

        [Fact]
        public void NodePicker_categories_sorted_and_unique()
        {
            Assert.Equal(new[] { "Generic Models", "Plumbing Fixtures" }, ConnectFixtures.NodeCategories(NODE_ROWS));
        }

        [Fact]
        public void NodePicker_families_scoped_to_category()
        {
            Assert.Equal(new[] { "760.403.110 INDUSTRIAL DRAIN FG", "Gully Trapped" },
                         ConnectFixtures.NodeFamilies(NODE_ROWS, "Plumbing Fixtures"));
            Assert.Equal(new[] { "Cylinder Chamber" }, ConnectFixtures.NodeFamilies(NODE_ROWS, "Generic Models"));
        }

        [Fact]
        public void NodePicker_types_scoped_to_family()
        {
            var got = ConnectFixtures.NodeTypesIn(NODE_ROWS, "Plumbing Fixtures", "760.403.110 INDUSTRIAL DRAIN FG");
            Assert.Equal(new[] { "110", "160" }, Types(got));
        }

        [Fact]
        public void NodePicker_search_matches_any_level_all_words()
        {
            Assert.Equal(new[] { "110", "160" }, Types(ConnectFixtures.SearchNodeRows(NODE_ROWS, "industrial")));
            // words may span category / family / type
            Assert.Equal(new[] { "1200 dia" }, Types(ConnectFixtures.SearchNodeRows(NODE_ROWS, "generic 1200")));
            Assert.Equal("160", ConnectFixtures.SearchNodeRows(NODE_ROWS, "drain 160")[0].Type);
        }

        [Fact]
        public void NodePicker_search_is_case_insensitive_and_empty_falls_back()
        {
            Assert.Single(ConnectFixtures.SearchNodeRows(NODE_ROWS, "GULLY"));
            Assert.Empty(ConnectFixtures.SearchNodeRows(NODE_ROWS, ""));
            Assert.Empty(ConnectFixtures.SearchNodeRows(NODE_ROWS, "   "));
        }

        [Fact]
        public void NodePicker_search_miss_is_empty()
        {
            Assert.Empty(ConnectFixtures.SearchNodeRows(NODE_ROWS, "ductwork"));
        }

        // ---------------------------------------------------------------
        // NearestSegment
        // ---------------------------------------------------------------

        [Fact]
        public void NearestSegment_plan_distance_clamps_and_measures()
        {
            AlmostEqual(7.0, ConnectFixtures.PlanDistToSegment((50, 7, 99), (0, 0, 0), (100, 0, 5)), 9);
            // beyond the end: distance to the endpoint
            AlmostEqual(5.0, ConnectFixtures.PlanDistToSegment((103, 4, 0), (0, 0, 0), (100, 0, 0)), 9);
        }

        // ---------------------------------------------------------------
        // TeeOffTheEnds: a branch point on the main's END cannot become a tee -
        // BreakCurve cannot split a pipe at its endpoint, so the connection
        // degraded to a takeoff/elbow. The branch point is nudged INWARD by a
        // fitting's worth (max of 2 diameters and 300 mm) so a real T-junction
        // places.
        // ---------------------------------------------------------------

        private static readonly P3 MAIN_A = (0.0, 0.0, 0.0);
        private static readonly P3 MAIN_B = (32.8, 0.0, 0.0);          // a ~10 m main along x
        private const double DIA = 100.0 / 304.8;

        private static double Margin() { return Math.Max(2.0 * DIA, 300.0 / 304.8); }

        [Fact]
        public void TeeOffTheEnds_projection_at_the_end_is_nudged_in()
        {
            // the outlet lies BEYOND the b end: the plan projection clamps
            // to the endpoint - the branch point must come in by the margin
            var r = BranchPoints((40.0, 5.0, 10.0), MAIN_A, MAIN_B, 100.0, DIA);
            AlmostEqual(32.8 - Margin(), r.End.x, 6);
        }

        [Fact]
        public void TeeOffTheEnds_projection_at_the_start_is_nudged_in()
        {
            var r = BranchPoints((-5.0, 5.0, 10.0), MAIN_A, MAIN_B, 100.0, DIA);
            AlmostEqual(Margin(), r.End.x, 6);
        }

        [Fact]
        public void TeeOffTheEnds_mid_span_is_untouched()
        {
            var r = BranchPoints((16.4, 5.0, 10.0), MAIN_A, MAIN_B, 100.0, DIA);
            AlmostEqual(16.4, r.End.x, 6);
        }
    }
}
