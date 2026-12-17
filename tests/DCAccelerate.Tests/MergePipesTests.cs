using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DCAccelerate.Lib;
using Xunit;

using P3 = (double x, double y, double z);
using Row = DCAccelerate.Lib.MergePipes.Row;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Port of tests/test_merge_pipes.py - the pipe-merge geometry + decisions:
    ///
    ///   - collinear pipes (any gap along the line) group into one chain;
    ///     parallel-but-offset or differently-aimed pipes do NOT;
    ///   - a chain's extremes are the EXACT outermost endpoint tuples (the new
    ///     pipe must match those XYZ perfectly);
    ///   - couplings fully inside a run are classed deletable, boundary
    ///     fittings (to the outside) are kept;
    ///   - large gaps along a run are surfaced.
    /// </summary>
    public class MergePipesTests
    {
        internal static Row MakeRow(long rid, P3 p0, P3 p1, double dia = 0.5)
        {
            // math.sqrt(sum((a - b) ** 2 for a, b in zip(p0, p1)))
            double s = 0;
            s += Math.Pow(p0.x - p1.x, 2);
            s += Math.Pow(p0.y - p1.y, 2);
            s += Math.Pow(p0.z - p1.z, 2);
            return new Row(rid, p0, p1, dia, Math.Sqrt(s));
        }

        private static Row row(long rid, P3 p0, P3 p1, double dia = 0.5) { return MakeRow(rid, p0, p1, dia); }

        // the slope and mm texts of the Merge Pipes / Quick Merge reports ("**1:{:g}**",
        // "{:.0f}"), as IronPython 2.7.12 printed them: ties away from zero, its own {:g}
        [Theory]
        [InlineData(150.0, "**1:150**")]
        [InlineData(66.66666666666667, "**1:66.6667**")]
        [InlineData(1e-05, "**1:0.00001**")]
        [InlineData(1234567.0, "**1:1.23457e+06**")]
        [InlineData(0.5, "**1:0.5**")]
        public void Slope_text_as_ironpython(double slope, string want)
        {
            Assert.Equal(want, DCAccelerate.Core.Py.Fmt("**1:{:g}**", slope));
        }

        [Theory]
        [InlineData(812.5, "813")]
        [InlineData(1500.5, "1501")]
        [InlineData(2.5, "3")]
        [InlineData(99.5, "100")]
        public void Mm_text_as_ironpython(double mm, string want)
        {
            Assert.Equal(want, DCAccelerate.Core.Py.Fmt("{:.0f}", mm));
        }

        // ------------------------------------------------------------------
        // Grouping
        // ------------------------------------------------------------------

        [Fact]
        public void test_three_collinear_with_gaps_make_one_chain()
        {
            var rows = new List<Row>
            {
                row(1, (0, 0, 0), (10, 0, 0)),
                row(2, (10.1, 0, 0), (20, 0, 0)),   // coupling gap
                row(3, (20.05, 0, 0), (30, 0, 0)),
            };
            var (chains, singles) = MergePipes.GroupCollinear(rows);
            Assert.Single(chains);
            Assert.Equal(3, chains[0].Count);
            Assert.Empty(singles);
        }

        [Fact]
        public void test_parallel_but_offset_do_not_merge()
        {
            var rows = new List<Row>
            {
                row(1, (0, 0, 0), (10, 0, 0)),
                row(2, (0, 5, 0), (10, 5, 0)),   // 5 ft to the side
            };
            var (chains, singles) = MergePipes.GroupCollinear(rows);
            Assert.Empty(chains);
            Assert.Equal(2, singles.Count);
        }

        [Fact]
        public void test_turn_of_any_angle_still_merges()
        {
            // doglegs of increasing sharpness at a coupling all still merge -
            // the meeting end aligns; angle is not consulted at all
            foreach (double deg in new[] { 30.0, 70.0, 110.0 })
            {
                double a = deg * Math.PI / 180.0;
                var rows = new List<Row>
                {
                    row(1, (0, 0, 0), (10, 0, 0)),
                    row(2, (10.1, 0, 0), (10.1 + 10 * Math.Cos(a), 10 * Math.Sin(a), 0)),
                };
                var (chains, singles) = MergePipes.GroupCollinear(rows);
                Assert.True(chains.Count == 1, "deg=" + deg + " should merge");
            }
        }

        [Fact]
        public void test_right_angle_meeting_merges_angle_ignored()
        {
            // two pipes meeting at a shared point but at a right angle: angle
            // is IGNORED, they line up end-to-end, so they become one pipe
            // spanning the two free ends (the corner is cut)
            var rows = new List<Row>
            {
                row(1, (0, 0, 0), (10, 0, 0)),
                row(2, (10, 0, 0), (10, 10, 0)),   // right angle
            };
            var (chains, singles) = MergePipes.GroupCollinear(rows);
            Assert.Single(chains);
            Assert.Equal(2, chains[0].Count);
        }

        [Fact]
        public void test_two_runs_kept_separate()
        {
            var rows = new List<Row>
            {
                row(1, (0, 0, 0), (10, 0, 0)),
                row(2, (10, 0, 0), (20, 0, 0)),
                row(3, (0, 8, 0), (10, 8, 0)),
                row(4, (10, 8, 0), (20, 8, 0)),
            };
            var (chains, singles) = MergePipes.GroupCollinear(rows);
            Assert.Equal(2, chains.Count);
            Assert.True(chains.All(c => c.Count == 2));
        }

        [Fact]
        public void test_collinear_in_3d()
        {
            var rows = new List<Row>
            {
                row(1, (0, 0, 0), (3, 3, 3)),
                row(2, (5, 5, 5), (9, 9, 9)),
            };
            var (chains, _) = MergePipes.GroupCollinear(rows);
            Assert.Single(chains);
        }

        [Fact]
        public void test_reversed_endpoints_still_collinear()
        {
            var rows = new List<Row>
            {
                row(1, (0, 0, 0), (10, 0, 0)),
                row(2, (20, 0, 0), (10.1, 0, 0)),  // p0/p1 swapped
            };
            var (chains, _) = MergePipes.GroupCollinear(rows);
            Assert.Single(chains);
        }

        // ------------------------------------------------------------------
        // Extremes
        // ------------------------------------------------------------------

        [Fact]
        public void test_exact_endpoint_tuples_returned()
        {
            P3 a = (0.0, 0.0, 0.0);
            P3 b = (30.123456, 0.0, 0.0);
            var rows = new List<Row>
            {
                row(1, a, (10, 0, 0)),
                row(2, (10.1, 0, 0), (20, 0, 0)),
                row(3, (20.05, 0, 0), b),
            };
            var (lo, hi) = MergePipes.ChainExtremes(rows);
            // identity in the Python (assertIs): here the exact same values
            Assert.Equal(a, lo);
            Assert.Equal(b, hi);
        }

        [Fact]
        public void test_extremes_independent_of_order()
        {
            P3 a = (0.0, 0.0, 0.0);
            P3 b = (30.0, 0.0, 0.0);
            var rows = new List<Row>
            {
                row(3, (20.05, 0, 0), b),
                row(1, a, (10, 0, 0)),
                row(2, (10.1, 0, 0), (20, 0, 0)),
            };
            var (lo, hi) = MergePipes.ChainExtremes(rows);
            Assert.Equal((a, b), (lo, hi));
        }

        [Fact]
        public void test_diagonal_extremes()
        {
            P3 a = (0.0, 0.0, 0.0);
            P3 b = (9.0, 9.0, 9.0);
            var rows = new List<Row> { row(1, a, (3, 3, 3)), row(2, (5, 5, 5), b) };
            var (lo, hi) = MergePipes.ChainExtremes(rows);
            Assert.Equal((a, b), (lo, hi));
        }

        // ------------------------------------------------------------------
        // Gaps
        // ------------------------------------------------------------------

        [Fact]
        public void test_coupling_gaps_not_flagged()
        {
            var rows = new List<Row>
            {
                row(1, (0, 0, 0), (10, 0, 0)),
                row(2, (10.1, 0, 0), (20, 0, 0)),   // 0.1 ft ~ 30 mm
            };
            Assert.Empty(MergePipes.ChainGaps(rows));
        }

        [Fact]
        public void test_large_gap_flagged()
        {
            var rows = new List<Row>
            {
                row(1, (0, 0, 0), (10, 0, 0)),
                row(2, (13, 0, 0), (20, 0, 0)),      // 3 ft break
            };
            var gaps = MergePipes.ChainGaps(rows);
            Assert.Single(gaps);
            Assert.Equal(3.0, gaps[0].gapFt, 6);
        }

        // ------------------------------------------------------------------
        // Fittings
        // ------------------------------------------------------------------

        private static Dictionary<long, List<long>> Links(params (long fid, long[] pipes)[] items)
        {
            var d = new Dictionary<long, List<long>>();
            foreach (var it in items) d[it.fid] = it.pipes.ToList();
            return d;
        }

        [Fact]
        public void test_internal_coupling_vs_boundary_elbow()
        {
            // coupling 100 joins pipes 1&2 (both in chain) -> internal
            // elbow 200 joins pipe 2 (in) and pipe 9 (outside) -> boundary
            var links = Links((100, new long[] { 1, 2 }), (200, new long[] { 2, 9 }), (300, new long[] { 1 }));
            var (internalIds, boundary) = MergePipes.ClassifyFittings(links, new long[] { 1, 2 });
            Assert.Equal(new long[] { 100 }, internalIds);
            Assert.Equal(new long[] { 200, 300 }, boundary.OrderBy(x => x));
        }

        [Fact]
        public void test_fitting_touching_only_outside_ignored()
        {
            var links = Links((100, new long[] { 8, 9 }));
            var (internalIds, boundary) = MergePipes.ClassifyFittings(links, new long[] { 1, 2 });
            Assert.Empty(internalIds);
            Assert.Empty(boundary);
        }

        // ------------------------------------------------------------------
        // RegradeExtremes - 100 ft plan run, ends at z=8 (e0, bottom) and
        // z=10 (e1, top)
        // ------------------------------------------------------------------

        private static readonly P3 E0 = (0.0, 0.0, 8.0);
        private static readonly P3 E1 = (100.0, 0.0, 10.0);

        [Fact]
        public void test_keep_bottom_pins_low_end_exactly()
        {
            var (a, b) = MergePipes.RegradeExtremes(E0, E1, 200.0, "bottom");
            Assert.Equal(E0, a);                            // exact tuple kept
            Assert.Equal((100.0, 0.0), (b.x, b.y));         // XY untouched
            Assert.Equal(8.0 + 100.0 / 200.0, b.z, 9);
        }

        [Fact]
        public void test_keep_top_pins_high_end_exactly()
        {
            var (a, b) = MergePipes.RegradeExtremes(E0, E1, 200.0, "top");
            Assert.Equal(E1, b);
            Assert.Equal((0.0, 0.0), (a.x, a.y));
            Assert.Equal(10.0 - 0.5, a.z, 9);
        }

        [Fact]
        public void test_order_independent_of_which_is_low()
        {
            // swap so e0 is the TOP end: keep-bottom must pin e1 now
            var (a, b) = MergePipes.RegradeExtremes(E1, E0, 200.0, "bottom");
            Assert.Equal(E0, b);
            Assert.Equal(8.5, a.z, 9);
        }

        [Fact]
        public void test_no_slope_unchanged()
        {
            Assert.Equal((E0, E1), MergePipes.RegradeExtremes(E0, E1, null));
            Assert.Equal((E0, E1), MergePipes.RegradeExtremes(E0, E1, 0));
        }

        // ------------------------------------------------------------------
        // WorksetDecision
        // ------------------------------------------------------------------

        [Fact]
        public void test_shared_workset_is_kept()
        {
            Assert.Equal(((long?)7, false), MergePipes.WorksetDecision(new long?[] { 7, 7, 7 }));
        }

        [Fact]
        public void test_mixed_worksets_fall_to_active_and_flag()
        {
            Assert.Equal(((long?)null, true), MergePipes.WorksetDecision(new long?[] { 7, 8, 7 }));
        }

        [Fact]
        public void test_no_workset_info_not_flagged()
        {
            // not workshared / unreadable: nothing to keep, nothing to warn
            Assert.Equal(((long?)null, false), MergePipes.WorksetDecision(new long?[0]));
            Assert.Equal(((long?)null, false), MergePipes.WorksetDecision(new long?[] { null, null }));
        }

        // ------------------------------------------------------------------
        // DonorCarryOver - the merged pipe carries the donor's instance data
        // (the pipe segment plus Mark and comments) snapshotted BEFORE the
        // donor is deleted, and the segment applied BEFORE the diameter is set.
        // ------------------------------------------------------------------

        [Fact]
        public void test_segment_is_first_carried_param()
        {
            string[] vals = MergePipes.DONOR_BIPS;
            Assert.Equal("RBS_PIPE_SEGMENT_PARAM", vals[0]);
            Assert.Contains("ALL_MODEL_MARK", vals);
            Assert.Contains("ALL_MODEL_INSTANCE_COMMENTS", vals);
        }

        private static string MergeChainSrc()
        {
            string path = Path.Combine(FrameworkCoreTests.RepoRoot(), "src", "DCAccelerate", "Lib", "MergePipes.Revit.cs");
            string src = File.ReadAllText(path);
            int start = src.IndexOf("public static MergeResult MergeChain(", StringComparison.Ordinal);
            Assert.True(start >= 0, "MergeChain not found");
            return src.Substring(start);      // MergeChain is the file's last method
        }

        [Fact]
        public void test_snapshot_taken_before_the_donor_dies()
        {
            string mc = MergeChainSrc();
            int snap = mc.IndexOf("donorVals = new", StringComparison.Ordinal);
            int start = mc.IndexOf("t.Start()", StringComparison.Ordinal);
            Assert.True(snap >= 0 && start >= 0);
            Assert.True(snap < start,
                        "donor params must be read before the transaction deletes the donor");
        }

        [Fact]
        public void test_segment_applied_before_diameter()
        {
            string mc = MergeChainSrc();
            int write = mc.IndexOf("WriteParam(newHost", StringComparison.Ordinal);
            int dia = mc.IndexOf("RBS_PIPE_DIAMETER_PARAM", StringComparison.Ordinal);
            Assert.True(write >= 0 && dia >= 0);
            Assert.True(write < dia,
                        "the segment must land before the diameter so the size survives the segment switch");
        }

        // ------------------------------------------------------------------
        // ParamSnapshot - ReadParam / WriteParam behave on stub parameters
        // ------------------------------------------------------------------

        /// <summary>Minimal stand-in for a Revit Parameter.</summary>
        private sealed class StubParam : MergePipes.IParam
        {
            public object V;
            public StubParam(object value = null, string storage = "Double", bool readOnly = false)
            {
                V = value;
                StorageType = storage;
                IsReadOnly = readOnly;
                HasValue = value != null;
            }
            public bool HasValue { get; }
            public bool IsReadOnly { get; }
            public string StorageType { get; }
            public double AsDouble() { return (double)V; }
            public int AsInteger() { return (int)V; }
            public string AsString() { return (string)V; }
            public object AsElementId() { return V; }
            public void Set(object v)
            {
                if (IsReadOnly) throw new InvalidOperationException("read-only");
                V = v;
            }
        }

        private sealed class StubElement : MergePipes.IParamHost
        {
            private readonly Dictionary<object, StubParam> _params;
            public StubElement(Dictionary<object, StubParam> p) { _params = p; }
            public MergePipes.IParam GetParameter(object bip)
            {
                StubParam p;
                return _params.TryGetValue(bip, out p) ? p : null;
            }
        }

        private static StubElement El(StubParam p)
        {
            return new StubElement(new Dictionary<object, StubParam> { { "BIP", p } });
        }

        [Fact]
        public void test_round_trip_by_storage_type()
        {
            var cases = new (string storage, object value)[]
            {
                ("Double", 0.5), ("Integer", 3), ("String", "MH-12"), ("ElementId", 4242),
            };
            foreach (var (storage, value) in cases)
            {
                StubElement src = El(new StubParam(value, storage));
                var dstP = new StubParam(null, storage);
                StubElement dst = El(dstP);
                object got = MergePipes.ReadParam(src, "BIP");
                Assert.Equal(value, got);
                MergePipes.WriteParam(dst, "BIP", got);
                Assert.Equal(value, dstP.V);
            }
        }

        [Fact]
        public void test_unset_param_reads_none_and_writes_nothing()
        {
            StubElement src = El(new StubParam(null));
            Assert.Null(MergePipes.ReadParam(src, "BIP"));
            var dstP = new StubParam(1.0);
            MergePipes.WriteParam(El(dstP), "BIP", null);
            Assert.Equal(1.0, dstP.V);
        }

        [Fact]
        public void test_missing_and_readonly_params_are_safe()
        {
            var empty = new StubElement(new Dictionary<object, StubParam>());
            Assert.Null(MergePipes.ReadParam(empty, "BIP"));
            MergePipes.WriteParam(empty, "BIP", 2.0);      // no param: no-op
            var ro = new StubParam(1.0, readOnly: true);
            MergePipes.WriteParam(El(ro), "BIP", 2.0);
            Assert.Equal(1.0, ro.V);
        }

        // ------------------------------------------------------------------
        // added: edge cases of the pure helpers
        // ------------------------------------------------------------------

        [Fact]
        public void Read_param_empty_or_null_string_reads_empty()
        {
            Assert.Equal("", MergePipes.ReadParam(El(new StubParam("", "String")), "BIP"));
            Assert.Null(MergePipes.ReadParam(El(new StubParam(1.0, "None")), "BIP"));
        }

        [Fact]
        public void Regrade_negative_slope_unchanged_and_tie_pins_first_as_bottom()
        {
            Assert.Equal((E0, E1), MergePipes.RegradeExtremes(E0, E1, -5.0));
            P3 a0 = (0.0, 0.0, 5.0), b0 = (30.0, 40.0, 5.0);
            var (a, b) = MergePipes.RegradeExtremes(a0, b0, 100.0, "bottom");
            Assert.Equal(a0, a);
            Assert.Equal(5.5, b.z);
            (a, b) = MergePipes.RegradeExtremes(a0, b0, 100.0, "top");
            Assert.Equal(b0, b);      // the tie makes e0 the bottom, so "top" pins e1
            Assert.Equal(4.5, a.z);
        }

        [Fact]
        public void Classify_keeps_the_dicts_order()
        {
            var links = new List<KeyValuePair<long, List<long>>>
            {
                new KeyValuePair<long, List<long>>(300, new List<long> { 1, 9 }),
                new KeyValuePair<long, List<long>>(100, new List<long> { 2, 1 }),
                new KeyValuePair<long, List<long>>(200, new List<long> { 2 }),
                new KeyValuePair<long, List<long>>(50, new List<long> { 1, 2, 2 }),
            };
            var (internalIds, boundary) = MergePipes.ClassifyFittings(links, new long[] { 1, 2 });
            Assert.Equal(new long[] { 100, 50 }, internalIds);
            Assert.Equal(new long[] { 300, 200 }, boundary);
        }

        [Fact]
        public void Ipy_key_order_is_the_hash_slot_order()
        {
            // IronPython 2.7: d = {}; for k in [9, 2, 16, 0]: d[k] = ... -> keys [0, 9, 2, 16]
            Assert.Equal(new long[] { 0, 9, 2, 16 }, MergePipes.IpyKeyOrder(new long[] { 9, 2, 16, 0, 9 }));
            // beyond the 32-bit range: insertion order
            Assert.Equal(new long[] { 5000000000L, 3 }, MergePipes.IpyKeyOrder(new long[] { 5000000000L, 3, 5000000000L }));
        }

        // ------------------------------------------------------------------
        // added: differential checks against the real IronPython 2.7 run of
        // the module's pure functions (MergePipesGoldenData.cs)
        // ------------------------------------------------------------------

        public static IEnumerable<object[]> GoldenCases()
        {
            return MergePipesGoldenData.Cases.Select(c => new object[] { c.Name });
        }

        private static void SameP3(long[] bits, int at, P3 p, string what)
        {
            Ulp.Same(bits[at], p.x, what + ".x");
            Ulp.Same(bits[at + 1], p.y, what + ".y");
            Ulp.Same(bits[at + 2], p.z, what + ".z");
        }

        [Theory]
        [MemberData(nameof(GoldenCases))]
        public void Golden_chains_extremes_gaps_and_regrades(string name)
        {
            MergePipesGoldenData.Case c = MergePipesGoldenData.Cases.Single(x => x.Name == name);
            var rows = new List<Row>();
            for (int i = 0; i < c.Rows.Length; i++)
            {
                double[] r = c.Rows[i];
                rows.Add(MakeRow(c.Ids[i], (r[0], r[1], r[2]), (r[3], r[4], r[5]), r[6]));
            }
            var (chains, singles) = MergePipes.GroupCollinear(rows);
            Assert.Equal(c.Chains.Length, chains.Count);
            for (int k = 0; k < chains.Count; k++)
                Assert.Equal(c.Chains[k], chains[k].Select(r => r.Id).ToArray());
            Assert.Equal(c.Singles, singles.Select(r => r.Id).ToArray());

            for (int k = 0; k < chains.Count; k++)
            {
                var (a, b) = MergePipes.ChainExtremes(chains[k]);
                SameP3(c.Extremes[k], 0, a, "extreme a");
                SameP3(c.Extremes[k], 3, b, "extreme b");

                var gaps = MergePipes.ChainGaps(chains[k]);
                Assert.Equal(c.Gaps[k].Length, gaps.Count * 2);
                for (int g = 0; g < gaps.Count; g++)
                {
                    Ulp.Same(c.Gaps[k][2 * g], gaps[g].gapFt, "gap");
                    Ulp.Same(c.Gaps[k][2 * g + 1], gaps[g].atFt, "at");
                }

                var (e0, e1) = MergePipes.RegradeExtremes(a, b, 150.0, "bottom");
                SameP3(c.RegradeBottom[k], 0, e0, "bottom e0");
                SameP3(c.RegradeBottom[k], 3, e1, "bottom e1");
                (e0, e1) = MergePipes.RegradeExtremes(a, b, 80.0, "top");
                SameP3(c.RegradeTop[k], 0, e0, "top e0");
                SameP3(c.RegradeTop[k], 3, e1, "top e1");
            }
        }
    }
}
