using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Port of tests/test_fence.py: station maths along the line (spacing,
    /// justification, endpoints, closed loops), the polyline walk that turns
    /// a station into a point + tangent, the spacing-configuration store, the
    /// network maths, the fence registry - and the PathKerb cases of the same
    /// file (pymep_path).
    /// </summary>
    public class FenceTests
    {
        // ---- helpers ----------------------------------------------------

        internal static List<(double X, double Y, double Z)> Poly(params (double X, double Y, double Z)[] pts)
        {
            return pts.ToList();
        }

        /// <summary>Python dict equality: same keys and values, order ignored.</summary>
        internal static void AssertDictEqual(IDictionary<string, object> expected, IDictionary<string, object> actual)
        {
            Assert.Equal(Json.Dumps(expected, sortKeys: true), Json.Dumps(actual, sortKeys: true));
            // value kinds too: an int stays an int, a float a float
            foreach (var kv in expected)
            {
                object a = actual[kv.Key];
                if (kv.Value is long || kv.Value is int) Assert.True(a is long, kv.Key + " should be an int");
                if (kv.Value is double) Assert.True(a is double, kv.Key + " should be a float");
                if (kv.Value is bool) Assert.True(a is bool, kv.Key + " should be a bool");
            }
        }

        private static JObj Full(params (string Key, object Value)[] overrides)
        {
            var d = new JObj
            {
                ["spacing_mm"] = 2000.0, ["endpoints"] = true,
                ["rotation_deg"] = 0.0, ["post"] = "", ["foundation"] = "",
                ["same_ends"] = true, ["end_post"] = "", ["end_foundation"] = "",
                ["line_style"] = "", ["priority"] = 99L,
                ["end_priority"] = false, ["panel"] = "",
                ["panel_width_param"] = "",
                ["easting_param"] = "EASTINGS",
                ["northing_param"] = "NORTHINGS",
                ["terrain_mode"] = "auto",
                ["terrains"] = new JArr(),
                ["align_to"] = "topo",
                ["floor_type"] = "",
                ["link_terrain"] = false,
                ["same_end_posts"] = true,
                ["same_end_foundations"] = true,
                ["post_col_size"] = "",
                ["post_fnd_depth"] = "",
                ["post_height"] = "",
                ["end_post_col_size"] = "",
                ["end_post_fnd_depth"] = "",
                ["end_post_height"] = "",
                ["fnd_embedment"] = "",
                ["fnd_diameter"] = "",
                ["fnd_depth"] = "",
                ["end_fnd_embedment"] = "",
                ["end_fnd_diameter"] = "",
                ["end_fnd_depth"] = "",
            };
            foreach (var o in overrides) d[o.Key] = o.Value;
            return d;
        }

        private static JObj Cfg(JObj configs, string name) { return (JObj)configs[name]; }

        // =================================================================
        // class Stations
        // =================================================================

        [Fact]
        public void Stations_start_with_endpoints()
        {
            Assert.Equal(new[] { 0.0, 3.0, 6.0, 9.0, 10.0 }, Fence.Stations(10.0, 3.0, "start", true));
        }

        [Fact]
        public void Stations_start_without_endpoints()
        {
            Assert.Equal(new[] { 3.0, 6.0, 9.0 }, Fence.Stations(10.0, 3.0, "start", false));
        }

        [Fact]
        public void Stations_exact_multiple_no_duplicate_end()
        {
            Assert.Equal(new[] { 0.0, 3.0, 6.0, 9.0 }, Fence.Stations(9.0, 3.0, "start", true));
            Assert.Equal(new[] { 3.0, 6.0 }, Fence.Stations(9.0, 3.0, "start", false));
        }

        [Fact]
        public void Stations_end_justify()
        {
            Assert.Equal(new[] { 1.0, 4.0, 7.0 }, Fence.Stations(10.0, 3.0, "end", false));
            Assert.Equal(new[] { 0.0, 1.0, 4.0, 7.0, 10.0 }, Fence.Stations(10.0, 3.0, "end", true));
        }

        [Fact]
        public void Stations_centre_splits_leftover_evenly()
        {
            // 10 = 3*3 + 1 -> pattern starts at 0.5, ends at 9.5
            Assert.Equal(new[] { 0.5, 3.5, 6.5, 9.5 }, Fence.Stations(10.0, 3.0, "centre", false));
        }

        [Fact]
        public void Stations_centre_short_line_gets_the_middle()
        {
            Assert.Equal(new[] { 2.0 }, Fence.Stations(4.0, 10.0, "centre", false));
        }

        [Fact]
        public void Stations_spacing_longer_than_line_start()
        {
            Assert.Equal(new[] { 0.0, 10.0 }, Fence.Stations(10.0, 50.0, "start", true));
            Assert.Empty(Fence.Stations(10.0, 50.0, "start", false));
        }

        [Fact]
        public void Stations_no_spacing_endpoints_only()
        {
            Assert.Equal(new[] { 0.0, 10.0 }, Fence.Stations(10.0, null, "start", true));
            Assert.Empty(Fence.Stations(10.0, 0.0, "start", false));
        }

        [Fact]
        public void Stations_zero_length()
        {
            Assert.Equal(new[] { 0.0 }, Fence.Stations(0.0, 3.0, "start", true));
            Assert.Empty(Fence.Stations(0.0, 3.0, "start", false));
        }

        [Fact]
        public void Stations_closed_loop_drops_the_seam_twin()
        {
            // 0 and length are the same point on a loop - one instance
            Assert.Equal(new[] { 0.0, 3.0, 6.0 }, Fence.Stations(9.0, 3.0, "start", true, closed: true));
        }

        [Fact]
        public void Stations_float_spacing_no_rounding_extras()
        {
            var o = Fence.Stations(39400.0 / 304.8, 5000.0 / 304.8, "start", true);
            // 39.4 m at 5 m: 0..35 m marks then the 39.4 endpoint
            Assert.Equal(9, o.Count);
            Assert.Equal(39400.0 / 304.8, o[o.Count - 1], 9);
        }

        // =================================================================
        // class PointAt
        // =================================================================

        private static readonly List<(double X, double Y, double Z)> POLY =
            Poly((0.0, 0.0, 0.0), (10.0, 0.0, 0.0), (10.0, 10.0, 0.0));

        [Fact]
        public void PointAt_first_segment()
        {
            var r = Fence.PointAt(POLY, 4.0);
            Assert.Equal((4.0, 0.0, 0.0), r.Point.Value);
            Assert.Equal((1.0, 0.0), r.Tangent);
        }

        [Fact]
        public void PointAt_second_segment_tangent_turns()
        {
            var r = Fence.PointAt(POLY, 15.0);
            Assert.Equal((10.0, 5.0, 0.0), r.Point.Value);
            Assert.Equal((0.0, 1.0), r.Tangent);
        }

        [Fact]
        public void PointAt_clamps_to_the_ends()
        {
            var r0 = Fence.PointAt(POLY, -5.0);
            Assert.Equal((0.0, 0.0, 0.0), r0.Point.Value);
            Assert.Equal((1.0, 0.0), r0.Tangent);
            var r1 = Fence.PointAt(POLY, 999.0);
            Assert.Equal((10.0, 10.0, 0.0), r1.Point.Value);
            Assert.Equal((0.0, 1.0), r1.Tangent);
        }

        [Fact]
        public void PointAt_kink_point_belongs_to_the_first_segment()
        {
            var r = Fence.PointAt(POLY, 10.0);
            Assert.Equal((10.0, 0.0, 0.0), r.Point.Value);
            Assert.Equal((1.0, 0.0), r.Tangent);
        }

        [Fact]
        public void PointAt_length_and_closed()
        {
            Assert.Equal(20.0, Fence.PolyLength(POLY), 7);
            Assert.False(Fence.IsClosed(POLY));
            var loop = POLY.Concat(new[] { (0.0, 0.0, 0.0) }).ToList();
            Assert.True(Fence.IsClosed(loop));
        }

        // =================================================================
        // class ConfigStore
        // =================================================================

        [Fact]
        public void ConfigStore_empty_settings_seed_default()
        {
            var cfgs = Fence.GetConfigs(new JObj());
            Assert.Equal(new[] { Fence.DEFAULT_NAME }, cfgs.Keys.ToArray());
            AssertDictEqual(Fence.DEFAULT_CONFIG, Cfg(cfgs, Fence.DEFAULT_NAME));
        }

        [Fact]
        public void ConfigStore_upsert_creates_and_updates()
        {
            var s = new JObj();
            Fence.UpsertConfig(s, "Posts 3m", "3000", true);
            Fence.UpsertConfig(s, "Posts 3m", 2500.0, false, "90", "Pad : 600x600");
            var cfgs = Fence.GetConfigs(s);
            AssertDictEqual(Full(("spacing_mm", 2500.0), ("endpoints", false), ("rotation_deg", 90.0),
                                 ("foundation", "Pad : 600x600")),
                            Cfg(cfgs, "Posts 3m"));
        }

        [Fact]
        public void ConfigStore_upsert_validates()
        {
            Assert.Throws<ValueError>(() => Fence.UpsertConfig(new JObj(), "  ", 1000, true));
            Assert.Throws<ValueError>(() => Fence.UpsertConfig(new JObj(), "x", "abc", true));
            Assert.Throws<ValueError>(() => Fence.UpsertConfig(new JObj(), "x", -5, true));
            Assert.Throws<ValueError>(() => Fence.UpsertConfig(new JObj(), "x", 1000, true, "ninety"));
        }

        [Fact]
        public void ConfigStore_negative_rotation_allowed()
        {
            var s = new JObj();
            Fence.UpsertConfig(s, "x", 1000, true, -45);
            Assert.Equal(-45.0, Cfg(Fence.GetConfigs(s), "x")["rotation_deg"]);
        }

        [Fact]
        public void ConfigStore_delete_last_reseeds_default()
        {
            var s = new JObj();
            Fence.UpsertConfig(s, "Only", 1000, true);
            // upsert seeded 'Default' via get_configs, then added 'Only'
            Fence.DeleteConfig(s, "Only");
            Fence.DeleteConfig(s, Fence.DEFAULT_NAME);
            var cfgs = Fence.GetConfigs(s);
            Assert.Equal(new[] { Fence.DEFAULT_NAME }, cfgs.Keys.ToArray());
        }

        [Fact]
        public void ConfigStore_bad_stored_values_are_dropped()
        {
            var s = new JObj
            {
                [Fence.SETTINGS_CONFIGS] = new JObj
                {
                    ["ok"] = new JObj { ["spacing_mm"] = 500L, ["endpoints"] = 0L },
                    ["bad"] = new JObj { ["spacing_mm"] = "nope" },
                    ["neg"] = new JObj { ["spacing_mm"] = -3L },
                },
            };
            var cfgs = Fence.GetConfigs(s);
            Assert.Equal(new[] { "ok" }, cfgs.Keys.ToArray());
            AssertDictEqual(Full(("spacing_mm", 500.0), ("endpoints", false)), Cfg(cfgs, "ok"));
        }

        // =================================================================
        // class EffectiveConfig
        // =================================================================

        private static JObj SNAP() { return Full(); }

        [Fact]
        public void EffectiveConfig_current_config_wins()
        {
            var s = new JObj();
            Fence.UpsertConfig(s, "Gate", 3000, false, 90, "Pad : 600", "Post : 100x100");
            var eff = Fence.EffectiveConfig(s, "Gate", SNAP());
            AssertDictEqual(Full(("spacing_mm", 3000.0), ("endpoints", false), ("rotation_deg", 90.0),
                                 ("post", "Post : 100x100"), ("foundation", "Pad : 600")),
                            eff);
        }

        [Fact]
        public void EffectiveConfig_missing_config_falls_back_to_snapshot()
        {
            var eff = Fence.EffectiveConfig(new JObj(), "Deleted", SNAP());
            AssertDictEqual(SNAP(), eff);
        }

        [Fact]
        public void EffectiveConfig_old_record_without_rotation()
        {
            var eff = Fence.EffectiveConfig(new JObj(), null,
                                            new JObj { ["spacing_mm"] = 1500.0, ["endpoints"] = false });
            AssertDictEqual(Full(("spacing_mm", 1500.0), ("endpoints", false)), eff);
        }

        [Fact]
        public void EffectiveConfig_snapshot_family_becomes_the_post()
        {
            // records from before posts joined configs carry 'family'
            var eff = Fence.EffectiveConfig(new JObj(), null,
                                            new JObj { ["spacing_mm"] = 1500.0, ["endpoints"] = true, ["family"] = "Bollard : 150" });
            Assert.Equal("Bollard : 150", eff["post"]);
        }

        [Fact]
        public void EffectiveConfig_config_without_post_key_keeps_record_family()
        {
            // a config saved BEFORE posts joined configs has no 'post'
            // key - the record's placed family stays in charge
            var s = new JObj
            {
                [Fence.SETTINGS_CONFIGS] = new JObj
                {
                    ["Gate"] = new JObj { ["spacing_mm"] = 3000L, ["endpoints"] = true },
                },
            };
            var eff = Fence.EffectiveConfig(s, "Gate", new JObj { ["family"] = "Bollard : 150" });
            Assert.Equal("Bollard : 150", eff["post"]);
            Assert.Equal(3000.0, eff["spacing_mm"]);
        }

        [Fact]
        public void EffectiveConfig_config_with_explicit_none_post_wins()
        {
            var s = new JObj();
            Fence.UpsertConfig(s, "Gate", 3000, true, 0, "Pad : 600", "");
            var eff = Fence.EffectiveConfig(s, "Gate", new JObj { ["family"] = "Bollard : 150" });
            Assert.Equal("", eff["post"]);
        }

        // =================================================================
        // class EndFamilies
        // =================================================================

        [Fact]
        public void EndFamilies_same_ends_mirror_the_main_pair()
        {
            var cfg = new JObj { ["post"] = "P", ["foundation"] = "F", ["same_ends"] = true, ["end_post"] = "EP", ["end_foundation"] = "EF" };
            Assert.Equal(("P", "F"), Fence.EndFamilies(cfg));
        }

        [Fact]
        public void EndFamilies_dedicated_ends()
        {
            var cfg = new JObj { ["post"] = "P", ["foundation"] = "F", ["same_ends"] = false, ["end_post"] = "EP", ["end_foundation"] = "EF" };
            Assert.Equal(("EP", "EF"), Fence.EndFamilies(cfg));
        }

        [Fact]
        public void EndFamilies_old_record_defaults_to_same()
        {
            Assert.Equal(("P", ""), Fence.EndFamilies(new JObj { ["post"] = "P" }));
        }

        [Fact]
        public void EndFamilies_places_something()
        {
            Assert.True(Fence.PlacesSomething(new JObj { ["post"] = "P" }));
            Assert.True(Fence.PlacesSomething(new JObj { ["foundation"] = "F" }));
            // nothing in between, ends only - valid when endpoints on
            var endsOnly = new JObj
            {
                ["post"] = "", ["foundation"] = "", ["endpoints"] = true, ["same_ends"] = false,
                ["end_post"] = "EP", ["end_foundation"] = "",
            };
            Assert.True(Fence.PlacesSomething(endsOnly));
            endsOnly["endpoints"] = false;
            Assert.False(Fence.PlacesSomething(endsOnly));
            Assert.False(Fence.PlacesSomething(new JObj
            {
                ["post"] = "", ["foundation"] = "", ["endpoints"] = true,
                ["same_ends"] = true, ["end_post"] = "EP", ["end_foundation"] = "EF",
            }));
        }

        // =================================================================
        // class NetworkMaths
        // =================================================================

        [Fact]
        public void NetworkMaths_edge_stations_full_bay_from_the_corner()
        {
            // no touching in-betweens: first post one SPACING from the
            // corner, run stops clear of the far circle
            Assert.Equal(new[] { 5.0, 10.0, 15.0 }, Fence.EdgeStations(20.0, 5.0, 0.0, 2.5));
        }

        [Fact]
        public void NetworkMaths_edge_stations_spacing_counts_from_the_double()
        {
            // a double post at 2.5 anchors the run - next at 7.5
            Assert.Equal(new[] { 7.5, 12.5, 17.5 }, Fence.EdgeStations(20.0, 5.0, 2.5, 2.5));
        }

        [Fact]
        public void NetworkMaths_edge_stations_last_bay_shortens()
        {
            // 19 long, far clearance 2: last post at 15, last bay 2 -
            // shorter than the spacing, never doubled up
            Assert.Equal(new[] { 5.0, 10.0, 15.0 }, Fence.EdgeStations(19.0, 5.0, 0.0, 2.0));
        }

        [Fact]
        public void NetworkMaths_edge_stations_unknown_circles_keep_one_spacing()
        {
            Assert.Equal(new[] { 5.0, 10.0, 15.0 }, Fence.EdgeStations(20.0, 5.0, 0.0, null));
        }

        private static bool BaysWithin(IList<double> sts, double length, double spacing)
        {
            var marks = new List<double> { 0.0 };
            marks.AddRange(sts);
            marks.Add(length);
            for (int i = 0; i < marks.Count - 1; i++)
            {
                if (marks[i + 1] - marks[i] > spacing + 1e-9) return false;
            }
            return true;
        }

        [Fact]
        public void NetworkMaths_edge_stations_bay_never_exceeds_spacing()
        {
            // 10 at spacing 3: full spacings + ONE short extra - the
            // old clear-one-spacing fallback made the last bay 4 here
            var sts = Fence.EdgeStations(10.0, 3.0, 0.0, null);
            Assert.Equal(new[] { 3.0, 6.0, 9.0 }, sts);
            Assert.True(BaysWithin(sts, 10.0, 3.0));
        }

        [Fact]
        public void NetworkMaths_edge_stations_clash_shifts_not_widens()
        {
            // extra bay (1.0) INSIDE the clearance (1.5): the last post
            // shifts back to the clearance, the bay before it shortens -
            // nothing exceeds the spacing
            var sts = Fence.EdgeStations(10.0, 3.0, 0.0, 1.5);
            Assert.Equal(new[] { 3.0, 6.0, 8.5 }, sts);
            Assert.True(BaysWithin(sts, 10.0, 3.0));
        }

        [Fact]
        public void NetworkMaths_edge_stations_no_room_drops_the_post()
        {
            // clearance bigger than the spacing: the shifted post would
            // land before its neighbour - dropped, the final gap is the
            // geometry's to keep
            Assert.Equal(new[] { 3.0 }, Fence.EdgeStations(9.0, 3.0, 0.0, 6.5));
        }

        [Fact]
        public void NetworkMaths_edge_stations_too_short()
        {
            Assert.Empty(Fence.EdgeStations(4.0, 5.0, 0.0, 2.5));
            Assert.Empty(Fence.EdgeStations(20.0, 0.0, 0.0, 2.5));
        }

        [Fact]
        public void NetworkMaths_cluster_nodes()
        {
            var pts = new List<(double X, double Y)> { (0.0, 0.0), (10.0, 0.0), (10.005, 0.0), (0.0, 0.002), (5.0, 5.0) };
            var r = Fence.ClusterNodes(pts, 0.01);
            Assert.Equal(3, r.Centers.Count);
            Assert.Equal(new[] { 0, 1, 1, 0, 2 }, r.Index);
        }

        [Fact]
        public void NetworkMaths_config_for_style()
        {
            var cfgs = new JObj
            {
                ["Std"] = new JObj { ["line_style"] = "FENCE - STANDARD" },
                ["Imp"] = new JObj { ["line_style"] = "FENCE - IMPACT RATED" },
                ["Plain"] = new JObj { ["line_style"] = "" },
            };
            Assert.Equal("Imp", Fence.ConfigForStyle(cfgs, "FENCE - IMPACT RATED").Value.Name);
            Assert.Null(Fence.ConfigForStyle(cfgs, "OTHER"));
            Assert.Null(Fence.ConfigForStyle(cfgs, ""));
        }

        private static (string, IDictionary<string, object>) Named(string name, long prio)
        {
            return (name, new JObj { ["priority"] = prio });
        }

        [Fact]
        public void NetworkMaths_pick_priority_smallest_wins()
        {
            var named = new[] { Named("Std", 5), Named("Imp", 1), Named("Mid", 3) };
            Assert.Equal("Imp", Fence.PickPriority(named).Value.Name);
        }

        [Fact]
        public void NetworkMaths_renumber_from_list_order()
        {
            var s = new JObj();
            Fence.UpsertConfig(s, "Standard", 2000, true);
            Fence.UpsertConfig(s, "Impact", 2000, true);
            Fence.UpsertConfig(s, "Gate", 2000, true);
            Fence.RenumberPriorities(s, new[] { "Impact", "Gate", "Standard" });
            var cfgs = Fence.GetConfigs(s);
            Assert.Equal(1L, Cfg(cfgs, "Impact")["priority"]);
            Assert.Equal(2L, Cfg(cfgs, "Gate")["priority"]);
            Assert.Equal(3L, Cfg(cfgs, "Standard")["priority"]);
            // the seeded 'Default' keeps 99 and stays at the bottom
            Assert.Equal(new[] { "Impact", "Gate", "Standard", "Default" }, Fence.PriorityOrder(cfgs));
        }

        [Fact]
        public void NetworkMaths_priority_order_ties_break_on_name()
        {
            var cfgs = new JObj
            {
                ["b"] = new JObj { ["priority"] = 99L },
                ["A"] = new JObj { ["priority"] = 99L },
                ["top"] = new JObj { ["priority"] = 1L },
            };
            Assert.Equal(new[] { "top", "A", "b" }, Fence.PriorityOrder(cfgs));
        }

        [Fact]
        public void NetworkMaths_pick_priority_tie_is_stable_by_name()
        {
            var named = new[] { Named("B", 2), Named("A", 2) };
            Assert.Equal("A", Fence.PickPriority(named).Value.Name);
        }

        [Fact]
        public void NetworkMaths_network_fence_label()
        {
            string lbl = Fence.FenceLabel(new JObj
            {
                ["kind"] = "network", ["id"] = 4L,
                ["lines"] = new JArr { 1L, 2L, 3L },
                ["instances"] = new JArr(Enumerable.Repeat((object)1L, 40)),
            });
            Assert.Contains("network 4", lbl);
            Assert.Contains("3 line(s)", lbl);
            Assert.Contains("40 post(s)", lbl);
        }

        // =================================================================
        // class Intersections
        // =================================================================

        [Fact]
        public void Intersections_segments_crossing()
        {
            var r = Fence.SegIntersect((0.0, 0.0), (10.0, 0.0), (5.0, -5.0), (5.0, 5.0)).Value;
            Assert.Equal(0.5, r.T, 7);
            Assert.Equal(0.5, r.U, 7);
        }

        [Fact]
        public void Intersections_segments_touching_at_endpoint()
        {
            var r = Fence.SegIntersect((0.0, 0.0), (10.0, 0.0), (10.0, 0.0), (10.0, 8.0)).Value;
            Assert.Equal(1.0, r.T, 7);
            Assert.Equal(0.0, r.U, 7);
        }

        [Fact]
        public void Intersections_segments_parallel_or_missing()
        {
            Assert.Null(Fence.SegIntersect((0.0, 0.0), (10.0, 0.0), (0.0, 1.0), (10.0, 1.0)));
            Assert.Null(Fence.SegIntersect((0.0, 0.0), (10.0, 0.0), (20.0, -5.0), (20.0, 5.0)));
        }

        [Fact]
        public void Intersections_poly_crossing_stations()
        {
            var pa = Poly((0.0, 0.0, 0.0), (10.0, 0.0, 0.0));
            var pb = Poly((4.0, -3.0, 0.0), (4.0, 7.0, 0.0));
            var hits = Fence.PolyIntersections(pa, pb);
            Assert.Single(hits);
            Assert.Equal(4.0, hits[0].DistA, 7);
            Assert.Equal(3.0, hits[0].DistB, 7);
            Assert.Equal(4.0, hits[0].X, 7);
            Assert.Equal(0.0, hits[0].Y, 7);
        }

        [Fact]
        public void Intersections_poly_crossing_through_a_kink()
        {
            // crossing at a shared vertex of two segments reports ONCE
            var pa = Poly((0.0, 0.0, 0.0), (5.0, 0.0, 0.0), (10.0, 0.0, 0.0));
            var pb = Poly((5.0, -5.0, 0.0), (5.0, 5.0, 0.0));
            var hits = Fence.PolyIntersections(pa, pb);
            Assert.Single(hits);
            Assert.Equal(5.0, hits[0].DistA, 7);
        }

        [Fact]
        public void Intersections_panel_bays()
        {
            // bays between consecutive posts: centre + width; the tiny
            // bay at a touching double post gets NO panel
            var bays = Fence.PanelBays(new[] { 0.0, 2.0, 7.0, 12.0, 12.05 }, 0.5);
            Assert.Equal(3, bays.Count);
            Assert.Equal((1.0, 2.0), bays[0]);
            Assert.Equal((4.5, 5.0), bays[1]);
            Assert.Equal((9.5, 5.0), bays[2]);
            Assert.Empty(Fence.PanelBays(new[] { 3.0 }, 0.5));
        }

        [Fact]
        public void Intersections_panel_bays_skip_corner_to_double()
        {
            // the corner-post-to-DOUBLE-post gap is foundation
            // clearance, not a fence bay - a skip span drops its panel
            // even when it is wider than min_len
            var sts = new[] { 0.0, 2.0, 12.0, 22.0, 27.0 };
            var bays = Fence.PanelBays(sts, 0.5, skip: new[] { (0.0, 2.0) });
            Assert.Equal(new[] { (7.0, 10.0), (17.0, 10.0), (24.5, 5.0) }, bays);
            // skip at the FAR end of a line works the same way
            bays = Fence.PanelBays(sts, 0.5, skip: new[] { (22.0, 27.0) });
            Assert.Equal(new[] { (1.0, 2.0), (7.0, 10.0), (17.0, 10.0) }, bays);
            // no skip spans: unchanged behaviour
            Assert.Equal(Fence.PanelBays(sts, 0.5), Fence.PanelBays(sts, 0.5, skip: new (double, double)[0]));
        }

        [Fact]
        public void Intersections_bbox2d_and_overlap()
        {
            // the AUTO-terrain relevance test: plan bounding boxes
            var a = Fence.Bbox2d(new[] { Poly((0.0, 0.0, 0.0), (10.0, 5.0, 2.0)) });
            Assert.Equal((0.0, 0.0, 10.0, 5.0), a.Value);
            Assert.Equal((-2.0, 1.0, 1.0, 4.0),
                         Fence.Bbox2d(new[] { Poly((1.0, 1.0, 0.0)), Poly((-2.0, 4.0, 0.0)) }).Value);
            Assert.Null(Fence.Bbox2d(new List<(double X, double Y, double Z)>[0]));
            Assert.Null(Fence.Bbox2d(new[] { Poly() }));
            (double, double, double, double)? b = (12.0, 0.0, 20.0, 5.0);     // 2 to the right of a
            Assert.False(Fence.BoxesOverlap2d(a, b));
            Assert.True(Fence.BoxesOverlap2d(a, b, margin: 2.0));
            Assert.True(Fence.BoxesOverlap2d(a, (5.0, 2.0, 6.0, 3.0)));
            Assert.False(Fence.BoxesOverlap2d(a, null));
            Assert.False(Fence.BoxesOverlap2d(null, b));
        }

        [Fact]
        public void Intersections_terrain_config_normalised()
        {
            var s = new JObj();
            Fence.UpsertConfig(s, "x", 1000, true, terrainMode: "AUTO", terrains: null);
            Assert.Equal(Fence.TERRAIN_AUTO, Cfg(Fence.GetConfigs(s), "x")["terrain_mode"]);
            Fence.UpsertConfig(s, "x", 1000, true, terrainMode: "named",
                               terrains: new List<string> { "Topo A", " Topo A ", "", "Topo B" });
            var cfg = Cfg(Fence.GetConfigs(s), "x");
            Assert.Equal(Fence.TERRAIN_NAMED, cfg["terrain_mode"]);
            Assert.Equal(new object[] { "Topo A", "Topo B" }, ((JArr)cfg["terrains"]).ToArray());
            // AUTO is the default: junk normalises to it, an explicit
            // 'pick' is honoured
            Fence.UpsertConfig(s, "x", 1000, true, terrainMode: "bogus", terrains: "not-a-list");
            cfg = Cfg(Fence.GetConfigs(s), "x");
            Assert.Equal(Fence.TERRAIN_AUTO, cfg["terrain_mode"]);
            Assert.Empty((JArr)cfg["terrains"]);
            Fence.UpsertConfig(s, "x", 1000, true, terrainMode: "pick");
            Assert.Equal(Fence.TERRAIN_PICK, Cfg(Fence.GetConfigs(s), "x")["terrain_mode"]);
        }

        private static (double, string, object) Pt(double st, string kind, object key) { return (st, kind, key); }

        private static Fence.MarkEdge Edge(List<(double X, double Y, double Z)> poly, object group,
                                           params (double, string, object)[] posts)
        {
            return new Fence.MarkEdge { Poly = poly, Posts = posts.ToList(), Group = group };
        }

        private static string M(Dictionary<(string Kind, object Key), string> m, string kind, object key)
        {
            return m[(kind, key)];
        }

        [Fact]
        public void Intersections_network_marks_single_line()
        {
            // one line, nodes at both ends, two in-between posts:
            // numbered from the start
            var edges = new Dictionary<int, Fence.MarkEdge>
            {
                [0] = Edge(Poly((0.0, 0.0, 0.0), (9.0, 0.0, 0.0)), null,
                           Pt(0.0, "node", 0), Pt(3.0, "post", (0, 3.0)), Pt(6.0, "post", (0, 6.0)), Pt(9.0, "node", 1)),
            };
            var m = Fence.NetworkMarks(edges, new[] { (0.0, 0.0), (9.0, 0.0) }, 0);
            Assert.Equal("1", M(m, "node", 0));
            Assert.Equal("2", M(m, "post", (0, 3.0)));
            Assert.Equal("3", M(m, "post", (0, 6.0)));
            Assert.Equal("4", M(m, "node", 1));
        }

        private static readonly (double X, double Y)[] SquareXy = { (0.0, 0.0), (4.0, 0.0), (4.0, 4.0), (0.0, 4.0) };

        private static List<(double X, double Y, double Z)> Pl(IList<(double X, double Y)> xy, int a, int b)
        {
            return Poly((xy[a].X, xy[a].Y, 0.0), (xy[b].X, xy[b].Y, 0.0));
        }

        [Fact]
        public void Intersections_network_marks_ccw_loop_reversed()
        {
            // a square drawn COUNTER-clockwise: the walk re-runs the
            // other way so the numbers go CLOCKWISE from the start
            var xy = SquareXy;
            var edges = new Dictionary<int, Fence.MarkEdge>
            {
                [0] = Edge(Pl(xy, 0, 1), null, Pt(0.0, "node", 0), Pt(2.0, "post", (0, 2.0)), Pt(4.0, "node", 1)),
                [1] = Edge(Pl(xy, 1, 2), null, Pt(0.0, "node", 1), Pt(4.0, "node", 2)),
                [2] = Edge(Pl(xy, 2, 3), null, Pt(0.0, "node", 2), Pt(4.0, "node", 3)),
                [3] = Edge(Pl(xy, 3, 0), null, Pt(0.0, "node", 3), Pt(4.0, "node", 0)),
            };
            var m = Fence.NetworkMarks(edges, xy, 0);
            Assert.Equal("1", M(m, "node", 0));
            // clockwise from (0,0): up the left side first
            Assert.Equal("2", M(m, "node", 3));
            Assert.Equal("3", M(m, "node", 2));
            Assert.Equal("4", M(m, "node", 1));
            // the in-between post on edge 0 is numbered walking 1 -> 0
            Assert.Equal("5", M(m, "post", (0, 2.0)));
        }

        [Fact]
        public void Intersections_network_marks_branch_naming()
        {
            // a straight chain with a spur at its middle corner: the
            // spur numbers off the corner's mark with a letter
            var xy = new[] { (0.0, 0.0), (6.0, 0.0), (12.0, 0.0), (6.0, 5.0) };
            var edges = new Dictionary<int, Fence.MarkEdge>
            {
                [0] = Edge(Poly((0.0, 0.0, 0.0), (12.0, 0.0, 0.0)), null,
                           Pt(0.0, "node", 0), Pt(3.0, "post", (0, 3.0)), Pt(6.0, "node", 1),
                           Pt(9.0, "post", (0, 9.0)), Pt(12.0, "node", 2)),
                [1] = Edge(Poly((6.0, 0.0, 0.0), (6.0, 5.0, 0.0)), null,
                           Pt(0.0, "node", 1), Pt(1.0, "double", (1, 1)), Pt(3.0, "post", (1, 3.0)), Pt(5.0, "node", 3)),
            };
            var m = Fence.NetworkMarks(edges, xy, 0);
            Assert.Equal("1", M(m, "node", 0));
            Assert.Equal("2", M(m, "post", (0, 3.0)));
            Assert.Equal("3", M(m, "node", 1));
            Assert.Equal("4", M(m, "post", (0, 9.0)));
            Assert.Equal("5", M(m, "node", 2));
            // the spur off corner 3: its OWN numbering, double first
            Assert.Equal("3A1", M(m, "double", (1, 1)));
            Assert.Equal("3A2", M(m, "post", (1, 3.0)));
            Assert.Equal("3A3", M(m, "node", 3));
        }

        [Fact]
        public void Intersections_network_marks_prefix_and_sweep()
        {
            // the GLOBAL prefix lands in front of every number, branch
            // anchors carry it through; a post the walks cannot reach
            // still gets a (prefixed) fallback mark
            var edges = new Dictionary<int, Fence.MarkEdge>
            {
                [0] = Edge(Poly((0.0, 0.0, 0.0), (6.0, 0.0, 0.0)), null,
                           Pt(0.0, "node", 0), Pt(3.0, "post", (0, 3.0)), Pt(6.0, "node", 1)),
                // degenerate: a lone edge with a single node and a
                // post - no segment, unreachable by any walk
                [1] = Edge(Poly((20.0, 0.0, 0.0), (20.0, 1.0, 0.0)), null, Pt(0.5, "post", (1, 0.5))),
            };
            var m = Fence.NetworkMarks(edges, new[] { (0.0, 0.0), (6.0, 0.0) }, 0, prefix: "FF");
            Assert.Equal("FF1", M(m, "node", 0));
            Assert.Equal("FF2", M(m, "post", (0, 3.0)));
            Assert.Equal("FF3", M(m, "node", 1));
            Assert.Equal("FFX1", M(m, "post", (1, 0.5)));
        }

        [Fact]
        public void Intersections_mark_settings()
        {
            Assert.Equal((false, ""), Fence.MarkSettings(new JObj()));
            var s = new JObj { [Fence.SETTINGS_MARK] = true, [Fence.SETTINGS_MARK_PREFIX] = " FF " };
            Assert.Equal((true, "FF"), Fence.MarkSettings(s));
        }

        [Fact]
        public void Intersections_toc_settings_and_eval()
        {
            Assert.Equal((false, "TOC", ""), Fence.TocSettings(new JObj()));
            var s = new JObj
            {
                [Fence.SETTINGS_TOC] = true, [Fence.SETTINGS_TOC_PARAM] = " Top ",
                [Fence.SETTINGS_TOC_FORMULA] = "z + 50",
            };
            Assert.Equal((true, "Top", "z + 50"), Fence.TocSettings(s));
            // empty equation = the ground level itself
            Assert.Equal(855.5, Fence.EvalToc("", 855.5));
            Assert.Equal(905.5, Fence.EvalToc("z + 50", 855.5));
            Assert.Equal(900.0, Fence.EvalToc("max(z, 900)", 855.5));
            Assert.Equal(860.0, Fence.EvalToc("round(z / 10) * 10", 856.0));
            // e / n (metres) available too
            Assert.Equal(105.0, Fence.EvalToc("z + e + n", 100.0, 2.0, 3.0));
            // a typo raises with the reason; builtins stay locked out
            Assert.Throws<ValueError>(() => Fence.EvalToc("z +", 100.0));
            Assert.Throws<ValueError>(() => Fence.EvalToc("q * 2", 100.0));
            Assert.Throws<ValueError>(() => Fence.EvalToc("__import__('os')", 100.0));
        }

        [Fact]
        public void Intersections_export_and_merge_settings()
        {
            var src = new JObj();
            Fence.UpsertConfig(src, "Impact 3.0m", 2750, true);
            src[Fence.SETTINGS_MARK] = true;
            src[Fence.SETTINGS_MARK_PREFIX] = "FF";
            src["unrelated"] = "stays home";
            var data = Fence.ExportSettings(src);
            Assert.True(data.ContainsKey(Fence.SETTINGS_CONFIGS));
            Assert.False(data.ContainsKey("unrelated"));
            Assert.Equal("FF", data[Fence.SETTINGS_MARK_PREFIX]);
            // merge into a profile that already has a config of the
            // SAME name (file wins) and one of its own (kept)
            var dst = new JObj();
            Fence.UpsertConfig(dst, "Impact 3.0m", 9999, false);
            Fence.UpsertConfig(dst, "Mine", 1500, true);
            var r = Fence.MergeSettings(dst, data);
            Assert.Equal(2, r.Updated);    // Impact + auto-seeded Default
            Assert.Equal(0, r.Added);
            var cfgs = Fence.GetConfigs(dst);
            Assert.Equal(2750.0, Cfg(cfgs, "Impact 3.0m")["spacing_mm"]);
            Assert.True(cfgs.ContainsKey("Mine"));
            Assert.Equal(true, dst[Fence.SETTINGS_MARK]);
            Assert.Equal("FF", dst[Fence.SETTINGS_MARK_PREFIX]);
            // not an export -> refused
            Assert.Throws<ValueError>(() => Fence.MergeSettings(new JObj(), new JObj { ["random"] = 1L }));
            Assert.Throws<ValueError>(() => Fence.MergeSettings(new JObj(), "no"));
        }

        [Fact]
        public void Intersections_end_families_split_flags()
        {
            // the ends can mix: same post on a DIFFERENT foundation,
            // and vice versa - each behind its own tick
            var cfg = new JObj
            {
                ["post"] = "P", ["foundation"] = "F", ["end_post"] = "EP", ["end_foundation"] = "EF",
                ["same_end_posts"] = true, ["same_end_foundations"] = false,
            };
            Assert.Equal(("P", "EF"), Fence.EndFamilies(cfg));
            cfg["same_end_posts"] = false;
            cfg["same_end_foundations"] = true;
            Assert.Equal(("EP", "F"), Fence.EndFamilies(cfg));
            // legacy records only carry same_ends - it stands in for both
            Assert.Equal(("EP", "EF"), Fence.EndFamilies(new JObj
            {
                ["post"] = "P", ["foundation"] = "F", ["end_post"] = "EP", ["end_foundation"] = "EF", ["same_ends"] = false,
            }));
            Assert.Equal(("P", "F"), Fence.EndFamilies(new JObj
            {
                ["post"] = "P", ["foundation"] = "F", ["end_post"] = "EP", ["end_foundation"] = "EF", ["same_ends"] = true,
            }));
        }

        [Fact]
        public void Intersections_parse_assignments_and_eval_assign()
        {
            // 'Parameter = equation' lines: blanks and #comments skip
            var a = Fence.ParseAssignments("Foundation Depth = 750\n\n# a comment\nHeight = 3200\nLabel = 'SHS 40x40'");
            Assert.Equal(new[] { ("Foundation Depth", "750"), ("Height", "3200"), ("Label", "'SHS 40x40'") }, a);
            Assert.Empty(Fence.ParseAssignments(""));
            Assert.Throws<ValueError>(() => Fence.ParseAssignments("no equals sign here"));
            Assert.Throws<ValueError>(() => Fence.ParseAssignments("= 5"));
            // numbers evaluate like TOC, TEXT comes through quoted
            Assert.Equal(750.0, Fence.EvalAssign("750", 0.0));
            Assert.Equal(110.0, Fence.EvalAssign("z + 10", 100.0));
            Assert.Equal("SHS 40x40", Fence.EvalAssign("'SHS 40x40'", 0.0));
            var p = new Dictionary<string, object> { ["Height"] = 3200.0 };
            Assert.Equal(1600.0, Fence.EvalAssign("Height / 2", 0.0, @params: p));
            Assert.Throws<ValueError>(() => Fence.EvalAssign("", 0.0));
        }

        [Fact]
        public void Intersections_eval_toc_parameter_names()
        {
            // the equation may use the foundation's OWN parameters by
            // name - spaces and all - or in [brackets]
            var p = new Dictionary<string, object>
            {
                ["Height Offset From Level"] = 855.5, ["Embedment"] = 300.0, ["Height"] = 9999.0,
            };
            Assert.Equal(555.5, Fence.EvalToc("Height Offset From Level - Embedment", 0.0, @params: p));
            Assert.Equal(865.5, Fence.EvalToc("[Height Offset From Level] + 10", 0.0, @params: p));
            // longest name wins - 'Height' inside the long name is NOT
            // matched on its own
            Assert.Equal(855.5, Fence.EvalToc("Height Offset From Level", 0.0, @params: p));
            // mixes with z and functions
            Assert.Equal(301.0, Fence.EvalToc("max(z, Embedment) + 1", 100.0, @params: p));
            // unknown names raise with a pointer at the spelling
            Assert.Throws<ValueError>(() => Fence.EvalToc("[Nope]", 0.0, 0.0, 0.0, p));
            Assert.Throws<ValueError>(() => Fence.EvalToc("Embedmet + 1", 0.0, 0.0, 0.0, p));
        }

        [Fact]
        public void Intersections_network_marks_longest_chain_absorbs_one_spur()
        {
            // no circle: the LONGEST run is the chain - one spur joins
            // it, the other hangs off as a branch. A LONGER spur wins
            // the chain regardless of group.
            var xy = new[] { (0.0, 0.0), (6.0, 0.0), (6.0, 5.0), (6.0, -9.0) };
            var edges = new Dictionary<int, Fence.MarkEdge>
            {
                [0] = Edge(Poly((0.0, 0.0, 0.0), (6.0, 0.0, 0.0)), "main", Pt(0.0, "node", 0), Pt(6.0, "node", 1)),
                [1] = Edge(Poly((6.0, 0.0, 0.0), (6.0, 5.0, 0.0)), "spur", Pt(0.0, "node", 1), Pt(5.0, "node", 2)),
                [2] = Edge(Poly((6.0, 0.0, 0.0), (6.0, -9.0, 0.0)), "spur", Pt(0.0, "node", 1), Pt(9.0, "node", 3)),
            };
            var m = Fence.NetworkMarks(edges, xy, 0);
            Assert.Equal("1", M(m, "node", 0));
            Assert.Equal("2", M(m, "node", 1));
            // the 9-long south spur continues the chain; the 5-long
            // north spur branches off corner 2
            Assert.Equal("3", M(m, "node", 3));
            Assert.Equal("2A1", M(m, "node", 2));
        }

        [Fact]
        public void Intersections_network_marks_full_circle_beats_styles()
        {
            // a loop of MIXED styles with a spur: the FULL CIRCLE is
            // always the main chain (clockwise), the spur branches
            var xy = new[] { (0.0, 0.0), (4.0, 0.0), (4.0, 4.0), (0.0, 4.0), (8.0, 0.0) };
            var edges = new Dictionary<int, Fence.MarkEdge>
            {
                [0] = Edge(Pl(xy, 0, 1), "impact", Pt(0.0, "node", 0), Pt(4.0, "node", 1)),
                [1] = Edge(Pl(xy, 1, 2), "standard", Pt(0.0, "node", 1), Pt(4.0, "node", 2)),
                [2] = Edge(Pl(xy, 2, 3), "standard", Pt(0.0, "node", 2), Pt(4.0, "node", 3)),
                [3] = Edge(Pl(xy, 3, 0), "standard", Pt(0.0, "node", 3), Pt(4.0, "node", 0)),
                // spur off node 1, pointing away from the loop
                [4] = Edge(Pl(xy, 1, 4), "palladine", Pt(0.0, "node", 1), Pt(4.0, "node", 4)),
            };
            var m = Fence.NetworkMarks(edges, xy, 0);
            // drawn counter-clockwise -> numbered the OTHER way round:
            // the whole loop is the chain despite the style changes
            Assert.Equal("1", M(m, "node", 0));
            Assert.Equal("2", M(m, "node", 3));
            Assert.Equal("3", M(m, "node", 2));
            Assert.Equal("4", M(m, "node", 1));
            // the spur branches off corner 4
            Assert.Equal("4A1", M(m, "node", 4));
        }

        [Fact]
        public void Intersections_polys_touch()
        {
            var a = Poly((0.0, 0.0, 0.0), (10.0, 0.0, 0.0));
            var crossing = Poly((5.0, -5.0, 0.0), (5.0, 5.0, 0.0));
            var touching = Poly((10.0, 0.01, 0.0), (10.0, 8.0, 0.0));
            var far = Poly((0.0, 5.0, 0.0), (10.0, 5.0, 0.0));
            Assert.True(Fence.PolysTouch(a, crossing, 0.1));
            Assert.True(Fence.PolysTouch(a, touching, 0.1));
            Assert.False(Fence.PolysTouch(a, far, 0.1));
        }

        [Fact]
        public void Intersections_project_to_poly()
        {
            var poly = Poly((0.0, 0.0, 0.0), (10.0, 0.0, 0.0));
            var r = Fence.ProjectToPoly(poly, 6.0, 2.0).Value;
            Assert.Equal(6.0, r.Along, 7);
            Assert.Equal(2.0, r.Away, 7);
            Assert.Equal(6.0, r.Px, 7);
            Assert.Equal(0.0, r.Py, 7);
            // beyond the end clamps to the endpoint
            var r2 = Fence.ProjectToPoly(poly, 14.0, 3.0).Value;
            Assert.Equal(10.0, r2.Along, 7);
            Assert.Equal(5.0, r2.Away, 7);
        }

        // =================================================================
        // class Registry
        // =================================================================

        private sealed class TempDir : IDisposable
        {
            public readonly string Path = Directory.CreateDirectory(
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dca_fence_" + System.IO.Path.GetRandomFileName())).FullName;

            public void Dispose()
            {
                try { Directory.Delete(Path, true); } catch (Exception) { }
            }
        }

        private static JObj Rec(params (string Key, object Value)[] kw)
        {
            var rec = new JObj
            {
                ["line_uid"] = "L1", ["terrain_uid"] = "T1",
                ["family"] = "Post : 100mm", ["spacing_mm"] = 2000.0,
                ["endpoints"] = true, ["justify"] = "start",
                ["config"] = "Default",
                ["instances"] = new JArr { new JObj { ["uid"] = "a", ["station_ft"] = 0.0, ["angle"] = 0.0 } },
                ["updated"] = "2026-08-10T00:00:00",
            };
            foreach (var o in kw) rec[o.Key] = o.Value;
            return rec;
        }

        private static List<long> Ids(JObj data)
        {
            return ((JArr)data["fences"]).Select(r => ((JObj)r).GetLong("id")).ToList();
        }

        [Fact]
        public void Registry_missing_registry_is_empty()
        {
            using (var d = new TempDir())
            {
                Assert.Equal("{\"fences\": []}", Json.Dumps(Fence.LoadFences(d.Path)));
            }
        }

        [Fact]
        public void Registry_add_assigns_sequential_ids()
        {
            using (var d = new TempDir())
            {
                Assert.Equal(1L, Fence.AddFence(d.Path, Rec()));
                Assert.Equal(2L, Fence.AddFence(d.Path, Rec()));
                Assert.Equal(new[] { 1L, 2L }, Ids(Fence.LoadFences(d.Path)));
            }
        }

        [Fact]
        public void Registry_update_replaces_by_id()
        {
            using (var d = new TempDir())
            {
                Fence.AddFence(d.Path, Rec());
                Fence.UpdateFence(d.Path, Rec(("id", 1L), ("spacing_mm", 999.0)));
                var data = Fence.LoadFences(d.Path);
                Assert.Single((JArr)data["fences"]);
                Assert.Equal(999.0, ((JObj)((JArr)data["fences"])[0])["spacing_mm"]);
            }
        }

        [Fact]
        public void Registry_drop()
        {
            using (var d = new TempDir())
            {
                Fence.AddFence(d.Path, Rec());
                Fence.AddFence(d.Path, Rec());
                Fence.DropFence(d.Path, 1L);
                Assert.Equal(new[] { 2L }, Ids(Fence.LoadFences(d.Path)));
            }
        }

        [Fact]
        public void Registry_corrupt_file_never_raises()
        {
            using (var d = new TempDir())
            {
                File.WriteAllText(Path.Combine(d.Path, Fence.REGISTRY), "{nope");
                Assert.Equal("{\"fences\": []}", Json.Dumps(Fence.LoadFences(d.Path)));
            }
        }

        [Fact]
        public void Registry_file_is_ascii_json()
        {
            using (var d = new TempDir())
            {
                Fence.AddFence(d.Path, Rec(("family", "Cl\u00f4ture : bois")));
                byte[] raw = File.ReadAllBytes(Path.Combine(d.Path, Fence.REGISTRY));
                Assert.True(raw.All(b => b < 128));
                var data = Fence.LoadFences(d.Path);
                Assert.Equal("Cl\u00f4ture : bois", ((JObj)((JArr)data["fences"])[0])["family"]);
            }
        }

        // =================================================================
        // class PairStations
        // =================================================================

        private static JArr INST()
        {
            return new JArr
            {
                new JObj { ["uid"] = "b", ["station_ft"] = 5.0, ["angle"] = 0.1 },
                new JObj { ["uid"] = "a", ["station_ft"] = 0.0, ["angle"] = 0.0 },
                new JObj { ["uid"] = "c", ["station_ft"] = 10.0, ["angle"] = 0.2 },
            };
        }

        [Fact]
        public void PairStations_pairs_in_station_order()
        {
            var pairs = Fence.PairStations(INST(), new[] { 12.0, 0.0, 6.0 });
            Assert.Equal(new[] { ("a", 0.0), ("b", 6.0), ("c", 12.0) },
                         pairs.Select(p => ((string)p.Instance["uid"], p.Station)).ToArray());
        }

        [Fact]
        public void PairStations_count_mismatch_means_rebuild()
        {
            Assert.Null(Fence.PairStations(INST(), new[] { 0.0, 5.0 }));
            Assert.Null(Fence.PairStations(new JArr(), new double[0]));
        }

        [Fact]
        public void PairStations_label_mentions_count()
        {
            string lbl = Fence.FenceLabel(new JObj
            {
                ["id"] = 3L, ["family"] = "Post : 100", ["spacing_mm"] = 2000.0,
                ["justify"] = "centre", ["instances"] = INST(),
            });
            Assert.Contains("Fence 3", lbl);
            Assert.Contains("3 post(s)", lbl);
        }

        // =================================================================
        // class TerrainAlign
        // =================================================================

        [Fact]
        public void TerrainAlign_defaults()
        {
            var c = Cfg(Fence.GetConfigs(new JObj()), Fence.DEFAULT_NAME);
            Assert.Equal(Fence.ALIGN_TOPO, c["align_to"]);
            Assert.Equal("", c["floor_type"]);
            Assert.False((bool)c["link_terrain"]);
        }

        [Fact]
        public void TerrainAlign_upsert_and_normalise()
        {
            var s = new JObj();
            Fence.UpsertConfig(s, "X", 2000, true, post: "P : T", alignTo: Fence.ALIGN_FLOORS,
                               floorType: " Footpath 150 ", linkTerrain: true);
            var c = Cfg(Fence.GetConfigs(s), "X");
            Assert.Equal(Fence.ALIGN_FLOORS, c["align_to"]);
            Assert.Equal("Footpath 150", c["floor_type"]);
            Assert.True((bool)c["link_terrain"]);
        }

        [Fact]
        public void TerrainAlign_junk_align_falls_back_to_topo()
        {
            var s = new JObj
            {
                ["fence_configs"] = new JObj
                {
                    ["X"] = new JObj { ["spacing_mm"] = 1000L, ["align_to"] = "nonsense", ["link_terrain"] = 1L },
                },
            };
            var c = Cfg(Fence.GetConfigs(s), "X");
            Assert.Equal(Fence.ALIGN_TOPO, c["align_to"]);
            Assert.True((bool)c["link_terrain"]);
        }

        [Fact]
        public void TerrainAlign_effective_config_snapshot_carries_align()
        {
            var snap = new JObj { ["spacing_mm"] = 1500L, ["align_to"] = "floors", ["floor_type"] = "Path", ["link_terrain"] = true };
            var o = Fence.EffectiveConfig(new JObj(), "gone", snap);
            Assert.Equal(Fence.ALIGN_FLOORS, o["align_to"]);
            Assert.Equal("Path", o["floor_type"]);
            Assert.True((bool)o["link_terrain"]);
        }

        [Fact]
        public void TerrainAlign_saved_config_wins_over_snapshot()
        {
            var s = new JObj();
            Fence.UpsertConfig(s, "X", 2000, true, post: "P : T", alignTo: Fence.ALIGN_FLOORS, floorType: "New");
            var o = Fence.EffectiveConfig(s, "X", new JObj { ["align_to"] = "topo", ["floor_type"] = "Old", ["post"] = "P" });
            Assert.Equal(Fence.ALIGN_FLOORS, o["align_to"]);
            Assert.Equal("New", o["floor_type"]);
        }

        // =================================================================
        // class PathKerb (pymep_path)
        // =================================================================

        [Fact]
        public void PathKerb_slope_angle_deg()
        {
            Assert.Equal(0.0, PathLib.SlopeAngleDeg(0.0, 10.0));
            Assert.Equal(45.0, PathLib.SlopeAngleDeg(1.0, 1.0), 7);
            Assert.Equal(-45.0, PathLib.SlopeAngleDeg(-1.0, 1.0), 7);
            // capped at +/-90, vertical faces included
            Assert.Equal(90.0, PathLib.SlopeAngleDeg(5.0, 0.0));
            Assert.Equal(-90.0, PathLib.SlopeAngleDeg(-5.0, 0.0));
            Assert.Equal(0.0, PathLib.SlopeAngleDeg(0.0, 0.0));
            double big = PathLib.SlopeAngleDeg(1e9, 1.0);
            Assert.True(-90.0 <= big && big <= 90.0);
        }

        [Fact]
        public void PathKerb_kerb_settings_defaults()
        {
            var r = PathLib.KerbSettings(new JObj());
            Assert.Equal(("", "Angle", "", false), (r.Family, r.AngleParam, r.LengthParam, r.SlopeFit));
            Assert.Equal(915.0, r.LengthMm);
            var s = new JObj
            {
                [PathLib.SETTINGS_KERB_FAMILY] = "Kerb : HB2",
                [PathLib.SETTINGS_KERB_LENGTH] = "450",
                [PathLib.SETTINGS_KERB_ANGLE_PARAM] = " Slope ",
                [PathLib.SETTINGS_KERB_LENGTH_PARAM] = "Length",
                [PathLib.SETTINGS_KERB_SLOPE_FIT] = true,
            };
            Assert.Equal(("Kerb : HB2", 450.0, "Slope", "Length", true), PathLib.KerbSettings(s));
        }

        [Fact]
        public void PathKerb_flat_kerb_settings_defaults()
        {
            var r = PathLib.FlatKerbSettings(new JObj());
            Assert.Equal(("", ""), (r.Family, r.LengthParam));
            Assert.Equal(915.0, r.LengthMm);
        }

        [Fact]
        public void PathKerb_flat_kerb_settings_remembered()
        {
            var s = new JObj
            {
                [PathLib.SETTINGS_FLAT_KERB_FAMILY] = "Kerb : Flat 255",
                [PathLib.SETTINGS_FLAT_KERB_LENGTH] = "600",
                [PathLib.SETTINGS_FLAT_KERB_LENGTH_PARAM] = " Length ",
            };
            Assert.Equal(("Kerb : Flat 255", 600.0, "Length"), PathLib.FlatKerbSettings(s));
        }

        [Fact]
        public void PathKerb_flat_kerb_keys_are_separate_from_angled()
        {
            // the two buttons must never overwrite each other's family
            Assert.NotEqual(PathLib.SETTINGS_FLAT_KERB_FAMILY, PathLib.SETTINGS_KERB_FAMILY);
            Assert.NotEqual(PathLib.SETTINGS_FLAT_KERB_LENGTH, PathLib.SETTINGS_KERB_LENGTH);
            var s = new JObj
            {
                [PathLib.SETTINGS_KERB_FAMILY] = "Kerb : HB2",
                [PathLib.SETTINGS_KERB_LENGTH] = "450",
            };
            var r = PathLib.FlatKerbSettings(s);
            Assert.Equal("", r.Family);           // angled pick doesn't leak
            Assert.Equal(915.0, r.LengthMm);
        }

        [Fact]
        public void PathKerb_flat_kerb_bad_length_falls_back()
        {
            foreach (object bad in new object[] { "abc", 0L, -5L, null, "" })
            {
                var r = PathLib.FlatKerbSettings(new JObj { [PathLib.SETTINGS_FLAT_KERB_LENGTH] = bad });
                Assert.Equal(915.0, r.LengthMm);
            }
        }

        [Fact]
        public void PathKerb_slope_fit_advance()
        {
            // the 3-4-5 triangle: a 5-long unit rising 3 advances 4 in
            // plan - the next unit starts where this one ends
            Assert.Equal(4.0, PathLib.SlopeFitAdvance(5.0, 3.0), 7);
            Assert.Equal(4.0, PathLib.SlopeFitAdvance(5.0, -3.0), 7);
            // flat ground: full unit length
            Assert.Equal(5.0, PathLib.SlopeFitAdvance(5.0, 0.0));
            // steeper than the unit itself: capped so the walk advances
            Assert.Equal(0.5, PathLib.SlopeFitAdvance(5.0, 5.0), 7);
            Assert.Equal(0.5, PathLib.SlopeFitAdvance(5.0, 99.0), 7);
        }
    }
}
