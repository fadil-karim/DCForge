using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;
using Num = DCAccelerate.Lib.ConduitAnalysis.Num;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The export verifier (port of scripts/verify_exports.py). The original
    /// has no tests: every case under Golden/VerifyExports/&lt;case&gt;/ holds
    /// small inputs, the command line (args.json, "{d}" = the case folder) and
    /// what the ORIGINAL printed and returned when run there with python3
    /// (stdout.txt, stderr.txt, exit.txt).
    /// </summary>
    public class VerifyExportsTests
    {
        private static string GoldenDir()
        {
            return Path.Combine(FrameworkCoreTests.RepoRoot(), "tests", "DCAccelerate.Tests", "Golden", "VerifyExports");
        }

        public static IEnumerable<object[]> Cases()
        {
            return Directory.GetDirectories(GoldenDir())
                .Select(Path.GetFileName)
                .OrderBy(n => n, StringComparer.Ordinal)
                .Select(n => new object[] { n });
        }

        private static string ReadText(string path)
        {
            return File.ReadAllText(path, new UTF8Encoding(false)).Replace("\r\n", "\n");
        }

        [Theory]
        [MemberData(nameof(Cases))]
        public void Golden_case(string name)
        {
            string dir = Path.Combine(GoldenDir(), name);
            var argList = (JArr)Json.Parse(ReadText(Path.Combine(dir, "args.json")));
            string[] args = argList.Select(a => ((string)a).Replace("{d}", dir)).ToArray();

            var stdout = new StringWriter { NewLine = "\n" };
            var stderr = new StringWriter { NewLine = "\n" };
            int code = VerifyExports.Run(args, stdout, stderr);

            // the original ran in the case folder with "." for {d}
            string Norm(string s) => s.Replace(Num.ReprStr(dir).Trim('\'', '"'), ".").Replace(dir, ".");

            Assert.Equal(int.Parse(ReadText(Path.Combine(dir, "exit.txt")).Trim()), code);
            Assert.Equal(ReadText(Path.Combine(dir, "stdout.txt")), Norm(stdout.ToString()));

            string wantErr = ReadText(Path.Combine(dir, "stderr.txt"));
            string gotErr = Norm(stderr.ToString());
            if (!wantErr.StartsWith("Traceback (most recent call last):\n", StringComparison.Ordinal))
            {
                Assert.Equal(wantErr, gotErr);
                return;
            }
            // an uncaught exception: the traceback's first and last lines (the frames are not reproduced)
            string[] want = wantErr.TrimEnd('\n').Split('\n');
            string[] got = gotErr.TrimEnd('\n').Split('\n');
            Assert.Equal(want[0], got[0]);
            string wantLast = want[want.Length - 1], gotLast = got[got.Length - 1];
            if (wantLast.StartsWith("xml.etree.ElementTree.ParseError: ", StringComparison.Ordinal)
                || wantLast.StartsWith("json.decoder.JSONDecodeError: ", StringComparison.Ordinal)
                   && !wantLast.Contains("BOM"))
            {
                // expat's and CPython json's own error wording is not reproduced: the exception type is
                string kind = wantLast.Substring(0, wantLast.IndexOf(": ", StringComparison.Ordinal) + 2);
                Assert.StartsWith(kind, gotLast);
            }
            else Assert.Equal(wantLast, gotLast);
        }

        [Fact]
        public void Every_kind_of_case_is_there()
        {
            // one golden set per check, plus the command line and the error paths
            var names = new HashSet<string>(Cases().Select(c => (string)c[0]));
            foreach (string n in new[] { "pass_basic", "fail_rim", "sump_fallback_fail", "fail_depth_arith_z",
                                         "rotation_rule_fail", "pipe_inverts_fail", "xml_duplicates_unnamed_cdata",
                                         "missing_coords_pass", "flat_invertless_fail", "fail_unmatched_missing_count",
                                         "missing_xml_file", "malformed_structs_json", "malformed_xml", "args_help", "args_none" })
                Assert.Contains(n, names);
        }

        [Fact]
        public void Hypot_and_round_match_cpython()
        {
            int n = 0;
            foreach (string line in File.ReadAllLines(Path.Combine(GoldenDir(), "py3_math_golden.txt")))
            {
                string[] p = line.Split(' ');
                if (p.Length < 3) continue;
                double D(int i) => BitConverter.Int64BitsToDouble(long.Parse(p[i], Py.Inv));
                if (p[0] == "hypot") Ulp.Same(long.Parse(p[3], Py.Inv), VerifyExports.Hypot(D(1), D(2)), line);
                else Ulp.Same(long.Parse(p[2], Py.Inv), VerifyExports.Round(D(1), 2), line);
                n++;
            }
            Assert.True(n > 1000);
        }

        [Fact]
        public void Module_functions()
        {
            Assert.Equal("Struct", VerifyExports.StripNs("{http://www.landxml.org/schema/LandXML-1.2}Struct"));
            Assert.Equal("Pipe", VerifyExports.StripNs("Pipe"));
            Assert.Equal(12.5, VerifyExports.Fnum(" 12.5 "));
            Assert.Null(VerifyExports.Fnum("abc"));
            Assert.Null(VerifyExports.Fnum(null));
            Assert.Equal(1000.0, VerifyExports.Fnum("1_000"));
            Assert.True(VerifyExports.IsDummy("Null Struct 4", null));
            Assert.True(VerifyExports.IsDummy("X", "a DUMMY NULL"));
            Assert.False(VerifyExports.IsDummy(null, "dummy"));
            Assert.Equal(0.3, VerifyExports.Metresish(300));
            Assert.Equal(0.3, VerifyExports.Metresish(0.3));
            Assert.Equal(-0.05, VerifyExports.Metresish(-50));
            Assert.Null(VerifyExports.Metresish(null));

            var st = new VerifyExports.Struct { Rim = null, Sump = null };
            Assert.Equal((1.2 + -1.2, -1.2), VerifyExports.ExpectedLevels(st));
            st = new VerifyExports.Struct { Rim = 9.0, Sump = 9.5 };
            Assert.Equal((10.7, 9.5), VerifyExports.ExpectedLevels(st));
            st = new VerifyExports.Struct { Rim = 10.0, Sump = null };
            Assert.Equal((10.0, 10.0 - 1.2), VerifyExports.ExpectedLevels(st));

            Assert.False(VerifyExports.HasXy(null));
            Assert.False(VerifyExports.HasXy(new VerifyExports.Struct { X = 1e-7, Y = -1e-7 }));
            Assert.True(VerifyExports.HasXy(new VerifyExports.Struct { X = 1e-7, Y = 1.0 }));

            var s = new VerifyExports.Struct();
            s.Inverts.Add(new VerifyExports.Invert { Elev = 5.0, Dir = "in", Ref = "P" });
            s.Inverts.Add(new VerifyExports.Invert { Elev = 4.0, Dir = "out", Ref = "P" });
            s.Inverts.Add(new VerifyExports.Invert { Elev = 3.0, Dir = "out", Ref = null });
            Assert.Equal(4.0, VerifyExports.InvertFor(s, "P", "out"));
            Assert.Equal(5.0, VerifyExports.InvertFor(s, "P", "sideways"));
            Assert.Equal(4.0, VerifyExports.InvertFor(s, "Q", "out"));
            Assert.Equal(3.0, VerifyExports.InvertFor(s, "Q", "up"));
            Assert.Null(VerifyExports.InvertFor(new VerifyExports.Struct(), "Q", "up"));

            var structs = new VerifyExports.Table<VerifyExports.Struct>();
            structs["MH-1"] = new VerifyExports.Struct();
            structs["MH-2 (SW)"] = new VerifyExports.Struct();
            Assert.Equal("MH-1", VerifyExports.XmlName("MH-1", "SW", structs));
            Assert.Equal("MH-1", VerifyExports.XmlName("MH-1 (SW)", "SW", structs));
            Assert.Equal("MH-2 (SW)", VerifyExports.XmlName("MH-2 (SW)", "SW", structs));
            Assert.Null(VerifyExports.XmlName("MH-1 (FW)", "SW", structs));
            Assert.Equal("MH-1", VerifyExports.XmlName("MH-1 (None)", null, structs));
        }
    }
}
