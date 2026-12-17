using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// ProjectDataUi (lib/pymep_project_data_ui.py). Expected values come from
    /// the Python original run under IronPython 2.7 with a stubbed pyrevit and
    /// fake window objects (PickListWindow._visible_indexes,
    /// ProjectDataWindow._merge_auto / _refresh called on them).
    /// </summary>
    public class ProjectDataUiTests
    {
        private static readonly List<(string group, string label, object payload)> Items =
            new List<(string group, string label, object payload)>
            {
                ("Floor Plan", "Arch L1", 1), ("3D", "Iso", 2), (null, "plain", 3),
                ("Floor Plan", "MEP L2", 4), ("Section", "Long Sect", 5), ("3D", "iso Coord", 6),
            };

        [Fact]
        public void GroupEntries_count_each_group_sorted()
        {
            Assert.Equal(new[] { "(all groups) (6)", "3D (2)", "Floor Plan (2)", "Section (1)" },
                         ProjectDataUi.GroupEntries(Items));
            Assert.Equal(new[] { "3D", "Floor Plan", "Section" }, ProjectDataUi.Groups(Items));
            Assert.Empty(ProjectDataUi.Groups(new List<(string, string, object)> { (null, "a", 1), ("", "b", 2) }));
        }

        [Fact]
        public void GroupOfEntry_drops_the_count()
        {
            Assert.Equal("Floor Plan", ProjectDataUi.GroupOfEntry("Floor Plan (2)"));
            Assert.Equal("A (x)", ProjectDataUi.GroupOfEntry("A (x) (3)"));
        }

        [Theory]
        [InlineData(0, "", new[] { 0, 1, 2, 3, 4, 5 })]
        [InlineData(0, "  ISO ", new[] { 1, 5 })]
        [InlineData(1, "", new[] { 1, 5 })]
        [InlineData(3, "l", new[] { 4 })]
        [InlineData(2, "zz", new int[0])]
        [InlineData(-1, "a", new[] { 0, 2 })]
        public void VisibleIndexes_filter_by_group_and_search(int comboIndex, string search, int[] expected)
        {
            List<string> entries = ProjectDataUi.GroupEntries(Items);
            // _current_group: index <= 0 is "all"
            string group = comboIndex <= 0 ? null : ProjectDataUi.GroupOfEntry(entries[comboIndex]);
            Assert.Equal(expected, ProjectDataUi.VisibleIndexes(Items, group, search));
        }

        [Fact]
        public void Ticks_and_counts()
        {
            Assert.Equal("2 of 3 ticked", ProjectDataUi.TickedText(new[] { true, false, true }));
            Assert.Equal(new[] { true, true, true, true, true, true }, ProjectDataUi.InitialTicks(Items, null));
            Assert.Equal(new[] { false, true, false, false, false, false },
                         ProjectDataUi.InitialTicks(Items, new[] { "Iso", "nope" }));
            Assert.Equal("0 of 4 redirected", ProjectDataUi.RedirectedText(0, 4));
            Assert.True(ProjectDataUi.MapRowVisible("Show New", " new"));
            Assert.False(ProjectDataUi.MapRowVisible("Show New", "old"));
            Assert.True(ProjectDataUi.MapRowVisible("x", "  "));
        }

        [Fact]
        public void PickOrder_sorts_by_group_then_label()
        {
            var its = new List<(string, string, object)>
            {
                (null, "b", 1), ("Model", "Zed", 2), ("Drafting", "beta", 3), (null, "B", 4), ("Drafting", "Alpha", 5),
            };
            Assert.Equal(new[] { "B", "b", "Alpha", "beta", "Zed" },
                         ProjectDataUi.PickOrder(its).Select(i => i.label));
            Assert.Equal("Select line patterns", ProjectDataUi.DefaultPickTitle("Line Patterns"));
        }

        private static readonly List<(string, string, object)> Tpl = new List<(string, string, object)>
        {
            ("3D", "T1", "t1"), ("3D", "T2", "t2"), ("Floor Plan", "T3", "t3"),
        };

        private static readonly List<(string, string, object)> Flt = new List<(string, string, object)>
        {
            (null, "A", "a"), (null, "B", "b"), (null, "C", "c"), (null, "D", "d"),
        };

        private static readonly Dictionary<string, List<string>> Refs = new Dictionary<string, List<string>>
        {
            { "T1", new List<string> { "B", "A" } }, { "T2", new List<string> { "C", "X" } }, { "T3", new List<string>() },
        };

        [Theory]
        [InlineData(new[] { 0, 1, 2 }, new[] { "A", "B", "C" }, "all 3 selected", "3 used by the picked templates (auto)")]
        [InlineData(new[] { 1 }, new[] { "C" }, "1 of 3 selected", "1 used by the picked templates (auto)")]
        [InlineData(new[] { 2 }, new string[0], "1 of 3 selected", "0 used by the picked templates (auto)")]
        [InlineData(new int[0], new string[0], "0 of 3 selected", "0 used by the picked templates (auto)")]
        public void AutoPick_takes_exactly_the_referenced_filters(int[] picked, string[] expected, string tplCount,
                                                                   string fltCount)
        {
            var src = picked.Select(i => Tpl[i]).ToList();
            var dst = ProjectDataUi.AutoPick(src, Refs, Flt);
            Assert.Equal(expected, dst.Select(i => i.label));
            Assert.Equal(tplCount, ProjectDataUi.CountLabel(src.Count, Tpl.Count, false));
            Assert.Equal(fltCount, ProjectDataUi.CountLabel(dst.Count, Flt.Count, true));
        }

        [Theory]
        [InlineData(0, 0, "none available")]
        [InlineData(3, 3, "all 3 selected")]
        [InlineData(1, 4, "1 of 4 selected")]
        [InlineData(0, 5, "0 of 5 selected")]
        public void CountLabel_without_auto(int n, int m, string expected)
        {
            Assert.Equal(expected, ProjectDataUi.CountLabel(n, m, false));
        }

        [Theory]
        [InlineData(3, 3, null)]
        [InlineData(15, 15, null)]
        [InlineData(16, 15, "... and 1 more - the full list is in the pyMEP report.")]
        [InlineData(40, 15, "... and 25 more - the full list is in the pyMEP report.")]
        public void NoticeLines_show_fifteen(int count, int shown, string more)
        {
            var notices = Enumerable.Range(0, count).Select(i => "n" + i).ToList();
            var (lines, moreText) = ProjectDataUi.NoticeLines(notices);
            Assert.Equal(shown, lines.Count);
            Assert.Equal("\u2022 n" + (shown - 1), lines[lines.Count - 1]);
            Assert.Equal(more, moreText);
            Assert.Equal("Missing for a clean import (" + count + ")",
                         ProjectDataUi.NoticesHeader("Missing for a clean import", count));
        }

        [Fact]
        public void DialogResult_picked_only_for_sections_that_are_on()
        {
            var r = new ProjectDataUi.DialogResult();
            r.Sections["a"] = new ProjectDataUi.SectionResult { On = true, Picked = new List<object> { 1, 2 } };
            r.Sections["b"] = new ProjectDataUi.SectionResult { On = false, Picked = new List<object> { 3 } };
            Assert.Equal(new object[] { 1, 2 }, r.Picked("a"));
            Assert.Empty(r.Picked("b"));
            Assert.Empty(r.Picked("missing"));
            Assert.True(r.IsOn("a"));
            Assert.False(r.IsOn("b"));
            Assert.False(r.IsOn("missing"));
        }
    }
}
