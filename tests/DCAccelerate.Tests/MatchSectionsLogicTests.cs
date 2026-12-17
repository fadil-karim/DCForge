using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;
using ML = DCAccelerate.Lib.MatchSectionsLogic;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The pure parts of the Match Sections script (no Python tests exist
    /// for it): expected values come from running the script's own
    /// functions (extracted by AST) and its matching / rename-plan code on
    /// the same inputs under IronPython 2.7 and CPython.
    /// </summary>
    public class MatchSectionsLogicTests
    {
        private static void Near(double expected, double actual)
        {
            Assert.True(Math.Abs(expected - actual) <= 1e-12 * Math.Max(1.0, Math.Abs(expected)),
                        Py.Fmt("{0!r} != {1!r}", expected, actual));
        }

        [Theory]
        [InlineData("GLT_MV CHAMBER SECTION SIDE A", "A")]
        [InlineData("section side b", "B")]
        [InlineData("SIDE_A", "A")]
        [InlineData("SIDEC", null)]
        [InlineData("Foo_A", "A")]
        [InlineData("Foo B ", "B")]
        [InlineData("Foo", null)]
        [InlineData("", null)]
        [InlineData(null, null)]
        [InlineData("SIDE  _ B x", "B")]
        [InlineData("Inside view A", "A")]
        [InlineData("BESIDE", null)]
        [InlineData("A SIDE", null)]
        [InlineData("x_b", "B")]
        public void Side_from_type_name(string name, string expected)
        {
            Assert.Equal(expected, ML.SideFromTypeName(name));
        }

        [Fact]
        public void Sanitize_and_unique_name()
        {
            Assert.Equal("K1_2", ML.Sanitize("K1:2"));
            Assert.Equal("a_b__c__d_e_f_g_h_i_j_k", ML.Sanitize(" a{b}[c]|d;e<f>g?h`i~j\\k "));
            Assert.Equal("LV1/Z1", ML.Sanitize("LV1/Z1"));
            Assert.Equal("A_3", ML.UniqueName("A", new HashSet<string> { "A", "A_2" }));
            Assert.Equal("B", ML.UniqueName("B", new HashSet<string> { "A" }));
            Assert.Equal(25.0, ML.Dist2((1.0, 2.0), (4.0, 6.0)));
        }

        private static readonly List<(double x, double y)> Chambers = new List<(double x, double y)>
        {
            (0.0, 0.0), (10.0, 0.0), (0.0, 10.0),
        };

        private static readonly List<ML.SectionPoint> Sections = new List<ML.SectionPoint>
        {
            new ML.SectionPoint(1, 1.0, 0.0), new ML.SectionPoint(2, 9.0, 0.0), new ML.SectionPoint(3, 0.5, 0.5),
            new ML.SectionPoint(4, 0.0, 9.0), new ML.SectionPoint(5, 0.2, 0.0), new ML.SectionPoint(6, 100.0, 100.0),
            new ML.SectionPoint(7, 0.0, 11.0),
        };

        private static readonly Dictionary<long, string> Sides = new Dictionary<long, string>
        {
            { 1, "A" }, { 2, "A" }, { 3, "B" }, { 4, "A" }, { 5, "A" }, { 6, "B" }, { 7, "B" },
        };

        private static readonly string[] Names = { "s1", "s2", "LV1/Z1 SIDE B", "s4", "s5", "s6", "s7" };
        private static readonly string[] Marks = { "LV1/Z1", null, "K1:2" };

        [Fact]
        public void Greedy_matching_closest_first_one_side_per_chamber()
        {
            List<ML.Pair> pairs = ML.MatchNearest(Chambers, Sections, Sides, null);
            Assert.Equal(new long[] { 5, 3, 2, 4, 7, 6 }, pairs.Select(p => Sections[p.Section].Sid));
            Assert.Equal(new[] { 0, 0, 1, 2, 2, 1 }, pairs.Select(p => p.Chamber));
            Assert.Equal(new[] { "A", "B", "A", "A", "B", "B" }, pairs.Select(p => p.Side));
            double[] dists = { 0.2, 0.7071067811865476, 1.0, 1.0, 1.0, 134.5362404707371 };
            for (int i = 0; i < dists.Length; i++) Near(dists[i], pairs[i].Dist);

            List<ML.Pair> limited = ML.MatchNearest(Chambers, Sections, Sides, 4.0);
            Assert.Equal(new long[] { 5, 3, 2, 4, 7 }, limited.Select(p => Sections[p.Section].Sid));
        }

        [Fact]
        public void Nothing_matched_message()
        {
            double? nearest = ML.NearestDistance(Chambers, Sections);
            Assert.Equal("No sections matched a 'Fam : T' instance.\n\nClosest chamber-to-section distance: 61 mm.",
                         ML.NoMatchMessage("Fam : T", nearest, null));
            Assert.Equal("No sections matched a 'Fam : T' instance.\n\nClosest chamber-to-section distance: 61 mm." +
                         "\nThis exceeds your max distance - raise it and re-run.",
                         ML.NoMatchMessage("Fam : T", nearest, 0.01));
            Assert.Null(ML.NearestDistance(Chambers, new List<ML.SectionPoint>()));
            Assert.Equal("No sections matched a 'X' instance.", ML.NoMatchMessage("X", null, null));
        }

        [Fact]
        public void Rename_plan_sorted_and_unique()
        {
            List<ML.Pair> pairs = ML.MatchNearest(Chambers, Sections, Sides, null);
            var planned = ML.PlanRenames(pairs.Select(p => (Sections[p.Section].Sid, Names[p.Section],
                                                            Marks[p.Chamber], p.Side, p.Dist)));
            Assert.Equal(new[] { "s2", "s6" }, planned.noMark);
            ML.AssignNames(planned.plan, new[] { "LV1/Z1 SIDE A", "K1_2 SIDE B", "other" });
            Assert.Equal(new long[] { 4, 7, 5, 3 }, planned.plan.Select(r => r.Sid));
            Assert.Equal(new[] { "K1_2 SIDE A", "K1_2 SIDE B", "LV1/Z1 SIDE A", "LV1/Z1 SIDE B" },
                         planned.plan.Select(r => r.Base));
            Assert.Equal(new[] { "K1_2 SIDE A", "K1_2 SIDE B_2", "LV1/Z1 SIDE A_2", "LV1/Z1 SIDE B" },
                         planned.plan.Select(r => r.New));
            Assert.Equal(new[] { true, true, true, false }, planned.plan.Select(r => r.Changed));

            Assert.Equal("-", ML.PreviewNewName(false, planned.plan[0]));
            Assert.Equal("<no Mark - not renamed>", ML.PreviewNewName(true, null));
            Assert.Equal("K1_2 SIDE B_2", ML.PreviewNewName(true, planned.plan[1]));
            Assert.Equal("(already ok)", ML.PreviewNewName(true, planned.plan[3]));
        }

        [Fact]
        public void RenamePassFollowsIronPythonDictOrder()
        {
            // temp_map = {}; filled with these section ids in this order;
            // IronPython 2.7.12 printed list(temp_map.keys()) as below
            var order = MergePipes.IpyKeyOrder(new List<long> { 5000123, 12, 300, 4000001, 77 });
            Assert.Equal(new List<long> { 300, 4000001, 12, 77, 5000123 }, order);
        }
    }
}
