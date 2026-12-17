using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;
using Frame = ((double x, double y, double z) origin, (double x, double y, double z) right, (double x, double y, double z) up, (double x, double y, double z) look);
using SC = DCAccelerate.Lib.SectionCut;
using Vec3 = (double x, double y, double z);

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Port of tests/test_section_cut.py, one test per Python test: the pure
    /// section-cut maths behind Create Chamber Sections' 'does this side cut
    /// any pipework?' check - centreline-vs-crop-frame crossing, fitting box
    /// straddle, and the survivor re-lettering. The Python test classes are
    /// the name prefixes here.
    /// </summary>
    public class SectionCutTests
    {
        // Side A of a chamber centred at the origin: plane at x = +10 looking back
        // along -X; right = up x look = (0, -1, 0). Crop is 3 wide / 2 high each way.
        internal static readonly Frame FA = ((10.0, 0.0, 0.0), (0.0, -1.0, 0.0), (0.0, 0.0, 1.0), (-1.0, 0.0, 0.0));
        internal const double HW = 3.0, HH = 2.0;

        private static (Vec3 origin, Vec3 right, Vec3 up, Vec3 look, Vec3 outward) RotatedFrame(double angleDeg,
                                                                                               double offset = 10.0)
        {
            double a = Py.Radians(angleDeg);
            Vec3 outward = (Math.Cos(a), Math.Sin(a), 0.0);
            Vec3 origin = (outward.x * offset, outward.y * offset, 0.0);
            Vec3 look = (-outward.x, -outward.y, 0.0);
            Vec3 up = (0.0, 0.0, 1.0);
            Vec3 right = (up.y * look.z - up.z * look.y,
                          up.z * look.x - up.x * look.z,
                          up.x * look.y - up.y * look.x);
            return (origin, right, up, look, outward);
        }

        private static void AlmostEqual(double expected, double actual)
        {
            ChamberSectionsTests.AlmostEqual(expected, actual);
        }

        // ------------------------------------------------------------------
        // class ToLocal
        // ------------------------------------------------------------------

        [Fact]
        public void ToLocal_axes()
        {
            Assert.Equal((0.0, 0.0, 0.0), SC.ToLocal(FA, (10.0, 0.0, 0.0)));
            var l = SC.ToLocal(FA, (4.0, 2.0, 5.0));
            AlmostEqual(-2.0, l.x);   // +Y world is -right
            AlmostEqual(5.0, l.y);
            AlmostEqual(6.0, l.z);    // 6 in front of the plane
        }

        // ------------------------------------------------------------------
        // class SegmentCut
        // ------------------------------------------------------------------

        [Fact]
        public void SegmentCut_run_through_plane_inside_crop()
        {
            Assert.True(SC.SegmentCut(FA, (0, 0, 0), (20, 0, 0), HW, HH));
            // direction does not matter
            Assert.True(SC.SegmentCut(FA, (20, 0, 0), (0, 0, 0), HW, HH));
        }

        [Fact]
        public void SegmentCut_crossing_outside_width()
        {
            Assert.False(SC.SegmentCut(FA, (0, 5, 0), (20, 5, 0), HW, HH));
        }

        [Fact]
        public void SegmentCut_radius_widens_crop()
        {
            Assert.True(SC.SegmentCut(FA, (0, 5, 0), (20, 5, 0), HW, HH, radius: 2.5));
        }

        [Fact]
        public void SegmentCut_crossing_outside_height()
        {
            Assert.False(SC.SegmentCut(FA, (0, 0, 5), (20, 0, 5), HW, HH));
            Assert.False(SC.SegmentCut(FA, (0, 0, -5), (20, 0, -5), HW, HH));
        }

        [Fact]
        public void SegmentCut_parallel_run_beyond_plane()
        {
            // runs along the side wall, half a unit inside the plane
            Assert.False(SC.SegmentCut(FA, (10.5, -1, 0), (10.5, 1, 0), HW, HH));
        }

        [Fact]
        public void SegmentCut_parallel_run_within_radius_band()
        {
            Assert.True(SC.SegmentCut(FA, (10.5, -1, 0), (10.5, 1, 0), HW, HH, radius: 0.6));
        }

        [Fact]
        public void SegmentCut_parallel_run_in_band_but_outside_crop()
        {
            Assert.False(SC.SegmentCut(FA, (10.0, 4, 0), (10.0, 6, 0), HW, HH));
        }

        [Fact]
        public void SegmentCut_run_stopping_short_of_plane()
        {
            // comes from the chamber side and ends before the plane
            Assert.False(SC.SegmentCut(FA, (0, 0, 0), (9.5, 0, 0), HW, HH));
            // or approaches from outside and ends before it
            Assert.False(SC.SegmentCut(FA, (20, 0, 0), (10.5, 0, 0), HW, HH));
        }

        [Fact]
        public void SegmentCut_run_ending_on_plane_counts()
        {
            Assert.True(SC.SegmentCut(FA, (0, 0, 0), (10.0, 0, 0), HW, HH));
            Assert.True(SC.SegmentCut(FA, (0, 0, 0), (9.5, 0, 0), HW, HH, radius: 0.5));
        }

        [Fact]
        public void SegmentCut_rotated_chamber()
        {
            var rf = RotatedFrame(37.0);
            Frame frame = (rf.origin, rf.right, rf.up, rf.look);
            Vec3 outward = rf.outward;
            Vec3 p0 = (0.0, 0.0, 0.0);
            Vec3 p1 = (outward.x * 30.0, outward.y * 30.0, 0.0);
            Assert.True(SC.SegmentCut(frame, p0, p1, HW, HH));
            // the same run rotated 90 deg runs parallel to the plane: no cut
            Vec3 perp = (-outward.y, outward.x, 0.0);
            Vec3 q0 = (perp.x * -30.0, perp.y * -30.0, 0.0);
            Vec3 q1 = (perp.x * 30.0, perp.y * 30.0, 0.0);
            Assert.False(SC.SegmentCut(frame, q0, q1, HW, HH));
        }

        [Fact]
        public void SegmentCut_none_radius()
        {
            Assert.True(SC.SegmentCut(FA, (0, 0, 0), (20, 0, 0), HW, HH, radius: null));
        }

        // ------------------------------------------------------------------
        // class PolylineCut
        // ------------------------------------------------------------------

        [Fact]
        public void PolylineCut_flex_run()
        {
            var pts = new Vec3[] { (0, 0, 0), (5, 1, 0), (9, 1.5, 0), (14, 1.0, 0) };
            Assert.True(SC.PolylineCut(FA, pts, HW, HH));
        }

        [Fact]
        public void PolylineCut_flex_run_that_turns_back()
        {
            var pts = new Vec3[] { (0, 0, 0), (5, 1, 0), (9, 1.5, 0), (5, 3.0, 0) };
            Assert.False(SC.PolylineCut(FA, pts, HW, HH));
        }

        [Fact]
        public void PolylineCut_degenerate()
        {
            Assert.False(SC.PolylineCut(FA, new Vec3[0], HW, HH));
            Assert.False(SC.PolylineCut(FA, new Vec3[] { (10, 0, 0) }, HW, HH));
        }

        // ------------------------------------------------------------------
        // class BoxCut
        // ------------------------------------------------------------------

        [Fact]
        public void BoxCut_straddling_box()
        {
            Assert.True(SC.BoxCut(FA, (9, -1, -1), (11, 1, 1), HW, HH));
        }

        [Fact]
        public void BoxCut_box_beyond_plane()
        {
            Assert.False(SC.BoxCut(FA, (11, -1, -1), (13, 1, 1), HW, HH));
        }

        [Fact]
        public void BoxCut_box_behind_plane()
        {
            Assert.False(SC.BoxCut(FA, (5, -1, -1), (9, 1, 1), HW, HH));
        }

        [Fact]
        public void BoxCut_straddling_but_outside_crop()
        {
            Assert.False(SC.BoxCut(FA, (9, 4, -1), (11, 6, 1), HW, HH));
            Assert.False(SC.BoxCut(FA, (9, -1, 3), (11, 1, 5), HW, HH));
        }

        [Fact]
        public void BoxCut_box_touching_plane()
        {
            Assert.True(SC.BoxCut(FA, (10, -1, -1), (12, 1, 1), HW, HH));
        }

        // ------------------------------------------------------------------
        // class PairSegments
        // ------------------------------------------------------------------

        [Fact]
        public void PairSegments_counts()
        {
            Assert.Empty(SC.PairSegments(new Vec3[0]));
            Assert.Equal(new[] { ((1.0, 2.0, 3.0), (1.0, 2.0, 3.0)) }, SC.PairSegments(new Vec3[] { (1, 2, 3) }));
            Assert.Single(SC.PairSegments(new[] { 1, 2 }));
            Assert.Equal(3, SC.PairSegments(new[] { 1, 2, 3 }).Count);
            Assert.Equal(6, SC.PairSegments(new[] { 1, 2, 3, 4 }).Count);
        }

        [Fact]
        public void PairSegments_elbow_on_the_plane_counts_but_chamber_stubs_do_not()
        {
            // an elbow just outside the plane: connectors either side of x = 10
            var elbow = SC.PairSegments(new Vec3[] { (9.5, 0, 0), (10.5, 0.2, 0) });
            Assert.Contains(elbow, s => SC.SegmentCut(FA, s.a, s.b, HW, HH));
            // a chamber modelled as a fitting: connectors on its four faces,
            // all well inside the plane - no pair reaches x = 10
            var stubs = SC.PairSegments(new Vec3[] { (2, 0, 0), (-2, 0, 0), (0, 2, 0), (0, -2, 0) });
            Assert.DoesNotContain(stubs, s => SC.SegmentCut(FA, s.a, s.b, HW, HH));
        }

        [Fact]
        public void PairSegments_cap_on_plane()
        {
            var cap = SC.PairSegments(new Vec3[] { (10.0, 0.5, 0.0) });
            Assert.All(cap, s => Assert.True(SC.SegmentCut(FA, s.a, s.b, HW, HH)));
            var cap2 = SC.PairSegments(new Vec3[] { (10.4, 0.5, 0.0) });
            Assert.DoesNotContain(cap2, s => SC.SegmentCut(FA, s.a, s.b, HW, HH));
            Assert.Contains(cap2, s => SC.SegmentCut(FA, s.a, s.b, HW, HH, radius: 0.5));
        }

        // ------------------------------------------------------------------
        // class PlanSides
        // ------------------------------------------------------------------

        [Fact]
        public void PlanSides_two_sides_cut()
        {
            var r = SC.PlanSides(new[] { 3, 0, 2, 0 });
            Assert.Equal(new[] { (0, "A", "A"), (2, "C", "B") }, r.sides);
            Assert.False(r.allKept);
        }

        [Fact]
        public void PlanSides_only_last_side_cut()
        {
            var r = SC.PlanSides(new[] { 0, 0, 0, 4 });
            Assert.Equal(new[] { (3, "D", "A") }, r.sides);
            Assert.False(r.allKept);
        }

        [Fact]
        public void PlanSides_all_sides_cut()
        {
            var r = SC.PlanSides(new[] { 1, 1, 1, 1 });
            Assert.Equal(new[] { (0, "A", "A"), (1, "B", "B"), (2, "C", "C"), (3, "D", "D") }, r.sides);
            Assert.False(r.allKept);
        }

        [Fact]
        public void PlanSides_nothing_cut_keeps_all()
        {
            var r = SC.PlanSides(new[] { 0, 0, 0, 0 });
            Assert.Equal(new[] { "A", "B", "C", "D" }, r.sides.Select(s => s.finalLetter));
            Assert.True(r.allKept);
        }

        [Fact]
        public void PlanSides_none_counts()
        {
            var r = SC.PlanSides(new int?[] { null, 2, null, null });
            Assert.Equal(new[] { (1, "B", "A") }, r.sides);
        }

        // ------------------------------------------------------------------
        // class LettersNeeded
        // ------------------------------------------------------------------

        [Fact]
        public void LettersNeeded_max_over_chambers()
        {
            var two = SC.PlanSides(new[] { 1, 0, 1, 0 }).sides;
            var four = SC.PlanSides(new[] { 0, 0, 0, 0 }).sides;
            var one = SC.PlanSides(new[] { 0, 0, 5, 0 }).sides;
            Assert.Equal(new[] { "A", "B" }, SC.LettersNeeded(new[] { two, one }));
            Assert.Equal(new[] { "A", "B", "C", "D" }, SC.LettersNeeded(new[] { two, four }));
            Assert.Equal(new[] { "A" }, SC.LettersNeeded(new[] { one }));
            Assert.Empty(SC.LettersNeeded(new List<(int, string, string)>[0]));
        }
    }
}
