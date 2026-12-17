using System;
using System.Collections.Generic;
using System.IO;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Every JSON file pyMEP writes, byte for byte: the expected text is what
    /// the original writers (pymep_json.dump / json.dumps with their own
    /// arguments) put on disk under IronPython 2.7.12, for one payload with
    /// floats, an astral character, accented letters, DEL and control
    /// characters. pymep_json leaves DEL as it is; the stdlib's ensure_ascii
    /// path (Bridge, COBie rule sets) writes it as \u007f.
    /// </summary>
    public class JsonWritersTests
    {
        private static readonly Dictionary<string, string> Gold = new Dictionary<string, string>
        {
            { "branches", "{\n  \"a\": {\n    \"y\": [\n      []\n    ], \n    \"z\": 1, \n    \"\\u00e9t\\u00e9\": 3.0\n  }, \n  \"b\": [\n    1.5, \n    0.10000000000000001, \n    304.80000000000001, \n    -0.0, \n    10000000000000000.0, \n    9.9999999999999995e-08, \n    2, \n    true, \n    null, \n    123456789.12300000, \n    -2.4999999999999998e-12, \n    \"caf\\u00e9 \\u96e8 \\ud83d\\ude00 \u007f \\u0001 tab\\t \\\"q\\\" \\\\ </x>\", \n    {}\n  ], \n  \"c\": 9876543210\n}" },
            { "bridge_design", "{\n  \"design\": {\n    \"ids\": [\n      1, \n      2\n    ], \n    \"name\": \"Br\\u007f\\u96e8\", \n    \"span\": 12.5, \n    \"w\": 0.10000000000000001\n  }, \n  \"extra\": 2.5, \n  \"kind\": \"pymep-bridge\", \n  \"name\": \"Bridge \\u96e8\\u007f\", \n  \"source\": {\n    \"end_ids\": [\n      13, \n      14\n    ], \n    \"start_ids\": [\n      11, \n      12\n    ], \n    \"x\": 304.80000000000001\n  }\n}" },
            { "bridge_registry", "{\n  \"bridges\": {\n    \"B1\": {\n      \"len\": 0.30000000000000004, \n      \"n\": \"\\u007f\"\n    }\n  }\n}" },
            { "cobie", "{\n  \"kind\": \"pymep-cobie-rules\", \n  \"params\": {\n    \"Mark\": {\n      \"kind\": \"type\", \n      \"type\": \"text\"\n    }\n  }, \n  \"rules\": [\n    {\n      \"categories\": [\n        \"Pipes\", \n        \"Duct\\u007f\"\n      ], \n      \"enabled\": true, \n      \"family\": \"F.*\", \n      \"name\": \"P\\u007fump \\u96e8\", \n      \"regex\": true, \n      \"system\": \"\", \n      \"type\": \"\", \n      \"uniclass\": {\n        \"EF\": {\n          \"code\": \"\", \n          \"title\": \"\"\n        }, \n        \"Pr\": {\n          \"code\": \"\", \n          \"title\": \"\"\n        }, \n        \"Ss\": {\n          \"code\": \"Ss_1\", \n          \"title\": \"T\\u96e8\"\n        }\n      }, \n      \"values\": {\n        \"Mark\": \"A\\u007f\", \n        \"Z\": \"1.5\"\n      }\n    }\n  ], \n  \"version\": 1\n}" },
            { "config", "{\n  \"a\": null, \n  \"z\": [\n    1.5, \n    \"\\u00e9\"\n  ]\n}" },
            { "fences", "{\n  \"a\": {\n    \"y\": [\n      []\n    ], \n    \"z\": 1, \n    \"\\u00e9t\\u00e9\": 3.0\n  }, \n  \"b\": [\n    1.5, \n    0.10000000000000001, \n    304.80000000000001, \n    -0.0, \n    10000000000000000.0, \n    9.9999999999999995e-08, \n    2, \n    true, \n    null, \n    123456789.12300000, \n    -2.4999999999999998e-12, \n    \"caf\\u00e9 \\u96e8 \\ud83d\\ude00 \u007f \\u0001 tab\\t \\\"q\\\" \\\\ </x>\", \n    {}\n  ], \n  \"c\": 9876543210\n}" },
            { "fill_page", "<script>var d = {\"t\": \"<\\/script>\\u007f\", \"v\": [0.10000000000000001, 2]}; /*__BRIDGE_DATA__*/null</script>" },
            { "indent1", "{\n \"a\": {\n  \"y\": [\n   []\n  ], \n  \"z\": 1, \n  \"\\u00e9t\\u00e9\": 3.0\n }, \n \"b\": [\n  1.5, \n  0.10000000000000001, \n  304.80000000000001, \n  -0.0, \n  10000000000000000.0, \n  9.9999999999999995e-08, \n  2, \n  true, \n  null, \n  123456789.12300000, \n  -2.4999999999999998e-12, \n  \"caf\\u00e9 \\u96e8 \\ud83d\\ude00 \u007f \\u0001 tab\\t \\\"q\\\" \\\\ </x>\", \n  {}\n ], \n \"c\": 9876543210\n}" },
            { "lines", "{\n  \"a\": {\n    \"y\": [\n      []\n    ], \n    \"z\": 1, \n    \"\\u00e9t\\u00e9\": 3.0\n  }, \n  \"b\": [\n    1.5, \n    0.10000000000000001, \n    304.80000000000001, \n    -0.0, \n    10000000000000000.0, \n    9.9999999999999995e-08, \n    2, \n    true, \n    null, \n    123456789.12300000, \n    -2.4999999999999998e-12, \n    \"caf\\u00e9 \\u96e8 \\ud83d\\ude00 \u007f \\u0001 tab\\t \\\"q\\\" \\\\ </x>\", \n    {}\n  ], \n  \"c\": 9876543210\n}" },
            { "project_files", "{\n  \"a\": {\n    \"y\": [\n      []\n    ], \n    \"z\": 1, \n    \"\\u00e9t\\u00e9\": 3.0\n  }, \n  \"b\": [\n    1.5, \n    0.10000000000000001, \n    304.80000000000001, \n    -0.0, \n    10000000000000000.0, \n    9.9999999999999995e-08, \n    2, \n    true, \n    null, \n    123456789.12300000, \n    -2.4999999999999998e-12, \n    \"caf\\u00e9 \\u96e8 \\ud83d\\ude00 \u007f \\u0001 tab\\t \\\"q\\\" \\\\ </x>\", \n    {}\n  ], \n  \"c\": 9876543210\n}" },
        };

        private static JObj Payload()
        {
            return new JObj
            {
                { "b", new JArr { 1.5, 0.1, 304.8, -0.0, 1e16, 1e-7, 2L, true, null, 123456789.123, -2.5e-12,
                                  "caf\u00e9 \u96e8 \ud83d\ude00 \u007f \u0001 tab\t \"q\" \\ </x>", new JObj() } },
                { "a", new JObj { { "z", 1L }, { "y", new JArr { new JArr() } }, { "\u00e9t\u00e9", 3.0 } } },
                { "c", 9876543210L },
            };
        }

        // the files are written in text mode: "\n" is the platform's line end, as in Python
        private static void AssertFile(string want, string path)
        {
            Assert.Equal(want.Replace("\n", Environment.NewLine), PyFile.ReadRaw(path));
        }

        private static string TempDir()
        {
            string d = Path.Combine(Path.GetTempPath(), "dca-jsonw-" + Guid.NewGuid().ToString("N"));
            return d;
        }

        [Fact]
        public void Registries_written_with_pymep_json_match_ironpython()
        {
            string d = TempDir();
            try
            {
                Fence.SaveFences(Path.Combine(d, "fences"), Payload());
                AssertFile(Gold["fences"], Path.Combine(d, "fences", Fence.REGISTRY));
                NodesTrack.SaveBranches(Path.Combine(d, "branches"), Payload());
                AssertFile(Gold["branches"], Path.Combine(d, "branches", NodesTrack.REGISTRY));
                LinesToPipes.SaveLinesRecord(Path.Combine(d, "lines"), Payload());
                AssertFile(Gold["lines"], Path.Combine(d, "lines", LinesToPipes.LINES_REGISTRY));
                ProjectFiles.SaveRegistry(Path.Combine(d, "pf"), Payload());
                AssertFile(Gold["project_files"], Path.Combine(d, "pf", ProjectFiles.REGISTRY));
            }
            finally
            {
                if (Directory.Exists(d)) Directory.Delete(d, true);
            }
        }

        [Fact]
        public void Indent_one_and_unsorted_writers_match_ironpython()
        {
            // pymep_drainage_networks.write_networks_json: indent=1, sort_keys=True
            Assert.Equal(Gold["indent1"], Json.Dumps(Payload(), 1, true));
            // pymep_config.save_settings: indent=2, keys as they come (one key per level here)
            var settings = new JObj { { "a", null }, { "z", new JArr { 1.5, "\u00e9" } } };
            Assert.Equal(Gold["config"], Json.Dumps(settings, 2));
        }

        [Fact]
        public void Cobie_rule_set_matches_ironpython()
        {
            var rule = new JObj
            {
                { "name", "P\u007fump \u96e8" },
                { "categories", new JArr { "Pipes", "Pipes", "Duct\u007f" } },
                { "family", "F.*" },
                { "regex", true },
                { "values", new JObj { { "Mark", "A\u007f" }, { "Z", 1.5 } } },
                { "uniclass", new JObj { { "Ss", new JObj { { "code", "Ss_1" }, { "title", "T\u96e8" } } } } },
            };
            var prms = new JObj { { "Mark", new JObj { { "kind", "type" }, { "type", "text" } } } };
            Assert.Equal(Gold["cobie"], Cobie.RulesToJson(new JArr { rule }, prms));
        }

        [Fact]
        public void Bridge_files_match_ironpython()
        {
            var design = new JObj { { "span", 12.5 }, { "w", 0.1 }, { "name", "Br\u007f\u96e8" }, { "ids", new JArr { 1L, 2L } } };
            var source = new JObj { { "start_ids", new JArr { 11L, 12L } }, { "end_ids", new JArr { 13L, 14L } }, { "x", 304.8 } };
            Assert.Equal(Gold["bridge_design"],
                         Bridge.DesignFileText("Bridge \u96e8\u007f", design, source, new JObj { { "extra", 2.5 } }));
            Assert.Equal(Gold["fill_page"],
                         Bridge.FillPage("<script>var d = /*__BRIDGE_DATA__*/null; /*__BRIDGE_DATA__*/null</script>",
                                         new JObj { { "t", "</script>\u007f" }, { "v", new JArr { 0.1, 2L } } }));
            string d = TempDir();
            try
            {
                string p = Path.Combine(d, "br", "reg.json");
                var reg = new JObj { { "bridges", new JObj { { "B1", new JObj { { "len", 0.30000000000000004 }, { "n", "\u007f" } } } } } };
                Bridge.SaveRegistry(p, reg);
                AssertFile(Gold["bridge_registry"], p);
            }
            finally
            {
                if (Directory.Exists(d)) Directory.Delete(d, true);
            }
        }
    }
}
