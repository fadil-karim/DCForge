using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;
using CS = DCAccelerate.Lib.ChamberSections;
using L = DCAccelerate.Lib.ChamberPlansLogic;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The pure helpers of the Chamber Plans script (no Python tests exist for
    /// it). Every expected value was produced by running the ORIGINAL script
    /// functions (_mm0, _sanitize, _name_list, _chamber_plan_halfspan, _drop,
    /// _scopebox_plan_angle, _box_over_point, _plan_text, _crop_halves) and its
    /// inline formulas under IronPython 2.7, on stub Revit objects.
    /// </summary>
    public class ChamberPlansLogicTests
    {
        private static void Near(double expected, double actual)
        {
            double tol = 1e-12 * Math.Max(1.0, Math.Abs(expected));
            Assert.True(Math.Abs(expected - actual) <= tol, expected.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + " != " + actual.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        }

        private static void Mm0Case(string text, double? expected)
        {
            double? got = L.Mm0(text);
            Assert.Equal(expected == null, got == null);
            if (expected != null) Near(expected.Value, got.Value);
        }

        private static List<string> Names(int n)
        {
            return Enumerable.Range(0, n).Select(i => "N" + i).ToList();
        }

        private static void HalfspanCase(double minX, double minY, double maxX, double maxY, double cx, double cy,
                                         double angle, double hx, double hy)
        {
            var got = L.ChamberPlanHalfspan((minX, minY, maxX, maxY), (cx, cy), angle);
            Near(hx, got.hx);
            Near(hy, got.hy);
        }

        private static void DropCase(double? cutZ, double? bottomNow, double? height, double? chamberBottom,
                                     double dz, string note)
        {
            var got = L.Drop(cutZ, bottomNow, height, chamberBottom);
            Near(dz, got.dz);
            Assert.Equal(note, got.note);
        }

        private static void EdgeCase(double dx, double dy, double dz, double? expected)
        {
            double? got = L.EdgePlanAngle(dx, dy, dz);
            Assert.Equal(expected == null, got == null);
            if (expected != null) Near(expected.Value, got.Value);
        }

        private static L.Extents Ext(string mode, double w, double d, string px, string py, double clear)
        {
            return new L.Extents
            {
                Mode = CS.EXTENTS_CROP, CropSizeMode = mode, CropWFt = w, CropDFt = d,
                CropParamX = px, CropParamY = py, CropClearFt = clear,
            };
        }

        private static void PlanTextCase(string extents, string mode, double w, double d, string px, string py,
                                         double clear, bool cutKnown, bool preferFresh, string levelName,
                                         string srcKind, (string, string, string)[] jobs, string[] noMark,
                                         string[] dups, string expected)
        {
            L.Extents e = Ext(mode, w, d, px, py, clear);
            e.Mode = extents;
            Assert.Equal(expected, L.PlanText(jobs.ToList(), noMark, dups, e, cutKnown, preferFresh, levelName, srcKind));
        }

        private static void CropFrameCase(double angle, double upRef, double phi, double halfA, double halfB)
        {
            var got = L.CropFrame(angle, upRef, 1.0, 2.0);
            Near(phi, got.phi);
            Assert.Equal(halfA, got.halfA);
            Assert.Equal(halfB, got.halfB);
        }

        [Fact]
        public void Mm0()
        {
            Mm0Case("12", 12);
            Mm0Case(" 12.5 mm", 12.5);
            Mm0Case("0", 0);
            Mm0Case("-1", null);
            Mm0Case("1,5", 1.5);
            Mm0Case("abc", null);
            Mm0Case("", null);
            Mm0Case("  ", null);
            Mm0Case("mm", null);
            Mm0Case("inf", null);
            Mm0Case("nan", null);
            Mm0Case("1e3", 1000);
            Mm0Case(" 7MM ", 7);
            Mm0Case("3 mm ", 3);
            Mm0Case(null, null);
        }

        [Fact]
        public void Sanitize_and_job_base()
        {
            Assert.Equal("LV1/Z1", L.Sanitize("LV1/Z1"));
            Assert.Equal("a_b_c__d__e_f_g_h_i_j_k", L.Sanitize(" a:b{c}[d]|e;f<g>h?i`j~k "));
            Assert.Equal("C_D", L.Sanitize("C\\D"));
            Assert.Equal("plain", L.Sanitize("plain"));
            Assert.Equal("LV1_Z1", L.JobBase("  LV1|Z1 "));
            Assert.Equal("", L.JobBase(null));
        }

        [Fact]
        public void NameList()
        {
            Assert.Equal(new List<string> {  }, L.NameList(Names(0)));
            Assert.Equal(new List<string> { "  - N0", "  - N1", "  - N2" }, L.NameList(Names(3)));
            Assert.Equal(new List<string> { "  - N0", "  - N1", "  - N2", "  - N3", "  - N4", "  - N5", "  - N6", "  - N7" }, L.NameList(Names(8)));
            Assert.Equal(new List<string> { "  - N0", "  - N1", "  - N2", "  - N3", "  - N4", "  - N5", "  - N6", "  - N7", "  ... and 1 more" }, L.NameList(Names(9)));
            Assert.Equal(new List<string> { "  - N0", "  - N1", "  - N2", "  - N3", "  - N4", "  - N5", "  - N6", "  - N7", "  ... and 4 more" }, L.NameList(Names(12)));
        }

        [Fact]
        public void ChamberPlanHalfspan()
        {
            HalfspanCase(0, 0, 4, 2, 2, 1, 0, 2, 1);
            HalfspanCase(-1.5, 3, 2.5, 7.25, 0.40000000000000002, 5.0999999999999996, 0.69999999999999996, 2.9912366208584618, 2.9590257364965771);
            HalfspanCase(10, 10, 13, 11, 11.5, 10.5, -2.2999999999999998, 1.3722666380080963, 1.4516958289049924);
            HalfspanCase(0, 0, 1, 1, 0.20000000000000001, 0.90000000000000002, 1.5707963267948966, 0.90000000000000002, 0.80000000000000004);
            var none = L.ChamberPlanHalfspan(null, (0.0, 0.0), 0.3);
            Near(1.6404199475065615, none.hx);
            Near(1.6404199475065615, none.hy);
            Near(1.6404199475065615, L.ChamberPlanHalfspan((0.0, 0.0, 1.0, 1.0), null, 0.3).hx);
        }

        [Fact]
        public void Drop()
        {
            DropCase(null, 1, 10, 0, 0, "height kept (cut plane unknown)");
            DropCase(5, 1, null, 0, 0, "height kept (cut plane unknown)");
            DropCase(5, 1, 0, 0, 0, "height kept (cut plane unknown)");
            DropCase(5, 1, 10, null, 0, "height kept (cut plane unknown)");
            DropCase(3, 2, 20, -4, -7.6404199475065617, "box wraps the chamber");
            DropCase(3, 2, 5, -4, -3.0157480314960630, "box as low as this plan's cut plane allows - a 2.9 m tall seed would reach the chamber");
            DropCase(10.5, -1.25, 6, 9, 8.6095800524934383, "box wraps the chamber");
            DropCase(0, 0, 3, 2, -0.98425196850393692, "box wraps the chamber");
        }

        [Fact]
        public void EdgePlanAngle()
        {
            EdgeCase(1, 0, 0, 0);
            EdgeCase(1, 1, 0, 0.78539816339744828);
            EdgeCase(0, 1, 0, 0);
            EdgeCase(-4, -1.5, 0, 0.35877067027057219);
            EdgeCase(0, 0, 1, null);
            EdgeCase(1.0000000000000001e-05, 0, 0, null);
            EdgeCase(1, 0, 0.5, null);
            EdgeCase(0.5, 3, 0, -0.16514867741462669);
        }

        [Fact]
        public void BoxOverPoint()
        {
            Assert.Equal(true, L.BoxOverPoint((0, 0, 10, 10), (5, 5)));
            Assert.Equal(true, L.BoxOverPoint((0, 0, 10, 10), (10.300000000000001, 5)));
            Assert.Equal(false, L.BoxOverPoint((0, 0, 10, 10), (10.400000000000000, 5)));
            Assert.Equal(true, L.BoxOverPoint((0, 0, 10, 10), (-0.29999999999999999, -0.29999999999999999)));
            Assert.Equal(false, L.BoxOverPoint((0, 0, 10, 10), (5, 11)));
            Assert.Null(L.BoxOverPoint(null, (1.0, 1.0)));
            Assert.Null(L.BoxOverPoint((0.0, 0.0, 1.0, 1.0), null));
        }

        [Fact]
        public void PlanText()
        {
            // crop fixed
            PlanTextCase("crop", "fixed", 3.2000000000000002, 2.1000000000000001, "", "", 0, true, false, "?", "plain plan",
                new[] { ("A", "none", "create"), ("B", "none", "exists") },
                new string[] {  }, new string[] {  },
                "Plan views to create: 1\n  - A\nExact crop: 975 x 640 mm along each chamber's X and Y, turned to the chamber. No scope boxes.");
            // crop params nothing
            PlanTextCase("crop", "params", 0, 0, "Width", "Length", 1.6399999999999999, true, true, "Level 1", "callout",
                new[] { ("A", "none", "exists") },
                new string[] { "Id 5 (x)" }, new string[] { "B", "A", "B" },
                "Nothing to do: every chamber with a Mark already has a plan view of that name.\nPlan views to create: 0\nExact crop: 'Width' x 'Length' from each chamber + 500 mm clearance each side, turned to the chamber. No scope boxes.\nPlans are created FRESH on level 'Level 1' - the active view is a callout, whose duplicates cannot carry a scope box.\nSKIPPED - blank Mark (populate it and re-run): 1\n  - Id 5 (x)\nDuplicate Marks (one box + plan per Mark): 3\n  - A\n  - B");
            // scope
            PlanTextCase("scope", "fixed", 0, 0, "", "", 0, true, false, "?", "plain plan",
                new[] { ("A", "create", "create"), ("B", "misplaced", "exists"), ("C", "exists", "create") },
                new string[] {  }, new string[] {  },
                "Scope boxes to create: 1\n  - A\nExisting scope boxes moved onto their chamber: 1\n  - B\nPlan views to create: 2\n  - A\n  - C\nBoxes go as low as this plan's cut plane allows: 500 mm under the chamber when the seed is tall enough, else the report says how tall the seed must be.");
            // scope nothing no cut
            PlanTextCase("scope", "fixed", 0, 0, "", "", 0, false, true, "?", "dependent view",
                new[] { ("A", "exists", "exists") },
                new string[] { "Id 0 (y)", "Id 1 (y)", "Id 2 (y)", "Id 3 (y)", "Id 4 (y)", "Id 5 (y)", "Id 6 (y)", "Id 7 (y)", "Id 8 (y)", "Id 9 (y)" }, new string[] {  },
                "Nothing to do: every chamber with a Mark already has a scope box over it and a plan view of that name.\nScope boxes to create: 0\nPlan views to create: 0\nThis plan's cut plane could not be read: boxes keep the seed's height.\nPlans are created FRESH on level '?' - the active view is a dependent view, whose duplicates cannot carry a scope box.\nSKIPPED - blank Mark (populate it and re-run): 10\n  - Id 0 (y)\n  - Id 1 (y)\n  - Id 2 (y)\n  - Id 3 (y)\n  - Id 4 (y)\n  - Id 5 (y)\n  - Id 6 (y)\n  - Id 7 (y)\n  ... and 2 more");
            // crop many
            PlanTextCase("crop", "fixed", 9.8399999999999999, 9.8399999999999999, "", "", 0, true, false, "?", "plain plan",
                new[] { ("M00", "create", "create"), ("M01", "create", "create"), ("M02", "create", "create"), ("M03", "create", "create"), ("M04", "create", "create"), ("M05", "create", "create"), ("M06", "create", "create"), ("M07", "create", "create"), ("M08", "create", "create"), ("M09", "create", "create"), ("M10", "create", "create") },
                new string[] {  }, new string[] {  },
                "Plan views to create: 11\n  - M00\n  - M01\n  - M02\n  - M03\n  - M04\n  - M05\n  - M06\n  - M07\n  ... and 3 more\nExact crop: 2999 x 2999 mm along each chamber's X and Y, turned to the chamber. No scope boxes.");
        }

        [Fact]
        public void Notes_and_frames()
        {
            Assert.Equal("parameter(s) 'Length' not found - bounding box used", L.MissingParamsNote(new List<string> { "Length" }));
            Assert.Equal("", L.MissingParamsNote(new List<string> {  }));
            Assert.Equal("parameter(s) 'A', 'B' not found - bounding box used", L.MissingParamsNote(new List<string> { "A", "B" }));
            CropFrameCase(0, 0, 0, 1, 2);
            CropFrameCase(0.29999999999999999, 0, 0.29999999999999999, 1, 2);
            CropFrameCase(1.2000000000000000, 0, -0.3707963267948966, 2, 1);
            CropFrameCase(2, 0.10000000000000001, 0.42920367320510333, 2, 1);
            CropFrameCase(-0.90000000000000002, 0, 0.67079632679489654, 2, 1);
            CropFrameCase(3, -0.40000000000000002, -0.14159265358979323, 1, 2);
            Near(0.5, L.CropTurn(0.5, 1, 0));
            Near(-1.0707963267948966, L.CropTurn(0.5, 0, 1));
            Near(0.14159265358979312, L.CropTurn(-3, -1, 0));
            Near(-2.3558900891779739, L.CropTurn(3, 0.59999999999999998, -0.80000000000000004));
            Assert.Equal(null, L.CropMismatch(4, 2, 2, 1));
            Assert.Equal(null, L.CropMismatch(4.0049999999999999, 2, 2, 1));
            Assert.Equal("the view kept a 1.28 x 0.61 m crop instead of 1.22 x 0.61 m", L.CropMismatch(4.2000000000000002, 2, 2, 1));
            Assert.Equal("the view kept a 0.91 x 0.76 m crop instead of 0.91 x 0.61 m", L.CropMismatch(3, 2.5, 1.5, 1));
            Assert.Equal("Project North", L.UpLabel(false, 0));
            Assert.Equal("True North (11.46 deg from Project North)", L.UpLabel(true, 0.20000000000000001));
            Assert.Equal("True North (348.54 deg from Project North)", L.UpLabel(true, -0.20000000000000001));
            Assert.Equal("True North (46.80 deg from Project North)", L.UpLabel(true, 7.0999999999999996));
            Assert.Equal("moved onto chamber (1.5 m): LV1/Z1  (box wraps the chamber)", L.MovedNote(3, 4, "LV1/Z1", "box wraps the chamber"));
            Assert.Equal("moved onto chamber (0.4 m): B  (x; y)", L.MovedNote(-1.1000000000000001, 0.37, "B", "x; y"));
            Assert.Equal("box at 17.2 deg, chamber at 107.1 deg", L.RotationNote(0.29999999999999999, 1.8700000000000001));
            Assert.Equal("box at -40.1 deg, chamber at -40.1 deg", L.RotationNote(-0.69999999999999996, -0.69999999999999996));
            Assert.Equal("exact crop 0.98 x 0.73 m, turned 33.3 deg", L.CropNote(1.6000000000000001, 1.2000000000000000, 33.299999999999997, ""));
            Assert.Equal("exact crop 1.22 x 0.43 m, turned -12.1 deg  -  parameter(s) 'A' not found - bounding box used", L.CropNote(2, 0.69999999999999996, -12.060000000000000, "parameter(s) 'A' not found - bounding box used"));
            Assert.Equal("created", L.CreatedNote("duplicate"));
            Assert.Equal("created (fresh plan on 'L1')", L.CreatedNote("fresh plan on 'L1'"));
            Assert.Equal("created", L.CreatedNote(""));
            Assert.Equal("created (duplicate, after regenerate)", L.CreatedNote("duplicate, after regenerate"));
            Assert.Equal("exact crop 3000 x 2000 mm, no scope boxes", L.CropExtentsDesc(Ext("fixed", 9.8425196850393704, 6.5616797900262496, "", "", 0)));
            Assert.Equal("exact crop from parameters 'Width' x 'Length' + 500 mm clearance each side, no scope boxes", L.CropExtentsDesc(Ext("params", 0, 0, "Width", "Length", 1.6404199475065617)));
        }
    }
}
