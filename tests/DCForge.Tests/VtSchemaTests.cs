using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using DCForge.Core;
using DCForge.Lib;
using Xunit;

namespace DCForge.Tests
{
    /// <summary>
    /// The pymep_vt_schema cases of tests/test_json_ascii.py (SchemaDumpsAscii),
    /// plus differential checks of the pure view-template modules against
    /// the Python original run under IronPython 2.7.12.
    /// </summary>
    public class VtSchemaTests
    {
        // ---- SchemaDumpsAscii (test_json_ascii.py) -------------------------

        [Fact]
        public void test_accented_filter_name_round_trips()
        {
            JObj doc = VtSchema.MakeDocument("2025");
            ((JArr)doc["filters"]).Add(new JObj
            {
                { "name", "B\u00e9ton arm\u00e9" },
                { "categories", new JArr { "OST_Walls" } },
            });
            string text = VtSchema.Dumps(doc);
            Assert.True(text.All(c => c < 128));
            var back = (JObj)VtSchema.Loads(text);
            Assert.Equal("B\u00e9ton arm\u00e9", ((JObj)((JArr)back["filters"])[0])["name"]);
        }

        [Fact]
        public void test_canonical_ascii_output_unchanged()
        {
            // pure-ASCII documents keep the exact old canonical text
            // (json.dumps(doc, sort_keys=True, indent=2, separators=(",", ": ")))
            JObj doc = VtSchema.MakeDocument("2025");
            const string expected = "{\n  \"exported\": \"\",\n  \"fill_patterns\": [],\n  \"filters\": [],\n  \"levels\": [],\n  \"line_patterns\": [],\n  \"line_styles\": [],\n  \"revit_build\": \"\",\n  \"revit_version\": \"2025\",\n  \"schema_version\": 1,\n  \"view_templates\": []\n}";
            Assert.Equal(expected, VtSchema.Dumps(doc));
        }

        // ---- differential: IronPython golden values ------------------------

        [Fact]
        public void Dumps_matches_ironpython_byte_for_byte()
        {
            // IronPython 2.7.12 prints floats with 17 significant digits
            // (0.10000000000000001); DCForge's Json writes the shortest text
            // that reads back as the same double (0.1). Same values, different
            // spelling: the golden's floats are respelled before comparing.
            for (int i = 0; i < DumpsInputs.Length; i++)
            {
                string mine = VtSchema.Dumps(VtSchema.Loads(DumpsInputs[i]));
                Assert.Equal(ShortFloats(DumpsGolden[i]), mine);
                Assert.True(ViewTemplatesTests.DeepEq(VtSchema.Loads(DumpsGolden[i]), VtSchema.Loads(mine)));
            }
        }

        private static string ShortFloats(string json)
        {
            return Regex.Replace(json, @"-?\d+\.\d+(?:e[+-]\d+)?|-?\d+e[+-]\d+",
                                 m => Py.ReprFloat(double.Parse(m.Value, CultureInfo.InvariantCulture)));
        }

        [Fact]
        public void Validate_document_matches_ironpython()
        {
            for (int i = 0; i < ValidateInputs.Length; i++)
                Assert.Equal(ValidateGolden[i], VtSchema.ValidateDocument((JObj)VtSchema.Loads(ValidateInputs[i])).ToArray());
        }

        [Fact]
        public void Family_label_matches_ironpython()
        {
            foreach (var row in LabelGolden)
                Assert.Equal(row[1], VtSchema.FamilyLabel(row[0]));
        }

        [Fact]
        public void Map_name_matches_ironpython()
        {
            foreach (string rowText in MapGolden)
            {
                var row = (JArr)Json.Parse(rowText);
                var mapping = row[0] as JObj;
                Assert.Equal(row[3] as string, VtDeserialize.MapName(mapping, (string)row[1], row[2] as string));
            }
        }

