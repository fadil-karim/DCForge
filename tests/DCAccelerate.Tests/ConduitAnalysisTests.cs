using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;
using CA = DCAccelerate.Lib.ConduitAnalysis;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The conduit analysis engine against the original conduit_analysis package
    /// (CPython 3.13 + numpy 2.5): every golden file under
    /// Golden/ConduitAnalysis was written by the Python (run_analysis.py on the
    /// case inputs, and the functions themselves for unit_golden.json /
    /// num_golden.txt). Floats are compared bit for bit.
    /// </summary>
    public class ConduitAnalysisTests
    {
        private static string GoldenDir()
        {
            return Path.Combine(FrameworkCoreTests.RepoRoot(), "tests", "DCAccelerate.Tests", "Golden", "ConduitAnalysis");
        }

        private static JObj _unit;
        private static JObj Unit()
        {
            if (_unit == null) _unit = Json.ParseObj(File.ReadAllText(Path.Combine(GoldenDir(), "unit_golden.json")));
            return _unit;
        }

        private static double D(object bits) { return BitConverter.Int64BitsToDouble(Convert.ToInt64(bits, CultureInfo.InvariantCulture)); }
        private static long B(double d) { return BitConverter.DoubleToInt64Bits(d); }
        private static double[] V(object arr) { return ((JArr)arr).Select(D).ToArray(); }
        /// <summary>A computed double against its golden value: the shared rule of Ulp.cs.</summary>
        private static bool IsSame(double expected, double actual) { return Ulp.IsSame(expected, actual); }
        private static void SameBits(object want, double got, string what)
        {
            double w = D(want);
            Assert.True(IsSame(w, got), what + ": want " + CA.Num.Repr(w) + " got " + CA.Num.Repr(got));
        }

        private static readonly Regex Number = new Regex(@"-?\d+(?:\.\d+)?(?:e[+-]\d+)?");

        /// <summary>
        /// Two texts that embed full-precision numbers (the JSON in the HTML views):
        /// the same text between the numbers, and every number <see cref="IsSame"/>
        /// (exact on Linux).
        /// </summary>
        private static bool SameWithNumbers(string want, string got)
        {
            if (want == got) return true;
            if (Number.Replace(want, "#") != Number.Replace(got, "#")) return false;
            var a = Number.Matches(want);
            var b = Number.Matches(got);
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].Value == b[i].Value) continue;
                if (!IsSame(CA.Num.ParseFloat(a[i].Value), CA.Num.ParseFloat(b[i].Value))) return false;
            }
            return true;
        }
        private static void SameBits(object want, double[] got, string what)
        {
            var w = (JArr)want;
            Assert.Equal(w.Count, got.Length);
            for (int i = 0; i < got.Length; i++) SameBits(w[i], got[i], what + "[" + i + "]");
        }

        // =================================================================
        // run_analysis.py end to end
        // =================================================================

        public static IEnumerable<object[]> GoldenCases()
        {
            foreach (string name in new[] { "straight", "plan_bend", "sloped", "multi", "multi_latest", "mixed", "bad_timestamp", "no_sets" })
                yield return new object[] { name };
        }

        [Theory]
        [MemberData(nameof(GoldenCases))]
        public void Run_matches_run_analysis_py(string name)
        {
            string caseDir = Path.Combine(GoldenDir(), name);
            JObj meta = Json.ParseObj(File.ReadAllText(Path.Combine(caseDir, "case.json")));
            string tmp = Path.Combine(Path.GetTempPath(), "dca_ca_" + Guid.NewGuid().ToString("N"));
            string work = Path.Combine(tmp, "Revit Exports");
            Directory.CreateDirectory(work);
            try
            {
                string input = Path.Combine(GoldenDir(), meta.GetStr("input"), "input");
                foreach (string f in Directory.GetFiles(input)) File.Copy(f, Path.Combine(work, Path.GetFileName(f)));
                var before = new HashSet<string>(Directory.GetFiles(work).Select(Path.GetFileName));

                var opt = new CA.Options { Folder = work, Timestamp = meta.GetStr("timestamp") };
                JArr args = meta.GetArr("args");
                for (int i = 0; i < args.Count; i++)
                {
                    string a = (string)args[i];
                    if (a == "--cover") opt.Cover = double.Parse((string)args[++i], CultureInfo.InvariantCulture);
                    else if (a == "--tolerance") opt.Tolerance = double.Parse((string)args[++i], CultureInfo.InvariantCulture);
                    else if (a == "--no-viz") opt.NoViz = true;
                    else if (a == "--no-chain-csv") opt.NoChainCsv = true;
                    else if (a == "--open") opt.OpenBrowser = true;
                    else throw new InvalidOperationException(a);
                }

                var stdout = new StringWriter();
                int code = CA.Run(opt, stdout);

                string expectedOut = File.ReadAllText(Path.Combine(caseDir, "expected", "stdout.txt"))
                    .Replace("{FOLDER}/", work + Path.DirectorySeparatorChar).Replace("{FOLDER}", work);
                Assert.Equal(expectedOut, stdout.ToString());
                Assert.Equal(meta.GetInt("exit"), code);

                var expectedFiles = Directory.GetFiles(Path.Combine(caseDir, "expected")).Select(Path.GetFileName)
                    .Where(f => f != "stdout.txt").OrderBy(f => f, StringComparer.Ordinal).ToList();
                var written = Directory.GetFiles(work).Select(Path.GetFileName).Where(f => !before.Contains(f))
                    .OrderBy(f => f, StringComparer.Ordinal).ToList();
                Assert.Equal(expectedFiles, written);
                foreach (string f in expectedFiles)
                {
                    // text mode: Python on Windows would have written CRLF just like PyFile.Write does there
                    string want = File.ReadAllText(Path.Combine(caseDir, "expected", f)).Replace("\n", Environment.NewLine);
                    string got = File.ReadAllText(Path.Combine(work, f));
                    // the HTML views embed full-precision doubles: compared through IsSame
                    bool same = f.EndsWith(".html", StringComparison.Ordinal) ? SameWithNumbers(want, got) : want == got;
                    if (!same)
                    {
                        int i = 0;
                        while (i < want.Length && i < got.Length && want[i] == got[i]) i++;
                        Assert.Fail(f + " differs at " + i + ": want ..." + Py.Slice(want, Math.Max(0, i - 40), i + 40)
                                    + "... got ..." + Py.Slice(got, Math.Max(0, i - 40), i + 40) + "...");
                    }
                }
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch (IOException) { }
            }
        }

        [Fact]
        public void Run_with_a_missing_folder_reports_no_sets()
        {
            string missing = Path.Combine(Path.GetTempPath(), "dca_ca_missing_" + Guid.NewGuid().ToString("N"));
            var stdout = new StringWriter();
            Assert.Equal(1, CA.Run(new CA.Options { Folder = missing }, stdout));
            Assert.EndsWith("ERROR: no export sets found in: " + missing + "\n", stdout.ToString());
        }

        [Fact]
        public void Run_with_only_a_pipes_file_fails_like_the_script()
        {
            // the fittings half is None: Python printed "Fittings:  None", then open(None) raised
            string tmp = Path.Combine(Path.GetTempPath(), "dca_ca_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                File.Copy(Path.Combine(GoldenDir(), "multi", "input", "pipes_20260101_000000.csv"), Path.Combine(tmp, "pipes_20260101_000000.csv"));
                var stdout = new StringWriter();
                Assert.ThrowsAny<Exception>(() => CA.Run(new CA.Options { Folder = tmp }, stdout));
                Assert.Contains("Fittings:  None\n", stdout.ToString());
            }
            finally { Directory.Delete(tmp, true); }
        }

        // =================================================================
        // CPython / numpy number semantics
        // =================================================================

        [Fact]
        public void PySet_iterates_in_cpython_order()
        {
            foreach (JObj s in Unit().GetArr("sets"))
            {
                var set = new CA.PySet();
                foreach (object x in s.GetArr("insert")) set.Add((int)(long)x);
                var want = s.GetArr("order").Select(x => (int)(long)x).ToList();
                Assert.Equal(want, set.ToList());
                Assert.Equal(want.Count, set.Count);
                foreach (int x in want) Assert.True(set.Contains(x));
                Assert.False(set.Contains(want.Count > 0 ? want.Max() + 1 : 0));
            }
        }

        [Fact]
        public void Numpy_pieces_match_numpy()
        {
            foreach (JObj r in Unit().GetArr("numpy"))
            {
                double[] a = V(r["a"]), b = V(r["b"]);
                SameBits(r["dot"], CA.Num.Dot(a, b), "dot");
                SameBits(r["norm"], CA.Num.Norm(a), "norm");
                if (r.ContainsKey("cross")) SameBits(r["cross"], CA.Num.Cross(a, b), "cross");
                var rows = r.GetArr("rows").Select(V).ToList();
                SameBits(r["mean0"], CA.Num.MeanAxis0(rows), "mean axis 0");
                double[] flat = V(r["flat"]);
                SameBits(r["mean"], CA.Num.Mean(flat), "mean");
                SameBits(r["pysum"], CA.Num.SumFloats(flat), "sum");
            }
        }

        [Fact]
        public void Fma_is_one_rounding()
        {
            var rnd = new Random(4711);
            for (int i = 0; i < 200000; i++)
            {
                double a = (rnd.NextDouble() - 0.5) * Math.Pow(2, rnd.Next(-60, 60));
                double b = (rnd.NextDouble() - 0.5) * Math.Pow(2, rnd.Next(-60, 60));
                double c = i % 3 == 0 ? -(a * b) * (1 + (rnd.NextDouble() - 0.5) * 1e-15) : (rnd.NextDouble() - 0.5) * Math.Pow(2, rnd.Next(-120, 120));
                Assert.Equal(B(Math.FusedMultiplyAdd(a, b, c)), B(CA.Num.Fma(a, b, c)));
            }
            Assert.Equal(B(Math.FusedMultiplyAdd(1e300, 1e10, -1e308)), B(CA.Num.Fma(1e300, 1e10, -1e308)));
            Assert.Equal(B(Math.FusedMultiplyAdd(1e-300, 1e-20, 5e-324)), B(CA.Num.Fma(1e-300, 1e-20, 5e-324)));
        }

        private static string Unescape(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c != '\\') { sb.Append(c); continue; }
                char n = s[++i];
                switch (n)
                {
                    case '\\': sb.Append('\\'); break;
                    case 't': sb.Append('\t'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'x': sb.Append((char)int.Parse(s.Substring(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)); i += 2; break;
                    case 'u': sb.Append((char)int.Parse(s.Substring(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture)); i += 4; break;
                    case 'U': sb.Append(char.ConvertFromUtf32(int.Parse(s.Substring(i + 1, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture))); i += 8; break;
                    default: throw new InvalidOperationException("bad escape " + n);
                }
            }
            return sb.ToString();
        }

        [Fact]
        public void Repr_fixed_and_float_parse_match_cpython()
        {
            int n = 0;
            foreach (string line in File.ReadAllLines(Path.Combine(GoldenDir(), "num_golden.txt"), Encoding.UTF8))
            {
                if (line.Length == 0) continue;
                string body = line.Substring(2);
                if (line[0] == 'R')
                {
                    int sp = body.IndexOf(' ');
                    double v = BitConverter.Int64BitsToDouble(long.Parse(body.Substring(0, sp), CultureInfo.InvariantCulture));
                    Assert.Equal(body.Substring(sp + 1), CA.Num.Repr(v));
                }
                else if (line[0] == 'F')
                {
                    string[] p = body.Split(' ');
                    double v = BitConverter.Int64BitsToDouble(long.Parse(p[0], CultureInfo.InvariantCulture));
                    Assert.Equal(p[2], CA.Num.Fixed(v, int.Parse(p[1], CultureInfo.InvariantCulture)));
                }
                else
                {
                    int tab = body.LastIndexOf('\t');
                    string s = Unescape(body.Substring(0, tab));
                    string want = body.Substring(tab + 1);
                    string got;
                    try
                    {
                        double v = CA.Num.ParseFloat(s);
                        got = double.IsNaN(v) ? "nan" + (B(v) < 0 ? "1" : "0") : B(v).ToString(CultureInfo.InvariantCulture);
                    }
                    catch (ValueError ex)
                    {
                        got = "ERR " + ex.Message;
                        want = want.StartsWith("ERR ", StringComparison.Ordinal) ? "ERR " + Unescape(want.Substring(4)) : want;
                    }
                    Assert.True(want == got, "float(" + CA.Num.ReprStr(s) + "): want " + want + " got " + got);
                }
                n++;
            }
            Assert.True(n > 3000);
        }

        [Fact]
        public void Num_cpython_builtins()
        {
            Assert.Equal(2.0, CA.Num.Round(2.5));
            Assert.Equal(-2.0, CA.Num.Round(-2.5));
            Assert.Equal(0L, B(CA.Num.Round(-0.4)));                // an int: never -0.0
            Assert.Throws<ValueError>(() => CA.Num.Round(double.NaN));
            Assert.Equal(355.0, CA.Num.Mod(-5.0, 360));
            Assert.Equal(0L, B(CA.Num.Mod(-360.0, 360)));
            Assert.Equal("62", CA.Num.Fmt("{:.0f}", 62.5));
            Assert.Equal("Cover:     -0 mm", CA.Num.Fmt("Cover:     {:.0f} mm", -0.4));
            Assert.Equal("1 None 1.5 1e+16 x", CA.Num.Fmt("{} {} {} {} {}", 1, null, 1.5, 1e16, "x"));
            Assert.Equal(new List<string> { "a", "b", "", "c" }, CA.Num.SplitLines("a" + (char)0x0B + "b\r\n" + (char)0x1C + "c"));
            Assert.Equal("x", CA.Num.Strip("\u3000 x\x1f"));
        }

        // =================================================================
        // geometry
        // =================================================================

        [Fact]
        public void ArcPointsFrom3Pts_and_CircumCentre2D_match_python()
        {
            foreach (JObj r in Unit().GetArr("arcs"))
            {
                double[] sp = V(r["sp"]), ep = V(r["ep"]), mid = V(r["mid"]);
                List<double[]> pts = CA.Geometry.ArcPointsFrom3Pts(sp, ep, mid, r.GetInt("n"));
                JArr want = r.GetArr("pts");
                Assert.Equal(want.Count, pts.Count);
                for (int i = 0; i < pts.Count; i++) SameBits(want[i], pts[i], "arc point " + i);
                double[] cc = CA.Geometry.CircumCentre2D(sp, mid, ep);
                if (r["cc"] == null) Assert.Null(cc);
                else SameBits(r["cc"], cc, "circumcentre");
            }
        }

        private sealed class CaseData
        {
            public List<CA.Elem> Elems;
            public List<List<int>> Runs;
            public List<List<CA.Curve>> Curves;
            public List<List<int>> Collections;
            public Dictionary<int, double> Ods;
            public List<CA.CsvRow> Pipes;
        }

        private static CaseData Load(string name, string ts)
        {
            string input = Path.Combine(GoldenDir(), name, "input");
            var d = new CaseData();
            d.Pipes = CA.Parser.ParseFile(Path.Combine(input, "pipes_" + ts + ".csv"));
            var fits = CA.Parser.ParseFile(Path.Combine(input, "fittings_" + ts + ".csv"));
            var (elems, runs) = CA.Clustering.ClusterAndOrder(d.Pipes, fits);
            d.Elems = elems;
            d.Runs = runs;
            d.Curves = runs.Select(ch => CA.Geometry.BuildRunCurves(ch, elems)).ToList();
            d.Collections = CA.Clustering.ClusterRunsIntoCollections(d.Curves, 2000.0);
            d.Ods = CA.Geometry.ComputeCollectionOds(d.Curves, d.Collections, CA.Parser.GetOd(d.Pipes));
            return d;
        }

        private static string Sha(string s)
        {
            using (var h = SHA256.Create())
                return string.Concat(h.ComputeHash(Encoding.UTF8.GetBytes(s)).Select(x => x.ToString("x2", CultureInfo.InvariantCulture)));
        }

        public static IEnumerable<object[]> UnitCases()
        {
            foreach (string name in new[] { "plan_bend", "mixed", "multi", "sloped", "straight" }) yield return new object[] { name };
        }

        [Theory]
        [MemberData(nameof(UnitCases))]
        public void Geometry_functions_match_python(string name)
        {
            JObj r = Unit().GetObj("cases").GetObj(name);
            CaseData d = Load(name, r.GetStr("ts"));

            Assert.Equal(Json.Dumps(r["runs"]), Json.Dumps(d.Runs));
            Assert.Equal(Json.Dumps(r["collections"]), Json.Dumps(d.Collections));
            JObj ods = r.GetObj("ods");
            Assert.Equal(ods.Count, d.Ods.Count);
            foreach (var kv in d.Ods) SameBits(ods[kv.Key.ToString(CultureInfo.InvariantCulture)], kv.Value, "od");

            // curves
            JArr wantCurves = r.GetArr("curves");
            Assert.Equal(wantCurves.Count, d.Curves.Count);
            for (int i = 0; i < d.Curves.Count; i++)
            {
                JArr wc = (JArr)wantCurves[i];
                Assert.Equal(wc.Count, d.Curves[i].Count);
                for (int k = 0; k < wc.Count; k++)
                {
                    var w = (JObj)wc[k];
                    CA.Curve c = d.Curves[i][k];
                    Assert.Equal(w.GetStr("type"), c.Type);
                    Assert.Equal(w.GetStr("id"), c.Id);
                    Assert.Equal(w.GetInt("npts"), c.Points.Count);
                    SameBits(w["last"], c.Points[c.Points.Count - 1], "curve end");
                    if (w["od"] == null) Assert.Null(c.Od);
                    else SameBits(w["od"], c.Od.Value, "curve od");
                }
            }

            // compute_average_centreline (not used by run_analysis), with a dict and with a float
            CheckAvg(r.GetArr("avg_dict"), CA.Geometry.ComputeAverageCentreline(d.Curves, d.Ods, 80.0));
            CheckAvg(r.GetArr("avg_float"), CA.Geometry.ComputeAverageCentreline(d.Curves, 132.5, 0.0));

            // the float-OD overloads, the ranges unify_collection_z_ranges returns, the views without collections
            var pb = CA.Geometry.ComputePlanBendOutlines(d.Curves, d.Collections, 140.0, 30.0);
            JArr wpb = r.GetArr("pb_float");
            Assert.Equal(wpb.Count, pb.Count);
            for (int i = 0; i < pb.Count; i++)
                SameBits(wpb[i], new[] { pb[i].OuterRadius, pb[i].InnerRadius, pb[i].OuterStartAngleDeg, pb[i].PipeBendRadiusMm }, "plan bend");
            var st = CA.Geometry.ComputeStraightRunOutlines(d.Curves, d.Collections, 140.0, 30.0, pb);
            var sl = CA.Geometry.ComputeSlopedStraightOutlines(d.Curves, d.Collections, 140.0, 30.0);
            var (sR, pbR) = CA.Geometry.UnifyCollectionZRanges(pb, st);
            var ranges = sR.Select(kv => ((string)null, kv.Key, kv.Value))
                           .Concat(pbR.Select(kv => ("pb", kv.Key, kv.Value))).ToList();
            JArr wantRanges = r.GetArr("ranges");
            Assert.Equal(wantRanges.Count, ranges.Count);
            for (int i = 0; i < ranges.Count; i++)
            {
                var w = (JArr)wantRanges[i];
                int o = ranges[i].Item1 == null ? 0 : 1;
                if (o == 1) Assert.Equal("pb", (string)w[0]);
                Assert.Equal((long)ranges[i].Key.Item1, (long)w[o]);
                Assert.Equal((long)ranges[i].Key.Item2, (long)w[o + 1]);
                SameBits(w[o + 2], ranges[i].Value.Item1, "bottom z");
                SameBits(w[o + 3], ranges[i].Value.Item2, "top z");
            }
            CA.Geometry.UnifySlopedCollectionDims(pb, st, sl);

            // the views without collections / with a float OD / with a dict holding a zero OD:
            // their SHA-256 on Linux; elsewhere (last-digit trigonometry) the SHA-256 of the
            // text with every number replaced by "#" - the numbers themselves are checked
            // by the end-to-end cases
            var htmls = new[]
            {
                CA.Visualization.GenerateHtml(d.Curves),
                CA.Visualization.GenerateHtml(d.Curves, 125.0, null, pb, st, sl),
                CA.PlanView.GeneratePlanHtml(d.Curves, null, pb, st),
                CA.Visualization.GenerateHtml(d.Curves, new Dictionary<int, double> { { 0, 0.0 }, { 1, 90.0 }, { 2, 90.0 } }, d.Collections),
            };
            bool linux = RuntimeInformation.IsOSPlatform(OSPlatform.Linux);
            JArr want = r.GetArr(linux ? "html" : "html_shape");
            for (int i = 0; i < htmls.Length; i++)
                Assert.Equal((string)want[i], Sha(linux ? htmls[i] : Number.Replace(htmls[i], "#")));

            Assert.Equal(r.GetArr("classify").Cast<string>().ToList(), d.Curves.SelectMany(cs => cs).Select(CA.Visualization.ClassifySegment).ToList());
        }

        private static void CheckAvg(JArr want, List<CA.AvgSegment> got)
        {
            Assert.Equal(want.Count, got.Count);
            for (int i = 0; i < got.Count; i++)
            {
                var w = (JObj)want[i];
                CA.AvgSegment s = got[i];
                Assert.Equal(w.GetStr("type"), s.Type);
                JArr pts = w.GetArr("pts");
                Assert.Equal(pts.Count, s.Points.Count);
                for (int k = 0; k < pts.Count; k++) SameBits(pts[k], s.Points[k], "avg point");
                SameBits(w["sp"], s.Sp, "avg sp");
                SameBits(w["ep"], s.Ep, "avg ep");
                SameBits(w["mid"], s.Mid, "avg mid");
                SameBits(w["hw"], s.HalfW, "half_w");
                SameBits(w["hh"], s.HalfH, "half_h");
            }
        }

        // =================================================================
        // clustering
        // =================================================================

        private static CA.CsvRow Row(JArr r)
        {
            var row = new CA.CsvRow { Sp = V(r[1]), Ep = V(r[2]) };
            row.Fields["ID"] = (string)r[0];
            return row;
        }

        [Fact]
        public void ClusterAndOrder_matches_python_on_element_soups()
        {
            // random endpoints: branches, loops, duplicates, lone elements - the walk
            // order follows CPython's set iteration
            foreach (JObj s in Unit().GetArr("soups"))
            {
                var pipes = s.GetArr("pipes").Select(x => Row((JArr)x)).ToList();
                var fits = s.GetArr("fits").Select(x => Row((JArr)x)).ToList();
                var (elems, runs) = CA.Clustering.ClusterAndOrder(pipes, fits);
                Assert.Equal(Json.Dumps(s["runs"]), Json.Dumps(runs));
                Assert.Equal(pipes.Count + fits.Count, elems.Count);
                Assert.Equal(Num_Strip((string)((JArr)s.GetArr("pipes").Concat(s.GetArr("fits")).First())[0]), elems[0].Id);
            }
        }

        private static string Num_Strip(string s) { return CA.Num.Strip(s); }

        [Fact]
        public void ClusterRunsIntoCollections_of_nothing_is_empty()
        {
            Assert.Empty(CA.Clustering.ClusterRunsIntoCollections(new List<List<CA.Curve>>()));
        }

        // =================================================================
        // parser and loader
        // =================================================================

        [Fact]
        public void Parser_matches_python()
        {
            foreach (JObj p in Unit().GetArr("parse"))
            {
                string text = p.GetStr("text");
                Assert.False(p.ContainsKey("error"));
                List<CA.CsvRow> rows = CA.Parser.ParseCsv(text);
                JArr want = p.GetArr("rows");
                Assert.Equal(want.Count, rows.Count);
                for (int i = 0; i < rows.Count; i++)
                {
                    var w = (JObj)want[i];
                    JObj wf = w.GetObj("fields");
                    Assert.Equal(wf.Keys.ToList(), rows[i].Fields.Keys.ToList());
                    foreach (string k in wf.Keys) Assert.Equal((string)wf[k], rows[i].Fields[k]);
                    SameBits(w["sp"], rows[i].Sp, "sp");
                    SameBits(w["ep"], rows[i].Ep, "ep");
                }
                SameBits(p["get_od"], CA.Parser.GetOd(rows), "get_od");
                var (map, dflt) = CA.Parser.GetOdMap(rows);
                JObj wm = p.GetObj("map");
                Assert.Equal(wm.Keys.ToList(), map.Keys.ToList());
                foreach (string k in wm.Keys) SameBits(wm[k], map[k], "od " + k);
                SameBits(p["default"], dflt, "default od");
            }
        }

        [Fact]
        public void Parser_errors_like_python()
        {
            var ex = Assert.Throws<ValueError>(() => CA.Parser.ParseCsv("ID,Start_X,Start_Y,Start_Z,End_X,End_Y,End_Z\n1,a,2,3,4,5,6\n"));
            Assert.Equal("could not convert string to float: 'a'", ex.Message);
            var kx = Assert.Throws<KeyError>(() => CA.Parser.ParseCsv("ID,Start_X,Start_Y\n1,2,3\n"));
            Assert.Equal("'Start_Z'", kx.Message);
            Assert.Throws<InvalidCastException>(() => CA.Parser.ParseCsv("ID,Start_X,Start_Y,Start_Z,End_X,End_Y,End_Z\n1,2,3\n"));
            Assert.Throws<InvalidCastException>(() => CA.Parser.ParseFile(null));
            Assert.Equal(205.0, CA.Parser.GetOd(new List<CA.CsvRow>()));
        }

        [Fact]
        public void Loader_matches_python()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "dca_ca_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                foreach (string f in Directory.GetFiles(Path.Combine(GoldenDir(), "multi", "input")))
                    File.Copy(f, Path.Combine(tmp, Path.GetFileName(f)));
                File.WriteAllText(Path.Combine(tmp, "pipes_2026_bad.csv"), "x\n");
                File.WriteAllText(Path.Combine(tmp, ".pipes_20250101_000000.csv"), "x\n");      // hidden: glob skips it
                var sets = CA.Loader.FindExportSets(tmp);
                var got = new JArr();
                foreach (var s in sets)
                    got.Add(new JArr { s.Timestamp, s.Label, s.Pipes == null ? null : Path.GetFileName(s.Pipes),
                                       s.Fittings == null ? null : Path.GetFileName(s.Fittings), (long)s.NPipes, (long)s.NFittings });
                Assert.Equal(Json.Dumps(Unit()["sets_found"]), Json.Dumps(got));
                Assert.Equal(tmp + Path.DirectorySeparatorChar + "pipes_20260420_083000.csv", sets[0].Pipes);
                var opts = CA.Loader.FormatDropdownOptions(sets);
                JObj want = Unit().GetObj("dropdown");
                Assert.Equal(want.Keys.ToList(), opts.Keys.ToList());
                foreach (string k in want.Keys) Assert.Equal((string)want[k], opts[k]);

                // an empty pipes file counts -1 rows (sum(1 for _ in f) - 1)
                File.WriteAllText(Path.Combine(tmp, "pipes_20000101_000000.csv"), "");
                var empty = CA.Loader.FindExportSets(tmp).Single(s => s.Timestamp == "20000101_000000");
                Assert.Equal(-1, empty.NPipes);
                Assert.Equal("2000-01-01 00:00:00 (-1 pipes)", CA.Loader.FormatDropdownOptions(new[] { empty }).Keys.Single());
            }
            finally { Directory.Delete(tmp, true); }
        }

        [Fact]
        public void Loader_globs_a_folder_name_with_brackets_like_python()
        {
            // glob reads "[ab]" in the folder name as a character class
            string tmp = Path.Combine(Path.GetTempPath(), "dca_ca_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(tmp, "x[ab]"));
            Directory.CreateDirectory(Path.Combine(tmp, "xa"));
            try
            {
                File.WriteAllText(Path.Combine(tmp, "x[ab]", "pipes_20260101_000000.csv"), "h\n1\n");
                File.WriteAllText(Path.Combine(tmp, "xa", "pipes_20260102_000000.csv"), "h\n1\n2\n");
                var sets = CA.Loader.FindExportSets(Path.Combine(tmp, "x[ab]"));
                Assert.Single(sets);
                Assert.Equal("20260102_000000", sets[0].Timestamp);
                Assert.Equal(Path.Combine(tmp, "xa", "pipes_20260102_000000.csv"), sets[0].Pipes);
                Assert.Equal(2, sets[0].NPipes);
            }
            finally { Directory.Delete(tmp, true); }
        }

        [Fact]
        public void JsonDumps_like_python()
        {
            var o = new JObj { ["a"] = new JArr { 1, 1.0, null, -0.0, double.NaN, double.NegativeInfinity, 1e16, 0.1 }, ["b"] = "\u00e9\"\x7f\n", ["c"] = true };
            Assert.Equal("{\"a\": [1, 1.0, null, -0.0, NaN, -Infinity, 1e+16, 0.1], \"b\": \"\\u00e9\\\"\\u007f\\n\", \"c\": true}", CA.JsonDumps(o));
        }
    }
}
