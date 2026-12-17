using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;
using SS = DCAccelerate.Lib.SheetSetup;
using Size = (double w, double h);

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Port of tests/test_sheet_setup.py, one test per Python test: the pure
    /// helpers behind Chamber Sheet Setup - grouping views by chamber Mark,
    /// the scale parser, the remembered settings and the row layout. The
    /// Python test classes are the name prefixes here.
    /// </summary>
    public class SheetSetupTests
    {
        // ------------------------------------------------------------------
        // class Keys
        // ------------------------------------------------------------------

        [Fact]
        public void Keys_side_letter()
        {
            Assert.Equal("A", SS.SideLetter("LV1/Z1 SIDE A"));
            Assert.Equal("C", SS.SideLetter("LV1/Z1 SIDE C_2"));
            Assert.Equal("B", SS.SideLetter("LV1 SIDEB"));
            foreach (string bad in new[] { null, "", "Section 29", "LV1/Z1", "LV1 SIDE a", "LV1 SIDE AB" })
                Assert.Null(SS.SideLetter(bad));
        }

        [Fact]
        public void Keys_key_from_section_name()
        {
            Assert.Equal("LV1/Z1", SS.KeyFromSectionName("LV1/Z1 SIDE A"));
            Assert.Equal("LV1", SS.KeyFromSectionName("LV1/SIDE A"));
            Assert.Equal("LV4/Z2", SS.KeyFromSectionName("LV4/Z2 SIDE D_2"));
            Assert.Equal("MH-7", SS.KeyFromSectionName("MH-7 SIDE B"));
            Assert.Null(SS.KeyFromSectionName("Section 29"));
            Assert.Null(SS.KeyFromSectionName("SIDE A"));
        }

        [Fact]
        public void Keys_has_key_is_whole_token()
        {
            Assert.True(SS.HasKey("LV1/Z1", "LV1/Z1"));
            Assert.True(SS.HasKey("LV1/Z1 SIDE A", "LV1/Z1"));
            Assert.True(SS.HasKey("Plan lv1/z1", "LV1/Z1"));
            Assert.True(SS.HasKey("LV1/Z1", "LV1"));
            Assert.False(SS.HasKey("LV1/Z10", "LV1/Z1"));
            Assert.False(SS.HasKey("LV11/Z1", "LV1/Z1"));
            Assert.False(SS.HasKey("XLV1/Z1", "LV1/Z1"));
            Assert.False(SS.HasKey("Level 1", "LV1"));
            Assert.False(SS.HasKey("LV1", ""));
        }

        [Fact]
        public void Keys_best_key_prefers_the_longest()
        {
            var keys = new[] { "LV1", "LV1/Z1", "LV1/Z2" };
            Assert.Equal("LV1/Z1", SS.BestKey("LV1/Z1 SIDE A", keys));
            Assert.Equal("LV1/Z2", SS.BestKey("LV1/Z2", keys));
            Assert.Equal("LV1", SS.BestKey("LV1/SIDE A", keys));
            Assert.Null(SS.BestKey("LV1/Z3", new[] { "LV1/Z1" }));
            // whatever order the keys come in
            Assert.Equal("LV1/Z1", SS.BestKey("LV1/Z1 SIDE A", keys.Reverse()));
        }

        // ------------------------------------------------------------------
        // class GroupChamberViews
        // ------------------------------------------------------------------

        private static readonly (string name, string kind)[] VIEWS =
        {
            ("Level 1", "plan"),
            ("LV1/Z1", "plan"),
            ("LV1/Z1 SIDE C", "section"),
            ("LV1/Z1 SIDE A", "section"),
            ("LV1/Z1 SIDE B", "section"),
            ("LV1/Z2", "plan"),                 // same LV number, other zone
            ("LV1/Z2 SIDE A", "section"),
            ("LV1/Z10", "plan"),
            ("LV1/Z10 SIDE A", "section"),
            ("LV2/Z2 SIDE A", "section"),
            ("LV3/Z2", "plan"),
            ("Section 29", "section"),
        };

        private static string[] SectionNames(SS.ViewGroup group)
        {
            return group.Sections.Select(s => s.name).ToArray();
        }

        [Fact]
        public void GroupChamberViews_grouping_keeps_zones_apart()
        {
            var g = SS.GroupChamberViews(VIEWS, knownMarks: new[] { "LV3/Z2" });
            Assert.Equal(new[] { "LV1/Z1", "LV1/Z10", "LV1/Z2", "LV2/Z2", "LV3/Z2" }, Py.Sorted(g.Keys));
            Assert.Equal(new[] { "LV1/Z1" }, g["LV1/Z1"].Plans);
            Assert.Equal(new[] { "LV1/Z1 SIDE A", "LV1/Z1 SIDE B", "LV1/Z1 SIDE C" }, SectionNames(g["LV1/Z1"]));
            Assert.Equal(new[] { "LV1/Z2" }, g["LV1/Z2"].Plans);
            Assert.Equal(new[] { "LV1/Z2 SIDE A" }, SectionNames(g["LV1/Z2"]));
            Assert.Equal(new[] { "LV1/Z10" }, g["LV1/Z10"].Plans);
            Assert.Empty(g["LV2/Z2"].Plans);
            Assert.Equal(new[] { "LV3/Z2" }, g["LV3/Z2"].Plans);
            Assert.Empty(g["LV3/Z2"].Sections);
        }

        [Fact]
        public void GroupChamberViews_bare_key_does_not_swallow_zoned_views()
        {
            var views = VIEWS.Concat(new[] { ("LV1/SIDE D", "section") });
            var g = SS.GroupChamberViews(views);
            Assert.Equal(new[] { "LV1/SIDE D" }, SectionNames(g["LV1"]));
            Assert.Empty(g["LV1"].Plans);
            Assert.Equal(new[] { "LV1/Z1" }, g["LV1/Z1"].Plans);
        }

        [Fact]
        public void GroupChamberViews_plain_plans_stay_out_without_known_marks()
        {
            var g = SS.GroupChamberViews(VIEWS);
            Assert.False(g.ContainsKey("Level 1"));
            Assert.False(g.ContainsKey("LV3/Z2"));
            Assert.DoesNotContain("Section 29", g.Values.SelectMany(grp => grp.Sections.Select(s => s.name)));
        }

        [Fact]
        public void GroupChamberViews_ordered_and_label()
        {
            var g = SS.GroupChamberViews(VIEWS);
            Assert.Equal(new[] { "LV1/Z1", "LV1/Z1 SIDE A", "LV1/Z1 SIDE B", "LV1/Z1 SIDE C" },
                         SS.OrderedViews(g["LV1/Z1"]));
            Assert.Equal(new[] { "LV2/Z2 SIDE A" }, SS.OrderedViews(g["LV2/Z2"]));
            Assert.Equal("LV1/Z1   (plan LV1/Z1 + 3 sections)", SS.GroupLabel("LV1/Z1", g["LV1/Z1"]));
            Assert.Equal("LV2/Z2   (no plan + 1 section)", SS.GroupLabel("LV2/Z2", g["LV2/Z2"]));
        }

        // ------------------------------------------------------------------
        // class ParseScale
        // ------------------------------------------------------------------

        [Fact]
        public void ParseScale_forms()
        {
            foreach (string text in new[] { "1:20", "1 : 20", "1/20", "20", " 20 ", ":20" })
                Assert.Equal(20L, SS.ParseScale(text));
            Assert.Equal("1:50", SS.ScaleText(50L));
        }

        [Fact]
        public void ParseScale_rejects()
        {
            foreach (string bad in new[] { null, "", "0", "-5", "2:20", "abc", "1:0", "1:2.5" })
                Assert.Null(SS.ParseScale(bad));
        }

        // ------------------------------------------------------------------
        // class SheetSettings
        // ------------------------------------------------------------------

        [Fact]
        public void SheetSettings_defaults()
        {
            JObj s = SS.SheetSettings(new JObj());
            Assert.Equal(20L, s["scale"]);
            Assert.Equal(15.0, s["gap"]);
            Assert.Equal(20.0, s["left"]);
            Assert.Equal(20.0, s["top"]);
            Assert.Equal(12.0, s["label"]);
            Assert.Equal("", s["plan_template"]);
            Assert.Equal("", s["section_template"]);
            Assert.Equal(20L, SS.SheetSettings(null)["scale"]);
        }

        [Fact]
        public void SheetSettings_templates_remembered()
        {
            JObj s = SS.SheetSettings(new JObj
            {
                { SS.SETTINGS_SHEET_PLAN_TEMPLATE, "CHAMBER PLAN" },
                { SS.SETTINGS_SHEET_SECTION_TEMPLATE, null },
            });
            Assert.Equal("CHAMBER PLAN", s["plan_template"]);
            Assert.Equal("", s["section_template"]);
        }

        [Fact]
        public void SheetSettings_template_choice()
        {
            Assert.Equal("", SS.TemplateChoice(null));
            Assert.Equal("", SS.TemplateChoice(""));
            Assert.Equal("", SS.TemplateChoice(SS.LEAVE_TEMPLATE));
            Assert.Equal("", SS.TemplateChoice(SS.DEFAULT_VIEWPORT));
            Assert.Equal("", SS.SheetSettings(new JObj())["viewport_type"]);
            Assert.Equal("No Title",
                         SS.SheetSettings(new JObj { { SS.SETTINGS_SHEET_VIEWPORT_TYPE, "No Title" } })["viewport_type"]);
            Assert.Equal("CHAMBER PLAN", SS.TemplateChoice("  CHAMBER PLAN "));
        }

        [Fact]
        public void SheetSettings_remembered_and_broken()
        {
            JObj s = SS.SheetSettings(new JObj
            {
                { SS.SETTINGS_SHEET_SCALE, 50L },
                { SS.SETTINGS_SHEET_GAP, "10" },
                { SS.SETTINGS_SHEET_LEFT, null },
                { SS.SETTINGS_SHEET_TOP, -3L },
                { SS.SETTINGS_SHEET_LABEL, "x" },
            });
            Assert.Equal(50L, s["scale"]);
            Assert.Equal(10.0, s["gap"]);
            Assert.Equal(20.0, s["left"]);
            Assert.Equal(20.0, s["top"]);
            Assert.Equal(12.0, s["label"]);
            Assert.Equal(25L, SS.SheetSettings(new JObj { { SS.SETTINGS_SHEET_SCALE, "1:25" } })["scale"]);
        }

        // ------------------------------------------------------------------
        // class NaturalKey
        // ------------------------------------------------------------------

        [Fact]
        public void NaturalKey_orders_numbers_numerically()
        {
            var keys = new[] { "LV10", "LV2", "LV1", "MH-3", "LV1A", "lv11" };
            Assert.Equal(new[] { "LV1", "LV1A", "LV2", "LV10", "lv11", "MH-3" },
                         Py.Sorted(keys, k => SS.NaturalKey(k)));
            Assert.Empty(SS.NaturalKey(null));
        }

        [Fact]
        public void NaturalKey_filter_labels()
        {
            var labels = new[] { "LV1   (plan + 3 sections)", "LV10   (no plan + 1 section)" };
            Assert.Equal(new[] { 0, 1 }, SS.FilterLabels(labels, ""));
            Assert.Equal(new[] { 1 }, SS.FilterLabels(labels, "no plan"));
            Assert.Equal(new[] { 0, 1 }, SS.FilterLabels(labels, "lv1 "));
        }

        // ------------------------------------------------------------------
        // class Layout
        // ------------------------------------------------------------------

        [Fact]
        public void Layout_single_row()
        {
            var rows = new[] { new Size[] { (100, 80), (60, 80), (60, 80) } };
            var r = SS.Layout(rows, 600, 400, 20, 20, 10, 10, 12);
            Assert.Equal(0, r.below);
            Assert.Single(r.centres);
            Assert.Equal(new[] { (70.0, 340.0), (160.0, 340.0), (230.0, 340.0) }, r.centres[0]);
        }

        [Fact]
        public void Layout_next_chamber_below()
        {
            var rows = new[] { new Size[] { (100, 80), (60, 50) }, new Size[] { (100, 80) } };
            var r = SS.Layout(rows, 600, 400, 20, 20, 10, 10, 12);
            // second row top = 380 - (80 + 12 + 10) = 278
            Assert.Equal(new[] { (70.0, 238.0) }, r.centres[1]);
            Assert.Equal(0, r.below);
        }

        [Fact]
        public void Layout_wraps_inside_a_row()
        {
            var rows = new[] { new Size[] { (300, 80), (300, 80), (100, 80) } };
            var r = SS.Layout(rows, 500, 400, 20, 20, 10, 10, 12);
            Assert.Equal(3, r.centres[0].Count);
            Assert.Equal((170.0, 340.0), r.centres[0][0]);
            Assert.Equal((170.0, 238.0), r.centres[0][1]);     // wrapped to a new line
            Assert.Equal((380.0, 238.0), r.centres[0][2]);
            Assert.Equal(0, r.below);
        }

        [Fact]
        public void Layout_first_view_never_wraps_even_if_too_wide()
        {
            var r = SS.Layout(new[] { new Size[] { (900, 80) } }, 500, 400, 20, 20, 10, 10, 12);
            Assert.Single(r.centres);
            Assert.Equal(new[] { (470.0, 340.0) }, r.centres[0]);
        }

        [Fact]
        public void Layout_counts_views_below_the_sheet()
        {
            var rows = new[] { new Size[] { (100, 200) }, new Size[] { (100, 200) }, new Size[] { (100, 200) } };
            var r = SS.Layout(rows, 600, 400, 20, 20, 10, 10, 12);
            Assert.Equal(2, r.below);
            Assert.Equal(3, r.centres.Count);
        }

        [Fact]
        public void Layout_empty()
        {
            var none = SS.Layout(new Size[0][], 600, 400, 20, 20, 10, 10, 12);
            Assert.Empty(none.centres);
            Assert.Equal(0, none.below);
            var blank = SS.Layout(new[] { new Size[0] }, 600, 400, 20, 20, 10, 10, 12);
            Assert.Single(blank.centres);
            Assert.Empty(blank.centres[0]);
            Assert.Equal(0, blank.below);
        }

        // ------------------------------------------------------------------
        // added: differential check, expected value printed by the Python
        // original (json.dumps of group_chamber_views)
        // ------------------------------------------------------------------

        [Fact]
        public void Diff_group_chamber_views()
        {
            var views = new List<(string name, string kind)>
            {
                ("LV1/Z1 SIDE B", "section"), ("Plan lv1/z1", "plan"), ("LV1 SIDE A", "section"),
                ("Level 1", "plan"), ("LV1/Z1 SIDE A_2", "section"), ("LV1/Z10", "plan"), ("x", "section"),
            };
            var groups = SS.GroupChamberViews(views, new[] { "LV1/Z1", "LV1/Z10" });
            var parts = groups.Select(kv => Py.Fmt("{0}: plans {1} sections {2}", kv.Key,
                                                   string.Join("|", kv.Value.Plans),
                                                   string.Join("|", kv.Value.Sections.Select(t => t.letter + "=" + t.name))));
            Assert.Equal(new[]
            {
                "LV1/Z1: plans Plan lv1/z1 sections A=LV1/Z1 SIDE A_2|B=LV1/Z1 SIDE B",
                "LV1: plans  sections A=LV1 SIDE A",
                "LV1/Z10: plans LV1/Z10 sections ",
            }, parts);
        }
    }
}