        [Fact]
        public void Validate_document_on_a_document_without_filters_list_flags_it()
        {
            var notes = VtSchema.ValidateDocument(new JObj { { "schema_version", 1L }, { "filters", new JObj() }, { "view_templates", new JArr() } });
            Assert.Equal(new[] { "no 'filters' list" }, notes.ToArray());
        }

        // ---- pure helpers of the other three modules ------------------------

        private enum Aliased
        {
            First = 1,
            Second = 2,
            AlsoFirst = 1,
            Negative = -5,
        }

        [Fact]
        public void Enum_maps_keep_every_name_and_the_first_alias()
        {
            var (byName, byId) = VtCompat.EnumMaps(typeof(Aliased));
            Assert.Equal(1L, byName["First"]);
            Assert.Equal(1L, byName["AlsoFirst"]);
            Assert.Equal(-5L, byName["Negative"]);
            Assert.Equal(4, byName.Count);
            Assert.Equal(3, byId.Count);
            string expected = Enum.GetNames(typeof(Aliased)).First(n => n == "First" || n == "AlsoFirst");
            Assert.Equal(expected, byId[1]);
            Assert.Equal("Negative", byId[-5]);
        }

        [Fact]
        public void Factory_tables_cover_the_schema_vocabulary()
        {
            foreach (string word in VtSchema.STRING_EVALUATOR_NAMES.Keys)
                Assert.True(VtCompat.STRING_FACTORY.ContainsKey(word), word);
            foreach (string word in VtSchema.NUMERIC_EVALUATOR_NAMES.Keys)
                Assert.True(VtCompat.NUMERIC_FACTORY.ContainsKey(word), word);
            Assert.Equal("Solid", VtCompat.SOLID_LINE);
            Assert.Equal("<Solid fill>", VtCompat.SOLID_FILL);
        }

        private static JObj Need(string kind, string name)
        {
            return new JObj { { "kind", kind }, { "name", name }, { "needed_by", new JArr() }, { "get", "" } };
        }

        [Fact]
        public void Preflight_needs_sort_by_kind_order_then_name_and_issues_dedupe()
        {
            var needs = new[]
            {
                Need("level", "L2"), Need("mystery", "a"), Need("filter", "Zeta"),
                Need("donor view", "Section"), Need("level", "L1"), Need("filter", "Alpha"),
                Need("shared parameter", "Z (GUID ?)"),
            };
            var issues = new List<(string, string, string)>
            {
                ("filter", "F", "x"), ("template", "T", "y"), ("filter", "F", "x"), ("filter", "F", "z"),
            };
            var (rows, deduped) = VtDeserialize.FinishPreflight(needs, issues);
            Assert.Equal(new[] { "filter/Alpha", "filter/Zeta", "level/L1", "level/L2", "shared parameter/Z (GUID ?)",
                                 "donor view/Section", "mystery/a" },
                         rows.Select(r => r["kind"] + "/" + r["name"]).ToArray());
            Assert.Equal(new[] { ("filter", "F", "x"), ("template", "T", "y"), ("filter", "F", "z") }, deduped.ToArray());
        }

        [Fact]
        public void Need_get_texts_cover_every_kind()
        {
            foreach (string kind in VtDeserialize.NEED_ORDER)
                Assert.True(VtDeserialize.NEED_GET.ContainsKey(kind), kind);
            Assert.Equal(VtDeserialize.NEED_ORDER.Count, VtDeserialize.NEED_GET.Count);
        }

        [Fact]
        public void Override_note_prefix_prints_the_key_tuple_like_ironpython()
        {
            // build_ogs's where = "{} {}".format(name, (category, subcategory))
            Assert.Equal("T ('OST_Walls', None)", Py.Fmt("{} {}", "T", ((object)"OST_Walls", (object)null)));
            Assert.Equal("T ('OST_Walls', u'B\\xe9ton')", Py.Fmt("{} {}", "T", ((object)"OST_Walls", (object)"B\u00e9ton")));
            Assert.Equal("('OST_Walls', '')", Py.Fmt("{}", ((object)"OST_Walls", (object)"")));
        }

