using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// BridgeSync's pure half. The Report cases are ported one to one from the
    /// Report class of tests/test_bridge_revit.py (which tests
    /// pymep_bridge_sync); the rest are differential checks whose expected
    /// values come from the real pymep_bridge_sync run under IronPython 2.7
    /// with its Revit-side imports stubbed.
    /// </summary>
    public class BridgeSyncTests
    {
        // =================================================================
        // tests/test_bridge_revit.py, class Report
        // =================================================================

        [Fact]
        public void Report_test_named_with_the_depth_and_the_typed_extension()
        {
            var res = new BridgeSync.SyncResult
            {
                ChordExtensionTyped = false,
                PostSize = (0.3, 0.2, "geometry"),
            };
            res.IntoPosts.Add(("top_chord:L:0:0", 0.095));
            string line = BridgeSync.ProblemLine(res);
            Assert.Contains("INTO THE POSTS", line);
            Assert.Contains("top_chord:L:0:0 (95 mm)", line);
            Assert.DoesNotContain("chord extension", line);
            res.ChordExtensionTyped = true;
            Assert.Contains("blank it to stop the chords at the post faces", BridgeSync.ProblemLine(res));
            Assert.Equal("", BridgeSync.ProblemLine(new BridgeSync.SyncResult()));
        }

        [Fact]
        public void Report_test_typed_extension_from_the_design_alone()
        {
            // no geometry to measure, but the design says the chords run 140 mm into the posts
            var res = new BridgeSync.SyncResult { ChordExtInto = 0.14, PostSize = (0.3, 0.2, "geometry") };
            string line = BridgeSync.ProblemLine(res);
            Assert.Contains("running the chords 140 mm into the posts", line);
            Assert.DoesNotContain("INTO THE POSTS - steel", line);
        }

        [Fact]
        public void Report_test_unmeasured_is_said()
        {
            var res = new BridgeSync.SyncResult { PostSize = (0.2, 0.2, "parameters") };
            Assert.Contains("the steel at the posts was not checked", BridgeSync.ProblemLine(res));
            Assert.Equal("posts 200 x 200 mm (from the type's size parameters)", BridgeSync.PostLine(res));
            res = new BridgeSync.SyncResult { PostSize = (0.3, 0.2, "geometry"), SteelUnchecked = 2 };
            Assert.Contains("the steel of 2 member(s) at the posts could not be read", BridgeSync.ProblemLine(res));
            Assert.Equal("posts 300 x 200 mm (measured from their geometry)", BridgeSync.PostLine(res));
        }

        // =================================================================
        // differential: the report lines
        // =================================================================

        private static BridgeSync.SyncResult Case(string tag)
        {
            switch (tag)
            {
                case "A":
                    return new BridgeSync.SyncResult
                    {
                        Recurved = 12, Retyped = 2, Created = 1, Deleted = 3, Deck = "deck kept", HostedKept = 4,
                        HostedMade = 5, PostSize = (0.3, 0.2, "geometry"),
                    };
                case "B":
                    return new BridgeSync.SyncResult
                    {
                        NotOurs = 2, Reseated = 3,
                        JoinsLeftOff = new List<string> { "top_chord:L:0:0", "diagonal:R:1" },
                        EndsMoved = new List<string> { "vertical:L:2" },
                        IntoPosts = new List<(string key, double depth)> { ("top_chord:L:0:0", 0.095), ("bottom_chord:R:0:1", 0.012) },
                        ChordExtensionTyped = true, PostSize = (0.25, 0.25, "parameters"), SteelUnchecked = 1,
                        Deck = "deck made",
                    };
                case "C":
                    return new BridgeSync.SyncResult
                    {
                        ChordExtInto = 0.14, SteelUnchecked = 2, PostSize = (0.3, 0.2, "geometry"),
                        Deck = "deck moved with its stiffeners and railings, re-typed",
                        IntoPosts = new List<(string key, double depth)> { ("bottom_chord:L:0:0", 0.003) },
                    };
                case "D":
                    return new BridgeSync.SyncResult { Deck = "deck FAILED: boom", SteelUnchecked = 4 };
                default:
                    return new BridgeSync.SyncResult
                    {
                        IntoPosts = new List<(string key, double depth)> { ("top_chord:R:0:0", 0.02) },
                        ChordExtensionTyped = false, PostSize = (0.2, 0.2, "geometry"),
                    };
            }
        }

        public static IEnumerable<object[]> Lines()
        {
            yield return new object[]
            {
                "A",
                "12 kept and re-aligned (2 re-typed), 1 added, 3 removed; deck kept; 4 stiffener(s)/railing(s) kept, 5 made; posts 300 x 200 mm (measured from their geometry)",
                "",
                "posts 300 x 200 mm (measured from their geometry)",
            };
            yield return new object[]
            {
                "B",
                "0 kept and re-aligned (0 re-typed), 0 added, 0 removed; deck made; 0 stiffener(s)/railing(s) kept, 0 made; 2 recorded id(s) pointed at elements that are not this bridge's (not marked with its name) - left alone, those members made new; 3 member(s) Revit had pulled off their lines put back; 2 member(s) left unjoined because a Revit join moved them again: top_chord:L:0:0, diagonal:R:1; STILL OFF THEIR LINES - check these: vertical:L:2; INTO THE POSTS - steel past the post faces: top_chord:L:0:0 (95 mm), bottom_chord:R:0:1 (12 mm) - the chord extension is typed (the 'ext' value on the elevation): blank it to stop the chords at the post faces; posts 250 x 250 mm (from the type's size parameters) - the steel at the posts was not checked",
                "2 member(s) left unjoined because a Revit join moved them again: top_chord:L:0:0, diagonal:R:1; STILL OFF THEIR LINES - check these: vertical:L:2; INTO THE POSTS - steel past the post faces: top_chord:L:0:0 (95 mm), bottom_chord:R:0:1 (12 mm) - the chord extension is typed (the 'ext' value on the elevation): blank it to stop the chords at the post faces; the posts' geometry could not be read: their size came from the type's parameters and the steel at the posts was not checked",
                "posts 250 x 250 mm (from the type's size parameters)",
            };
            yield return new object[]
            {
                "C",
                "0 kept and re-aligned (0 re-typed), 0 added, 0 removed; deck moved with its stiffeners and railings, re-typed; 0 stiffener(s)/railing(s) kept, 0 made; INTO THE POSTS - steel past the post faces: bottom_chord:L:0:0 (3 mm) - the chord extension is typed (the 'ext' value on the elevation), running the chords 140 mm into the posts: blank it to stop them at the post faces; posts 300 x 200 mm (measured from their geometry); the steel of 2 member(s) at the posts could not be read",
                "INTO THE POSTS - steel past the post faces: bottom_chord:L:0:0 (3 mm) - the chord extension is typed (the 'ext' value on the elevation), running the chords 140 mm into the posts: blank it to stop them at the post faces; the steel of 2 member(s) at the posts could not be read, so was not checked",
                "posts 300 x 200 mm (measured from their geometry)",
            };
            yield return new object[]
            {
                "D",
                "0 kept and re-aligned (0 re-typed), 0 added, 0 removed; deck FAILED: boom; 0 stiffener(s)/railing(s) kept, 0 made; the steel of 4 member(s) at the posts could not be read",
                "the steel of 4 member(s) at the posts could not be read, so was not checked",
                "",
            };
            yield return new object[]
            {
                "E",
                "0 kept and re-aligned (0 re-typed), 0 added, 0 removed; ; 0 stiffener(s)/railing(s) kept, 0 made; INTO THE POSTS - steel past the post faces: top_chord:R:0:0 (20 mm); posts 200 x 200 mm (measured from their geometry)",
                "INTO THE POSTS - steel past the post faces: top_chord:R:0:0 (20 mm)",
                "posts 200 x 200 mm (measured from their geometry)",
            };
        }

        [Theory]
        [MemberData(nameof(Lines))]
        public void Report_lines_match_the_python(string tag, string summary, string problem, string post)
        {
            BridgeSync.SyncResult res = Case(tag);
            Assert.Equal(summary, BridgeSync.SummaryLine(res));
            Assert.Equal(problem, BridgeSync.ProblemLine(res));
            Assert.Equal(post, BridgeSync.PostLine(res));
        }

        // =================================================================
        // differential: deleting and forgetting
        // =================================================================

        private static JObj Registry(params string[] names)
        {
            var bridges = new JObj();
            foreach (string n in names) bridges[n] = new JObj { { "n", n } };
            return new JObj { { "bridges", bridges } };
        }

        private static (List<long> ours, int gone, List<long> other) Elements(JObj rec, string name, List<object> others)
        {
            switch (name)
            {
                case "A": return (new List<long> { 1, 2, 3 }, 0, new List<long>());
                case "B": return (new List<long> { 4 }, 2, new List<long> { 9, 10 });
                default: return (new List<long>(), 1, new List<long> { 7 });
            }
        }

        [Fact]
        public void RemovalText_matches_the_python()
        {
            JObj reg = Registry("A", "B", "C");
            var calls = new List<(string name, List<object> others)>();
            Func<JObj, string, List<object>, (List<long>, int, List<long>)> be = (rec, name, others) =>
            {
                calls.Add((name, others));
                return Elements(rec, name, others);
            };
            Assert.Equal(
                "B: 1 element(s) deleted (2 already gone); 2 left alone - not marked 'B' in Comments\n" +
                "A: 3 element(s) deleted\n" +
                "C: 0 element(s) deleted (1 already gone); 1 left alone - not marked 'C' in Comments\n\n" +
                "The posts are not touched. One undo step per bridge - but undo brings the elements back without the " +
                "tracking: build the bridge again (or use Forget instead) if unsure.",
                BridgeSync.RemovalText(reg, new[] { "B", "Z", "A", "C" }, true, be));
            Assert.Equal(
                "C: no longer tracked; its 1 element(s) stay in the model\n" +
                "A: no longer tracked; its 3 element(s) stay in the model\n\n" +
                "Nothing in the model changes. Its posts are free for a new bridge, and Update Bridges no longer moves it.",
                BridgeSync.RemovalText(reg, new[] { "C", "A" }, false, be));
            // the other bridges' names go along (as a set: IronPython's dict order differs)
            Assert.Equal(new[] { "B", "A", "C", "C", "A" }, calls.Select(c => c.name).ToArray());
            Assert.Equal(new object[] { "A", "C" }, calls[0].others.OrderBy(o => (string)o, StringComparer.Ordinal).ToArray());
            Assert.Equal(new object[] { "B", "C" }, calls[1].others.OrderBy(o => (string)o, StringComparer.Ordinal).ToArray());
        }

        [Fact]
        public void DeletedNote_matches_the_python_remove()
        {
            Assert.Equal("5 element(s) deleted; the posts are untouched",
                         BridgeSync.DeletedNote("A", 5, 0, new List<long>()));
            Assert.Equal("0 element(s) deleted, 3 were already gone; 2 left alone - not marked 'B' in Comments (11, 12); " +
                         "the posts are untouched",
                         BridgeSync.DeletedNote("B", 0, 3, new List<long> { 11, 12 }));
            Assert.Equal("7 element(s) deleted, 1 were already gone; 10 left alone - not marked 'C' in Comments " +
                         "(100, 101, 102, 103, 104, 105, 106, 107, ...); the posts are untouched",
                         BridgeSync.DeletedNote("C", 7, 1, Enumerable.Range(100, 10).Select(i => (long)i).ToList()));
            Assert.Equal("1 element(s) deleted; 8 left alone - not marked 'D' in Comments " +
                         "(200, 201, 202, 203, 204, 205, 206, 207); the posts are untouched",
                         BridgeSync.DeletedNote("D", 1, 0, Enumerable.Range(200, 8).Select(i => (long)i).ToList()));
        }

        // =================================================================
        // differential: newer designs and the dialog rows
        // =================================================================

        private static JObj Src(long a, long b, long c, long d)
        {
            return new JObj { { "start_ids", new JArr { a, b } }, { "end_ids", new JArr { c, d } } };
        }

        private static JObj Parsed(string name, JObj design, JObj source)
        {
            return Bridge.ParseDesignFile(Bridge.DesignFileText(name, design, source));
        }

        private static (List<(string path, double mtime, JObj parsed)> cands, JObj r1, JObj r2, JObj r3, JObj r4) Setup()
        {
            JObj src = Src(1, 2, 3, 4);
            JObj d1 = Bridge.NormalizeDesign(new JObj { { "truss", "pratt" } });
            JObj d2 = Bridge.NormalizeDesign(new JObj { { "truss", "howe" } });
            var cands = new List<(string path, double mtime, JObj parsed)>
            {
                ("/x/bridge_a.json", 150.0, Parsed("Bridge 1", d1, src)),
                ("/x/bridge_b.json", 90.0, Parsed("Bridge 1", d2, src)),
                ("/x/bridge_c.json", 160.0, Parsed("Bridge 2", d2, Src(5, 6, 7, 8))),
            };
            var r1 = new JObj { { "source", src }, { "design", d1 }, { "design_mtime", 100.0 } };
            var r2 = new JObj { { "source", Src(8, 7, 6, 5) }, { "design", d1 }, { "design_mtime", 100.0 } };
            var r3 = new JObj { { "source", Src(8, 7, 6, 5) }, { "design", d1 }, { "design_mtime", 170.0 } };
            var r4 = new JObj { { "source", src }, { "design", d2 } };
            return (cands, r1, r2, r3, r4);
        }

        [Fact]
        public void NewerDesign_matches_the_python()
        {
            var s = Setup();
            Assert.Null(BridgeSync.NewerDesign(s.r1, s.cands));
            var n2 = BridgeSync.NewerDesign(s.r2, s.cands);
            Assert.Equal("/x/bridge_c.json", n2.Value.path);
            Assert.Equal(160.0, n2.Value.mtime);
            Assert.Null(BridgeSync.NewerDesign(s.r3, s.cands));
            var n4 = BridgeSync.NewerDesign(s.r4, s.cands);
            Assert.Equal("/x/bridge_a.json", n4.Value.path);
            Assert.Equal(150.0, n4.Value.mtime);
        }

        [Fact]
        public void BridgeRows_say_when_a_newer_design_is_saved()
        {
            var s = Setup();
            var reg = new JObj
            {
                { "bridges", new JObj { { "Bridge 1", s.r4 }, { "Bridge 2", s.r2 }, { "Bridge 3", s.r1 }, { "Bridge 4", s.r3 } } },
            };
            var rows = new List<BridgeRevit.BridgeRow>
            {
                new BridgeRevit.BridgeRow { Name = "Bridge 1", Status = "unchanged" },
                new BridgeRevit.BridgeRow { Name = "Bridge 2", Status = "posts moved" },
                new BridgeRevit.BridgeRow { Name = "Bridge 3", Status = "unchanged" },
                new BridgeRevit.BridgeRow { Name = "Bridge 4", Status = "posts moved" },
            };
            BridgeSync.BridgeRows(rows, reg, s.cands);
            Assert.Equal(new[] { "newer design saved", "posts moved, newer design saved", "unchanged", "posts moved" },
                         rows.Select(r => r.Status).ToArray());
        }

        // =================================================================
        // differential: the design files on disk
        // =================================================================

        [Fact]
        public void DesignCandidates_read_every_readable_design_once()
        {
            string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "dca_bs_" + Path.GetRandomFileName())).FullName;
            try
            {
                string one = Directory.CreateDirectory(Path.Combine(root, "one")).FullName;
                string two = Directory.CreateDirectory(Path.Combine(root, "two")).FullName;
                JObj d1 = Bridge.NormalizeDesign(new JObj { { "truss", "pratt" } });
                byte[] good = Encoding.UTF8.GetBytes(Bridge.DesignFileText("Bridge 9", d1, Src(1, 2, 3, 4)));
                File.WriteAllBytes(Path.Combine(one, "bridge_a.json"), good);
                File.WriteAllBytes(Path.Combine(one, "bridge_b.json"), Encoding.ASCII.GetBytes("{not json"));
                File.WriteAllBytes(Path.Combine(one, "other.json"), good);
                // IronPython's io.open drops a leading byte-order mark, and refuses bytes that are not UTF-8
                File.WriteAllBytes(Path.Combine(one, "bridge_c.json"), new byte[] { 0xEF, 0xBB, 0xBF }.Concat(good).ToArray());
                File.WriteAllBytes(Path.Combine(one, "bridge_d.json"), new byte[] { 0xFF, 0xFE }.Concat(good).ToArray());
                File.WriteAllBytes(Path.Combine(two, "bridge_e.json"),
                                   Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(good).Replace("\n", "\r\n")));
                var output = BridgeSync.DesignCandidates(new[]
                {
                    one, null, "", Path.Combine(root, "missing"), two, Path.Combine(one, "..", "one"),
                });
                Assert.Equal(new[] { "bridge_a.json", "bridge_c.json", "bridge_e.json" },
                             output.Select(c => Path.GetFileName(c.path)).OrderBy(p => p, StringComparer.Ordinal).ToArray());
                Assert.All(output, c => Assert.Equal("Bridge 9", c.parsed["name"]));
                Assert.All(output, c => Assert.True(c.mtime > 1e9));
            }
            finally
            {
                try { Directory.Delete(root, true); } catch (Exception) { }
            }
        }

        [Fact]
        public void GetMtime_is_whole_seconds_as_ironpython_stat()
        {
            // IronPython 2.7.12's stat truncates the file time to an int: a file
            // written at ...045.123 reads 1767323045 (checked under ipy)
            string p = Path.Combine(Path.GetTempPath(), "dca_bs_" + Path.GetRandomFileName());
            try
            {
                File.WriteAllText(p, "x");
                File.SetLastWriteTimeUtc(p, new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(1234567));
                Assert.Equal(1767323045.0, BridgeSync.GetMtime(p));
            }
            finally
            {
                File.Delete(p);
            }
        }

        [Fact]
        public void ReadText_is_strict_utf8_with_the_leading_mark_dropped()
        {
            string p = Path.Combine(Path.GetTempPath(), "dca_bs_" + Path.GetRandomFileName());
            try
            {
                File.WriteAllBytes(p, new byte[] { 0xEF, 0xBB, 0xBF, (byte)'a', (byte)'b', 0xEF, 0xBB, 0xBF, (byte)'c',
                                                   (byte)'\r', (byte)'\n', (byte)'d', (byte)'\r', (byte)'e' });
                Assert.Equal("ab" + (char)0xFEFF + "c\nd\ne", BridgeSync.ReadText(p));
                File.WriteAllBytes(p, new byte[] { (byte)'a', 0xFF, (byte)'c' });
                Assert.ThrowsAny<Exception>(() => BridgeSync.ReadText(p));
            }
            finally
            {
                File.Delete(p);
            }
        }

        [Fact]
        public void Dirname_and_basename_follow_os_path()
        {
            if (Path.DirectorySeparatorChar == '/')
            {
                // posixpath, from IronPython on Linux
                var cases = new[]
                {
                    ("/a/b/c.json", "/a/b", "c.json"), ("c.json", "", "c.json"), ("/c.json", "/", "c.json"),
                    ("//x", "//", "x"), ("/a//b//", "/a//b", ""), ("a/b/", "a/b", ""),
                };
                foreach (var c in cases)
                {
                    Assert.Equal(c.Item2, BridgeSync.Dirname(c.Item1));
                    Assert.Equal(c.Item3, BridgeSync.Basename(c.Item1));
                }
            }
            else
            {
                // ntpath
                var cases = new[]
                {
                    ("C:\\a\\b.json", "C:\\a", "b.json"), ("C:\\b.json", "C:\\", "b.json"), ("b.json", "", "b.json"),
                    ("C:b.json", "C:", "b.json"), ("a/b\\c.json", "a/b", "c.json"),
                    ("\\\\srv\\share\\x.json", "\\\\srv\\share\\", "x.json"),
                };
                foreach (var c in cases)
                {
                    Assert.Equal(c.Item2, BridgeSync.Dirname(c.Item1));
                    Assert.Equal(c.Item3, BridgeSync.Basename(c.Item1));
                }
            }
        }
    }

    /// <summary>BridgeSync.DesignFolders reads the settings (the Downloads folder).</summary>
    [Collection("config")]
    public class BridgeSyncConfigTests
    {
        [Fact]
        public void DesignFolders_are_downloads_then_the_built_files_folders()
        {
            var reg = new JObj
            {
                {
                    "bridges", new JObj
                    {
                        { "a", new JObj { { "design_file", Path.Combine("q", "r", "bridge_x.json") } } },
                        { "b", new JObj() },
                        { "c", new JObj { { "design_file", "" } } },
                        { "d", new JObj { { "design_file", "bridge_y.json" } } },
                    }
                },
            };
            List<string> folders;
            using (new ConfigSandbox())
                folders = BridgeSync.DesignFolders(reg);
            Assert.Equal(3, folders.Count);
            Assert.Equal(new[] { Path.Combine("q", "r"), "" }, folders.Skip(1).ToArray());
        }
    }
}
