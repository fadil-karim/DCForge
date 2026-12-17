using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The pure half of TopoCut (lib/pymep_topo_cut.py). pyMEP has no tests for this module: the
    /// expected values are golden values from the ORIGINAL functions, run on stand-in Revit objects
    /// under IronPython 2.7 and CPython 3 (both gave the same numbers, bit for bit).
    /// </summary>
    public class TopoCutTests
    {
        private static double D(string hex) { return BitConverter.Int64BitsToDouble(Convert.ToInt64(hex, 16)); }

        public static IEnumerable<object[]> LoopPlanAreaCases()
        {
            yield return new object[] { "square_ccw", new List<(double X, double Y)> { (D("0000000000000000"), D("0000000000000000")), (D("3ff0000000000000"), D("0000000000000000")), (D("3ff0000000000000"), D("0000000000000000")), (D("3ff0000000000000"), D("3ff0000000000000")), (D("3ff0000000000000"), D("3ff0000000000000")), (D("0000000000000000"), D("3ff0000000000000")), (D("0000000000000000"), D("3ff0000000000000")), (D("0000000000000000"), D("0000000000000000")) }, D("3ff0000000000000") };
            yield return new object[] { "square_cw", new List<(double X, double Y)> { (D("0000000000000000"), D("0000000000000000")), (D("0000000000000000"), D("3ff0000000000000")), (D("0000000000000000"), D("3ff0000000000000")), (D("3ff0000000000000"), D("3ff0000000000000")), (D("3ff0000000000000"), D("3ff0000000000000")), (D("3ff0000000000000"), D("0000000000000000")), (D("3ff0000000000000"), D("0000000000000000")), (D("0000000000000000"), D("0000000000000000")) }, D("bff0000000000000") };
            yield return new object[] { "rect_noise", new List<(double X, double Y)> { (D("3fb999999999999a"), D("3fc999999999999a")), (D("400b333333333333"), D("3fc999999999999a")), (D("400b333333333333"), D("3fc999999999999a")), (D("400b333333333333"), D("4007333333333334")), (D("400b333333333333"), D("4007333333333334")), (D("3fb999999999999a"), D("4007333333333334")), (D("3fb999999999999a"), D("4007333333333334")), (D("3fb999999999999a"), D("3fc999999999999a")) }, D("4021d1eb851eb853") };
            yield return new object[] { "triangle_one_curve", new List<(double X, double Y)> { (D("0000000000000000"), D("0000000000000000")), (D("4010000000000000"), D("0000000000000000")), (D("0000000000000000"), D("4008000000000000")) }, D("4018000000000000") };
            yield return new object[] { "two_points", new List<(double X, double Y)> { (D("0000000000000000"), D("0000000000000000")), (D("4010000000000000"), D("0000000000000000")) }, D("0000000000000000") };
            yield return new object[] { "one_point", new List<(double X, double Y)> { (D("4000000000000000"), D("4014000000000000")) }, D("0000000000000000") };
            yield return new object[] { "empty", new List<(double X, double Y)> {  }, D("0000000000000000") };
            yield return new object[] { "empty_curves", new List<(double X, double Y)> {  }, D("0000000000000000") };
            yield return new object[] { "site_coords", new List<(double X, double Y)> { (D("4132d687e4189375"), D("415d32ec47df3b64")), (D("4132d68a64189375"), D("415d32ec47df3b64")), (D("4132d68a64189375"), D("415d32ec47df3b64")), (D("4132d68a64189375"), D("415d32ec97df3b64")), (D("4132d68a64189375"), D("415d32ec97df3b64")), (D("4132d687e4189375"), D("415d32ec97df3b64")), (D("4132d687e4189375"), D("415d32ec97df3b64")), (D("4132d687e4189375"), D("415d32ec47df3b64")) }, D("4009000000000000") };
            yield return new object[] { "site_coords_cw", new List<(double X, double Y)> { (D("c0f81cd6e9e1b08a"), D("40fe240c9fbe76c9")), (D("c0f81cd6e9e1b08a"), D("40fe240f0ff97248")), (D("c0f81cd6e9e1b08a"), D("40fe240f0ff97248")), (D("c0f81cd2096bb98d"), D("40fe240f0ff97248")), (D("c0f81cd2096bb98d"), D("40fe240f0ff97248")), (D("c0f81cd2096bb98d"), D("40fe240c9fbe76c9")), (D("c0f81cd2096bb98d"), D("40fe240c9fbe76c9")), (D("c0f81cd6e9e1b08a"), D("40fe240c9fbe76c9")) }, D("bfa7c88000000000") };
            yield return new object[] { "dodecagon_two_arcs", new List<(double X, double Y)> { (D("3ff0000000000000"), D("0000000000000000")), (D("3febb67ae8584caa"), D("3fe0000000000000")), (D("3fe0000000000000"), D("3febb67ae8584caa")), (D("0000000000000000"), D("3ff0000000000000")), (D("bfe0000000000000"), D("3febb67ae8584caa")), (D("bfebb67ae8584caa"), D("3fe0000000000000")), (D("bff0000000000000"), D("0000000000000000")), (D("bff0000000000000"), D("0000000000000000")), (D("bfebb67ae8584caa"), D("bfe0000000000000")), (D("bfe0000000000000"), D("bfebb67ae8584caa")), (D("0000000000000000"), D("bff0000000000000")), (D("3fe0000000000000"), D("bfebb67ae8584caa")), (D("3febb67ae8584caa"), D("bfe0000000000000")), (D("3ff0000000000000"), D("0000000000000000")) }, D("4008000000000000") };
            yield return new object[] { "dodecagon_cw", new List<(double X, double Y)> { (D("3febb67ae8584caa"), D("bfe0000000000000")), (D("3fe0000000000000"), D("bfebb67ae8584caa")), (D("0000000000000000"), D("bff0000000000000")), (D("bfe0000000000000"), D("bfebb67ae8584caa")), (D("bfebb67ae8584caa"), D("bfe0000000000000")), (D("bff0000000000000"), D("0000000000000000")), (D("bfebb67ae8584caa"), D("3fe0000000000000")), (D("bfe0000000000000"), D("3febb67ae8584caa")), (D("0000000000000000"), D("3ff0000000000000")), (D("3fe0000000000000"), D("3febb67ae8584caa")), (D("3febb67ae8584caa"), D("3fe0000000000000")), (D("3ff0000000000000"), D("0000000000000000")) }, D("c008000000000000") };
            yield return new object[] { "lcg_polygon", new List<(double X, double Y)> { (D("4074dab439581062"), D("4070c0c49ba5e354")), (D("407ca60c49ba5e35"), D("408bd10c49ba5e35")), (D("40849b6c8b439581"), D("c075458d4fdf3b64")), (D("40885f916872b021"), D("c08b1c9fbe76c8b4")), (D("4085d3e76c8b4396"), D("4058a95810624dd3")), (D("c088a2d0e5604189"), D("c060f828f5c28f5c")), (D("c08a241cac083127"), D("c064e589374bc6a8")), (D("c08a4b5c28f5c28f"), D("c049ebc6a7ef9db2")), (D("407d45851eb851ec"), D("c087f9e76c8b4396")), (D("c0354ed916872b02"), D("c078ed916872b021")), (D("c088cb3333333333"), D("4042ac6a7ef9db23")), (D("c062014fdf3b645a"), D("4081d178d4fdf3b6")), (D("40170f5c28f5c28f"), D("4086a6f3b645a1cb")), (D("4087973f7ced9168"), D("4078d57ced916873")), (D("c0821e04189374bc"), D("4084fcd916872b02")), (D("406948dd2f1a9fbe"), D("40758f126e978d50")), (D("408ddd1a9fbe76c9"), D("c08b85f7ced91687")), (D("c08757fbe76c8b44"), D("c08213f9db22d0e5")), (D("c0672926e978d4fe"), D("c08bc23333333333")), (D("c0711af5c28f5c29"), D("c067d95810624dd3")), (D("c07cc6f5c28f5c29"), D("407371999999999a")), (D("407a9e9ba5e353f8"), D("c08154ac083126e9")), (D("c0549322d0e56042"), D("c08c890000000000")), (D("4079f6147ae147ae"), D("c06809a9fbe76c8b")), (D("403c9645a1cac083"), D("408c69a3d70a3d71")) }, D("c130db35f3d7dbf4") };
            yield return new object[] { "site_star", new List<(double X, double Y)> { (D("4132d684f33ed5b4"), D("415d32ed58468fdd")), (D("4132d68b93369e3e"), D("415d32ebc1ddae9b")), (D("4132d68636c6aa91"), D("415d32ecd51c747b")), (D("4132d68be6a9e873"), D("415d32ec24de74ff")), (D("4132d68a601db61f"), D("415d32ece059294f")), (D("4132d6865d8c6121"), D("415d32ed6f96e6a9")), (D("4132d68940888722"), D("415d32ed0f0a5f4c")), (D("4132d68a8aff27df"), D("415d32ec07be2a99")), (D("4132d683d4b09583"), D("415d32ecb355cd9a")), (D("4132d686206fe0bf"), D("415d32eb4b3aeff6")), (D("4132d68c156559af"), D("415d32eb4f0a5f4c")), (D("4132d68a93ba15a4"), D("415d32ecfbbb1106")), (D("4132d684a571ace1"), D("415d32ec5b2e89aa")), (D("4132d68b1b0b7b10"), D("415d32ece3b4dde1")), (D("4132d684d4b09583"), D("415d32ed8148e30b")), (D("4132d686f172b3cf"), D("415d32eb86c62cab")), (D("4132d68be6a9e873"), D("415d32eb382dc345")), (D("4132d68cb0ffab56"), D("415d32ebe4de74ff")), (D("4132d68ab7ee7736"), D("415d32ec020f47ca")), (D("4132d68c64bce8b4"), D("415d32eb5297ad0e")), (D("4132d686fa6f5d47"), D("415d32ed42e634ef")), (D("4132d684c714b976"), D("415d32eb52d9cea3")), (D("4132d68900573a5c"), D("415d32ed6d85da01")), (D("4132d68be4189375"), D("415d32ebf0aff562")), (D("4132d6837b13b287"), D("415d32ec96a93df9")), (D("4132d68caef1cdbe"), D("415d32ecb05d4b68")), (D("4132d68366474ee6"), D("415d32ed421fd030")), (D("4132d68afc7d3adf"), D("415d32ed2dc7fb96")), (D("4132d689316244e3"), D("415d32ec21d56a68")), (D("4132d68caf338971"), D("415d32ebe69cd7ad")), (D("4132d68a7258c4c2"), D("415d32ed7ab28ab2")), (D("4132d685309d11ca"), D("415d32ec1a579c85")), (D("4132d68bcdc1c9a3"), D("415d32ecf46edc54")), (D("4132d68600573a5c"), D("415d32ecea199d0a")), (D("4132d68a0a1916ec"), D("415d32eb52347aae")), (D("4132d689fbb807c6"), D("415d32ec05ef3f86")), (D("4132d685ff920743"), D("415d32ebbf79f7f8")), (D("4132d68814a02696"), D("415d32eb2caeecdc")), (D("4132d687129248fe"), D("415d32ebb3ea992a")), (D("4132d68bd3262f51"), D("415d32eceeaf711f")) }, D("4056df0000000000") };
            yield return new object[] { "z_ignored", new List<(double X, double Y)> { (D("0000000000000000"), D("0000000000000000")), (D("4000000000000000"), D("0000000000000000")), (D("4000000000000000"), D("0000000000000000")), (D("4000000000000000"), D("4000000000000000")), (D("4000000000000000"), D("4000000000000000")), (D("0000000000000000"), D("0000000000000000")) }, D("4000000000000000") };
            yield return new object[] { "collinear", new List<(double X, double Y)> { (D("0000000000000000"), D("0000000000000000")), (D("3ff0000000000000"), D("3ff0000000000000")), (D("4000000000000000"), D("4000000000000000")), (D("4008000000000000"), D("4008000000000000")) }, D("0000000000000000") };
        }

        [Theory]
        [MemberData(nameof(LoopPlanAreaCases))]
        public void loop_plan_area(string name, List<(double X, double Y)> pts, double area)
        {
            Assert.True(BitConverter.DoubleToInt64Bits(area) == BitConverter.DoubleToInt64Bits(TopoCut.LoopPlanArea(pts)), name);
        }

        public static IEnumerable<object[]> OuterLoopOnlyCases()
        {
            yield return new object[] { "mixed", new double[] { D("4010000000000000"), D("c022000000000000"), D("4018000000000000"), D("bff0000000000000"), D("4000000000000000") }, new int[] { 2, 0, 4 } };
            yield return new object[] { "positive_ties", new double[] { D("4008000000000000"), D("4014000000000000"), D("4008000000000000"), D("4014000000000000"), D("3ff0000000000000") }, new int[] { 1, 3, 0, 2, 4 } };
            yield return new object[] { "all_negative", new double[] { D("c000000000000000"), D("c01c000000000000"), D("c008000000000000") }, new int[] { 1 } };
            yield return new object[] { "all_negative_ties", new double[] { D("c01c000000000000"), D("c000000000000000"), D("c01c000000000000") }, new int[] { 0 } };
            yield return new object[] { "all_zero", new double[] { D("0000000000000000"), D("0000000000000000"), D("0000000000000000") }, new int[] { 0 } };
            yield return new object[] { "empty", new double[] {  }, new int[] {  } };
            yield return new object[] { "single_positive", new double[] { D("4004000000000000") }, new int[] { 0 } };
            yield return new object[] { "single_negative", new double[] { D("c004000000000000") }, new int[] { 0 } };
            yield return new object[] { "zero_and_negative", new double[] { D("0000000000000000"), D("bff0000000000000"), D("0000000000000000") }, new int[] { 1 } };
            yield return new object[] { "tiny_positive", new double[] { D("3f30000000000000"), D("c014000000000000") }, new int[] { 0 } };
            yield return new object[] { "already_sorted", new double[] { D("4022000000000000"), D("4020000000000000"), D("401c000000000000") }, new int[] { 0, 1, 2 } };
            yield return new object[] { "ascending", new double[] { D("3ff0000000000000"), D("4000000000000000"), D("4008000000000000"), D("4010000000000000") }, new int[] { 3, 2, 1, 0 } };
            yield return new object[] { "holes_between", new double[] { D("bff0000000000000"), D("4024000000000000"), D("c000000000000000"), D("4024000000000000"), D("c008000000000000"), D("3fe0000000000000"), D("4024000000000000") }, new int[] { 1, 3, 6, 5 } };
        }

        [Theory]
        [MemberData(nameof(OuterLoopOnlyCases))]
        public void outer_loop_only(string name, double[] areas, int[] keep)
        {
            // the loops are their indices; each one's signed plan area is given
            var loops = Enumerable.Range(0, areas.Length).ToList();
            var calls = 0;
            List<int> got = TopoCut.OuterLoopOnly(loops, i => { calls++; return areas[i]; });
            Assert.Equal(keep, got.ToArray());
            Assert.True(calls >= areas.Length, name);
        }

        public static IEnumerable<object[]> MinZCases()
        {
            yield return new object[] { "empty", new double[] {  }, null, null };
            yield return new object[] { "identity", new double[] { D("3ff8000000000000"), D("4011000000000000"), D("3ff8000000000000"), D("4011000000000000"), D("3ff8000000000000"), D("4011000000000000"), D("3ff8000000000000"), D("4011000000000000") }, D("3ff8000000000000"), D("4011000000000000") };
            yield return new object[] { "identity_offset", new double[] { D("4042500000000000"), D("4042d00000000000"), D("4042500000000000"), D("4042d00000000000"), D("4042500000000000"), D("4042d00000000000"), D("4042500000000000"), D("4042d00000000000") }, D("4042500000000000"), D("4042d00000000000") };
            yield return new object[] { "tilted", new double[] { D("402899999999999a"), D("402a333333333334"), D("402899999999999a"), D("402a333333333334"), D("40324ccccccccccd"), D("403319999999999a"), D("40324ccccccccccd"), D("403319999999999a") }, D("402899999999999a"), D("403319999999999a") };
            yield return new object[] { "skewed", new double[] { D("c012d4fdf3b645a2"), D("c00dfbe76c8b4395"), D("c004c49ba5e353f7"), D("bffa2d0e56041892"), D("bff03126e978d4fe"), D("bfaa9fbe76c8b440"), D("3ff199999999999c"), D("40007ae147ae147c") }, D("c012d4fdf3b645a2"), D("40007ae147ae147c") };
            yield return new object[] { "three_solids", new double[] { D("4008000000000000"), D("4010000000000000"), D("4008000000000000"), D("4010000000000000"), D("4008000000000000"), D("4010000000000000"), D("4008000000000000"), D("4010000000000000"), D("c014666666666667"), D("c012ccccccccccce"), D("c014666666666667"), D("c012ccccccccccce"), D("c012000000000001"), D("c010666666666668"), D("c012000000000001"), D("c010666666666668"), D("3fd3333333333333"), D("4023800000000000"), D("3fd3333333333333"), D("4023800000000000"), D("3fd3333333333333"), D("4023800000000000"), D("3fd3333333333333"), D("4023800000000000") }, D("c014666666666667"), D("4023800000000000") };
            yield return new object[] { "degenerate", new double[] { D("4000000000000000"), D("4000000000000000"), D("4000000000000000"), D("4000000000000000"), D("4000000000000000"), D("4000000000000000"), D("4000000000000000"), D("4000000000000000") }, D("4000000000000000"), D("4000000000000000") };
            yield return new object[] { "all_negative", new double[] { D("c022000000000000"), D("c020000000000000"), D("c022000000000000"), D("c020000000000000"), D("c022000000000000"), D("c020000000000000"), D("c022000000000000"), D("c020000000000000"), D("c008000000000000"), D("c004000000000000"), D("c008000000000000"), D("c004000000000000"), D("c008000000000000"), D("c004000000000000"), D("c008000000000000"), D("c004000000000000") }, D("c022000000000000"), D("c004000000000000") };
        }

        [Theory]
        [MemberData(nameof(MinZCases))]
        public void solids_min_z_and_top(string name, double[] zs, double? lo, double? hi)
        {
            (double? gotLo, double? gotHi) = TopoCut.MinZAndTop(zs);
            Assert.True(Equals(lo, gotLo) && Equals(hi, gotHi), name);
        }

        public static IEnumerable<object[]> TemplatePathCases()
        {
            yield return new object[] { "metric_in_base", new string[] {  }, new string[] { "Metric Generic Model.rft" }, "", false, "Metric Generic Model.rft", null };
            yield return new object[] { "generic_in_base", new string[] {  }, new string[] { "Generic Model.rft" }, "", false, "Generic Model.rft", null };
            yield return new object[] { "face_based_in_base", new string[] {  }, new string[] { "Metric Generic Model face based.rft" }, "", false, "Metric Generic Model face based.rft", null };
            yield return new object[] { "candidate_order_in_base", new string[] {  }, new string[] { "Generic Model.rft", "Metric Generic Model face based.rft", "Metric Generic Model.rft" }, "", false, "Metric Generic Model.rft", null };
            yield return new object[] { "english_before_metric", new string[] { "English", "Metric" }, new string[] { "English/Generic Model.rft", "Metric/Metric Generic Model.rft" }, "", false, "English/Generic Model.rft", null };
            yield return new object[] { "base_before_english", new string[] { "English" }, new string[] { "Metric Generic Model face based.rft", "English/Metric Generic Model.rft" }, "", false, "Metric Generic Model face based.rft", null };
            yield return new object[] { "english_i_only", new string[] { "English_I" }, new string[] { "English_I/Metric Generic Model face based.rft" }, "", false, "English_I/Metric Generic Model face based.rft", null };
            yield return new object[] { "metric_folder", new string[] { "Metric" }, new string[] { "Metric/Generic Model.rft" }, "", false, "Metric/Generic Model.rft", null };
            yield return new object[] { "english_i_before_metric", new string[] { "English_I", "Metric" }, new string[] { "English_I/Metric Generic Model face based.rft", "Metric/Metric Generic Model.rft" }, "", false, "English_I/Metric Generic Model face based.rft", null };
            yield return new object[] { "candidate_is_a_folder", new string[] { "Metric Generic Model.rft", "English" }, new string[] { "English/Generic Model.rft" }, "", false, "English/Generic Model.rft", null };
            yield return new object[] { "walk_deep", new string[] { "Sub", "Sub/Deep" }, new string[] { "Sub/Deep/My GENERIC MODEL thing.RFT" }, "", false, "Sub/Deep/My GENERIC MODEL thing.RFT", null };
            yield return new object[] { "walk_top_first", new string[] { "Zub" }, new string[] { "site Generic Model 2.rft", "Zub/Metric Generic Model.rft" }, "", false, "site Generic Model 2.rft", null };
            yield return new object[] { "walk_no_match", new string[] { "Sub" }, new string[] { "model.rft", "generic model.txt", "Sub/Generic Model.rfa", "Sub/x.RFT" }, "", false, null, "Could not find a Generic Model family template (.rft). Set the Revit family template path in Options, or check your library install." };
            yield return new object[] { "walk_folder_named_like_one", new string[] { "generic model.rft", "generic model.rft/inner" }, new string[] { "generic model.rft/inner/a generic model b.rft" }, "", false, "generic model.rft/inner/a generic model b.rft", null };
            yield return new object[] { "empty_base_folder", new string[] {  }, new string[] {  }, "", false, null, "Could not find a Generic Model family template (.rft). Set the Revit family template path in Options, or check your library install." };
            yield return new object[] { "trailing_separator", new string[] { "English" }, new string[] { "English/Generic Model.rft" }, "", true, "English/Generic Model.rft", null };
            yield return new object[] { "nested_base", new string[] { "Templates", "Templates/English" }, new string[] { "Metric Generic Model.rft", "Templates/English/Generic Model.rft" }, "Templates", false, "Templates/English/Generic Model.rft", null };
            yield return new object[] { "missing_base", new string[] {  }, new string[] { "Metric Generic Model.rft" }, "nope", false, null, "Could not find a Generic Model family template (.rft). Set the Revit family template path in Options, or check your library install." };
            yield return new object[] { "base_is_a_file", new string[] {  }, new string[] { "afile" }, "afile", false, null, "Could not find a Generic Model family template (.rft). Set the Revit family template path in Options, or check your library install." };
            yield return new object[] { "walk_skips_other_ext", new string[] { "A" }, new string[] { "A/Generic Model.rft.bak", "A/Generic Model.rte", "A/Annotation Generic Model.rft" }, "", false, "A/Annotation Generic Model.rft", null };
        }

        [Theory]
        [MemberData(nameof(TemplatePathCases))]
        public void void_family_template_path(string name, string[] dirs, string[] files, string baseRel, bool trailing,
                                              string result, string error)
        {
            string root = Path.Combine(Path.GetTempPath(), "topo_gold_" + Guid.NewGuid().ToString("N"));
            string caseRoot = Path.Combine(root, name);
            Directory.CreateDirectory(caseRoot);
            try
            {
                foreach (string dir in dirs) Directory.CreateDirectory(Path.Combine(caseRoot, dir.Replace('/', Path.DirectorySeparatorChar)));
                foreach (string f in files) File.WriteAllText(Path.Combine(caseRoot, f.Replace('/', Path.DirectorySeparatorChar)), "");
                string @base = baseRel.Length == 0 ? caseRoot : Path.Combine(caseRoot, baseRel.Replace('/', Path.DirectorySeparatorChar));
                if (trailing) @base += Path.DirectorySeparatorChar;
                if (error != null)
                {
                    var ex = Assert.Throws<IOException>(() => TopoCut.VoidFamilyTemplatePath(@base));
                    Assert.Equal(error, ex.Message);
                    return;
                }
                string got = TopoCut.VoidFamilyTemplatePath(@base);
                Assert.StartsWith(caseRoot + Path.DirectorySeparatorChar, got);
                Assert.Equal(result, got.Substring(caseRoot.Length + 1).Replace(Path.DirectorySeparatorChar, '/'));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Fact]
        public void void_family_template_path_no_base()
        {
            // App(""), App(None) and an app whose FamilyTemplatePath raises all search nothing
            foreach (string @base in new[] { "", null })
            {
                var ex = Assert.Throws<IOException>(() => TopoCut.VoidFamilyTemplatePath(@base));
                Assert.Equal("Could not find a Generic Model family template (.rft). Set the Revit family template path in Options, or check your library install.", ex.Message);
            }
        }

        [Fact]
        public void cut_result()
        {
            var r = new TopoCut.CutResult<long>();
            Assert.Equal(new[] { 0, 0, 0, 0, 0, 0, 0 }, new[] { r.CutCount, r.NoGeometry.Count, r.SilhouetteFailed.Count, r.CutFailed.Count,
                                      r.FamilyFailed.Count, r.CutterIds.Count, r.TotalAttempted() });
            r.CutCount = 3;
            r.NoGeometry.AddRange(new long[] { 11, 12 });
            r.SilhouetteFailed.Add(13);
            r.FamilyFailed.AddRange(new long[] { 14, 15, 16 });
            r.CutterIds.AddRange(new long[] { 21, 22, 23 });
            Assert.Equal(9, r.TotalAttempted());
            r.CutFailed.AddRange(new long[] { 17, 18, 19, 20 });
            Assert.Equal(13, r.TotalAttempted());
            Assert.Equal("pyMEP_TopoCut", TopoCut.CUTTER_MARK);
        }

        [Fact]
        public void family_names()
        {
            Assert.Equal("pyMEP_TopoCutVoid_1", TopoCut.VoidFamilyName(1L));
            Assert.Equal("pyMEP_TopoCutVoid_123456", TopoCut.VoidFamilyName(123456L));
            Assert.Equal("pyMEP_TopoCutVoid_2147483647", TopoCut.VoidFamilyName(2147483647L));
            Assert.Equal("pyMEP_TopoCutVoid_5000000000", TopoCut.VoidFamilyName(5000000000L));
            Assert.Equal("pyMEP_TopoCutVoid_987654321012345", TopoCut.VoidFamilyName(987654321012345L));
        }

        [Fact]
        public void rises_message()
        {
            // the log line, with the format string the module uses
            Assert.Equal("Cut rises to Z = top of topo + 50 mm.", Py.Fmt("Cut rises to Z = top of topo + {:.0f} mm.", D("4049000000000000")));
            Assert.Equal("Cut rises to Z = top of topo + 0 mm.", Py.Fmt("Cut rises to Z = top of topo + {:.0f} mm.", D("0000000000000000")));
            Assert.Equal("Cut rises to Z = top of topo + 100 mm.", Py.Fmt("Cut rises to Z = top of topo + {:.0f} mm.", D("4059000000000000")));
            Assert.Equal("Cut rises to Z = top of topo + 49 mm.", Py.Fmt("Cut rises to Z = top of topo + {:.0f} mm.", D("4048b33333333333")));
            Assert.Equal("Cut rises to Z = top of topo + 151 mm.", Py.Fmt("Cut rises to Z = top of topo + {:.0f} mm.", D("4062d33333333333")));
            Assert.Equal("Cut rises to Z = top of topo + 1234 mm.", Py.Fmt("Cut rises to Z = top of topo + {:.0f} mm.", D("4093480000000000")));
        }

        [Fact]
        public void z_top()
        {
            Assert.Equal(BitConverter.DoubleToInt64Bits(D("3fc4ff53fd4ff540")), BitConverter.DoubleToInt64Bits(TopoCut.ZTop(D("0000000000000000"), D("4049000000000000"))));
            Assert.Equal(BitConverter.DoubleToInt64Bits(D("407483f7fae1f7d2")), BitConverter.DoubleToInt64Bits(TopoCut.ZTop(D("4074815810624dd3"), D("4049000000000000"))));
            Assert.Equal(BitConverter.DoubleToInt64Bits(D("c028ac02b00ac02b")), BitConverter.DoubleToInt64Bits(TopoCut.ZTop(D("c029000000000000"), D("4049000000000000"))));
            Assert.Equal(BitConverter.DoubleToInt64Bits(D("4059533333333333")), BitConverter.DoubleToInt64Bits(TopoCut.ZTop(D("4059533333333333"), D("0000000000000000"))));
            Assert.Equal(BitConverter.DoubleToInt64Bits(D("404c466666666666")), BitConverter.DoubleToInt64Bits(TopoCut.ZTop(D("404bc66666666666"), D("40730ccccccccccd"))));
            Assert.Equal(BitConverter.DoubleToInt64Bits(D("401c555555555555")), BitConverter.DoubleToInt64Bits(TopoCut.ZTop(D("401c000000000000"), D("4039666666666666"))));
            Assert.Equal(BitConverter.DoubleToInt64Bits(D("412e848000d7035c")), BitConverter.DoubleToInt64Bits(TopoCut.ZTop(D("412e848000000000"), D("3fe0000000000000"))));
        }

        [Fact]
        public void os_path_join_matches_ironpython()
        {
            // ntpath.join / posixpath.join of IronPython 2.7 for every (path, name)
            Assert.Equal("C:\\ProgramData\\Autodesk\\RVT 2024\\Family Templates\\English\\English", TopoCut.OsPathJoin("C:\\ProgramData\\Autodesk\\RVT 2024\\Family Templates\\English", "English", windows: true));
            Assert.Equal("C:\\ProgramData\\Autodesk\\RVT 2024\\Family Templates\\English/English", TopoCut.OsPathJoin("C:\\ProgramData\\Autodesk\\RVT 2024\\Family Templates\\English", "English", windows: false));
            Assert.Equal("C:\\ProgramData\\Autodesk\\RVT 2024\\Family Templates\\English\\Metric Generic Model.rft", TopoCut.OsPathJoin("C:\\ProgramData\\Autodesk\\RVT 2024\\Family Templates\\English", "Metric Generic Model.rft", windows: true));
            Assert.Equal("C:\\ProgramData\\Autodesk\\RVT 2024\\Family Templates\\English/Metric Generic Model.rft", TopoCut.OsPathJoin("C:\\ProgramData\\Autodesk\\RVT 2024\\Family Templates\\English", "Metric Generic Model.rft", windows: false));
            Assert.Equal("C:\\T\\English", TopoCut.OsPathJoin("C:\\T\\", "English", windows: true));
            Assert.Equal("C:\\T\\/English", TopoCut.OsPathJoin("C:\\T\\", "English", windows: false));
            Assert.Equal("C:\\T\\Metric Generic Model.rft", TopoCut.OsPathJoin("C:\\T\\", "Metric Generic Model.rft", windows: true));
            Assert.Equal("C:\\T\\/Metric Generic Model.rft", TopoCut.OsPathJoin("C:\\T\\", "Metric Generic Model.rft", windows: false));
            Assert.Equal("C:/T/English", TopoCut.OsPathJoin("C:/T/", "English", windows: true));
            Assert.Equal("C:/T/English", TopoCut.OsPathJoin("C:/T/", "English", windows: false));
            Assert.Equal("C:/T/Metric Generic Model.rft", TopoCut.OsPathJoin("C:/T/", "Metric Generic Model.rft", windows: true));
            Assert.Equal("C:/T/Metric Generic Model.rft", TopoCut.OsPathJoin("C:/T/", "Metric Generic Model.rft", windows: false));
            Assert.Equal("C:English", TopoCut.OsPathJoin("C:", "English", windows: true));
            Assert.Equal("C:/English", TopoCut.OsPathJoin("C:", "English", windows: false));
            Assert.Equal("C:Metric Generic Model.rft", TopoCut.OsPathJoin("C:", "Metric Generic Model.rft", windows: true));
            Assert.Equal("C:/Metric Generic Model.rft", TopoCut.OsPathJoin("C:", "Metric Generic Model.rft", windows: false));
            Assert.Equal("c:English", TopoCut.OsPathJoin("c:", "English", windows: true));
            Assert.Equal("c:/English", TopoCut.OsPathJoin("c:", "English", windows: false));
            Assert.Equal("c:Metric Generic Model.rft", TopoCut.OsPathJoin("c:", "Metric Generic Model.rft", windows: true));
            Assert.Equal("c:/Metric Generic Model.rft", TopoCut.OsPathJoin("c:", "Metric Generic Model.rft", windows: false));
            Assert.Equal("C:T\\English", TopoCut.OsPathJoin("C:T", "English", windows: true));
            Assert.Equal("C:T/English", TopoCut.OsPathJoin("C:T", "English", windows: false));
            Assert.Equal("C:T\\Metric Generic Model.rft", TopoCut.OsPathJoin("C:T", "Metric Generic Model.rft", windows: true));
            Assert.Equal("C:T/Metric Generic Model.rft", TopoCut.OsPathJoin("C:T", "Metric Generic Model.rft", windows: false));
            Assert.Equal("\\\\server\\share\\English", TopoCut.OsPathJoin("\\\\server\\share", "English", windows: true));
            Assert.Equal("\\\\server\\share/English", TopoCut.OsPathJoin("\\\\server\\share", "English", windows: false));
            Assert.Equal("\\\\server\\share\\Metric Generic Model.rft", TopoCut.OsPathJoin("\\\\server\\share", "Metric Generic Model.rft", windows: true));
            Assert.Equal("\\\\server\\share/Metric Generic Model.rft", TopoCut.OsPathJoin("\\\\server\\share", "Metric Generic Model.rft", windows: false));
            Assert.Equal("\\\\server\\share\\English", TopoCut.OsPathJoin("\\\\server\\share\\", "English", windows: true));
            Assert.Equal("\\\\server\\share\\/English", TopoCut.OsPathJoin("\\\\server\\share\\", "English", windows: false));
            Assert.Equal("\\\\server\\share\\Metric Generic Model.rft", TopoCut.OsPathJoin("\\\\server\\share\\", "Metric Generic Model.rft", windows: true));
            Assert.Equal("\\\\server\\share\\/Metric Generic Model.rft", TopoCut.OsPathJoin("\\\\server\\share\\", "Metric Generic Model.rft", windows: false));
            Assert.Equal("\\\\server\\share\\dir\\English", TopoCut.OsPathJoin("\\\\server\\share\\dir", "English", windows: true));
            Assert.Equal("\\\\server\\share\\dir/English", TopoCut.OsPathJoin("\\\\server\\share\\dir", "English", windows: false));
            Assert.Equal("\\\\server\\share\\dir\\Metric Generic Model.rft", TopoCut.OsPathJoin("\\\\server\\share\\dir", "Metric Generic Model.rft", windows: true));
            Assert.Equal("\\\\server\\share\\dir/Metric Generic Model.rft", TopoCut.OsPathJoin("\\\\server\\share\\dir", "Metric Generic Model.rft", windows: false));
            Assert.Equal("//server/share/dir\\English", TopoCut.OsPathJoin("//server/share/dir", "English", windows: true));
            Assert.Equal("//server/share/dir/English", TopoCut.OsPathJoin("//server/share/dir", "English", windows: false));
            Assert.Equal("//server/share/dir\\Metric Generic Model.rft", TopoCut.OsPathJoin("//server/share/dir", "Metric Generic Model.rft", windows: true));
            Assert.Equal("//server/share/dir/Metric Generic Model.rft", TopoCut.OsPathJoin("//server/share/dir", "Metric Generic Model.rft", windows: false));
            Assert.Equal("\\\\server\\English", TopoCut.OsPathJoin("\\\\server", "English", windows: true));
            Assert.Equal("\\\\server/English", TopoCut.OsPathJoin("\\\\server", "English", windows: false));
            Assert.Equal("\\\\server\\Metric Generic Model.rft", TopoCut.OsPathJoin("\\\\server", "Metric Generic Model.rft", windows: true));
            Assert.Equal("\\\\server/Metric Generic Model.rft", TopoCut.OsPathJoin("\\\\server", "Metric Generic Model.rft", windows: false));
            Assert.Equal("\\\\\\x\\English", TopoCut.OsPathJoin("\\\\\\x", "English", windows: true));
            Assert.Equal("\\\\\\x/English", TopoCut.OsPathJoin("\\\\\\x", "English", windows: false));
            Assert.Equal("\\\\\\x\\Metric Generic Model.rft", TopoCut.OsPathJoin("\\\\\\x", "Metric Generic Model.rft", windows: true));
            Assert.Equal("\\\\\\x/Metric Generic Model.rft", TopoCut.OsPathJoin("\\\\\\x", "Metric Generic Model.rft", windows: false));
            Assert.Equal("\\\\server\\\\x\\English", TopoCut.OsPathJoin("\\\\server\\\\x", "English", windows: true));
            Assert.Equal("\\\\server\\\\x/English", TopoCut.OsPathJoin("\\\\server\\\\x", "English", windows: false));
            Assert.Equal("\\\\server\\\\x\\Metric Generic Model.rft", TopoCut.OsPathJoin("\\\\server\\\\x", "Metric Generic Model.rft", windows: true));
            Assert.Equal("\\\\server\\\\x/Metric Generic Model.rft", TopoCut.OsPathJoin("\\\\server\\\\x", "Metric Generic Model.rft", windows: false));
            Assert.Equal("English", TopoCut.OsPathJoin("", "English", windows: true));
            Assert.Equal("English", TopoCut.OsPathJoin("", "English", windows: false));
            Assert.Equal("Metric Generic Model.rft", TopoCut.OsPathJoin("", "Metric Generic Model.rft", windows: true));
            Assert.Equal("Metric Generic Model.rft", TopoCut.OsPathJoin("", "Metric Generic Model.rft", windows: false));
            Assert.Equal("rel\\dir\\English", TopoCut.OsPathJoin("rel\\dir", "English", windows: true));
            Assert.Equal("rel\\dir/English", TopoCut.OsPathJoin("rel\\dir", "English", windows: false));
            Assert.Equal("rel\\dir\\Metric Generic Model.rft", TopoCut.OsPathJoin("rel\\dir", "Metric Generic Model.rft", windows: true));
            Assert.Equal("rel\\dir/Metric Generic Model.rft", TopoCut.OsPathJoin("rel\\dir", "Metric Generic Model.rft", windows: false));
            Assert.Equal("rel/dir/English", TopoCut.OsPathJoin("rel/dir/", "English", windows: true));
            Assert.Equal("rel/dir/English", TopoCut.OsPathJoin("rel/dir/", "English", windows: false));
            Assert.Equal("rel/dir/Metric Generic Model.rft", TopoCut.OsPathJoin("rel/dir/", "Metric Generic Model.rft", windows: true));
            Assert.Equal("rel/dir/Metric Generic Model.rft", TopoCut.OsPathJoin("rel/dir/", "Metric Generic Model.rft", windows: false));
            Assert.Equal("/abs\\English", TopoCut.OsPathJoin("/abs", "English", windows: true));
            Assert.Equal("/abs/English", TopoCut.OsPathJoin("/abs", "English", windows: false));
            Assert.Equal("/abs\\Metric Generic Model.rft", TopoCut.OsPathJoin("/abs", "Metric Generic Model.rft", windows: true));
            Assert.Equal("/abs/Metric Generic Model.rft", TopoCut.OsPathJoin("/abs", "Metric Generic Model.rft", windows: false));
            Assert.Equal("\\abs\\English", TopoCut.OsPathJoin("\\abs\\", "English", windows: true));
            Assert.Equal("\\abs\\/English", TopoCut.OsPathJoin("\\abs\\", "English", windows: false));
            Assert.Equal("\\abs\\Metric Generic Model.rft", TopoCut.OsPathJoin("\\abs\\", "Metric Generic Model.rft", windows: true));
            Assert.Equal("\\abs\\/Metric Generic Model.rft", TopoCut.OsPathJoin("\\abs\\", "Metric Generic Model.rft", windows: false));
            Assert.Equal("x\\English", TopoCut.OsPathJoin("x", "English", windows: true));
            Assert.Equal("x/English", TopoCut.OsPathJoin("x", "English", windows: false));
            Assert.Equal("x\\Metric Generic Model.rft", TopoCut.OsPathJoin("x", "Metric Generic Model.rft", windows: true));
            Assert.Equal("x/Metric Generic Model.rft", TopoCut.OsPathJoin("x", "Metric Generic Model.rft", windows: false));
            Assert.Equal("D:\\a b\\c\\English", TopoCut.OsPathJoin("D:\\a b\\c", "English", windows: true));
            Assert.Equal("D:\\a b\\c/English", TopoCut.OsPathJoin("D:\\a b\\c", "English", windows: false));
            Assert.Equal("D:\\a b\\c\\Metric Generic Model.rft", TopoCut.OsPathJoin("D:\\a b\\c", "Metric Generic Model.rft", windows: true));
            Assert.Equal("D:\\a b\\c/Metric Generic Model.rft", TopoCut.OsPathJoin("D:\\a b\\c", "Metric Generic Model.rft", windows: false));
        }

        [Fact]
        public void mkdtemp_makes_a_new_empty_folder()
        {
            string a = TopoCut.MkDTemp("pymep_topocut_");
            string b = TopoCut.MkDTemp("pymep_topocut_");
            try
            {
                Assert.NotEqual(a, b);
                foreach (string dir in new[] { a, b })
                {
                    Assert.True(Directory.Exists(dir));
                    Assert.Empty(Directory.GetFileSystemEntries(dir));
                    Assert.StartsWith("pymep_topocut_", Path.GetFileName(dir));
                    Assert.Equal(20, Path.GetFileName(dir).Length);
                    Assert.Equal(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar),
                                 Path.GetDirectoryName(dir));
                }
            }
            finally
            {
                Directory.Delete(a);
                Directory.Delete(b);
            }
        }
    }
}