        [Fact]
        public void Coerce_takes_ints_then_floats_then_text()
        {
            Assert.Equal(2L, VtSchema.Coerce(Aliased.Second));
            Assert.Equal("http://weird/", VtSchema.Coerce(new Uri("http://weird/")));
            string text = VtSchema.Dumps(new JObj { { "t", (1, "a") }, { "e", Aliased.Negative } });
            Assert.Equal("{\n  \"e\": -5,\n  \"t\": [\n    1,\n    \"a\"\n  ]\n}", text);
        }

        // generated by scratchpad gen_tests.py from IronPython 2.7.12 running lib/pymep_vt_schema.py
        internal static readonly string[] DumpsInputs =
        {
            "{\"schema_version\": 1, \"revit_version\": \"2025\", \"filters\": [{\"name\": \"B\\u00e9ton arm\\u00e9\", \"categories\": [\"OST_Walls\"], \"element_filter\": {\"logic\": \"and\", \"children\": [{\"logic\": \"rules\", \"rules\": [{\"parameter\": {\"kind\": \"builtin\", \"id\": \"ALL_MODEL_MARK\"}, \"rule\": \"double\", \"evaluator\": \"greater\", \"value\": 3.2808, \"epsilon\": 1e-06, \"inverted\": false}, {\"parameter\": {\"kind\": \"shared\", \"guid\": \"abc\", \"name\": \"Z\"}, \"rule\": \"integer\", \"evaluator\": \"less\", \"value\": -5, \"inverted\": true}]}]}}], \"view_templates\": [{\"name\": \"T \\u96e8\", \"view_family\": \"FloorPlan\", \"properties\": {\"scale\": 100, \"detail_level\": \"Fine\"}, \"view_range\": {\"top\": {\"offset\": 7.5459, \"level\": \"L1\"}, \"cut\": {\"offset\": 0.1, \"special\": -4}}, \"category_overrides\": [{\"category\": \"OST_Walls\", \"subcategory\": null, \"overrides\": {\"projection_lines\": {\"weight\": 3, \"color\": [255, 0, 128], \"pattern\": \"Solid\"}, \"transparency\": 40, \"halftone\": true}}], \"filters\": []}], \"levels\": [{\"name\": \"L1\", \"elevation_ft\": 0.0}, {\"name\": \"L2\", \"elevation_ft\": 13.123359580052492}, {\"name\": \"L3\", \"elevation_ft\": -1e-07}, {\"name\": \"L4\", \"elevation_ft\": 1e+16}, {\"name\": \"L5\", \"elevation_ft\": 123456789.123}], \"fill_patterns\": [{\"name\": \"Diag\", \"grids\": [{\"angle\": 0.7853981633974483, \"origin\": [0.0, 0.0], \"offset\": 0.0098425196850393689, \"shift\": 0.0, \"segments\": []}]}], \"line_patterns\": [], \"line_styles\": [], \"exported\": \"2025-01-01T00:00:00\", \"pymep_version\": \"v1.321.0\", \"zz\": {\"tab\": \"a\\tb\\n\\\"q\\\"\\\\\", \"ctl\": \"\\u0001\\u007f\", \"astral\": \"\\ud83d\\ude00\", \"empty_list\": [], \"empty_obj\": {}, \"nested\": [[1, 2], [true, null]]}}",
            "{}",
            "{\"b\": [], \"a\": {}}",
        };
        internal static readonly string[] DumpsGolden =
        {
            "{\n  \"exported\": \"2025-01-01T00:00:00\",\n  \"fill_patterns\": [\n    {\n      \"grids\": [\n        {\n          \"angle\": 0.78539816339744828,\n          \"offset\": 0.0098425196850393682,\n          \"origin\": [\n            0.0,\n            0.0\n          ],\n          \"segments\": [],\n          \"shift\": 0.0\n        }\n      ],\n      \"name\": \"Diag\"\n    }\n  ],\n  \"filters\": [\n    {\n      \"categories\": [\n        \"OST_Walls\"\n      ],\n      \"element_filter\": {\n        \"children\": [\n          {\n            \"logic\": \"rules\",\n            \"rules\": [\n              {\n                \"epsilon\": 9.9999999999999995e-07,\n                \"evaluator\": \"greater\",\n                \"inverted\": false,\n                \"parameter\": {\n                  \"id\": \"ALL_MODEL_MARK\",\n                  \"kind\": \"builtin\"\n                },\n                \"rule\": \"double\",\n                \"value\": 3.2808000000000002\n              },\n              {\n                \"evaluator\": \"less\",\n                \"inverted\": true,\n                \"parameter\": {\n                  \"guid\": \"abc\",\n                  \"kind\": \"shared\",\n                  \"name\": \"Z\"\n                },\n                \"rule\": \"integer\",\n                \"value\": -5\n              }\n            ]\n          }\n        ],\n        \"logic\": \"and\"\n      },\n      \"name\": \"B\\u00e9ton arm\\u00e9\"\n    }\n  ],\n  \"levels\": [\n    {\n      \"elevation_ft\": 0.0,\n      \"name\": \"L1\"\n    },\n    {\n      \"elevation_ft\": 13.123359580052492,\n      \"name\": \"L2\"\n    },\n    {\n      \"elevation_ft\": -9.9999999999999995e-08,\n      \"name\": \"L3\"\n    },\n    {\n      \"elevation_ft\": 10000000000000000.0,\n      \"name\": \"L4\"\n    },\n    {\n      \"elevation_ft\": 123456789.12300000,\n      \"name\": \"L5\"\n    }\n  ],\n  \"line_patterns\": [],\n  \"line_styles\": [],\n  \"pymep_version\": \"v1.321.0\",\n  \"revit_version\": \"2025\",\n  \"schema_version\": 1,\n  \"view_templates\": [\n    {\n      \"category_overrides\": [\n        {\n          \"category\": \"OST_Walls\",\n          \"overrides\": {\n            \"halftone\": true,\n            \"projection_lines\": {\n              \"color\": [\n                255,\n                0,\n                128\n              ],\n              \"pattern\": \"Solid\",\n              \"weight\": 3\n            },\n            \"transparency\": 40\n          },\n          \"subcategory\": null\n        }\n      ],\n      \"filters\": [],\n      \"name\": \"T \\u96e8\",\n      \"properties\": {\n        \"detail_level\": \"Fine\",\n        \"scale\": 100\n      },\n      \"view_family\": \"FloorPlan\",\n      \"view_range\": {\n        \"cut\": {\n          \"offset\": 0.10000000000000001,\n          \"special\": -4\n        },\n        \"top\": {\n          \"level\": \"L1\",\n          \"offset\": 7.5458999999999996\n        }\n      }\n    }\n  ],\n  \"zz\": {\n    \"astral\": \"\\ud83d\\ude00\",\n    \"ctl\": \"\\u0001\u007f\",\n    \"empty_list\": [],\n    \"empty_obj\": {},\n    \"nested\": [\n      [\n        1,\n        2\n      ],\n      [\n        true,\n        null\n      ]\n    ],\n    \"tab\": \"a\\tb\\n\\\"q\\\"\\\\\"\n  }\n}",
            "{}",
            "{\n  \"a\": {},\n  \"b\": []\n}",
        };
        internal static readonly string[] ValidateInputs =
        {
            "{}",
            "{\"schema_version\": \"1\", \"filters\": [], \"view_templates\": []}",
            "{\"schema_version\": 1.9, \"filters\": [], \"view_templates\": []}",
            "{\"schema_version\": null, \"filters\": {}, \"view_templates\": null}",
            "{\"schema_version\": 2, \"filters\": [{\"name\": \"\"}, {\"name\": \"F\", \"element_filter\": {\"logic\": \"or\", \"children\": [{\"logic\": \"rules\", \"rules\": [{\"rule\": \"regex\", \"parameter\": {\"kind\": \"weird\"}}, {\"rule\": \"string\"}]}, {\"logic\": \"nand\"}, {\"logic\": null}, {\"logic\": 5}]}}, {\"name\": \"G\", \"element_filter\": null}], \"view_templates\": [{\"name\": null}, {\"name\": \"T\"}]}",
            "{\"schema_version\": \"abc\", \"filters\": [{\"name\": \"F\", \"element_filter\": {\"logic\": \"rules\", \"rules\": [{\"rule\": \"has_value\", \"parameter\": null}]}}], \"view_templates\": []}",
        };
        internal static readonly string[][] ValidateGolden =
        {
            new string[] { "schema_version None (this build reads 1)", "no 'filters' list", "no 'view_templates' list" },
            new string[] {  },
            new string[] {  },
            new string[] { "schema_version None (this build reads 1)", "no 'filters' list", "no 'view_templates' list" },
            new string[] { "schema_version 2 (this build reads 1)", "a filter with no name", "filter 'F': unknown rule kind 'regex'", "filter 'F': unknown parameter kind 'weird'", "filter 'F': unknown parameter kind 'None'", "filter 'F': unknown logic 'nand'", "filter 'F': unknown logic 'None'", "filter 'F': unknown logic '5'", "a view template with no name" },
            new string[] { "schema_version abc (this build reads 1)", "filter 'F': unknown parameter kind 'None'" },
        };
        internal static readonly string[][] LabelGolden =
        {
            new[] { "ThreeD", "3D" },
            new[] { "FloorPlan", "Floor Plan" },
            new[] { "CeilingPlan", "Ceiling Plan" },
            new[] { "Section", "Section" },
            new[] { "DraftingView", "Drafting" },
            new[] { "EngineeringPlan", "Structural Plan" },
            new[] { "", "Other" },
            new[] { null, "Other" },
            new[] { "AreaPlan", "Area Plan" },
            new[] { "Elevation", "Elevation" },
            new[] { "Detail", "Detail" },
            new[] { "DrawingSheet", "Drawing Sheet" },
            new[] { "CostReport", "Cost Report" },
            new[] { "ProjectBrowser", "Project Browser" },
            new[] { "SystemBrowser", "System Browser" },
            new[] { "Legend", "Legend" },
            new[] { "Walkthrough", "Walkthrough" },
            new[] { "Rendering", "Rendering" },
            new[] { "PanelSchedule", "Panel Schedule" },
            new[] { "ColumnSchedule", "Column Schedule" },
            new[] { "Schedule", "Schedule" },
            new[] { "Undefined", "Undefined" },
            new[] { "Internal", "Internal" },
            new[] { "Report", "Report" },
            new[] { "SystemsAnalysisReport", "Systems Analysis Report" },
            new[] { "ABC", "A B C" },
            new[] { "aB", "a B" },
            new[] { "xYZ", "x Y Z" },
        };
        internal static readonly string[] MapGolden =
        {
            "[null, \"levels\", \"L1\", \"L1\"]",
            "[{}, \"levels\", \"L1\", \"L1\"]",
            "[{\"levels\": {\"L1\": \"Level 1\"}}, \"levels\", \"L1\", \"Level 1\"]",
            "[{\"levels\": {\"L1\": \"Level 1\"}}, \"levels\", \"L2\", \"L2\"]",
            "[{\"levels\": {\"L1\": \"\"}}, \"levels\", \"L1\", \"L1\"]",
            "[{\"levels\": {\"L1\": null}}, \"levels\", \"L1\", \"L1\"]",
            "[{\"levels\": null}, \"levels\", \"L1\", \"L1\"]",
            "[{\"levels\": [\"L1\"]}, \"levels\", \"L1\", \"L1\"]",
            "[{\"fill_patterns\": {\"A\": \"B\"}}, \"levels\", \"A\", \"A\"]",
            "[{\"levels\": {\"L1\": \"X\"}}, \"levels\", null, null]",
        };
    }
}
