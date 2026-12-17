using System;
using System.IO;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The node-branch tracker's pure parts (port of tests/test_nodes_track.py):
    /// the registry IO and the two geometric decisions the UPDATE pass rests
    /// on - did the outlet move, and is a pipe a piece of the stored main
    /// line. Plus the stored-record readers the Revit half leans on.
    /// </summary>
    public class NodesTrackTests
    {
        // ---------------------------------------------------------------
        // Registry
        // ---------------------------------------------------------------

        private sealed class TempDir : IDisposable
        {
            public readonly string Path;
            public TempDir() { Path = Directory.CreateDirectory(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dca_nt_" + System.IO.Path.GetRandomFileName())).FullName; }
            public void Dispose() { try { Directory.Delete(Path, true); } catch (Exception) { } }
        }

        private static JObj Rec(string uid, long slope)
        {
            return new JObj { { "node_uid", uid }, { "slope", slope } };
        }

        [Fact]
        public void Registry_empty_and_roundtrip()
        {
            using (var d = new TempDir())
            {
                Assert.Equal("{\"branches\": []}", Json.Dumps(NodesTrack.LoadBranches(d.Path)));
                NodesTrack.AddBranch(d.Path, Rec("u1", 100));
                Assert.Single((JArr)NodesTrack.LoadBranches(d.Path)["branches"]);
            }
        }

        [Fact]
        public void Registry_one_record_per_node()
        {
            using (var d = new TempDir())
            {
                NodesTrack.AddBranch(d.Path, Rec("u1", 100));
                NodesTrack.AddBranch(d.Path, Rec("u1", 150));
                var recs = (JArr)NodesTrack.LoadBranches(d.Path)["branches"];
                Assert.Single(recs);
                Assert.Equal(150L, ((JObj)recs[0])["slope"]);
            }
        }

        [Fact]
        public void Registry_corrupt_registry_recovers()
        {
            using (var d = new TempDir())
            {
                File.WriteAllText(Path.Combine(d.Path, "node_branches.json"), "{broken");
                Assert.Equal("{\"branches\": []}", Json.Dumps(NodesTrack.LoadBranches(d.Path)));
            }
        }

        // ---------------------------------------------------------------
        // OutletMoved
        // ---------------------------------------------------------------

        [Fact]
        public void OutletMoved_within_tolerance_is_unmoved()
        {
            Assert.False(NodesTrack.OutletMoved((0, 0, 0), (0.01, 0, 0), 0.0164));
        }

        [Fact]
        public void OutletMoved_beyond_tolerance_is_moved()
        {
            Assert.True(NodesTrack.OutletMoved((0, 0, 0), (1.0, 0, 0), 0.0164));
            Assert.True(NodesTrack.OutletMoved((0, 0, 0), (0, 0, 0.5), 0.0164));
        }

        // ---------------------------------------------------------------
        // OnMainLine
        // ---------------------------------------------------------------

        private static readonly (double, double, double) A = (0.0, 0.0, 10.0);
        private static readonly (double, double, double) B = (100.0, 0.0, 8.0);

        [Fact]
        public void OnMainLine_piece_of_the_line()
        {
            // a split piece of the main: endpoints on the (sloped) line
            Assert.True(NodesTrack.OnMainLine((30.0, 0.0, 9.4), (60.0, 0.0, 8.8), A, B, 0.25));
        }

        [Fact]
        public void OnMainLine_branch_pipe_is_not()
        {
            // a sloped branch leaves the line immediately
            Assert.False(NodesTrack.OnMainLine((30.0, 0.0, 9.4), (30.0, 40.0, 9.8), A, B, 0.25));
        }

        [Fact]
        public void OnMainLine_parallel_offset_is_not()
        {
            Assert.False(NodesTrack.OnMainLine((0.0, 5.0, 10.0), (100.0, 5.0, 8.0), A, B, 0.25));
        }

        // ---------------------------------------------------------------
        // added: the stored-record readers and the file layout
        // ---------------------------------------------------------------

        [Fact]
        public void Stored_points_read_whole_numbers_and_floats()
        {
            JObj rec = Json.ParseObj("{\"main_line\": [[0, 1.5, 2], [3, 4, 5.25]], \"outlet\": [1, 2, 3]}");
            var (a, b) = NodesTrack.MainLine(rec);
            Assert.Equal((0.0, 1.5, 2.0), a);
            Assert.Equal((3.0, 4.0, 5.25), b);
            Assert.Equal((1.0, 2.0, 3.0), NodesTrack.Point(rec["outlet"]));
            Assert.Throws<KeyError>(() => NodesTrack.MainLine(new JObj()));
            Assert.Throws<ValueError>(() => NodesTrack.MainLine(Json.ParseObj("{\"main_line\": [[0, 0, 0]]}")));
        }

        [Fact]
        public void Pose_comparison_follows_python_equality()
        {
            // a stored pose read back from JSON (whole numbers come back as longs) equals today's floats
            JArr stored = (JArr)Json.Parse("[1, -0.0, null, null, true]");
            Assert.False(NodesTrack.PoseChanged(stored, new JArr { 1.0, 0.0, null, null, true }));
            Assert.True(NodesTrack.PoseChanged(stored, new JArr { 1.0, 0.0, null, null, false }));
            Assert.True(NodesTrack.PoseChanged(stored, new JArr { 1.0, 0.0001, null, null, true }));
            Assert.True(NodesTrack.PoseChanged(stored, new JArr { 1.0, 0.0, null, null }));
            // True == 1 in Python
            Assert.False(NodesTrack.PoseChanged((JArr)Json.Parse("[1]"), new JArr { true }));
        }

        [Fact]
        public void Saved_registry_is_sorted_indented_json()
        {
            using (var d = new TempDir())
            {
                var rec = new JObj { { "slope", 100L }, { "node_uid", "u1" }, { "end", new JArr { 1.5, 2.0, 3.0 } } };
                NodesTrack.AddBranch(d.Path, rec);
                string text = PyFile.Read(Path.Combine(d.Path, NodesTrack.REGISTRY));
                Assert.Equal(Json.Dumps(new JObj { { "branches", new JArr { rec } } }, 2, true), text);
                Assert.True(text.IndexOf("\"end\"", StringComparison.Ordinal) < text.IndexOf("\"node_uid\"", StringComparison.Ordinal));
                Assert.True(text.IndexOf("\"node_uid\"", StringComparison.Ordinal) < text.IndexOf("\"slope\"", StringComparison.Ordinal));
            }
        }
    }
}
