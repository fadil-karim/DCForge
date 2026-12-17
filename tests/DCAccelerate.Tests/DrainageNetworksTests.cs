using System;
using System.Collections.Generic;
using System.IO;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

using P3 = (double x, double y, double z);

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The drainage-networks dashboard's pure parts (port of
    /// tests/test_drainage_networks.py): type-name parsing, main-line keys,
    /// run extremes, the main's new-ends math, Z projection, and the
    /// edits-file plumbing.
    /// </summary>
    public class DrainageNetworksTests
    {
        private const double FT = 304.8 / 1000.0;

        // assertAlmostEqual(a, b): round(a - b, 7) == 0
        private static void AlmostEqual(double expected, double actual)
        {
            Assert.True(Py.Round(actual - expected, 7) == 0.0,
                        Py.Repr(actual) + " != " + Py.Repr(expected));
        }

        private static JObj Obj(params (string key, object value)[] items)
        {
            var o = new JObj();
            foreach (var kv in items) o[kv.key] = kv.value;
            return o;
        }

        // ---- NetworksSettings ------------------------------------------------

        [Fact]
        public void test_defaults()
        {
            Assert.Equal(("node", "", true), DrainageNetworks.NetworksSettings(new JObj()));
        }

        [Fact]
        public void test_values_and_blanks()
        {
            JObj s = Obj(("networks_filter", "  chamber "),
                         ("networks_edits_folder", " C:\\edits "),
                         ("networks_confirm_apply", false));
            Assert.Equal(("chamber", "C:\\edits", false), DrainageNetworks.NetworksSettings(s));
            Assert.Equal(("node", "", true), DrainageNetworks.NetworksSettings(Obj(("networks_filter", "   "))));
        }

        // ---- ParseNetwork ----------------------------------------------------

        [Fact]
        public void test_three_parts()
        {
            JObj n = DrainageNetworks.ParseNetwork("STORMWATER - IN - N1");
            Assert.Equal("STORMWATER", n["system"]);
            Assert.Equal("IN", n["flow"]);
            Assert.Equal("N1", n["label"]);
            Assert.Equal("STORMWATER - IN - N1", n["name"]);
        }

        [Fact]
        public void test_fewer_parts_degrade()
        {
            Assert.Equal("FOUL", DrainageNetworks.ParseNetwork("FOUL")["system"]);
            Assert.Equal("", DrainageNetworks.ParseNetwork("FOUL")["flow"]);
            Assert.Equal("B", DrainageNetworks.ParseNetwork("A - B")["flow"]);
            Assert.Equal("(unnamed)", DrainageNetworks.ParseNetwork("")["name"]);
        }

        // ---- NextCollectorName -----------------------------------------------

        [Fact]
        public void test_first_and_next()
        {
            Assert.Equal("STORMWATER - IN - C1",
                         DrainageNetworks.NextCollectorName(new string[0], "STORMWATER - IN"));
            Assert.Equal("STORMWATER - IN - C4", DrainageNetworks.NextCollectorName(
                new[] { "STORMWATER - IN - C1", "STORMWATER - IN - C3" },
                "STORMWATER - IN"));
        }

        [Fact]
        public void test_other_types_and_junk_ignored()
        {
            Assert.Equal("STORMWATER - IN - C1", DrainageNetworks.NextCollectorName(
                new[] { "FOUL - OUT - C7", "STORMWATER - IN - Cx", null, "" },
                "STORMWATER - IN"));
        }

        [Fact]
        public void test_blank_type()
        {
            Assert.Equal("NETWORK - C1", DrainageNetworks.NextCollectorName(new string[0], ""));
        }

        // ---- LineKey ---------------------------------------------------------

        [Fact]
        public void test_direction_independent()
        {
            P3 a = (1.23456, 2.0, 3.0), b = (9.0, 8.0, 7.0);
            Assert.Equal(DrainageNetworks.LineKey(a, b), DrainageNetworks.LineKey(b, a));
        }

        [Fact]
        public void test_rounds_to_3dp()
        {
            Assert.Equal(DrainageNetworks.LineKey((1.0004, 0, 0), (2, 0, 0)),
                         DrainageNetworks.LineKey((1.0001, 0, 0), (2, 0, 0)));
        }

        [Fact]
        public void line_key_of_a_stored_line_reads_like_the_points()
        {
            // the registry's [[x, y, z], [x, y, z]], whole numbers stored as longs
            var stored = new JArr { new JArr { 9L, 8.0, 7L }, new JArr { 1.23456, 2L, 3.0 } };
            Assert.Equal(DrainageNetworks.LineKey((1.23456, 2.0, 3.0), (9.0, 8.0, 7.0)),
                         DrainageNetworks.LineKey(stored));
        }

        // ---- RunExtremes -----------------------------------------------------

        [Fact]
        public void test_farthest_pair()
        {
            var ends = new List<P3> { (0, 0, 10), (40, 0, 9.5), (40, 0, 9.5), (100, 0, 9) };
            (P3? a, P3? b) = DrainageNetworks.RunExtremes(ends);
            var xs = new List<double> { a.Value.x, b.Value.x };
            xs.Sort();
            Assert.Equal(new List<double> { 0, 100 }, xs);
        }

        // ---- NewMainEnds -----------------------------------------------------

        private static readonly P3 A = (0.0, 0.0, 33.0);     // upper
        private static readonly P3 B = (100.0, 0.0, 32.0);   // lower

        [Fact]
        public void test_untouched()
        {
            Assert.Equal((A, B), DrainageNetworks.NewMainEnds(A, B, 1.0));
        }

        [Fact]
        public void test_regrade_keep_lower()
        {
            (P3 a2, P3 b2) = DrainageNetworks.NewMainEnds(A, B, 1.0, slopeN: 200, keep: "lower");
            Assert.Equal(B, b2);                  // lower end pinned
            AlmostEqual(32.0 + 100.0 / 200, a2.z);
        }

        [Fact]
        public void test_regrade_keep_upper()
        {
            (P3 a2, P3 b2) = DrainageNetworks.NewMainEnds(A, B, 1.0, slopeN: 100, keep: "upper");
            Assert.Equal(A, a2);                  // upper end pinned
            AlmostEqual(33.0 - 1.0, b2.z);
        }

        [Fact]
        public void test_set_lower_invert()
        {
            double dia = 0.9843;  // ~300 mm in ft
            (P3 a2, P3 b2) = DrainageNetworks.NewMainEnds(A, B, dia, invertEnd: "lower", invertM: 9.0);
            // lower end centreline = invert + dia/2; fall preserved (1.0 ft)
            AlmostEqual(9.0 / FT + dia / 2.0, b2.z);
            AlmostEqual(1.0, a2.z - b2.z);
        }

        [Fact]
        public void test_set_upper_invert_with_slope()
        {
            (P3 a2, P3 b2) = DrainageNetworks.NewMainEnds(A, B, 0.0, slopeN: 50, invertEnd: "upper",
                                                          invertM: 10.0);
            AlmostEqual(10.0 / FT, a2.z);
            AlmostEqual(100.0 / 50, a2.z - b2.z);
        }

        // ---- ProjectZ --------------------------------------------------------

        [Fact]
        public void test_interpolates()
        {
            P3 a = (0, 0, 10), b = (100, 0, 8);
            AlmostEqual(9.0, DrainageNetworks.ProjectZ((50, 5, 99), a, b));
            AlmostEqual(10.0, DrainageNetworks.ProjectZ((-10, 0, 0), a, b));
        }

        // ---- the edits-file plumbing -----------------------------------------

        public sealed class EditsPlumbing : IDisposable
        {
            private readonly string _base;

            public EditsPlumbing()
            {
                _base = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),
                                                               "dca_nw_" + Path.GetRandomFileName())).FullName;
            }

            public void Dispose()
            {
                try { Directory.Delete(_base, true); } catch (Exception) { }
            }

            [Fact]
            public void test_parse_rejects_junk()
            {
                Assert.Throws<ValueError>(() => DrainageNetworks.ParseEdits("{nope"));
                Assert.Throws<ValueError>(() => DrainageNetworks.ParseEdits("{\"kind\": \"x\"}"));
                Assert.Throws<ValueError>(() => DrainageNetworks.ParseEdits(
                    "{\"kind\": \"pymep-drainage-edits\", \"edits\": []}"));
            }

            [Fact]
            public void test_parse_accepts_real()
            {
                JObj d = DrainageNetworks.ParseEdits("{\"kind\": \"pymep-drainage-edits\", " +
                                                     "\"edits\": [{\"network\": \"N\"}]}");
                Assert.Single((JArr)d["edits"]);
            }

            [Fact]
            public void parse_reasons_read_as_in_pymep()
            {
                Assert.Equal("the file isn't valid JSON",
                             Assert.Throws<ValueError>(() => DrainageNetworks.ParseEdits("{nope")).Message);
                Assert.Equal("not a pyMEP drainage-edits file (kind != pymep-drainage-edits)",
                             Assert.Throws<ValueError>(() => DrainageNetworks.ParseEdits("[1]")).Message);
                Assert.Equal("the file contains no edits",
                             Assert.Throws<ValueError>(() => DrainageNetworks.ParseEdits(
                                 "{\"kind\": \"pymep-drainage-edits\", \"edits\": {\"a\": 1}}")).Message);
            }

            private string Touch(string name, double age = 0)
            {
                string p = Path.Combine(_base, name);
                File.WriteAllText(p, "{}");
                File.SetLastWriteTimeUtc(p, DateTime.UtcNow.AddSeconds(-age));
                return p;
            }

            [Fact]
            public void test_newest_wins_and_applied_skipped()
            {
                Touch("pymep_network_edits.json", age: 100);
                string newest = Touch("pymep_network_edits (1).json", age: 10);
                Touch("pymep_network_edits (2).applied.json", age: 0);
                Touch("other.json", age: 0);
                Assert.Equal(newest, DrainageNetworks.FindEditsFile(_base));
            }

            [Fact]
            public void test_none_when_empty()
            {
                Assert.Null(DrainageNetworks.FindEditsFile(_base));
            }

            [Fact]
            public void none_when_the_folder_is_missing()
            {
                Assert.Null(DrainageNetworks.FindEditsFile(Path.Combine(_base, "gone")));
            }

            [Fact]
            public void test_mark_applied_renames()
            {
                string p = Touch("pymep_network_edits.json");
                string newPath = DrainageNetworks.MarkApplied(p);
                Assert.EndsWith(".applied.json", newPath);
                Assert.False(File.Exists(p));
                Assert.Null(DrainageNetworks.FindEditsFile(_base));
            }

            [Fact]
            public void mark_applied_numbers_repeats()
            {
                Touch("pymep_network_edits.applied.json");
                string p = Touch("pymep_network_edits.json");
                Assert.Equal(Path.Combine(_base, "pymep_network_edits.applied2.json"),
                             DrainageNetworks.MarkApplied(p));
            }

            [Fact]
            public void test_edits_stamp_prefers_saved()
            {
                string p = Touch("pymep_network_edits.json");
                Assert.Equal("2026-07-29T10:00:00Z",
                             DrainageNetworks.EditsStamp(Obj(("saved", "2026-07-29T10:00:00Z")), p));
                // no saved key -> the file's mtime identifies the save
                string s = DrainageNetworks.EditsStamp(new JObj(), p);
                Assert.StartsWith("mtime:", s);
                Assert.Equal(s, DrainageNetworks.EditsStamp(Obj(("saved", "")), p));
                // missing file AND no stamp -> empty (never blocks the apply)
                Assert.Equal("", DrainageNetworks.EditsStamp(new JObj(), Path.Combine(_base, "gone.json")));
            }

            [Fact]
            public void edits_stamp_without_saved_is_the_file_time_in_whole_seconds()
            {
                string p = Touch("pymep_network_edits.json");
                var when = new DateTime(2026, 7, 29, 10, 0, 0, DateTimeKind.Utc).AddMilliseconds(900);
                File.SetLastWriteTimeUtc(p, when);
                // whole seconds, the fraction cut off (not rounded)
                Assert.Equal("mtime:1785319200", DrainageNetworks.EditsStamp(null, p));
                Assert.Equal("mtime:1785319200", DrainageNetworks.EditsStamp(Obj(("saved", "  ")), p));
                Assert.Equal("  x ".Trim(), DrainageNetworks.EditsStamp(Obj(("saved", "  x ")), p));
                // the same file saved again later is a new save
                File.SetLastWriteTimeUtc(p, when.AddSeconds(5));
                Assert.Equal("mtime:1785319205", DrainageNetworks.EditsStamp(null, p));
            }

            [Fact]
            public void find_edits_file_orders_by_whole_seconds_then_path()
            {
                // os.path.getmtime is an int of whole seconds in IronPython: two files saved
                // within one second tie, and the tuple sort falls through to the path
                string a = Touch("pymep_network_edits (2).json");
                string b = Touch("pymep_network_edits (1).json");
                var when = new DateTime(2026, 7, 29, 10, 0, 0, DateTimeKind.Utc);
                File.SetLastWriteTimeUtc(a, when.AddMilliseconds(100));
                File.SetLastWriteTimeUtc(b, when.AddMilliseconds(900));
                Assert.Equal(a, DrainageNetworks.FindEditsFile(_base));
            }
        }

        // ---- differential checks against the IronPython original -------------

        private static void Near(double expected, double actual, string what)
        {
            double tol = 1e-12 * Math.Max(1.0, Math.Abs(expected));
            Assert.True(Math.Abs(expected - actual) <= tol,
                        what + ": expected " + Py.Repr(expected) + ", got " + Py.Repr(actual));
        }

        private static void Near(P3 expected, P3 actual, string what)
        {
            Near(expected.x, actual.x, what + ".x");
            Near(expected.y, actual.y, what + ".y");
            Near(expected.z, actual.z, what + ".z");
        }

        [Fact]
        public void gold_parse_network()
        {
            foreach (var c in DrainageNetworksGold.ParseNetwork)
            {
                JObj n = DrainageNetworks.ParseNetwork(c.input);
                Assert.Equal(c.name, n["name"]);
                Assert.Equal(c.system, n["system"]);
                Assert.Equal(c.flow, n["flow"]);
                Assert.Equal(c.label, n["label"]);
            }
        }

        [Fact]
        public void gold_next_collector_name()
        {
            foreach (var c in DrainageNetworksGold.NextCollector)
                Assert.Equal(c.expected, DrainageNetworks.NextCollectorName(c.existing, c.type));
        }

        [Fact]
        public void gold_line_key()
        {
            int i = 0;
            foreach (var c in DrainageNetworksGold.LineKey)
            {
                var k = DrainageNetworks.LineKey(c.a, c.b);
                Near(c.ka, k.a, "line_key[" + i + "].a");
                Near(c.kb, k.b, "line_key[" + i + "].b");
                i++;
            }
        }

        [Fact]
        public void gold_run_extremes()
        {
            int i = 0;
            foreach (var c in DrainageNetworksGold.RunExtremes)
            {
                (P3? a, P3? b) = DrainageNetworks.RunExtremes(c.ends);
                Near(c.a, a.Value, "run_extremes[" + i + "].a");
                Near(c.b, b.Value, "run_extremes[" + i + "].b");
                i++;
            }
        }

        [Fact]
        public void gold_new_main_ends()
        {
            int i = 0;
            foreach (var c in DrainageNetworksGold.NewMainEnds)
            {
                (P3 ra, P3 rb) = DrainageNetworks.NewMainEnds(c.a, c.b, c.dia, slopeN: c.slope, keep: c.keep,
                                                              invertEnd: c.invertEnd, invertM: c.invertM);
                Near(c.ra, ra, "new_main_ends[" + i + "].a");
                Near(c.rb, rb, "new_main_ends[" + i + "].b");
                i++;
            }
        }

        [Fact]
        public void gold_project_z()
        {
            int i = 0;
            foreach (var c in DrainageNetworksGold.ProjectZ)
            {
                Near(c.z, DrainageNetworks.ProjectZ(c.p, c.a, c.b), "project_z[" + i + "]");
                i++;
            }
        }

        [Fact]
        public void gold_networks_settings()
        {
            // confirm: 0 = key missing, then True, False, None, 0, 2, "", "no"
            var cvals = new object[] { null, true, false, null, 0L, 2L, "", "no" };
            foreach (var c in DrainageNetworksGold.Settings)
            {
                var d = new JObj();
                if (c.filter != null) d["networks_filter"] = c.filter;
                if (c.folder != null) d["networks_edits_folder"] = c.folder;
                if (c.confirm != 0) d["networks_confirm_apply"] = cvals[c.confirm];
                Assert.Equal((c.ef, c.ed, c.ec), DrainageNetworks.NetworksSettings(d));
            }
        }
    }
}
