using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Fencing > Fence Configs: the pure logic of the list and the editor
    /// (FenceConfigsLogic). pyMEP has no tests for this script; the expected
    /// texts and the stored settings come from running the script's own
    /// functions under IronPython 2.7.
    /// </summary>
    public class FenceConfigsLogicTests
    {
        private static JObj Mk(params (string Key, object Value)[] kv)
        {
            var d = new JObj(Fence.DEFAULT_CONFIG);
            foreach (var p in kv) d[p.Key] = p.Value;
            return d;
        }

        private static JArr Arr(params string[] items)
        {
            var a = new JArr();
            foreach (string s in items) a.Add(s);
            return a;
        }

        // ---- _row_text (golden: IronPython 2.7) -------------------------

        [Fact]
        public void RowText_default()
        {
            Assert.Equal("Default  \u2014  2000 mm, ends ON, rot +0\u00b0  |  post: none  |  fnd: none",
                         FenceConfigsLogic.RowText("Default", new JObj(Fence.DEFAULT_CONFIG)));
        }

        [Fact]
        public void RowText_everything_and_a_stale_style()
        {
            JObj cfg = Mk(("spacing_mm", 2500.5), ("endpoints", false), ("rotation_deg", -12.5),
                          ("post", "Post : 100"), ("same_end_posts", false), ("same_end_foundations", false),
                          ("end_foundation", "Pile : 600"), ("panel", "Panel : A"), ("terrain_mode", "named"),
                          ("terrains", Arr("Topo 1", "Topo 2")), ("link_terrain", true),
                          ("line_style", "Fence-A"), ("end_priority", true));
            Assert.Equal("Paddock  \u2014  2500.5 mm, ends off, rot -12.5\u00b0  |  post: Post : 100  |  fnd: none  |  END post: none  |  END fnd: Pile : 600  |  panel: Panel : A  |  topo: Topo 1, Topo 2 +links  |  NET: 'Fence-A' END-PRIORITY  !! style NOT in the model (renamed?) - Edit and re-pick",
                         FenceConfigsLogic.RowText("Paddock", cfg, new List<string> { "Fence-B" }));
        }

        [Fact]
        public void RowText_floors_without_type_and_unchecked_style()
        {
            JObj cfg = Mk(("align_to", "floors"), ("floor_type", ""), ("line_style", "L1"), ("foundation", "F : 1"));
            Assert.Equal("Floors  \u2014  2000 mm, ends ON, rot +0\u00b0  |  post: none  |  fnd: F : 1  |  align: floors '?'  |  NET: 'L1'",
                         FenceConfigsLogic.RowText("Floors", cfg));
        }

        [Fact]
        public void RowText_pick_and_legacy_same_ends()
        {
            var cfg = new JObj
            {
                ["spacing_mm"] = 3000.0, ["endpoints"] = true, ["rotation_deg"] = 90.0, ["post"] = "",
                ["foundation"] = "x", ["same_ends"] = false, ["end_post"] = "EP", ["end_foundation"] = "",
                ["terrain_mode"] = "pick", ["line_style"] = "L1",
            };
            Assert.Equal("Pick  \u2014  3000 mm, ends ON, rot +90\u00b0  |  post: none  |  fnd: x  |  END post: EP  |  END fnd: none  |  topo: pick at run  |  NET: 'L1'",
                         FenceConfigsLogic.RowText("Pick", cfg, new List<string> { "L1" }));
        }

        [Fact]
        public void RowText_floors_win_over_named()
        {
            JObj cfg = Mk(("terrain_mode", "named"), ("terrains", new JArr()), ("align_to", "floors"),
                          ("floor_type", "Gravel 150"), ("link_terrain", true));
            Assert.Equal("Named  \u2014  2000 mm, ends ON, rot +0\u00b0  |  post: none  |  fnd: none  |  align: floors 'Gravel 150' +links",
                         FenceConfigsLogic.RowText("Named", cfg, new List<string>()));
        }

        [Fact]
        public void RowText_named_empty_list()
        {
            JObj cfg = Mk(("terrain_mode", "named"), ("terrains", new JArr()));
            Assert.Equal("E  \u2014  2000 mm, ends ON, rot +0\u00b0  |  post: none  |  fnd: none  |  topo: ?",
                         FenceConfigsLogic.RowText("E", cfg));
        }

        [Fact]
        public void RowText_g_formatting()
        {
            Assert.Equal("Big  \u2014  0.5 mm, ends ON, rot +1.23457e+06\u00b0  |  post: P  |  fnd: none",
                         FenceConfigsLogic.RowText("Big", Mk(("spacing_mm", 0.5), ("rotation_deg", 1234567.0), ("post", "P"))));
            Assert.Equal("Zaun \u00e4  \u2014  1999.9 mm, ends ON, rot +0.25\u00b0  |  post: none  |  fnd: none  |  topo: Gel\u00e4nde",
                         FenceConfigsLogic.RowText("Zaun \u00e4", Mk(("spacing_mm", 1999.9), ("rotation_deg", 0.25),
                                                                   ("terrain_mode", "named"), ("terrains", Arr("Gel\u00e4nde")))));
        }

        [Fact]
        public void ListRow_numbers_from_one()
        {
            Assert.Equal("3.  abc", FenceConfigsLogic.ListRow(2, "abc"));
        }

        // ---- the info line (golden: IronPython 2.7) -----------------------

        [Fact]
        public void InfoText_mark_states()
        {
            Assert.Equal("1 configuration(s), top wins corner posts in Fence Network.",
                         FenceConfigsLogic.InfoText(1, false, ""));
            Assert.Equal("3 configuration(s), top wins corner posts in Fence Network.  MARK numbering ON.",
                         FenceConfigsLogic.InfoText(3, true, ""));
            Assert.Equal("12 configuration(s), top wins corner posts in Fence Network.  MARK numbering ON - prefix 'FF'.",
                         FenceConfigsLogic.InfoText(12, true, "FF"));
            Assert.Equal("2 configuration(s), top wins corner posts in Fence Network.",
                         FenceConfigsLogic.InfoText(2, false, "FF"));
        }

        // ---- list helpers -------------------------------------------------

        [Fact]
        public void PickAfterFill_falls_back_to_the_first()
        {
            var cfgs = new JObj { ["A"] = new JObj(), ["B"] = new JObj() };
            var names = new List<string> { "B", "A" };
            Assert.Equal("A", FenceConfigsLogic.PickAfterFill(cfgs, names, "A"));
            Assert.Equal("B", FenceConfigsLogic.PickAfterFill(cfgs, names, "Z"));
            Assert.Equal("B", FenceConfigsLogic.PickAfterFill(cfgs, names, null));
        }

        [Fact]
        public void NewConfigName_first_free()
        {
            Assert.Equal("New config", FenceConfigsLogic.NewConfigName(new JObj { ["Default"] = new JObj() }));
            var cfgs = new JObj { ["New config"] = new JObj(), ["New config 2"] = new JObj(), ["New config 4"] = new JObj() };
            Assert.Equal("New config 3", FenceConfigsLogic.NewConfigName(cfgs));
        }

        [Fact]
        public void Priorities_edit_keeps_new_joins_bottom()
        {
            Assert.Equal(7L, FenceConfigsLogic.EditPriority(new JObj { ["priority"] = 7L }));
            Assert.Equal(99L, FenceConfigsLogic.EditPriority(new JObj { ["priority"] = 0L }));
            Assert.Equal(99L, FenceConfigsLogic.EditPriority(new JObj()));
            Assert.Equal(3L, FenceConfigsLogic.EditPriority(new JObj { ["priority"] = 3.9 }));
            var cfgs = new JObj
            {
                ["A"] = new JObj { ["priority"] = 2L }, ["B"] = new JObj { ["priority"] = 99L },
                ["C"] = new JObj { ["priority"] = null },
            };
            Assert.Equal(100L, FenceConfigsLogic.NewPriority(cfgs));
            Assert.Equal(1L, FenceConfigsLogic.NewPriority(new JObj()));
        }

        [Fact]
        public void MovedOrder_swaps_or_refuses()
        {
            var names = new List<string> { "A", "B", "C" };
            Assert.Equal(new[] { "B", "A", "C" }, FenceConfigsLogic.MovedOrder(names, 1, -1));
            Assert.Equal(new[] { "A", "C", "B" }, FenceConfigsLogic.MovedOrder(names, 1, 1));
            Assert.Null(FenceConfigsLogic.MovedOrder(names, 0, -1));
            Assert.Null(FenceConfigsLogic.MovedOrder(names, 2, 1));
            Assert.Null(FenceConfigsLogic.MovedOrder(names, -1, 1));
            Assert.Equal(new[] { "A", "B", "C" }, names);
        }

        // ---- storing the editor's result (golden: IronPython 2.7) ---------

        private static FenceConfigsLogic.EditResult Res(string name)
        {
            return new FenceConfigsLogic.EditResult
            {
                Name = name, Spacing = 2000.0, Endpoints = true, Rotation = 0.0, Post = "P : 1", Foundation = "",
                SameEnds = true, SameEndPosts = true, SameEndFoundations = true, EndPost = "", EndFoundation = "",
                LineStyle = "", EndPriority = false, Panel = "", PanelWidthParam = "", EastingParam = "",
                NorthingParam = "N2", TerrainMode = "auto", Terrains = new List<string>(), AlignTo = "topo",
                FloorType = "", LinkTerrain = false,
                Dims = new JObj
                {
                    ["post_col_size"] = "", ["post_fnd_depth"] = "z-100", ["post_height"] = "",
                    ["end_post_col_size"] = "", ["end_post_fnd_depth"] = "", ["end_post_height"] = "",
                    ["fnd_embedment"] = "", ["fnd_diameter"] = "600", ["fnd_depth"] = "",
                    ["end_fnd_embedment"] = "", ["end_fnd_diameter"] = "", ["end_fnd_depth"] = "",
                },
            };
        }

        private const string StoreGolden = @"{""fence_configs"": {""B"": {""align_to"": ""topo"", ""easting_param"": ""EASTINGS"", ""end_fnd_depth"": """", ""end_fnd_diameter"": """", ""end_fnd_embedment"": """", ""end_foundation"": """", ""end_post"": ""EP : 2"", ""end_post_col_size"": """", ""end_post_fnd_depth"": """", ""end_post_height"": """", ""end_priority"": false, ""endpoints"": true, ""floor_type"": """", ""fnd_depth"": """", ""fnd_diameter"": ""600"", ""fnd_embedment"": """", ""foundation"": """", ""line_style"": """", ""link_terrain"": false, ""northing_param"": ""N2"", ""panel"": """", ""panel_width_param"": """", ""post"": ""P : 1"", ""post_col_size"": """", ""post_fnd_depth"": ""z-100"", ""post_height"": """", ""priority"": 101, ""rotation_deg"": -15.0, ""same_end_foundations"": true, ""same_end_posts"": false, ""same_ends"": false, ""spacing_mm"": 2500.5, ""terrain_mode"": ""named"", ""terrains"": [""T1"", ""T2""]}, ""C"": {""align_to"": ""floors"", ""easting_param"": ""EASTINGS"", ""end_fnd_depth"": """", ""end_fnd_diameter"": """", ""end_fnd_embedment"": """", ""end_foundation"": """", ""end_post"": """", ""end_post_col_size"": """", ""end_post_fnd_depth"": """", ""end_post_height"": """", ""end_priority"": false, ""endpoints"": true, ""floor_type"": ""Gravel"", ""fnd_depth"": """", ""fnd_diameter"": ""600"", ""fnd_embedment"": """", ""foundation"": """", ""line_style"": ""L"", ""link_terrain"": true, ""northing_param"": ""N2"", ""panel"": """", ""panel_width_param"": """", ""post"": ""P : 1"", ""post_col_size"": """", ""post_fnd_depth"": ""z-100"", ""post_height"": """", ""priority"": 100, ""rotation_deg"": 0.0, ""same_end_foundations"": true, ""same_end_posts"": true, ""same_ends"": true, ""spacing_mm"": 2000.0, ""terrain_mode"": ""auto"", ""terrains"": []}, ""Default"": {""align_to"": ""topo"", ""easting_param"": ""EASTINGS"", ""end_fnd_depth"": """", ""end_fnd_diameter"": """", ""end_fnd_embedment"": """", ""end_foundation"": """", ""end_post"": """", ""end_post_col_size"": """", ""end_post_fnd_depth"": """", ""end_post_height"": """", ""end_priority"": false, ""endpoints"": true, ""floor_type"": """", ""fnd_depth"": """", ""fnd_diameter"": """", ""fnd_embedment"": """", ""foundation"": """", ""line_style"": """", ""link_terrain"": false, ""northing_param"": ""NORTHINGS"", ""panel"": """", ""panel_width_param"": """", ""post"": """", ""post_col_size"": """", ""post_fnd_depth"": """", ""post_height"": """", ""priority"": 99, ""rotation_deg"": 0.0, ""same_end_foundations"": true, ""same_end_posts"": true, ""same_ends"": true, ""spacing_mm"": 2000.0, ""terrain_mode"": ""auto"", ""terrains"": []}}}";

        [Fact]
        public void StoreResult_add_add_then_rename()
        {
            var s = new JObj();
            Assert.Null(FenceConfigsLogic.StoreResult(s, Res("A"), "New config", new JObj(Fence.DEFAULT_CONFIG), false));
            var b = Res("B");
            b.Spacing = 2500.5;
            b.Rotation = -15.0;
            b.SameEnds = false;
            b.SameEndPosts = false;
            b.EndPost = "EP : 2";
            b.TerrainMode = "named";
            b.Terrains = new List<string> { "T1", "T2" };
            Assert.Null(FenceConfigsLogic.StoreResult(s, b, "New config 2", new JObj(Fence.DEFAULT_CONFIG), false));
            var cfgA = (JObj)Fence.GetConfigs(s)["A"];
            var c = Res("C");
            c.AlignTo = "floors";
            c.FloorType = "Gravel";
            c.LinkTerrain = true;
            c.LineStyle = "L";
            Assert.Null(FenceConfigsLogic.StoreResult(s, c, "A", cfgA, true));
            Assert.Equal(new[] { "Default", "C", "B" }, Fence.PriorityOrder(Fence.GetConfigs(s)));
            Assert.Equal(StoreGolden, Json.Dumps(s, sortKeys: true));
        }

        [Fact]
        public void StoreResult_reports_the_ValueError()
        {
            var s = new JObj();
            var r = Res("A");
            r.Spacing = -1.0;
            Assert.Equal("spacing must be a positive number (mm)",
                         FenceConfigsLogic.StoreResult(s, r, "A", new JObj(Fence.DEFAULT_CONFIG), false));
            Assert.False(s.ContainsKey(Fence.SETTINGS_CONFIGS));
        }

        [Fact]
        public void StoreResult_same_name_edit_keeps_the_config()
        {
            var s = new JObj();
            Assert.Null(FenceConfigsLogic.StoreResult(s, Res("A"), "New config", new JObj(Fence.DEFAULT_CONFIG), false));
            var cfgA = (JObj)Fence.GetConfigs(s)["A"];
            Assert.Null(FenceConfigsLogic.StoreResult(s, Res("A"), "A", cfgA, true));
            Assert.Equal(new[] { "Default", "A" }, Fence.PriorityOrder(Fence.GetConfigs(s)));
            Assert.Equal(100L, ((JObj)Fence.GetConfigs(s)["A"])["priority"]);
        }

        // ---- editor pickers -----------------------------------------------

        [Fact]
        public void Picked_none_and_empty()
        {
            Assert.Equal("", FenceConfigsLogic.Picked(null));
            Assert.Equal("", FenceConfigsLogic.Picked("(none)"));
            Assert.Equal("", FenceConfigsLogic.Picked(""));
            Assert.Equal("A : B", FenceConfigsLogic.Picked("A : B"));
        }

        [Fact]
        public void PickItems_filters_case_insensitive()
        {
            var labels = new List<string> { "Post : 100", "post : 200", "Pile : 600" };
            Assert.Equal(new[] { "(none)", "Post : 100", "post : 200", "Pile : 600" }, FenceConfigsLogic.PickItems(labels, ""));
            Assert.Equal(new[] { "(none)", "Post : 100", "post : 200" }, FenceConfigsLogic.PickItems(labels, "  POST "));
            Assert.Equal(new[] { "(none)" }, FenceConfigsLogic.PickItems(labels, "zzz"));
        }

        [Fact]
        public void SearchIndex_previous_then_last_then_first_match()
        {
            var items = new List<string> { "(none)", "a1", "a2" };
            Assert.Equal(2, FenceConfigsLogic.SearchIndex(items, "a2", "a1", "a"));
            Assert.Equal(1, FenceConfigsLogic.SearchIndex(items, "b", "a1", "a"));
            Assert.Equal(1, FenceConfigsLogic.SearchIndex(items, "", "zz", "a"));
            Assert.Equal(0, FenceConfigsLogic.SearchIndex(items, "", null, ""));
            Assert.Equal(0, FenceConfigsLogic.SearchIndex(new List<string> { "(none)" }, "", null, "q"));
        }

        [Fact]
        public void IsUnknownPick_only_real_labels_missing_from_the_model()
        {
            var labels = new List<string> { "A" };
            Assert.False(FenceConfigsLogic.IsUnknownPick(null, labels));
            Assert.False(FenceConfigsLogic.IsUnknownPick("(none)", labels));
            Assert.False(FenceConfigsLogic.IsUnknownPick("A", labels));
            Assert.True(FenceConfigsLogic.IsUnknownPick("B", labels));
        }

        // ---- editor terrain + floor lists ---------------------------------

        [Fact]
        public void Terrain_lists_and_selection_set()
        {
            var model = new List<string> { "T1", "T2" };
            var stored = FenceConfigsLogic.StoredTerrains(Mk(("terrains", Arr("T2", "Old", "Old"))));
            Assert.Equal(new[] { "T2", "Old", "Old" }, stored);
            Assert.Equal(new[] { "T1", "T2", "Old", "Old" }, FenceConfigsLogic.TerrainLabels(model, stored));
            Assert.Empty(FenceConfigsLogic.StoredTerrains(new JObj()));
            Assert.Equal(new[] { "T1" }, FenceConfigsLogic.TerrainItems(new[] { "T1", "x2" }, " t "));
            var sel = FenceConfigsLogic.TerrainSelection(new[] { "T1", "Old" }, new[] { "T1", "T2" }, new[] { "T2" });
            Assert.Equal(new[] { "Old", "T2" }, sel.OrderBy(x => x, System.StringComparer.Ordinal));
        }

        [Fact]
        public void FloorTypeItems_keep_the_stored_type()
        {
            Assert.Equal(new[] { "A", "B" }, FenceConfigsLogic.FloorTypeItems(new[] { "A", "B" }, "B"));
            Assert.Equal(new[] { "A", "Z" }, FenceConfigsLogic.FloorTypeItems(new[] { "A" }, "Z"));
            Assert.Equal(new[] { "A" }, FenceConfigsLogic.FloorTypeItems(new[] { "A" }, ""));
        }

        [Fact]
        public void Editor_modes_from_the_config()
        {
            Assert.Equal("auto", FenceConfigsLogic.EditorTerrainMode(new JObj()));
            Assert.Equal("named", FenceConfigsLogic.EditorTerrainMode(new JObj { ["terrain_mode"] = "named" }));
            Assert.Equal("weird", FenceConfigsLogic.EditorTerrainMode(new JObj { ["terrain_mode"] = "weird" }));
            Assert.True(FenceConfigsLogic.EditorAlignFloors(new JObj { ["align_to"] = "floors" }));
            Assert.False(FenceConfigsLogic.EditorAlignFloors(new JObj { ["align_to"] = null }));
        }

        // ---- editor Save ---------------------------------------------------

        private static FenceConfigsLogic.EditFields Fields()
        {
            return new FenceConfigsLogic.EditFields
            {
                Name = "  Fence A ", SpacingText = "2500", RotationText = "", Endpoints = true,
                Post = "P : 1", Foundation = "", SamePosts = true, SameFnds = true,
                TerrainAuto = true, TerrainLabels = new List<string> { "T1", "T2", "T3" },
                TerrainSelection = new HashSet<string> { "T3", "T1" },
                PanelParamText = " Width ", EastParamText = " E ", NorthParamText = "",
                PostFndDepthText = " z - 100 ", FndDiaText = "600 ",
            };
        }

        [Fact]
        public void Save_checks_in_order()
        {
            var f = Fields();
            f.Name = "   ";
            Assert.Equal("The configuration needs a name.", FenceConfigsLogic.Save(f).Error);
            f = Fields();
            f.SpacingText = "abc";
            Assert.Equal("Spacing must be a positive number (mm).", FenceConfigsLogic.Save(f).Error);
            f.SpacingText = "0";
            Assert.Equal("Spacing must be a positive number (mm).", FenceConfigsLogic.Save(f).Error);
            f = Fields();
            f.RotationText = "x";
            Assert.Equal("Rotation must be a number (degrees).", FenceConfigsLogic.Save(f).Error);
            f = Fields();
            f.Post = "";
            Assert.Equal("This configuration would place NOTHING - every family is '(none)'.", FenceConfigsLogic.Save(f).Error);
            f.SamePosts = false;
            f.EndPost = "EP";
            Assert.Null(FenceConfigsLogic.Save(f).Error);
            f.Endpoints = false;
            Assert.Equal("This configuration would place NOTHING - every family is '(none)'.", FenceConfigsLogic.Save(f).Error);
            f = Fields();
            f.AlignFloors = true;
            f.FloorTypeItem = "  ";
            Assert.Equal("ALIGN TO FLOORS needs a floor type - pick one, or align to topo.", FenceConfigsLogic.Save(f).Error);
            f = Fields();
            f.TerrainAuto = false;
            f.TerrainNamed = true;
            f.TerrainSelection = new HashSet<string> { "gone" };
            Assert.Equal("Tick at least one terrain element - or choose another terrain option.", FenceConfigsLogic.Save(f).Error);
            f.AlignFloors = true;
            f.FloorTypeItem = "Gravel";
            Assert.Null(FenceConfigsLogic.Save(f).Error);
        }

        [Fact]
        public void Save_result()
        {
            var f = Fields();
            f.SameFnds = false;
            f.TerrainAuto = false;
            f.TerrainNamed = false;
            var r = FenceConfigsLogic.Save(f).Result;
            Assert.Equal("Fence A", r.Name);
            Ulp.Same(2500.0, r.Spacing);
            Ulp.Same(0.0, r.Rotation);
            Assert.False(r.SameEnds);
            Assert.True(r.SameEndPosts);
            Assert.False(r.SameEndFoundations);
            Assert.Equal("pick", r.TerrainMode);
            Assert.Equal(new[] { "T1", "T3" }, r.Terrains);
            Assert.Equal("topo", r.AlignTo);
            Assert.Equal("", r.FloorType);
            Assert.Equal("Width", r.PanelWidthParam);
            Assert.Equal("E", r.EastingParam);
            Assert.Equal("", r.NorthingParam);
            Assert.Equal(Fence.DIM_KEYS.OrderBy(k => k, System.StringComparer.Ordinal),
                         r.Dims.Keys.OrderBy(k => k, System.StringComparer.Ordinal));
            Assert.Equal("z - 100", r.Dims["post_fnd_depth"]);
            Assert.Equal("600", r.Dims["fnd_diameter"]);
            f.RotationText = " -7.5 ";
            Ulp.Same(-7.5, FenceConfigsLogic.Save(f).Result.Rotation);
        }
    }
}
