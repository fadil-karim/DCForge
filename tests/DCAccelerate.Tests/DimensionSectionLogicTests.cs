using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The pure helpers of Dimension Section (06_DimensionSection.pushbutton).
    /// pyMEP has no tests for this script: the expected values come from the
    /// original functions (_section_cross_point, _group, _bbox_frame,
    /// _inside_model_bb, _frame_at pulled out by AST and run with stand-in
    /// XYZ / element classes) and, for the report texts, from the script's
    /// format expressions run under IronPython 2.7.
    /// </summary>
    public class DimensionSectionLogicTests
    {
        private static (double, double, double) V(double x, double y, double z)
        {
            return (x, y, z);
        }

        public static IEnumerable<object[]> CrossCases()
        {
            yield return new object[] { V(0, 0, 0), V(10, 0, 0), V(3.3, 1, 1), V(1, 0, 0), V(3.3, 0.0, 0.0) };
            yield return new object[]
            {
                V(1, 2, 3), V(4, -5, 6.5), V(2, 0, 0), V(0.6, 0.8, 0),
                V(1.789473684210526, 0.15789473684210575, 3.921052631578947),
            };
            // clamped to the far end / the near end
            yield return new object[] { V(1, 2, 3), V(4, 5, 6), V(0, 0, 100), V(0, 0, 1), V(4.0, 5.0, 6.0) };
            yield return new object[] { V(1, 2, 3), V(4, 5, 6), V(0, 0, -100), V(0, 0, 1), V(1.0, 2.0, 3.0) };
            // parallel to the plane: the midpoint
            yield return new object[] { V(1, 2, 3), V(4, 5, 3), V(0, 0, 7), V(0, 0, 1), V(2.5, 3.5, 3.0) };
            yield return new object[]
            {
                V(0.1, 0.2, 0.3), V(0.7, -0.11, 0.9), V(0.33, 0.21, 0.45),
                V(0.267261241912424, 0.534522483824849, 0.801783725737273),
                V(0.3359550561797753, 0.07808988764044944, 0.5359550561797753),
            };
        }

        [Theory]
        [MemberData(nameof(CrossCases))]
        public void SectionCrossPoint_matches_the_script((double, double, double) p0, (double, double, double) p1,
                                                         (double, double, double) origin,
                                                         (double, double, double) normal,
                                                         (double, double, double) want)
        {
            var got = DimensionSectionLogic.SectionCrossPoint(p0, p1, origin, normal);
            Assert.Equal(want.Item1, got.x);
            Assert.Equal(want.Item2, got.y);
            Assert.Equal(want.Item3, got.z);
        }

        [Fact]
        public void Group_clusters_on_the_first_member_and_sorts_by_key()
        {
            var items = new List<(string name, double k)>
            {
                ("a", 0.0), ("b", 0.1), ("c", 0.16), ("d", -0.2), ("e", 0.05), ("f", 0.31), ("g", 0.15),
            };
            var cl = DimensionSectionLogic.Group(items, it => it.k, 0.15);
            Assert.Equal(new[] { -0.2, 0.0, 0.16 }, cl.Select(c => c.K).ToArray());
            Assert.Equal(new[] { "d" }, cl[0].Items.Select(i => i.name).ToArray());
            Assert.Equal(new[] { "a", "b", "e", "g" }, cl[1].Items.Select(i => i.name).ToArray());
            Assert.Equal(new[] { "c", "f" }, cl[2].Items.Select(i => i.name).ToArray());
            Assert.Empty(DimensionSectionLogic.Group(new List<double>(), x => x, 1.0));
        }

        [Fact]
        public void Extent_of_a_box_in_the_view_frame_matches_bbox_frame()
        {
            var right = V(0.6, 0.8, 0.0);
            var up = V(0.0, 0.0, 1.0);
            var e = DimensionSectionLogic.Extent(DimensionSectionLogic.BoxCorners(V(1, -2, 3), V(4.5, 6.25, 9)),
                                                 p => DimensionSectionLogic.Along(p, right),
                                                 p => DimensionSectionLogic.Along(p, up));
            Assert.Equal(-1.0, e.minR);
            Assert.Equal(7.699999999999999, e.maxR);
            Assert.Equal(3.0, e.minU);
            Assert.Equal(9.0, e.maxU);
        }

        [Fact]
        public void BoxCorners_follow_the_x_y_z_loop_order()
        {
            var c = DimensionSectionLogic.BoxCorners(V(0, 0, 0), V(1, 2, 3));
            Assert.Equal(8, c.Count);
            Assert.Equal(V(0, 0, 0), c[0]);
            Assert.Equal(V(0, 0, 3), c[1]);
            Assert.Equal(V(0, 2, 0), c[2]);
            Assert.Equal(V(1, 0, 0), c[4]);
            Assert.Equal(V(1, 2, 3), c[7]);
        }

        [Fact]
        public void InsideBox_matches_inside_model_bb()
        {
            var mn = V(0, 0, 0);
            var mx = V(1, 2, 3);
            Assert.True(DimensionSectionLogic.InsideBox(mn, mx, V(-0.5, 0, 0), 0.5));
            Assert.False(DimensionSectionLogic.InsideBox(mn, mx, V(-0.5000001, 0, 0), 0.5));
            Assert.True(DimensionSectionLogic.InsideBox(mn, mx, V(1.5, 2.5, 3.5), 0.5));
            Assert.False(DimensionSectionLogic.InsideBox(mn, mx, V(0.5, 1, 3.6), 0.5));
            Assert.True(DimensionSectionLogic.InsideBox(mn, mx, V(0.2, -0.4, 1), 0.5));
        }

        [Fact]
        public void At_matches_frame_at()
        {
            var right = V(0.6, 0.8, 0.0);
            var up = V(0.0, 0.0, 1.0);
            var anchor = V((1 + 4.5) * 0.5, (-2 + 6.25) * 0.5, (3 + 9) * 0.5);
            double aR = DimensionSectionLogic.Along(anchor, right);
            double aU = DimensionSectionLogic.Along(anchor, up);
            var p = DimensionSectionLogic.At(anchor, right, up, aR, aU, 1.25, -3.5);
            Assert.Equal(1.49, p.x);
            Assert.Equal(0.44499999999999984, p.y);
            Assert.Equal(-3.5, p.z);
        }

        [Fact]
        public void ExtentFromPlanes_needs_two_planes_a_direction()
        {
            var box = (-1.0, 2.0, -3.0, 4.0);
            var e = DimensionSectionLogic.ExtentFromPlanes(box, new List<double> { 0.5, -0.25, 1.5 }, new List<double> { 7.0 });
            Assert.Equal((-0.25, 1.5, -3.0, 4.0, "planes", "box"), e);
            e = DimensionSectionLogic.ExtentFromPlanes(box, new List<double>(), new List<double> { 2.0, -2.0 });
            Assert.Equal((-1.0, 2.0, -2.0, 2.0, "box", "planes"), e);
            Assert.Equal("extent across: box, up: planes", DimensionSectionLogic.ExtentNote("box", "planes"));
        }

        [Fact]
        public void OutsidePlanes_matches_positions_to_planes()
        {
            double tol = 100.0 / 304.8;
            // z1..z4 at 0, 1, 2, 5 ft; the box reaches 0..3 ft: z4 is outside
            var pos = new[] { 0.0, 1.0, 2.0, 5.0 };
            Assert.Equal(new[] { 3 }, DimensionSectionLogic.OutsidePlanes(pos, 4, 0.0, 3.0, tol, null, null));
            Assert.Equal(new[] { 3 }, DimensionSectionLogic.OutsidePlanes(pos, 4, 0.0, 3.0, tol, 0.0, 5.0));
            // positions read back in any order give the same planes
            Assert.Equal(new[] { 3 },
                         DimensionSectionLogic.OutsidePlanes(new[] { 5.0, 2.0, 1.0, 0.0 }, 4, 0.0, 3.0, tol, null, null));
            // x1 on the right of a section looking the other way: the lowest
            // position is the last plane
            Assert.Equal(new[] { 3 }, DimensionSectionLogic.OutsidePlanes(new[] { -2.0, 1.0, 2.0, 3.0 }, 4, 0.0, 3.0,
                                                                         tol, 3.0, -2.0));
            Assert.Equal(new[] { 0 }, DimensionSectionLogic.OutsidePlanes(new[] { -2.0, 1.0, 2.0, 3.0 }, 4, 0.0, 3.0,
                                                                         tol, -2.0, 3.0));
            // both ends outside, falling numbers
            Assert.Equal(new[] { 4, 0 }, DimensionSectionLogic.OutsidePlanes(new[] { -1.0, 0.5, 1.0, 2.0, 4.0 }, 5,
                                                                            0.0, 3.0, tol, 4.0, -1.0));
            // on the outline, and just inside the tolerance beyond it: kept
            Assert.Empty(DimensionSectionLogic.OutsidePlanes(new[] { 0.0, 3.0 }, 2, 0.0, 3.0, tol, null, null));
            Assert.Empty(DimensionSectionLogic.OutsidePlanes(new[] { -0.32, 3.32 }, 2, 0.0, 3.0, tol, null, null));
            Assert.Equal(new[] { 0, 1 },
                         DimensionSectionLogic.OutsidePlanes(new[] { -0.33, 3.33 }, 2, 0.0, 3.0, tol, null, null));
            // a direct (two-reference) string: first and last plane only
            Assert.Equal(new[] { 1 }, DimensionSectionLogic.OutsidePlanes(new[] { 0.0, 5.0 }, 2, 0.0, 3.0, tol, null, null));
            // positions that do not match the planes: nothing is dropped
            Assert.Empty(DimensionSectionLogic.OutsidePlanes(new[] { 0.0, 5.0 }, 3, 0.0, 3.0, tol, null, null));
            Assert.Empty(DimensionSectionLogic.OutsidePlanes(new double[0], 2, 0.0, 3.0, tol, null, null));
        }

        [Fact]
        public void StringOrder_puts_the_natural_side_first()
        {
            Assert.Equal(new[] { "vertical", "horizontal" }, DimensionSectionLogic.StringOrder("z"));
            Assert.Equal(new[] { "horizontal", "vertical" }, DimensionSectionLogic.StringOrder("x"));
            Assert.Equal(new[] { "horizontal", "vertical" }, DimensionSectionLogic.StringOrder("y"));
        }

        [Fact]
        public void Pipe_string_texts()
        {
            Assert.Equal("pipes + conduits + ducts",
                         DimensionSectionLogic.PipesLabel(new object[] { "pipe", "conduit", "duct" }));
            Assert.Equal("conduits", DimensionSectionLogic.PipesLabel(new object[] { "conduit" }));
            Assert.Equal("3 pipes + ducts outside the chamber ignored",
                         DimensionSectionLogic.RejectedNote(3, "pipes + ducts"));
            Assert.Equal("7 run(s), 3 column(s) x 2 row(s)", DimensionSectionLogic.BankText(7, 3, 2));
            Assert.Equal("columns skipped (single column)", DimensionSectionLogic.ChainSkippedText("columns"));
            Assert.Equal("rows skipped (single row)", DimensionSectionLogic.ChainSkippedText("rows"));
            Assert.Equal("2 column(s) gave no centreline reference", DimensionSectionLogic.NoCentrelineNote(2, "columns"));
            Assert.Equal("2 row(s) gave no centreline reference", DimensionSectionLogic.NoCentrelineNote(2, "rows"));
            Assert.Equal("setting-out x1, y1 NOT created (no plane given)",
                         DimensionSectionLogic.SettingOutNotCreatedText("x1, y1", new List<string>()));
            Assert.Equal("setting-out x1, y1 NOT created (x1 not in the family; y1 does not face this view)",
                         DimensionSectionLogic.SettingOutNotCreatedText(
                             "x1, y1", new List<string> { "x1 not in the family", "y1 does not face this view" }));
        }

        [Fact]
        public void Plane_string_texts()
        {
            Assert.Equal("z 1-: created z1 to z3 (chain of 3, vertical)",
                         DimensionSectionLogic.RuleCreatedText("z 1-", new List<string> { "z1", "z2", "z3" }, true,
                                                               "vertical", new List<string>(), new List<string>(),
                                                               new List<string>()));
            Assert.Equal("x 1-5: created x1 to x5 (direct, horizontal), skipped x3, outside the outline: x0, x9, " +
                         "not in family: x4, x5",
                         DimensionSectionLogic.RuleCreatedText("x 1-5", new List<string> { "x1", "x5" }, false,
                                                               "horizontal", new List<string> { "x3" },
                                                               new List<string> { "x0", "x9" },
                                                               new List<string> { "x4", "x5" }));
            Assert.Equal("y all: only 1 usable plane(s)",
                         DimensionSectionLogic.UsablePlanesText("y all", 1, new List<string>()));
            Assert.Equal("y 2,3: only 0 usable plane(s) (missing y2, y3)",
                         DimensionSectionLogic.UsablePlanesText("y 2,3", 0, new List<string> { "y2", "y3" }));
            Assert.Equal("only z2 can be dimensioned here",
                         DimensionSectionLogic.TooFewUsableText(new List<string> { "z2" }));
            Assert.Equal("none of the planes can be dimensioned here",
                         DimensionSectionLogic.TooFewUsableText(new List<string>()));
            Assert.Equal("z 1-", DimensionSectionLogic.RuleLabel("z", "1-"));
        }

        [Fact]
        public void SplitWanted_keeps_the_spec_order_for_missing_and_sorts_the_rest()
        {
            var found = new HashSet<long> { 1, 2, 5 };
            List<long> wanted = ChamberSections.WantedNumbers(ChamberSections.ParsePlaneSpec("5,1-3"), found);
            var s = DimensionSectionLogic.SplitWanted("z", wanted, found);
            Assert.Equal(new[] { "z3" }, s.missing.ToArray());
            Assert.Equal(new long[] { 1, 2, 5 }, s.present.ToArray());
        }

        [Fact]
        public void Report_texts()
        {
            var rules = new List<object>
            {
                ChamberSections.NormaliseRule(new JObj { { "axis", "z" }, { "spec", "1-" } }),
                ChamberSections.PipesRule(new JArr { "pipe" }, true, false),
            };
            Assert.Equal("**Sections:** 2  |  **Dimension type:** RHD_2.5  |  **Strings created:** 5  |  " +
                         "**Rules:** z  1-  chain  (skip missing)  (inside the outline); pipes  centrelines: columns above",
                         DimensionSectionLogic.SummaryLine(2, "RHD_2.5", 5, rules.Select(ChamberSections.RuleLabel)));
            Assert.Equal("**Sections:** 0  |  **Dimension type:** (view default)  |  **Strings created:** 0  |  " +
                         "**Rules:** none",
                         DimensionSectionLogic.SummaryLine(0, null, 0, new string[0]));
            Assert.Equal("- Dimension type 'RHD_2.5' was not found; the view default was used.",
                         DimensionSectionLogic.MissingTypeLine("RHD_2.5"));
            Assert.Equal(new object[] { "S1", "-", "-", "" },
                         DimensionSectionLogic.ReportRow("S1", "", new List<string>(), new List<string>()));
            Assert.Equal(new object[] { "S2", "MH1", "a | b", "n1; n2" },
                         DimensionSectionLogic.ReportRow("S2", "MH1", new List<string> { "a", "b" },
                                                         new List<string> { "n1", "n2" }));
        }

        [Fact]
        public void Tolerances_and_margin_are_the_scripts()
        {
            Assert.Equal(300.0, DimensionSectionLogic.DUCT_MARGIN_MM);
            Assert.Equal(50.0, DimensionSectionLogic.COL_TOL_MM);
            Assert.Equal(50.0, DimensionSectionLogic.ROW_TOL_MM);
            Assert.Equal(304.8, DimensionSectionLogic.MM_PER_FOOT);
        }
    }
}
