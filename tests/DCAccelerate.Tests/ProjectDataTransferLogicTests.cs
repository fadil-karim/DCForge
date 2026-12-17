using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// ExportProjectDataLogic / ImportProjectDataLogic: the pure parts of the
    /// two Project Data Transfer scripts. Expected values come from the
    /// scripts' own code run under IronPython 2.7.
    /// </summary>
    public class ProjectDataTransferLogicTests
    {
        private static JObj Obj(string json) { return Json.ParseObj(json); }

        private static List<JObj> Objs(string json)
        {
            return ((JArr)Json.Parse(json)).Cast<JObj>().ToList();
        }

        // ---------------------------------------------------------- export

        [Theory]
        [InlineData("L1", 0.0, "L1  (0.000 m)")]
        [InlineData("Level 2", 13.123359580052492, "Level 2  (4.000 m)")]
        [InlineData("B", -9.84251968503937, "B  (-3.000 m)")]
        [InlineData("Roof", 41.5, "Roof  (12.649 m)")]
        // IronPython 2.7.12 rounds {:.3f} at 15 significant digits, ties away from zero
        [InlineData("L1", 0.0049212598425196855, "L1  (0.002 m)")]
        [InlineData("L1", 1.6404199475065617, "L1  (0.500 m)")]
        [InlineData("L1", -0.0016404199475065617, "L1  (-0.001 m)")]
        public void LevelLabel(string name, double ft, string expected)
        {
            Assert.Equal(expected, ExportProjectDataLogic.LevelLabel(name, ft));
        }

        private static readonly string ExportData =
            "{\"filters\": [{\"name\": \"A\"}, {\"name\": \"B\"}]," +
            " \"view_templates\": [{\"name\": \"T1\", \"filters\": [{\"name\": \"A\"}, {\"name\": \"Z\"}, {\"name\": \"\"}]}," +
            " {\"name\": \"T2\", \"filters\": null}," +
            " {\"name\": \"T3\", \"filters\": [{\"name\": \"M\"}, {\"name\": \"Z\"}, {\"name\": \"B\"}]}]," +
            " \"levels\": [1, 2, 3], \"fill_patterns\": [], \"line_patterns\": [1], \"line_styles\": [1, 2]}";

        [Fact]
        public void MissingRefs_and_their_messages()
        {
            JObj data = Obj(ExportData);
            List<string> missing = ExportProjectDataLogic.MissingRefs(data);
            Assert.Equal(new[] { "M", "Z" }, missing);
            Assert.Equal("! **2** filter(s) referenced by the exported templates are NOT in this file - the import " +
                         "will flag every one. Re-export with the auto tick ON (or Tick EVERYTHING) to include them: M, Z",
                         ExportProjectDataLogic.MissingRefsLog(missing));
            var twelve = Enumerable.Range(1, 12).Reverse().Select(i => "f" + i.ToString("00")).ToList();
            Assert.Equal("! **12** filter(s) referenced by the exported templates are NOT in this file - the import " +
                         "will flag every one. Re-export with the auto tick ON (or Tick EVERYTHING) to include them: " +
                         "f01, f02, f03, f04, f05, f06, f07, f08, f09, f10 ...",
                         ExportProjectDataLogic.MissingRefsLog(twelve));
            Assert.Equal("Exported 3 template(s), 2 filter(s), 3 level(s), 0 fill pattern(s), 1 line pattern(s), " +
                         "2 line style(s) (1,234,567 bytes) to:\nC:\\x\\p.json\n\nWARNING: 2 filter(s) the templates " +
                         "use are NOT in this file - the import will flag them. Re-export with the auto tick ON to " +
                         "include them.",
                         ExportProjectDataLogic.DoneMessage(data, 1234567, "C:\\x\\p.json", 2));
            Assert.Equal("Exported 3 template(s), 2 filter(s), 3 level(s), 0 fill pattern(s), 1 line pattern(s), " +
                         "2 line style(s) (999 bytes) to:\nC:\\x\\p.json",
                         ExportProjectDataLogic.DoneMessage(data, 999, "C:\\x\\p.json", 0));
            Assert.Equal("Written: **C:\\p.json** (**1,234,567** bytes)",
                         ExportProjectDataLogic.WrittenLine("C:\\p.json", 1234567));
        }

        private static readonly List<JObj> Results = Objs(
            "[{\"item\": \"A\", \"kind\": \"filter\", \"status\": \"exported\", \"reason\": \"\"}," +
            " {\"item\": \"T1\", \"kind\": \"template\", \"status\": \"degraded\", \"reason\": \"x; y\"}," +
            " {\"item\": \"Sel\", \"kind\": \"filter\", \"status\": \"skipped\", \"reason\": \"selection filter\"}," +
            " {\"item\": \"L1\", \"kind\": \"level\", \"status\": \"exported\", \"reason\": null}]");

        [Fact]
        public void Summary_counts_and_finish()
        {
            Assert.Equal(new[]
            {
                "#### Summary", "| item | kind | status | notes |", "|---|---|---|---|",
                "| A | filter | **exported** | - |", "| T1 | template | **degraded** | x; y |",
                "| Sel | filter | **skipped** | selection filter |", "| L1 | level | **exported** | - |",
            }, ExportProjectDataLogic.SummaryLines(Results));
            Assert.Equal("- degraded: **1**, exported: **2**, skipped: **1**", ExportProjectDataLogic.CountsLine(Results));
            Assert.Equal("Import finished:\n  degraded: 1\n  exported: 2\n  skipped: 1\n\nDetails are in the pyMEP report.",
                         ImportProjectDataLogic.FinishMessage(Results));
        }

        // ---------------------------------------------------------- import

        [Fact]
        public void FileLine_shows_question_marks_for_blanks()
        {
            JObj d = Obj("{\"revit_version\": \"2024\", \"exported\": \"2025-01-02T03:04:05\", \"pymep_version\": \"\"}");
            Assert.Equal("File: **C:\\p.json** (exported from Revit 2024 on 2025-01-02T03:04:05, pyMEP ?)",
                         ImportProjectDataLogic.FileLine("C:\\p.json", d));
        }

        private static readonly List<JObj> FileTemplates = Objs(
            "[{\"name\": \"T1\", \"view_family\": \"FloorPlan\", \"filters\": [{\"name\": \"A\"}, {\"name\": \"Q\"}], \"phase_filter\": \"Show New\"}," +
            " {\"name\": \"\", \"view_family\": \"ThreeD\", \"phase_filter\": \"Show All\"}," +
            " {\"name\": \"T3\", \"view_family\": null, \"filters\": [{\"name\": \"B\"}], \"phase_filter\": \"Show New\"}]");

        private static readonly List<JObj> FileFilters = Objs(
            "[{\"name\": \"A\"}, {\"name\": \"B\"}, {\"name\": \"C\"}, {\"name\": \"B\", \"dup\": 1}]");

        private static readonly List<JObj> FileLevels = Objs(
            "[{\"name\": \"L1\", \"elevation_ft\": 10}, {\"name\": null, \"elevation_ft\": null}," +
            " {\"name\": \"L3\", \"elevation_ft\": \"2.5\"}]");

        private static readonly List<JObj> FileFills = Objs(
            "[{\"name\": \"Hatch\", \"target\": \"Model\"}, {\"name\": \"Dots\"}, {\"target\": \"Drafting\"}]");

        [Fact]
        public void Sections_labels_from_the_file()
        {
            var secs = ImportProjectDataLogic.Sections(FileTemplates, FileFilters, FileLevels, FileFills,
                                                       new List<JObj>(), new List<JObj>());
            Assert.Equal(new[] { "templates", "filters", "levels", "fill_patterns", "line_patterns", "line_styles" },
                         secs.Select(s => s.Key));
            Assert.Equal(new[] { ("Floor Plan", "T1"), ("3D", "?"), ("Other", "T3") },
                         secs[0].Items.Select(i => (i.group, i.label)));
            Assert.Equal(new[] { "L1  (3.048 m)", "?  (0.000 m)", "L3  (0.762 m)" }, secs[2].Items.Select(i => i.label));
            Assert.Equal(new[] { ("Model", "Hatch (Model)"), ("Drafting", "Dots (?)"), ("Drafting", "? (Drafting)") },
                         secs[3].Items.Select(i => (i.group, i.label)));
            Assert.Null(secs[1].Items[0].group);
            Assert.Same(FileFilters[1], secs[1].Items[1].payload);
        }

        [Fact]
        public void Preflight_lines_and_notices()
        {
            var needs = Objs("[{\"kind\": \"level\", \"name\": \"L9\", \"needed_by\": [\"a\", \"b\"], \"get\": \"export it\"}," +
                             " {\"kind\": \"parameter\", \"name\": \"P\", \"needed_by\": [\"n0\",\"n1\",\"n2\",\"n3\",\"n4\",\"n5\",\"n6\",\"n7\",\"n8\"], \"get\": \"bind it\"}]");
            var issues = new List<(string, string, string)> { ("template", "T1", "clash"), ("filter", "F", "bad") };
            Assert.Equal(new[]
            {
                "#### What this transfer still needs (2)", "| needed | kind | needed by | how to get it |", "|---|---|---|---|",
                "| **L9** | level | a, b | export it |",
                "| **P** | parameter | n0, n1, n2, n3, n4, n5 ... +3 more | bind it |",
                "#### Also flagged", "- template 'T1': clash", "- filter 'F': bad",
            }, ImportProjectDataLogic.PreflightLines(needs, issues));
            Assert.Equal(new[]
            {
                "level 'L9' - 2 item(s) need it", "parameter 'P' - 9 item(s) need it",
                "template 'T1': clash", "filter 'F': bad",
            }, ImportProjectDataLogic.Notices(needs, issues));
            Assert.Empty(ImportProjectDataLogic.PreflightLines(new List<JObj>(), new List<(string, string, string)>()));
        }

        [Fact]
        public void WantFilters_MapRows_and_mapping()
        {
            var pickedTemplates = new List<object> { FileTemplates[0], FileTemplates[2] };
            var want = ImportProjectDataLogic.WantFilters(FileFilters, new List<object> { FileFilters[2] }, pickedTemplates);
            Assert.Equal(new[] { "A", "B", "C" }, want.SortedNames());
            Assert.Same(FileFilters[3], want["B"]);      // the last same-name filter in the file wins

            var rows = ImportProjectDataLogic.MapRows(
                FileLevels.Cast<object>(), want, FileFills.Cast<object>(),
                Objs("[{\"name\": \"Dash\"}, {\"name\": \"Dot\"}]").Cast<object>(),
                new List<object> { FileTemplates[0], FileTemplates[2], FileTemplates[1] },
                new HashSet<string> { "L1", "Level 0" }, new HashSet<string> { "C", "Zed", "B2" },
                new HashSet<string> { "Show All", "Complete" }, new HashSet<string> { "Dash" },
                new HashSet<string> { "Hatch", "Cross" });
            Assert.Equal(new[]
            {
                "levels|Levels|L3|L1,Level 0", "filters|Filters|A|B2,C,Zed", "filters|Filters|B|B2,C,Zed",
                "fill_patterns|Fill patterns|Dots|Cross,Hatch", "line_patterns|Line patterns|Dot|Dash",
                "phase_filters|Phase filters|Show New|Complete,Show All",
            }, rows.Select(r => r.kind + "|" + r.header + "|" + r.name + "|" + string.Join(",", r.candidates)));

            var mapping = Obj("{\"filters\": {\"B\": \"B2\", \"A\": \"A\"}, \"levels\": {\"L3\": \"Level 0\"}}");
            Assert.Equal(new[]
            {
                "- map filters 'A' -> 'A'", "- map filters 'B' -> 'B2'", "- map levels 'L3' -> 'Level 0'",
            }, ImportProjectDataLogic.MappingLines(mapping));
            var mapped = ImportProjectDataLogic.TakeMappedFilters(want, mapping);
            Assert.Single(mapped);
            Assert.Equal("{\"item\": \"B\", \"kind\": \"filter\", \"status\": \"mapped\", \"reason\": \"references redirect to 'B2'\"}",
                         Json.Dumps(mapped[0]));
            Assert.Equal(new[] { "A", "C" }, want.SortedNames());
        }

        [Fact]
        public void Entries_need_dicts()
        {
            Assert.Empty(ImportProjectDataLogic.Entries(null));
            Assert.Equal(2, ImportProjectDataLogic.Entries(Json.Parse("[{}, {}]")).Count);
            Assert.Throws<System.InvalidOperationException>(() => ImportProjectDataLogic.Entries(Json.Parse("[1]")));
        }

        // ------------------------------------------- id rule element references

        [Fact]
        public void ElementRef_carries_the_family_only_for_a_type()
        {
            Assert.Equal("{\"category\": \"OST_Levels\", \"name\": \"Level 1\"}",
                         Json.Dumps(VtSerialize.ElementRefOf("OST_Levels", "Level 1", null)));
            Assert.Equal("{\"category\": \"OST_LightingFixtures\", \"family\": \"Downlight\", \"name\": \"600x600\"}",
                         Json.Dumps(VtSerialize.ElementRefOf("OST_LightingFixtures", "600x600", "Downlight"), sortKeys: true));
            Assert.Equal("{\"category\": null, \"name\": \"New Construction\"}",
                         Json.Dumps(VtSerialize.ElementRefOf(null, "New Construction", null)));
        }

        [Fact]
        public void ElementRef_matches_what_it_was_written_from()
        {
            JObj level = VtSerialize.ElementRefOf("OST_Levels", "Level 1", null);
            Assert.True(VtDeserialize.ElementRefMatches(level, "OST_Levels", "Level 1", null));
            Assert.False(VtDeserialize.ElementRefMatches(level, "OST_Levels", "Level 2", null));
            Assert.False(VtDeserialize.ElementRefMatches(level, "OST_Views", "Level 1", null));
            // a type of that name is not the instance the reference names
            Assert.False(VtDeserialize.ElementRefMatches(level, "OST_Levels", "Level 1", "Level"));

            JObj phase = VtSerialize.ElementRefOf(null, "New Construction", null);
            Assert.True(VtDeserialize.ElementRefMatches(phase, null, "New Construction", null));
            Assert.False(VtDeserialize.ElementRefMatches(phase, "OST_Views", "New Construction", null));
        }

        [Fact]
        public void ElementRef_to_a_type_needs_its_family()
        {
            JObj type = VtSerialize.ElementRefOf("OST_LightingFixtures", "600x600", "Downlight");
            Assert.True(VtDeserialize.ElementRefMatches(type, "OST_LightingFixtures", "600x600", "Downlight"));
            // the same type name in another family or category
            Assert.False(VtDeserialize.ElementRefMatches(type, "OST_LightingFixtures", "600x600", "Panel"));
            Assert.False(VtDeserialize.ElementRefMatches(type, "OST_ElectricalFixtures", "600x600", "Downlight"));
            // an instance of the type carries the type's name but is not the type
            Assert.False(VtDeserialize.ElementRefMatches(type, "OST_LightingFixtures", "600x600", null));
            Assert.False(VtDeserialize.ElementRefMatches(type, "OST_LightingFixtures", "600x600", null, typeFallback: true));
            // a type without a family name
            JObj bare = VtSerialize.ElementRefOf("OST_LightingFixtures", "600x600", "");
            Assert.True(VtDeserialize.ElementRefMatches(bare, "OST_LightingFixtures", "600x600", ""));
            Assert.False(VtDeserialize.ElementRefMatches(bare, "OST_LightingFixtures", "600x600", null));
        }

        [Fact]
        public void ElementRef_without_a_family_reaches_types_only_as_the_fallback()
        {
            JObj reference = Obj("{\"category\": \"OST_PipeCurves\", \"name\": \"Standard\"}");
            Assert.False(VtDeserialize.ElementRefMatches(reference, "OST_PipeCurves", "Standard", "Pipe Types"));
            Assert.True(VtDeserialize.ElementRefMatches(reference, "OST_PipeCurves", "Standard", "Pipe Types", typeFallback: true));
            Assert.False(VtDeserialize.ElementRefMatches(reference, "OST_PipeCurves", "Standard", null, typeFallback: true));
            // an empty category is no category, as the Python read it
            JObj noCat = Obj("{\"category\": \"\", \"name\": \"Existing\"}");
            Assert.True(VtDeserialize.ElementRefMatches(noCat, null, "Existing", null));
        }
    }
}
