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
    /// The pure halves of Export, Build, Connect and the Encasement button.
    /// There are no Python tests for them; the expected values come from
    /// running the original functions (copied out of pymep_export,
    /// pymep_build, pymep_connect and the Encasement script) under
    /// IronPython 2.7.
    /// </summary>
    public class EncasementTests
    {
        // ---------------------------------------------------------------
        // Export
        // ---------------------------------------------------------------

        [Fact]
        public void Export_headers()
        {
            Assert.Equal("ID,Type,Start_X,Start_Y,Start_Z,End_X,End_Y,End_Z,Length_mm,OD_mm,ID_mm", Export.PIPES_HEADER);
            Assert.Equal("ID,Type,Start_X,Start_Y,Start_Z,End_X,End_Y,End_Z,OD_mm,BendRadius_mm,BendAngle_deg", Export.FITTINGS_HEADER);
        }

        [Fact]
        public void Export_pipe_rows_match_ironpython()
        {
            Assert.Equal("300134,Conduit 110 - uPVC,2442.5,250.3,-900.0,5110.0,250.3,-900.0,2667.5,110.0,104.0",
                Export.PipeRowText(300134, "Conduit 110 - uPVC", 8.01345, 0.82123, -2.95276, 16.76509, 0.82123, -2.95276,
                                   8.75164, 110.0, 104.0));
            Assert.Equal("12,?,-1016.0,2370.7,36.9,-376.3,3010.4,98.5,905.3,,",
                Export.PipeRowText(12, "?", -3.33333, 7.77777, 0.12121, -1.23456, 9.87654, 0.32323, 2.97001, null, null));
            Assert.Equal("5000000001,PE, 160,30517.5,-61099.0,1154.9,31085.6,-60689.0,1219.8,701.0,160.0,141.1",
                Export.PipeRowText(5000000001L, "PE, 160", 100.123, -200.456, 3.789, 101.987, -199.111, 4.002, 2.3,
                                   159.99, 141.13));
        }

        [Fact]
        public void Export_fitting_rows_match_ironpython()
        {
            Assert.Equal("300165,Coupling,2442.5,410.3,-900.0,2412.5,410.3,-900.0,110.0,,0.0",
                Export.FittingRowText(300165, "Coupling", 8.01345, 1.34612, -2.95276, 7.91502, 1.34612, -2.95276,
                                      110.0, null, 0.0, null));
            Assert.Equal("300301,Bend 45,335.3,670.6,1005.8,518.2,883.9,1005.8,110.0,600.5,45.0",
                Export.FittingRowText(300301, "Bend 45", 1.1, 2.2, 3.3, 1.7, 2.9, 3.3, 110.0, 1.97, 45.0000001, 600.0));
            Assert.Equal("300302,Bend param,335.3,670.6,1005.8,518.2,883.9,1005.8,,812.3,0.0",
                Export.FittingRowText(300302, "Bend param", 1.1, 2.2, 3.3, 1.7, 2.9, 3.3, null, 0.0, 0.3, 812.34));
            Assert.Equal("300303,Bend none,335.3,670.6,1005.8,518.2,883.9,1005.8,63.0,,0.0",
                Export.FittingRowText(300303, "Bend none", 1.1, 2.2, 3.3, 1.7, 2.9, 3.3, 63.01, null, null, 0.0));
            Assert.Equal("300304,Bend 90,-121.9,0.0,3657.6,0.0,121.9,3657.6,50.0,120.0,90.0",
                Export.FittingRowText(300304, "Bend 90", -0.4, 0.0, 12.0, 0.0, 0.4, 12.0, 50.0, 0.3937, 89.99987, null));
        }

        [Fact]
        public void Export_bend_radius_and_angle_follow_python_truthiness()
        {
            Assert.Null(Export.BendRadiusMm(null, null));
            Assert.Null(Export.BendRadiusMm(0.0, 0.0));
            Assert.Equal(600.0, Export.BendRadiusMm(0.0, 600.0));
            Assert.Equal(304.8, Export.BendRadiusMm(1.0, 600.0));
            Assert.Equal(0.0, Export.BendAngle(null));
            Assert.Equal(0.0, Export.BendAngle(0.5));
            Assert.Equal(0.0, Export.BendAngle(double.NaN));
            Assert.Equal(0.51, Export.BendAngle(0.51));
        }

        [Fact]
        public void Export_timestamp_and_paths()
        {
            string ts = Export.Timestamp(new DateTime(2026, 4, 17, 9, 51, 6));
            Assert.Equal("20260417_095106", ts);
            Assert.Equal(Path.Combine("x", "pipes_20260417_095106.csv"), Export.PipesPath("x", ts));
            Assert.Equal(Path.Combine("x", "fittings_20260417_095106.csv"), Export.FittingsPath("x", ts));
        }

        // ---------------------------------------------------------------
        // Build
        // ---------------------------------------------------------------

        private static Dictionary<string, string> Row(params string[] kv)
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < kv.Length; i += 2) d[kv[i]] = kv[i + 1];
            return d;
        }

        private static Dictionary<string, string> GoodRow()
        {
            return Row("Collection", "1", "Order", "3", "StartX_mm", "10", "StartY_mm", " 20.5 ", "StartZ_mm", "-900",
                       "EndX_mm", "1e3", "EndY_mm", "20.5", "EndZ_mm", "-950", "Width_mm", "330", "Height_mm", "450");
        }

        [Fact]
        public void Build_parse_row()
        {
            Build.CentrelineRow r = Build.ParseRow(GoodRow());
            Assert.Equal(10.0, r.Sx);
            Assert.Equal(20.5, r.Sy);
            Assert.Equal(-900.0, r.Sz);
            Assert.Equal(1000.0, r.Ex);
            Assert.Equal(-950.0, r.Ez);
            Assert.Equal(330.0, r.WidthMm);
            Assert.Equal(450.0, r.HeightMm);
            Assert.Equal(RevitUtil.Mm2Ft(-925.0), Build.ZMidFt(r));
        }

        [Fact]
        public void Build_parse_row_errors()
        {
            var missing = GoodRow();
            missing.Remove("EndY_mm");
            // IronPython's str(KeyError('EndY_mm')) is the bare key
            Assert.Equal("EndY_mm", Assert.Throws<KeyError>(() => Build.ParseRow(missing)).Message);

            var shortRow = GoodRow();
            shortRow["Height_mm"] = null;     // a short CSV record: float(None)
            Assert.Equal("Object reference not set to an instance of an object.",
                Assert.Throws<NullReferenceException>(() => Build.ParseRow(shortRow)).Message);

            var bad = GoodRow();
            bad["StartZ_mm"] = "abc";
            Assert.Throws<ValueError>(() => Build.ParseRow(bad));

            var flat = GoodRow();
            flat["Width_mm"] = "0";
            Assert.Equal("non-positive W or H", Assert.Throws<ValueError>(() => Build.ParseRow(flat)).Message);
            var neg = GoodRow();
            neg["Height_mm"] = "-1";
            Assert.Equal("non-positive W or H", Assert.Throws<ValueError>(() => Build.ParseRow(neg)).Message);

            // the coordinates are read first: a bad one wins over a bad width
            var both = GoodRow();
            both["Width_mm"] = "0";
            both.Remove("StartX_mm");
            Assert.Throws<KeyError>(() => Build.ParseRow(both));
        }

        [Theory]
        [InlineData(330.0 / 304.8, 330.0 / 304.8, 330.0, 330.0, true, false, "duct size did not take: wanted 330 x 330 mm, got 330.0 x 330.0 mm")]
        [InlineData(90.0 / 304.8, 330.0 / 304.8, 330.0, 330.0, false, true, "duct size did not take: wanted 330 x 330 mm, got 90.0 x 330.0 mm")]
        [InlineData(450.04 / 304.8, 300.0 / 304.8, 300.0, 450.0, true, true, "duct size did not take: wanted 300 x 450 mm, got 450.0 x 300.0 mm")]
        [InlineData(450.2 / 304.8, 300.0 / 304.8, 300.0, 450.0, false, true, "duct size did not take: wanted 300 x 450 mm, got 450.2 x 300.0 mm")]
        [InlineData(1.0, 2.0, 304.8, 609.6, true, false, "duct size did not take: wanted 305 x 610 mm, got 304.8 x 609.6 mm")]
        [InlineData(0.33333, 0.66666, 101.6, 203.2, true, false, "duct size did not take: wanted 102 x 203 mm, got 101.6 x 203.2 mm")]
        public void Build_size_check_matches_ironpython(double wNow, double hNow, double widthMm, double heightMm,
                                                        bool took, bool off, string message)
        {
            Assert.Equal(took, Build.SizeTook(wNow, hNow, widthMm, heightMm));
            Assert.Equal(off, Build.OffSize(wNow, hNow, RevitUtil.Mm2Ft(widthMm), RevitUtil.Mm2Ft(heightMm)));
            Assert.Equal(message, Build.SizeError(widthMm, heightMm, wNow, hNow));
        }

        [Fact]
        public void Build_marks_and_lines()
        {
            Assert.Equal("C1-O3", Build.MarkFor(Row("Collection", "1", "Order", "3")));
            Assert.Equal("C2-O", Build.MarkFor(Row("Collection", " 2 ", "Order", null)));
            Assert.Equal("C-O", Build.MarkFor(Row()));
            Assert.Equal("C-O7", Build.MarkFor(Row("Collection", "", "Order", "7 ")));
            Assert.Equal("  Row 1: C1-O3 | 330 x 450 mm [OK]", Build.OkLine(0, "C1-O3", 330.0, 449.7));
            Assert.Equal("  Row 5: FAILED - non-positive W or H", Build.FailLine(4, "non-positive W or H"));
        }

        // ---------------------------------------------------------------
        // Connect
        // ---------------------------------------------------------------

        private static List<Dictionary<string, string>> CsvRows(string text)
        {
            string path = Path.Combine(Path.GetTempPath(), "dca_elec_" + Guid.NewGuid().ToString("N") + ".csv");
            try
            {
                File.WriteAllText(path, text);
                return Csv.ReadCsvDicts(path);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private const string BendCsv =
            "Collection,BendIdx,PipeBendRadius_mm,Other\n1,0,600.0,x\r\n1,2,812.5\n\n2,0,abc,y\nx,1,5\n1,1,700.25,z\n"
            + ",0,1\n2,1,1e3,\n1,0,650,\n";

        [Fact]
        public void Connect_load_radii_matches_ironpython()
        {
            var radii = Connect.LoadRadii(CsvRows(BendCsv));
            var keys = radii.Keys.OrderBy(k => k.col).ThenBy(k => k.bidx).ToList();
            Assert.Equal(new[] { (1, 0), (1, 1), (1, 2), (2, 1) }, keys.Select(k => (k.col, k.bidx)).ToArray());
            Assert.Equal(650.0, radii[(1, 0)]);
            Assert.Equal(700.25, radii[(1, 1)]);
            Assert.Equal(812.5, radii[(1, 2)]);
            Assert.Equal(1000.0, radii[(2, 1)]);
            Assert.Equal(new List<int> { 0, 1, 2 }, Connect.ColBendIndices(radii, 1));
            Assert.Equal(new List<int> { 1 }, Connect.ColBendIndices(radii, 2));
            Assert.Empty(Connect.ColBendIndices(radii, 3));
        }

        [Fact]
        public void Connect_load_radii_errors()
        {
            // a short record leaves PipeBendRadius_mm None: float(None) is not caught
            var withShort = CsvRows(BendCsv + "3,0\n");
            Assert.Equal("Object reference not set to an instance of an object.",
                Assert.Throws<NullReferenceException>(() => Connect.LoadRadii(withShort)).Message);
            // int(None) raised IronPython's TypeError, not caught either
            var noBidx = CsvRows("Collection,BendIdx,PipeBendRadius_mm\n1,0,600\n4\n");
            Assert.Throws<InvalidCastException>(() => Connect.LoadRadii(noBidx));

            var ex = Assert.Throws<ValueError>(() => Connect.LoadRadii(CsvRows("Collection,BendIdx\n1,0\n")));
            Assert.Equal("No PipeBendRadius_mm values found in the plan_bend_outlines CSV. "
                         + "Re-run Export Pipework Data so the column is written.", ex.Message);
            Assert.Throws<ValueError>(() => Connect.LoadRadii(new List<Dictionary<string, string>>()));
        }

        [Theory]
        [InlineData("C1-O3", 1, 3, true)]
        [InlineData(" C12-O007 ", 12, 7, true)]
        [InlineData("C1-O3@4", -1, -1, true)]
        [InlineData("c1-o3", -1, -1, false)]
        [InlineData("C1-O3\n", 1, 3, true)]
        [InlineData("C-O1", -1, -1, false)]
        [InlineData("", -1, -1, false)]
        [InlineData(null, -1, -1, false)]
        [InlineData("C1-O3 x", -1, -1, false)]
        public void Marks_match_ironpython(string mark, int col, int order, bool buildMark)
        {
            var parsed = Connect.ParseMark(mark);
            if (col < 0) Assert.Null(parsed);
            else Assert.Equal((col, order), (parsed.Value.col, parsed.Value.order));
            Assert.Equal(buildMark, EncasementLogic.IsBuildMark(mark));
        }

        [Fact]
        public void Connect_lines()
        {
            string tag = Connect.Tag(1, 3, 4);
            Assert.Equal("C1-O3@4", tag);
            Assert.Equal("  C1-O3@4: elbow OK, Nominal Radius = 812 mm", Connect.RadiusLine(tag, true, "Nominal Radius", 812.34));
            Assert.Equal("  C1-O3@4: elbow OK, **no radius param found** (tried Throat Fixed Radius, Nominal Radius, Radius, Bend Radius)",
                         Connect.RadiusLine(tag, true, null, 812.34));
            Assert.Equal("  C1-O3@4: elbow OK, no bend radius available", Connect.RadiusLine(tag, false, null, 0.0));
        }

        // ---------------------------------------------------------------
        // Encasement script
        // ---------------------------------------------------------------

        [Fact]
        public void Csv_timestamp()
        {
            Assert.Equal("20260417_095106", EncasementLogic.CsvTimestamp(Path.Combine("a", "duct_centrelines_20260417_095106.csv")));
            Assert.Null(EncasementLogic.CsvTimestamp("duct_centrelines_20260417_095106 (1).csv"));
            Assert.Null(EncasementLogic.CsvTimestamp("duct_centrelines_20260417_095106.CSV"));
            Assert.Null(EncasementLogic.CsvTimestamp("duct_centrelines_2026041_095106.csv"));
        }

        [Fact]
        public void Newest_csv_goes_by_the_embedded_timestamp()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "dca_elec_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                Assert.Null(EncasementLogic.NewestCsv(tmp, "duct_centrelines_*.csv"));
                foreach (string n in new[]
                {
                    "duct_centrelines_20240101_120000.csv",
                    "duct_centrelines_20241231_235959.csv",
                    "duct_centrelines_20250101_000000 (1).csv",
                    "duct_centrelines_x.csv",
                    "duct_centrelines_20260101_000000.csv.bak",
                    "plan_bend_outlines_20270101_000000.csv",
                })
                    File.WriteAllText(Path.Combine(tmp, n), "x");
                Assert.Equal(Path.Combine(tmp, "duct_centrelines_20241231_235959.csv"),
                             EncasementLogic.NewestCsv(tmp, "duct_centrelines_*.csv"));
                Assert.Equal(Path.Combine(tmp, "plan_bend_outlines_20270101_000000.csv"),
                             EncasementLogic.NewestCsv(tmp, "plan_bend_outlines_*.csv"));
                Assert.Null(EncasementLogic.NewestCsv(Path.Combine(tmp, "missing"), "duct_centrelines_*.csv"));
            }
            finally
            {
                Directory.Delete(tmp, true);
            }
        }

        [Theory]
        [InlineData("100", 100.0)]
        [InlineData("0", 0.0)]
        [InlineData(" 7.25 ", 7.25)]
        [InlineData("62.123456789012345", 62.123456789012345)]
        public void Cover_accepted(string text, double expected)
        {
            Assert.Equal(expected, EncasementLogic.ParseCover(text));
        }

        [Theory]
        [InlineData("1e6")]
        [InlineData("-1")]
        [InlineData("nan")]
        [InlineData("inf")]
        public void Cover_out_of_range(string text)
        {
            Assert.Equal("cover must be >= 0 mm and < 1e6 mm",
                         Assert.Throws<ValueError>(() => EncasementLogic.ParseCover(text)).Message);
        }

        [Fact]
        public void Cover_not_a_number()
        {
            // the alert text as IronPython 2.7.12 printed it
            var ex = Assert.Throws<ValueError>(() => EncasementLogic.ParseCover("abc"));
            Assert.Equal("Invalid cover value: 'abc'\n\ninvalid literal for float(): abc",
                         Py.Fmt("Invalid cover value: '{}'\n\n{}", "abc", ex.Message));
        }

        [Fact]
        public void Cover_log_line()
        {
            Assert.Equal("Cover: **62.1 mm**", Py.Fmt("Cover: **{:.1f} mm**", 62.123456789012345));
            // an exact tie rounds away from zero in IronPython 2.7.12
            Assert.Equal("Cover: **12.3 mm**", Py.Fmt("Cover: **{:.1f} mm**", 12.25));
        }

        [Theory]
        // the cover goes through "{}".format(cover_mm) on the command line and
        // back through argparse's float(); bits from IronPython
        [InlineData("100", "100.0")]
        [InlineData("62.123456789012345", "62.1234567890")]
        [InlineData("0", "0.0")]
        [InlineData("12.5", "12.5")]
        [InlineData("0.30000000000000004", "0.3")]
        [InlineData("123456.789012345", "123456.789012")]
        public void Analysis_options_carry_the_command_line_cover(string typed, string onCommandLine)
        {
            double cover = EncasementLogic.ParseCover(typed);
            Assert.Equal(onCommandLine, Py.Fmt("{}", cover));
            ConduitAnalysis.Options o = EncasementLogic.AnalysisOptions(Path.Combine("x", "y"), cover, "20260417_095106");
            Assert.Equal(Py.Float(onCommandLine), o.Cover);
            Assert.Equal(Path.Combine("x", "y"), o.Folder);
            Assert.Equal("20260417_095106", o.Timestamp);
            Assert.True(o.OpenBrowser);
            Assert.False(o.NoViz);
            Assert.False(o.NoChainCsv);
            Assert.Equal(2000.0, o.Tolerance);
        }

        [Fact]
        public void Stderr_text_is_the_lines_joined()
        {
            Assert.Equal("", EncasementLogic.StderrText(""));
            Assert.Equal("a\nb", EncasementLogic.StderrText("a\r\nb\r\n"));
            Assert.Equal("a\n\nb", EncasementLogic.StderrText("a\n\nb\n"));
        }

        private static string GoldenDir()
        {
            return Path.Combine(FrameworkCoreTests.RepoRoot(), "tests", "DCAccelerate.Tests", "Golden", "ConduitAnalysis");
        }

        [Fact]
        public void Run_analysis_gives_the_script_output_and_exit_code()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "dca_elec_" + Guid.NewGuid().ToString("N"));
            string work = Path.Combine(tmp, "Model");
            Directory.CreateDirectory(work);
            try
            {
                // no export set: run_analysis.py printed its error and exited 1
                ConduitAnalysis.Options none = EncasementLogic.AnalysisOptions(work, 100.0, "20260417_095106");
                none.OpenBrowser = false;
                EncasementLogic.AnalysisResult r0 = EncasementLogic.RunAnalysis(none);
                Assert.Equal(1, r0.ExitCode);
                Assert.Equal("", r0.Stderr);
                Assert.Contains("ERROR: no export sets found in: " + work, r0.Stdout);

                string input = Path.Combine(GoldenDir(), "straight", "input");
                foreach (string f in Directory.GetFiles(input)) File.Copy(f, Path.Combine(work, Path.GetFileName(f)));
                ConduitAnalysis.Options opt = EncasementLogic.AnalysisOptions(work, 100.0, "20260417_095106");
                opt.OpenBrowser = false;          // the button opens the views; a test must not
                EncasementLogic.AnalysisResult r = EncasementLogic.RunAnalysis(opt);
                string expected = File.ReadAllText(Path.Combine(GoldenDir(), "straight", "expected", "stdout.txt"))
                    .Replace("{FOLDER}/", work + Path.DirectorySeparatorChar).Replace("{FOLDER}", work);
                Assert.Equal(0, r.ExitCode);
                Assert.Equal("", r.Stderr);
                Assert.Equal(expected, r.Stdout);
                Assert.True(File.Exists(Path.Combine(work, "duct_centrelines_20260417_095106.csv")));
                Assert.True(File.Exists(Path.Combine(work, "plan_bend_outlines_20260417_095106.csv")));
                Assert.Equal(Path.Combine(work, "duct_centrelines_20260417_095106.csv"),
                             EncasementLogic.NewestCsv(work, "duct_centrelines_*.csv"));
            }
            finally
            {
                Directory.Delete(tmp, true);
            }
        }

        [Fact]
        public void Run_analysis_exception_plays_a_python_traceback()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "dca_elec_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                // a pipes file that is not a CSV of the export: the parser raises
                File.WriteAllText(Path.Combine(tmp, "pipes_20260417_095106.csv"), "ID,Type\n1,x\n");
                File.WriteAllText(Path.Combine(tmp, "fittings_20260417_095106.csv"), "nonsense\n");
                ConduitAnalysis.Options opt = EncasementLogic.AnalysisOptions(tmp, 100.0, "20260417_095106");
                opt.OpenBrowser = false;
                EncasementLogic.AnalysisResult r = EncasementLogic.RunAnalysis(opt);
                Assert.Equal(1, r.ExitCode);
                Assert.StartsWith("Traceback (most recent call last):\n", r.Stderr);
                Assert.False(r.Stderr.EndsWith("\n", StringComparison.Ordinal));
                Assert.Contains("1. Selecting export set", r.Stdout);
            }
            finally
            {
                Directory.Delete(tmp, true);
            }
        }
    }
}
