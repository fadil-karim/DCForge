using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

using P2 = (double x, double y);

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Unit tests for the Lines to Pipes network solver (port of
    /// tests/test_lines_to_pipes.py): segment intersection, duplicate-line
    /// dropping, the junction graph with overshoot trimming, Dijkstra depths
    /// and the run/tee/elbow plan, the head-fed (Invert Level marker)
    /// solving, AimPick against the real ConnectFixtures ray / distance
    /// helpers, the marker invert resolution and the build record.
    ///
    /// A small network in mm:
    ///   trunk    (0,0) -> (30000,0)
    ///   lateral  (10000,-800) -> (10000,12000)   crosses the trunk, 800 overshoot
    ///   corner   (30000,0) -> (30000,20000)      end-to-end elbow with the trunk
    ///   twin     (5000,0) -> (18000,0)           drawn ON the trunk (duplicate)
    ///   loner    (50000,50000) -> (50000,60000)  touches nothing
    /// </summary>
    public class LinesToPipesTests
    {
        private static readonly (P2 a, P2 b) TRUNK = ((0.0, 0.0), (30000.0, 0.0));
        private static readonly (P2 a, P2 b) LATERAL = ((10000.0, -800.0), (10000.0, 12000.0));
        private static readonly (P2 a, P2 b) CORNER = ((30000.0, 0.0), (30000.0, 20000.0));
        private static readonly (P2 a, P2 b) TWIN = ((5000.0, 0.0), (18000.0, 0.0));
        private static readonly (P2 a, P2 b) LONER = ((50000.0, 50000.0), (50000.0, 60000.0));
        private static readonly List<(P2 a, P2 b)> LINES = new List<(P2 a, P2 b)> { TRUNK, LATERAL, CORNER, TWIN, LONER };

        private static List<(P2 a, P2 b)> L(params (P2 a, P2 b)[] lines) { return lines.ToList(); }

        private static LinesToPipes.Solution Solved(P2? pick = null)
        {
            return LinesToPipes.Solve(new List<(P2 a, P2 b)>(LINES), pick ?? (0.0, 0.0), 200.0);
        }

        // assertAlmostEqual(a, b, places=7): round(a - b, places) == 0
        private static void AlmostEqual(double expected, double actual, int places = 7)
        {
            Assert.True(Py.Round(actual - expected, places) == 0.0,
                        Py.Repr(actual) + " != " + Py.Repr(expected) + " within " + places + " places");
        }

        // {(round(x), round(y)): node_index}
        private static Dictionary<(double, double), int> Idx(LinesToPipes.Solution sol)
        {
            var idx = new Dictionary<(double, double), int>();
            for (int i = 0; i < sol.Nodes.Count; i++)
                idx[(Py.Round(sol.Nodes[i].x), Py.Round(sol.Nodes[i].y))] = i;
            return idx;
        }

        private static List<(P2 xy, double z)> Src(params (P2 xy, double z)[] s) { return s.ToList(); }

        // ---------------------------------------------------------------
        // Intersect
        // ---------------------------------------------------------------

        [Fact]
        public void Intersect_proper_crossing()
        {
            var (t, u, p) = LinesToPipes.Intersect((0, 0), (10, 0), (5, -5), (5, 5)).Value;
            AlmostEqual(0.5, t);
            AlmostEqual(0.5, u);
            Assert.Equal((5.0, 0.0), p);
        }

        [Fact]
        public void Intersect_parallel_is_none()
        {
            Assert.Null(LinesToPipes.Intersect((0, 0), (10, 0), (0, 1), (10, 1)));
        }

        [Fact]
        public void Intersect_disjoint_is_none()
        {
            Assert.Null(LinesToPipes.Intersect((0, 0), (10, 0), (20, -5), (20, 5)));
        }

        // ---------------------------------------------------------------
        // Duplicates
        // ---------------------------------------------------------------

        [Fact]
        public void Duplicates_shorter_copy_is_dropped()
        {
            var (kept, dropped) = LinesToPipes.DropDuplicates(L(TRUNK, TWIN));
            Assert.Equal(new List<int> { 0 }, kept);
            Assert.Equal(new List<(int, int)> { (1, 0) }, dropped);
        }

        [Fact]
        public void Duplicates_perpendicular_lines_are_not_duplicates()
        {
            var (kept, dropped) = LinesToPipes.DropDuplicates(L(TRUNK, LATERAL));
            Assert.Equal(new List<int> { 0, 1 }, kept);
            Assert.Empty(dropped);
        }

        // ---------------------------------------------------------------
        // Network
        // ---------------------------------------------------------------

        [Fact]
        public void Network_crossing_becomes_one_shared_node()
        {
            var net = LinesToPipes.BuildNetwork(L(TRUNK, LATERAL));
            // trunk: end + crossing + end = 3 nodes -> 2 segs; lateral: the
            // 800 overshoot tail is dropped, one seg above the trunk
            Assert.Equal(3, net.Segs.Count);
            Assert.Single(net.TailDropped);
            var (li, length) = net.TailDropped[0];
            Assert.Equal(1, li);
            AlmostEqual(800.0, length, 6);
        }

        [Fact]
        public void Network_long_sides_survive()
        {
            var net = LinesToPipes.BuildNetwork(L(TRUNK, LATERAL));
            var lens = Py.Sorted(net.Segs.Select(s => Py.Round(s.Length)));
            Assert.Equal(new List<double> { 10000, 12000, 20000 }, lens);
        }

        [Fact]
        public void Network_isolated_line_keeps_its_geometry()
        {
            var net = LinesToPipes.BuildNetwork(L(LONER));
            Assert.Single(net.Segs);
            Assert.Empty(net.TailDropped);
        }

        // ---------------------------------------------------------------
        // Depths
        // ---------------------------------------------------------------

        [Fact]
        public void Depths_distance_accumulates_through_junctions()
        {
            var net = LinesToPipes.BuildNetwork(L(TRUNK, LATERAL));
            int? out_ = LinesToPipes.NearestNode(net, (0.0, 0.0));
            var d = LinesToPipes.AssignDepths(net, out_);
            int far = LinesToPipes.NearestNode(net, (30000.0, 0.0)).Value;
            int top = LinesToPipes.NearestNode(net, (10000.0, 12000.0)).Value;
            AlmostEqual(30000.0, d[far], 6);
            AlmostEqual(22000.0, d[top], 6);
        }

        [Fact]
        public void Depths_unreachable_nodes_are_absent()
        {
            var net = LinesToPipes.BuildNetwork(L(TRUNK, LONER));
            int? out_ = LinesToPipes.NearestNode(net, (0.0, 0.0));
            var d = LinesToPipes.AssignDepths(net, out_);
            int lone = LinesToPipes.NearestNode(net, (50000.0, 50000.0)).Value;
            Assert.False(d.ContainsKey(lone));
        }

        // ---------------------------------------------------------------
        // Solve
        // ---------------------------------------------------------------

        [Fact]
        public void Solve_the_whole_little_network()
        {
            var sol = Solved();
            var runLines = Py.Sorted(sol.Runs.Select(r => r.Line));
            Assert.Equal(new List<int> { 0, 1, 2 }, runLines);
            Assert.Single(sol.Tees);
            var tee = sol.Tees[0];
            Assert.Equal(0, tee.HostLine);
            Assert.Equal(1, tee.BranchLine);
            Assert.Single(sol.Elbows);
            Assert.Equal(new HashSet<int> { 0, 2 }, new HashSet<int> { sol.Elbows[0].La, sol.Elbows[0].Lb });
        }

        [Fact]
        public void Solve_runs_are_oriented_shallow_to_deep()
        {
            var sol = Solved();
            foreach (var r in sol.Runs)
                Assert.True(sol.Depths[r.A] < sol.Depths[r.B]);
        }

        [Fact]
        public void Solve_duplicate_and_loner_reported()
        {
            var sol = Solved();
            string text = string.Join(" / ", sol.Skipped);
            Assert.Contains("drawn twice", text);
            Assert.Contains("not piped", text);
            Assert.Contains("overshoot", text);
        }

        [Fact]
        public void Solve_outfall_at_the_picked_end()
        {
            var sol = Solved((29990.0, 10.0));
            AlmostEqual(0.0, sol.Depths[sol.OutfallNode.Value]);
        }

        // ---------------------------------------------------------------
        // InvertMath
        // ---------------------------------------------------------------

        [Fact]
        public void InvertMath_invert_is_outfall_plus_rise()
        {
            // 40 m at 1:200 accumulates a 200 mm rise
            AlmostEqual(10.2, LinesToPipes.NodeZM(200.0, 10.0));
        }

        [Fact]
        public void InvertMath_outfall_sits_at_the_given_invert()
        {
            AlmostEqual(3.25, LinesToPipes.NodeZM(0.0, 3.25));
        }

        // ---------------------------------------------------------------
        // StyleSlope
        // ---------------------------------------------------------------

        [Fact]
        public void StyleSlope_pipe_one_dash_n_names()
        {
            foreach (var (name, n) in new[] { ("Pipe 1-8", 8.0), ("Pipe 1-80", 80.0),
                                             ("Pipe 1-100", 100.0), ("Pipe 1-300", 300.0) })
                Assert.Equal((object)n, LinesToPipes.ParseStyleSlope(name));
        }

        [Fact]
        public void StyleSlope_custom_is_flagged_not_parsed()
        {
            Assert.Equal("custom", LinesToPipes.ParseStyleSlope("Slope Custom"));
            Assert.Equal("custom", LinesToPipes.ParseStyleSlope("PIPE CUSTOM"));
        }

        [Fact]
        public void StyleSlope_unnumbered_styles_get_none()
        {
            foreach (string name in new[] { "Pipe", "Thin Lines", "<Lines>", "", null })
                Assert.Null(LinesToPipes.ParseStyleSlope(name));
        }

        [Fact]
        public void StyleSlope_colon_and_spacing_variants()
        {
            Assert.Equal((object)60.0, LinesToPipes.ParseStyleSlope("Pipe 1 - 60"));
            Assert.Equal((object)150.0, LinesToPipes.ParseStyleSlope("Pipe 1:150"));
        }

        [Fact]
        public void StyleSlope_decimal_slope()
        {
            Assert.Equal((object)2.5, LinesToPipes.ParseStyleSlope("Pipe 1-2.5"));
        }

        // ---------------------------------------------------------------
        // PerLineSlopes
        // ---------------------------------------------------------------

        [Fact]
        public void PerLineSlopes_scalar_becomes_uniform()
        {
            Assert.Equal(new Dictionary<int, double> { { 0, 80.0 }, { 1, 80.0 } },
                         LinesToPipes.NormalizeSlopes(L(TRUNK, LATERAL), 80.0));
        }

        [Fact]
        public void PerLineSlopes_dict_passes_through_with_default_one()
        {
            var got = LinesToPipes.NormalizeSlopes(L(TRUNK, LATERAL, CORNER),
                                                   new Dictionary<int, double> { { 0, 80.0 }, { 2, 40.0 } });
            Assert.Equal(new Dictionary<int, double> { { 0, 80.0 }, { 1, 1.0 }, { 2, 40.0 } }, got);
        }

        [Fact]
        public void PerLineSlopes_each_line_rises_at_its_own_slope()
        {
            // trunk 1:200, lateral 1:40 - lateral's top end climbs 12 m/40
            // above the junction, the junction 10 m/200 above the outfall
            var sol = LinesToPipes.Solve(L(TRUNK, LATERAL), (0.0, 0.0),
                                         new Dictionary<int, double> { { 0, 200.0 }, { 1, 40.0 } });
            int? top = null;
            for (int i = 0; i < sol.Nodes.Count; i++)
                if (Math.Abs(sol.Nodes[i].y - 12000.0) < 1.0) top = i;
            Assert.NotNull(top);
            AlmostEqual(10000.0 / 200.0 + 12000.0 / 40.0, sol.Depths[top.Value], 6);
        }

        // ---------------------------------------------------------------
        // FitPlan
        // ---------------------------------------------------------------

        [Fact]
        public void FitPlan_network_lands_inside_the_canvas()
        {
            var (scale, ox, oy) = LinesToPipes.FitPlan(L(TRUNK, LATERAL, CORNER), 560.0, 360.0);
            foreach (var ln in new[] { TRUNK, LATERAL, CORNER })
            {
                foreach (P2 p in new[] { ln.a, ln.b })
                {
                    double cx = p.x * scale + ox;
                    double cy = -p.y * scale + oy;
                    Assert.True(cx >= 15.9);
                    Assert.True(cx <= 560.1 - 15.9);
                    Assert.True(cy >= 15.9);
                    Assert.True(cy <= 360.1 - 15.9);
                }
            }
        }

        [Fact]
        public void FitPlan_north_is_up()
        {
            var (scale, ox, oy) = LinesToPipes.FitPlan(L(TRUNK, CORNER), 400.0, 400.0);
            double y0 = -0.0 * scale + oy;
            double yTop = -20000.0 * scale + oy;
            Assert.True(yTop < y0);
        }

        // ---------------------------------------------------------------
        // InvertMarkers: head-fed solving - Invert Level nodes pin the HIGH
        // ends and the pick marks the LOW (outfall) end, which needs no node.
        // ---------------------------------------------------------------

        [Fact]
        public void InvertMarkers_marker_is_the_high_point()
        {
            // marker at the trunk's west end pins 51324 mm; the pick marks
            // the east end as the outfall - 30 m at 1:200 falls 150 mm
            var sol = LinesToPipes.Solve(L(TRUNK), (30000.0, 0.0), 200.0,
                                         sources: Src(((0.0, 0.0), 51324.0)));
            int? west = null, east = null;
            for (int i = 0; i < sol.Nodes.Count; i++)
            {
                if (Math.Abs(sol.Nodes[i].x) < 1.0) west = i;
                if (Math.Abs(sol.Nodes[i].x - 30000.0) < 1.0) east = i;
            }
            AlmostEqual(51324.0, sol.Depths[west.Value], 6);
            AlmostEqual(51174.0, sol.Depths[east.Value], 6);
            Assert.Equal(east, sol.OutfallNode);
        }

        [Fact]
        public void InvertMarkers_two_islands_each_take_their_own_marker()
        {
            // pick on the trunk; the loner is an island with its own
            // marker - it keeps the fall-away-from-the-node rule
            var sol = LinesToPipes.Solve(L(TRUNK, LONER), (30000.0, 0.0), 100.0,
                                         sources: Src(((0.0, 0.0), 10000.0),
                                                      ((50000.0, 50000.0), 20000.0)));
            int? loneTop = null;
            for (int i = 0; i < sol.Nodes.Count; i++)
                if (Math.Abs(sol.Nodes[i].y - 60000.0) < 1.0) loneTop = i;
            AlmostEqual(19900.0, sol.Depths[loneTop.Value], 6);
            // both lines build - the loner is no longer 'not piped'
            Assert.Equal(new List<int> { 0, 1 }, Py.Sorted(sol.Runs.Select(r => r.Line)));
            Assert.Equal(2, sol.SourceNodes.Count);
        }

        [Fact]
        public void InvertMarkers_heads_pin_their_levels_exactly()
        {
            // markers at both trunk ends: each stays at ITS typed level -
            // a feed arriving below a pinned head is reported, not fudged
            var sol = LinesToPipes.Solve(L(TRUNK), (0.0, 0.0), 100.0,
                                         sources: Src(((0.0, 0.0), 10000.0),
                                                      ((30000.0, 0.0), 10100.0)));
            int? west = null, east = null;
            for (int i = 0; i < sol.Nodes.Count; i++)
            {
                if (Math.Abs(sol.Nodes[i].x) < 1.0) west = i;
                if (Math.Abs(sol.Nodes[i].x - 30000.0) < 1.0) east = i;
            }
            AlmostEqual(10000.0, sol.Depths[west.Value], 6);
            AlmostEqual(10100.0, sol.Depths[east.Value], 6);
        }

        [Fact]
        public void InvertMarkers_headless_branches_rise_off_the_mains()
        {
            // ONE head west, outfall picked east: the trunk falls west ->
            // east, and the lateral / corner (no head above them) RISE
            // away from the network at their grade so they drain into it
            var sol = LinesToPipes.Solve(L(TRUNK, LATERAL, CORNER), (30000.0, 0.0), 100.0,
                                         sources: Src(((0.0, 0.0), 50000.0)));
            var idx = Idx(sol);
            AlmostEqual(49900.0, sol.Depths[idx[(10000, 0)]], 6);       // tee
            AlmostEqual(49700.0, sol.Depths[idx[(30000, 0)]], 6);       // out
            AlmostEqual(50020.0, sol.Depths[idx[(10000, 12000)]], 6);   // lateral rises off the tee
            AlmostEqual(49900.0, sol.Depths[idx[(30000, 20000)]], 6);   // corner rises off the out
            // every line builds - nothing 'fed from both ends'
            Assert.Equal(new List<int> { 0, 1, 2 }, Py.Sorted(sol.Runs.Select(r => r.Line).Distinct()));
        }

        [Fact]
        public void InvertMarkers_merge_takes_the_lower_feed()
        {
            // two heads feed one junction; the run continues from the
            // LOWER feed and the higher feed's last stretch is steeper -
            // it still builds, nothing is flagged
            (P2 a, P2 b) A = ((0.0, 0.0), (20000.0, 0.0));
            (P2 a, P2 b) B = ((10000.0, 10000.0), (10000.0, 0.0));
            var sol = LinesToPipes.Solve(L(A, B), (20000.0, 0.0), 100.0,
                                         sources: Src(((0.0, 0.0), 50000.0),
                                                      ((10000.0, 10000.0), 49000.0)));
            var idx = Idx(sol);
            AlmostEqual(48900.0, sol.Depths[idx[(10000, 0)]], 6);
            AlmostEqual(48800.0, sol.Depths[idx[(20000, 0)]], 6);
            AlmostEqual(50000.0, sol.Depths[idx[(0, 0)]], 6);
            Assert.Equal(new List<int> { 0, 1 }, Py.Sorted(sol.Runs.Select(r => r.Line).Distinct()));
            Assert.DoesNotContain(sol.Skipped, s => s.Contains("fed from both ends"));
            // the higher head's last stretch IS steeper than its grade -
            // that is now SAID in the report, not silent
            Assert.Contains(sol.Skipped, s => s.Contains("STEEPER"));
        }

        [Fact]
        public void InvertMarkers_head_on_grade_is_not_flagged_steeper()
        {
            // a single head feeding the outfall exactly at its grade: no
            // STEEPER note - the note only fires when a pinned level forces
            // a run steeper than its line's slope
            var sol = LinesToPipes.Solve(L(TRUNK), (30000.0, 0.0), 100.0,
                                         sources: Src(((0.0, 0.0), 50000.0)));
            Assert.DoesNotContain(sol.Skipped, s => s.Contains("STEEPER"));
        }

        [Fact]
        public void InvertMarkers_far_away_marker_pins_nothing()
        {
            // a marker 5 m from every line node must NOT snap across the
            // site onto the nearest node: it is ignored with a note, and
            // the branch it would have pinned rises at its grade instead
            var sol = LinesToPipes.Solve(L(TRUNK, LATERAL), (30000.0, 0.0), 150.0,
                                         sources: Src(((0.0, 0.0), 50000.0),
                                                      ((10000.0, 17000.0), 51050.0)));
            var idx = Idx(sol);
            // lateral top rises at 1:150 off the tee - not pinned at 51050
            double teeZ = sol.Depths[idx[(10000, 0)]];
            AlmostEqual(teeZ + 12000.0 / 150.0, sol.Depths[idx[(10000, 12000)]], 6);
            var notes = sol.Skipped.Where(s => s.Contains("IGNORED")).ToList();
            Assert.Single(notes);
            Assert.Contains("5.0 m", notes[0]);
            Assert.Single(sol.SourceNodes);
        }

        [Fact]
        public void InvertMarkers_head_pinned_high_flags_the_steep_run()
        {
            // a lateral whose head is pinned WAY above where 1:n from the
            // collector lands - the run connects steeper (1:20 instead of
            // 1:150) and the report must say so, with the node's plan
            // position in the note
            var sol = LinesToPipes.Solve(L(TRUNK, LATERAL), (30000.0, 0.0), 150.0,
                                         sources: Src(((0.0, 0.0), 50000.0),
                                                      ((10000.0, 12000.0), 51050.0)));
            var idx = Idx(sol);
            // junction governed by the trunk's (lower) feed; the head keeps
            // its exact pinned level above it
            AlmostEqual(51050.0, sol.Depths[idx[(10000, 12000)]], 6);
            var notes = sol.Skipped.Where(s => s.Contains("STEEPER")).ToList();
            Assert.Single(notes);
            Assert.Contains("(10000, 12000)", notes[0]);
        }

        [Fact]
        public void InvertMarkers_three_run_ends_become_a_join()
        {
            // two feeds and the outfall run all END at one point - the
            // solver emits a 3-way JOIN with the straight-through pair
            // first, and nothing is 'left unconnected'
            (P2 a, P2 b) A = ((0.0, 0.0), (10000.0, 0.0));
            (P2 a, P2 b) B = ((10000.0, 10000.0), (10000.0, 0.0));
            (P2 a, P2 b) C = ((10000.0, 0.0), (20000.0, 0.0));
            var sol = LinesToPipes.Solve(L(A, B, C), (20000.0, 0.0), 100.0,
                                         sources: Src(((0.0, 0.0), 50000.0),
                                                      ((10000.0, 10000.0), 49000.0)));
            Assert.Single(sol.Joins);
            var jn = sol.Joins[0];
            var linesIn = jn.Runs.Select(r => r.Line).ToList();
            Assert.Equal(new List<int> { 0, 1, 2 }, Py.Sorted(linesIn));
            // the collinear pair (A and C) carries straight through
            Assert.Equal(new List<int> { 0, 2 }, Py.Sorted(linesIn.Take(2)));
            Assert.Equal(1, linesIn[2]);
            Assert.DoesNotContain(sol.Skipped, s => s.Contains("left unconnected"));
        }

        [Fact]
        public void InvertMarkers_loop_segment_left_out()
        {
            // a closed square has no single flow direction - one segment
            // is dropped with a note, the rest still solves
            (P2 a, P2 b) L0 = ((0.0, 0.0), (10000.0, 0.0));
            (P2 a, P2 b) L1 = ((10000.0, 0.0), (10000.0, 10000.0));
            (P2 a, P2 b) L2 = ((10000.0, 10000.0), (0.0, 10000.0));
            (P2 a, P2 b) L3 = ((0.0, 10000.0), (0.0, 0.0));
            var sol = LinesToPipes.Solve(L(L0, L1, L2, L3), (0.0, 0.0), 100.0,
                                         sources: Src(((0.0, 10000.0), 50000.0)));
            Assert.Contains(sol.Skipped, s => s.Contains("LOOP"));
        }

        // ---------------------------------------------------------------
        // AimPick: node-to-pipe association for Inflow to Lines, run against
        // the REAL ray/distance helpers from ConnectFixtures
        // ---------------------------------------------------------------

        private static (string key, string how) Aim(P2 o, IEnumerable<P2> dirs, List<(string key, P2 a, P2 b)> segs,
                                                    double? under = null, bool fallback = true)
        {
            return LinesToPipes.AimPick(o, dirs, segs, ConnectFixtures.RayHitsMain,
                                        ConnectFixtures.PlanDistToSegment, under, fallback);
        }

        private static List<P2> D(params P2[] d) { return d.ToList(); }

        // two parallel mains (in feet): near at y=10, far at y=30
        private static readonly List<(string key, P2 a, P2 b)> SEGS = new List<(string key, P2 a, P2 b)>
        {
            ("near", (0.0, 10.0), (100.0, 10.0)),
            ("far", (0.0, 30.0), (100.0, 30.0)),
        };

        [Fact]
        public void AimPick_facing_hit_wins_over_nearness()
        {
            // node at y=20 between the mains, FACING the far one
            Assert.Equal(("far", "aimed"), Aim((50.0, 20.0), D((0.0, 1.0), (0.0, -1.0)), SEGS));
        }

        [Fact]
        public void AimPick_first_direction_with_a_hit_decides()
        {
            Assert.Equal(("near", "aimed"), Aim((50.0, 20.0), D((0.0, -1.0), (0.0, 1.0)), SEGS));
        }

        [Fact]
        public void AimPick_nearest_hit_wins_within_one_direction()
        {
            // aiming up from BELOW both mains: the near one is hit first
            Assert.Equal(("near", "aimed"), Aim((50.0, 0.0), D((0.0, 1.0)), SEGS));
        }

        [Fact]
        public void AimPick_no_hit_falls_back_to_plan_nearest()
        {
            // aiming along x hits nothing (parallel) -> nearest by distance
            Assert.Equal(("near", "nearest"), Aim((50.0, 12.0), D((1.0, 0.0)), SEGS));
        }

        [Fact]
        public void AimPick_real_node_directions_feed_straight_in()
        {
            // the exact chain the button runs: node_directions -> aim_pick
            var inst = new ConnectFixtures.NodeAxes((0.0, 1.0), (1.0, 0.0));
            var dirs = ConnectFixtures.NodeDirections(inst);
            Assert.Equal(D((0.0, 1.0), (-0.0, -1.0), (1.0, 0.0), (-1.0, -0.0)), dirs);
            Assert.Equal(("far", "aimed"), Aim((50.0, 20.0), dirs, SEGS));
        }

        [Fact]
        public void AimPick_no_segments_is_none()
        {
            Assert.Equal(((string)null, (string)null),
                         Aim((0.0, 0.0), D((0.0, 1.0)), new List<(string key, P2 a, P2 b)>()));
        }

        [Fact]
        public void AimPick_pipe_directly_under_wins_before_any_ray()
        {
            // the node sits ON a run whose direction matches its arrow: a
            // parallel ray cannot hit it and would catch the NEXT pipe
            // along - with under set, the pipe below wins outright
            var below = ("below", ((double, double))(-100.0, 0.3), ((double, double))(100.0, 0.3));
            var far = ("far", ((double, double))(150.0, -100.0), ((double, double))(150.0, 100.0));
            var segs = new List<(string key, P2 a, P2 b)> { below, far };
            Assert.Equal(("below", "under"), Aim((0.0, 0.0), D((1.0, 0.0)), segs, under: 1.0));
            // without under the parallel ray latches onto the far pipe
            Assert.Equal(("far", "aimed"), Aim((0.0, 0.0), D((1.0, 0.0)), segs));
        }

        [Fact]
        public void AimPick_aim_directions_follow_the_drawn_arrow()
        {
            // the node families draw their direction wire OPPOSITE the API
            // FacingOrientation: with API facing +y, the arrow points -y.
            // A pipe on the ARROW side gets aimed; a pipe on the API-facing
            // side (behind the arrow) must NOT - the plan-nearest fallback
            // reports 'nearest' instead and no backwards branch builds
            var inst = new ConnectFixtures.NodeAxes((0.0, 1.0), (1.0, 0.0));
            var aim = ConnectFixtures.NodeAimDirections(inst);
            Assert.Equal(D((-0.0, -1.0)), aim);
            var arrowSide = new List<(string key, P2 a, P2 b)> { ("arrow", (-100.0, -50.0), (100.0, -50.0)) };
            Assert.Equal(("arrow", "aimed"), Aim((0.0, 0.0), aim, arrowSide));
            var apiSide = new List<(string key, P2 a, P2 b)> { ("api", (-100.0, 50.0), (100.0, 50.0)) };
            Assert.Equal(("api", "nearest"), Aim((0.0, 0.0), aim, apiSide));
        }

        [Fact]
        public void AimPick_no_fallback_reports_a_miss_instead_of_nearest()
        {
            // Connect Inflow runs with fallback=false: a node whose arrow
            // hits nothing must be SKIPPED, not latched onto whatever pipe
            // is closest
            Assert.Equal(((string)null, "miss"), Aim((50.0, 12.0), D((1.0, 0.0)), SEGS, fallback: false));
            // a real hit still aims, and 'under' still wins outright
            Assert.Equal(("near", "aimed"), Aim((50.0, 0.0), D((0.0, 1.0)), SEGS, fallback: false));
            Assert.Equal(("near", "under"), Aim((50.0, 10.2), D((1.0, 0.0)), SEGS, under: 1.0, fallback: false));
            // no segments at all stays (None, None), miss needs candidates
            Assert.Equal(((string)null, (string)null),
                         Aim((0.0, 0.0), D((1.0, 0.0)), new List<(string key, P2 a, P2 b)>(), fallback: false));
        }

        // ---------------------------------------------------------------
        // MarkerZ: the marker family's invert resolution order - its own
        // 'Invert Level' parameter first, Level + Elevation from Level next,
        // the location point last.
        // ---------------------------------------------------------------

        private sealed class P : LinesToPipes.IMarkerParam
        {
            private readonly double? _v;
            public P(double? v) { _v = v; }
            public bool HasValue { get { return _v.HasValue; } }
            public string StorageType { get { return "Double"; } }
            public double AsDouble() { return _v.Value; }
        }

        private sealed class El : LinesToPipes.IMarkerElement
        {
            private readonly Dictionary<string, P> _p;
            public El(Dictionary<string, P> p, object levelId = null, bool noLevel = false)
            {
                _p = p;
                LevelId = noLevel ? null : (levelId ?? "LID");
            }
            public object LevelId { get; private set; }
            public LinesToPipes.IMarkerParam LookupParameter(string nm) { return Py.Get(_p, nm, null); }
        }

        private sealed class Lvl : LinesToPipes.IMarkerLevel
        {
            public Lvl(double proj) { ProjectElevation = proj; Elevation = proj + 150.0; }   // internal differs - must NOT win
            public double ProjectElevation { get; private set; }
            public double Elevation { get; private set; }
        }

        private sealed class Doc : LinesToPipes.IMarkerDoc
        {
            private readonly LinesToPipes.IMarkerLevel _lvl;
            public Doc(LinesToPipes.IMarkerLevel lvl) { _lvl = lvl; }
            public LinesToPipes.IMarkerLevel GetElement(object id) { return _lvl; }
        }

        private sealed class RaisingDoc : LinesToPipes.IMarkerDoc
        {
            public LinesToPipes.IMarkerLevel GetElement(object id) { throw new Exception("no level"); }
        }

        [Fact]
        public void MarkerZ_workplane_datum_wins_over_the_marker_level()
        {
            // the lines' work plane is the authoritative datum - the
            // marker's own (possibly wrong/unset) level must not shift it
            var el = new El(new Dictionary<string, P> { { "Invert Level", new P(169.7) } });
            var doc = new Doc(new Lvl(0.0));    // marker level internal = 150
            AlmostEqual(169.7 - 144.2, LinesToPipes.MarkerZFt(doc, el, 999.0, datumZFt: -144.2));
        }

        [Fact]
        public void MarkerZ_invert_level_param_is_level_relative()
        {
            // the typed invert is measured above the marker's LEVEL, and
            // the level's INTERNAL elevation carries it into model space
            var el = new El(new Dictionary<string, P> { { "Invert Level", new P(169.7) },
                                                       { "Elevation from Level", new P(5.0) } });
            var doc = new Doc(new Lvl(0.0));     // internal = 0 + 150
            AlmostEqual(169.7 + 150.0, LinesToPipes.MarkerZFt(doc, el, 999.0));
        }

        [Fact]
        public void MarkerZ_invert_level_param_without_level()
        {
            var el = new El(new Dictionary<string, P> { { "Invert Level", new P(169.7) } }, noLevel: true);
            AlmostEqual(169.7, LinesToPipes.MarkerZFt(new RaisingDoc(), el, 999.0));
        }

        [Fact]
        public void MarkerZ_zero_invert_falls_back_to_level_plus_offset()
        {
            var el = new El(new Dictionary<string, P> { { "Invert Level", new P(0.0) },
                                                       { "Elevation from Level", new P(5.0) } });
            var doc = new Doc(new Lvl(10.0));
            AlmostEqual(15.0, LinesToPipes.MarkerZFt(doc, el, 999.0));
        }

        [Fact]
        public void MarkerZ_project_elevation_not_internal()
        {
            var el = new El(new Dictionary<string, P> { { "Elevation from Level", new P(5.0) } });
            var doc = new Doc(new Lvl(0.0));
            // internal is proj + 150; the answer must use proj (0) + 5
            AlmostEqual(5.0, LinesToPipes.MarkerZFt(doc, el, 999.0));
        }

        [Fact]
        public void MarkerZ_location_z_as_last_resort()
        {
            var el = new El(new Dictionary<string, P>(), noLevel: true);
            AlmostEqual(42.0, LinesToPipes.MarkerZFt(new Doc(null), el, 42.0));
        }

        // ---------------------------------------------------------------
        // BuildRecord: load/save of the Update Pipes registry (plain json file)
        // ---------------------------------------------------------------

        private static string TempBase()
        {
            string d = Path.Combine(Path.GetTempPath(), "dca_ltp_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            return d;
        }

        [Fact]
        public void BuildRecord_round_trip()
        {
            string bse = TempBase();
            var rec = new JObj
            {
                { "dia_mm", 150.0 }, { "invert_m", 5.0 },
                { "pick_mm", new JArr { 318290.0, 63620.0 } },
                { "custom_slopes", new JObj { { "uid-1", 40.0 } } },
                { "element_uids", new JArr { "a", "b", "c" } }, { "when", "now" },
            };
            LinesToPipes.SaveLinesRecord(bse, rec);
            JObj got = LinesToPipes.LoadLinesRecord(bse);
            Assert.Equal(new List<object> { "a", "b", "c" }, ((JArr)got["element_uids"]).ToList());
            var cs = (JObj)got["custom_slopes"];
            Assert.Single(cs);
            Assert.Equal(40.0, Py.Float(cs["uid-1"]));
            Assert.Equal(new List<double> { 318290.0, 63620.0 },
                         ((JArr)got["pick_mm"]).Select(v => Py.Float(v)).ToList());
        }

        [Fact]
        public void BuildRecord_missing_file_is_empty_dict()
        {
            Assert.Empty(LinesToPipes.LoadLinesRecord(TempBase()));
        }

        [Fact]
        public void BuildRecord_corrupt_file_is_empty_dict()
        {
            string bse = TempBase();
            File.WriteAllText(Path.Combine(bse, "lines_network.json"), "{not json");
            Assert.Empty(LinesToPipes.LoadLinesRecord(bse));
        }

        [Fact]
        public void BuildRecord_save_creates_the_folder()
        {
            string deep = Path.Combine(TempBase(), "sub", "deeper");
            LinesToPipes.SaveLinesRecord(deep, new JObj { { "x", 1L } });
            JObj got = LinesToPipes.LoadLinesRecord(deep);
            Assert.Single(got);
            Assert.Equal(1L, got["x"]);
        }
    }
}
