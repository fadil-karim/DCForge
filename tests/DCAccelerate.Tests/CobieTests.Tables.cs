using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    public partial class CobieTests
    {
        /// <summary>
        /// Golden section M: the pure tail of pymep_cobie_revit (load_tables,
        /// write_report), replayed on the same files the golden run used.
        /// </summary>
        [Fact]
        public void Gold_M_load_tables_and_write_report()
        {
            string[] gold = (string[])GOLD["M"].Clone();
            // pyMEP read the tables one character per byte (UTF-8 titles garbled, a file with a
            // byte-order mark skipped); here they are decoded as UTF-8, a file that is not UTF-8
            // (f_ansi) is read one character per byte
            gold[0] = "load => [{\"EF_3\": \"Three\", \"Pr_1\": \"ignored later title\", \"Pr_2\": \"Two\", "
                + "\"Pr_5\": \"Caf\\u00e9 \\u2013 x\", \"Pr_6\": \"Six\", \"Pr_7\": \"Caf\\u00e9 st\\u00e5l \\u0096 x\", "
                + "\"Pr_8\": \"Eight\", \"Ss_1\": \"First ss\", \"Ss_9\": \"Nine\", \"Zz_1\": \"Other\"}, "
                + "\"6 file(s), 10 code(s) - EF 1, Pr 6, Ss 2, Zz 1 - skipped: d_nohead.csv (no Code / Title columns); "
                + "e_empty.csv (no Code / Title columns)\"]";
            string tmp = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "cobie_gold_" + Path.GetRandomFileName())).FullName;
            try
            {
                Action<string, byte[]> put = (name, data) => File.WriteAllBytes(Path.Combine(tmp, name), data);
                Func<string, byte[]> latin = s =>
                {
                    var b = new byte[s.Length];
                    for (int i = 0; i < s.Length; i++) b[i] = (byte)s[i];
                    return b;
                };
                put("b_pr.csv", latin("Code,Title\r\nPr_1,One\r\nPr_2,Two\r\nSs_9,Nine\r\n"));
                put("a_ss.CSV", latin("Code,Title\nSs_1,First ss\nPr_1,ignored later title\nEF_3,Three\nZz_1,Other\n"));
                put("c.txt", latin("Code,Title\nPr_99,Not read\n"));
                put("d_nohead.csv", latin("x,y\n1,2\n"));
                put("e_empty.csv", new byte[0]);
                put("f_ansi.csv", latin("Code,Title\nPr_7,Caf\u00e9 st\u00e5l \u0096 x\n"));
                put("g_bom.csv", latin("\u00ef\u00bb\u00bfCode,Title\nPr_8,Eight\n"));
                put("h_utf8.csv", new UTF8Encoding(false).GetBytes("Title,Code\nCaf\u00e9 \u2013 x,Pr_5\n"));
                put("i_bomtitle.csv", latin("\u00ef\u00bb\u00bfNotes,Code,Title\nn,Pr_6,Six\n"));

                Func<string, Func<object>, string> run = (label, fn) =>
                    (label + " " + Outcome(fn)).Replace(Dump(tmp + Path.DirectorySeparatorChar).Trim('"'), "<TMP>/");
                var got = new List<string>
                {
                    run("load", () => CobieRevit.LoadTables(tmp)),
                    run("load blank", () => CobieRevit.LoadTables("")),
                    run("load none", () => CobieRevit.LoadTables(null)),
                    run("load missing", () => CobieRevit.LoadTables(Path.Combine(tmp, "nope"))),
                };
                string sub = Path.Combine(tmp, "only");
                Directory.CreateDirectory(sub);
                got.Add(run("load emptydir", () => CobieRevit.LoadTables(sub)));
                File.WriteAllBytes(Path.Combine(sub, "z.csv"), latin("nothing\n"));
                got.Add(run("load onlybad", () => CobieRevit.LoadTables(sub)));

                string outDir = Path.Combine(tmp, "rep", "deep");
                string p = CobieRevit.WriteReport(outDir, "cobie_dry", new object[] { "Id", "A,b", "q\"t" },
                    new List<object[]>
                    {
                        new object[] { 1L, "x", null },
                        new object[] { 2.5, "a,b", "say \"hi\"" },
                        new object[] { true, "line\nbreak", "cr\rx" },
                        new object[] { "caf\u00e9", "", " sp " },
                    });
                string bn = p == null ? "" : Path.GetFileName(p);
                got.Add("report name ok " + Dump(p != null && bn.StartsWith("cobie_dry_", StringComparison.Ordinal)
                                               && bn.Length == "cobie_dry_YYYYMMDD_HHMMSS.csv".Length));
                var raw = new StringBuilder();
                foreach (byte b in File.ReadAllBytes(p)) raw.Append((char)b);
                got.Add("report bytes " + Dump(raw.ToString()));
                got.Add(run("report bad folder", () => CobieRevit.WriteReport(Path.Combine(tmp, "c.txt", "x"), "s",
                                                                             new object[] { "a" }, new List<object[]>())));

                Assert.Equal(gold.Length, got.Count);
                for (int i = 0; i < gold.Length; i++)
                    Assert.True(gold[i] == got[i], "M #" + i + "\n  Python: " + gold[i] + "\n  here:   " + got[i]);
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch (IOException) { }
            }
        }
    }
}
