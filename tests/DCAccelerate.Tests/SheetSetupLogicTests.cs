using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;
using SS = DCAccelerate.Lib.SheetSetup;
using SL = DCAccelerate.Lib.SheetSetupLogic;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The pure parts of the Sheet Setup script (no Python tests exist for
    /// it): expected values come from running the script's own functions
    /// (extracted by AST) under IronPython 2.7 and CPython.
    /// </summary>
    public class SheetSetupLogicTests
    {
        [Theory]
        [InlineData("12", 12.0)]
        [InlineData(" 12.5 ", 12.5)]
        [InlineData("12,5", 12.5)]
        [InlineData("12 mm", 12.0)]
        [InlineData("12MM", 12.0)]
        [InlineData("0", 0.0)]
        [InlineData("1e2", 100.0)]
        [InlineData("3 mm ", 3.0)]
        [InlineData(".5", 0.5)]
        [InlineData("5.", 5.0)]
        [InlineData("+7", 7.0)]
        public void Mm0_accepts(string text, double expected)
        {
            Assert.Equal(expected, SL.Mm0(text));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("mm")]
        [InlineData("")]
        [InlineData("  ")]
        [InlineData("-1")]
        [InlineData("nan")]
        [InlineData("inf")]
        [InlineData("abc")]
        [InlineData("1.5.2")]
        public void Mm0_refuses(string text)
        {
            Assert.Null(SL.Mm0(text));
        }

        [Fact]
        public void Sheet_label_trims_dashes_and_spaces()
        {
            Assert.Equal("?", SL.SheetLabel("", "?"));
            Assert.Equal("A-101 - Chambers", SL.SheetLabel("A-101", "Chambers"));
            Assert.Equal("X1 - - Plan", SL.SheetLabel("X1", "- Plan -"));
        }

        [Fact]
        public void Rows_label_what_is_already_placed()
        {
            var views = new List<(string, string)>
            {
                ("Plan LV1/Z1", "plan"), ("LV1/Z1 SIDE A", "section"), ("LV1/Z1 SIDE B", "section"),
                ("LV2 SIDE A", "section"), ("LV10", "plan"), ("LV10 SIDE A", "section"),
                ("LV3 SIDE B", "section"), ("Level 1", "plan"),
            };
            var sheetOf = new Dictionary<string, string>
            {
                { "Plan LV1/Z1", "S-02" }, { "LV1/Z1 SIDE A", "S-01" }, { "LV2 SIDE A", "" },
                { "LV10", "S-05" }, { "LV10 SIDE A", "" }, { "LV3 SIDE B", "S-01" }, { "LV1/Z1 SIDE B", "S-01" },
            };
            var groups = SS.GroupChamberViews(views, new[] { "LV1/Z1", "LV2", "LV10", "LV3" });
            var rows = Py.Sorted(groups.Keys, k => SS.NaturalKey(k))
                .Select(k => SL.BuildRow(k, groups[k], n => sheetOf[n])).ToList();
            Assert.Equal(new[] { "LV1/Z1", "LV2", "LV3", "LV10" }, rows.Select(r => r.Key));
            Assert.Equal(new[]
            {
                "LV1/Z1   (plan Plan LV1/Z1 + 2 sections)   - all on sheet S-01, S-02",
                "LV2   (no plan + 1 section)",
                "LV3   (no plan + 1 section)   - all on sheet S-01",
                "LV10   (plan LV10 + 1 section)   - 1 already on a sheet",
            }, rows.Select(r => r.Label));
            Assert.Equal(new[] { 0, 1, 0, 1 }, rows.Select(r => r.Free));
        }

        private static JObj Remembered()
        {
            return SS.SheetSettings(new JObj
            {
                { SS.SETTINGS_SHEET_SCALE, "1:50" },
                { SS.SETTINGS_SHEET_GAP, 10.0 },
                { SS.SETTINGS_SHEET_PLAN_TEMPLATE, "Chamber plan" },
            });
        }

        [Fact]
        public void Headless_options_keep_known_keys_and_report_missing()
        {
            var res = SL.HeadlessOptions(Remembered(), new[] { "LV2", "LV9", "LV1" }, null,
                                         new List<string> { "LV1", "LV2" });
            Assert.Equal(new[] { "LV2", "LV1" }, res.opt.Keys);
            Assert.Equal(new[] { "LV9" }, res.missing);
            Assert.Equal(50L, res.opt.Scale);
            Assert.Equal(10.0, res.opt.Gap);
            Assert.Equal(SS.DEFAULT_LEFT_MM, res.opt.Left);
            Assert.Equal(SS.DEFAULT_TOP_MM, res.opt.Top);
            Assert.Equal(SS.DEFAULT_LABEL_MM, res.opt.Label);
            Assert.Equal("Chamber plan", res.opt.PlanTemplate);
            Assert.Equal("", res.opt.SectionTemplate);
            Assert.Equal("", res.opt.ViewportType);
        }

        [Fact]
        public void Headless_scale_wins_over_the_remembered_one()
        {
            Assert.Equal(25L, SL.HeadlessOptions(Remembered(), new[] { "LV1" }, 25L, new[] { "LV1" }).opt.Scale);
            Assert.Equal(100L, SL.HeadlessOptions(Remembered(), new[] { "LV1" }, 100, new[] { "LV1" }).opt.Scale);
            // 0 is falsy: the remembered scale
            Assert.Equal(50L, SL.HeadlessOptions(Remembered(), new[] { "LV1" }, 0L, new[] { "LV1" }).opt.Scale);
            Assert.Throws<ValueError>(() => SL.ScaleValue("20"));
        }

        [Fact]
        public void Nothing_to_place_message()
        {
            Assert.Equal("Sheet C-01 - Chambers: none of the chambers LV1, LV2 has a plan or section view yet - nothing to place.",
                         SL.NothingToPlaceMessage("C-01 - Chambers", new[] { "LV1", "LV2" }));
        }

        [Fact]
        public void Options_round_trip_through_the_settings()
        {
            var opt = new SL.Options
            {
                Keys = new List<string> { "LV1" }, Scale = 25, Gap = 7.5, Left = 0.0, Top = 30.0, Label = 9.0,
                PlanTemplate = "P", SectionTemplate = "", ViewportType = "Title w Line",
            };
            var settings = new JObj { { "other", 1L } };
            SL.StoreOptions(settings, opt);
            Assert.Equal(25L, settings[SS.SETTINGS_SHEET_SCALE]);
            JObj back = SS.SheetSettings(Json.Parse(Json.Dumps(settings)) as JObj);
            Assert.Equal(25L, back["scale"]);
            Assert.Equal(7.5, back["gap"]);
            Assert.Equal(0.0, back["left"]);
            Assert.Equal(30.0, back["top"]);
            Assert.Equal(9.0, back["label"]);
            Assert.Equal("P", back["plan_template"]);
            Assert.Equal("", back["section_template"]);
            Assert.Equal("Title w Line", back["viewport_type"]);
        }

        [Fact]
        public void Report_header_lines()
        {
            var opt = new SL.Options
            {
                Keys = new List<string> { "LV1", "LV2" }, Scale = 20, Gap = 15.0, Left = 20.0, Top = 12.5, Label = 12.0,
                PlanTemplate = "", SectionTemplate = "Sec", ViewportType = "",
            };
            List<string> lines = SL.ReportHeader("A1 - Sheet", opt, 5, 2, 3, 841.0 / 304.8, 594.0 / 304.8);
            Assert.Equal("**Sheet:** A1 - Sheet  |  **Scale:** 1:20  |  **Chambers:** 2  |  **Views placed:** 5  |  **Skipped:** 2",
                         lines[0]);
            Assert.Equal("**Gap:** 15 mm  |  **Left / top margin:** 20 / 12.5 mm  |  **Title room:** 12 mm  |  **Sheet:** 841 x 594 mm",
                         lines[1]);
            Assert.Equal("**Plan template:** (left as is)  |  **Section template:** Sec  |  **Templates applied:** 3  |  **Viewport type:** (Revit default)",
                         lines[2]);
            Assert.Equal("placed at 120, 455 mm", SL.PlacedNote(120.2 / 304.8, 454.6 / 304.8));
        }
    }
}
