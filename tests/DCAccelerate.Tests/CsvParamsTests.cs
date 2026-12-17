using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// pymep_csv_params - reading a CSV, keys and values, the lookup, the
    /// plan and the preview page (port of tests/test_csv_params.py), plus
    /// differential checks against values the Python original produces.
    /// </summary>
    public class CsvParamsTests
    {
        /// <summary>[(key, old), ...] -> element records with ids 1, 2, 3 ...</summary>
        private static List<CsvParams.ElementRow> Elems(params string[][] pairs)
        {
            var res = new List<CsvParams.ElementRow>();
            for (int i = 0; i < pairs.Length; i++)
                res.Add(new CsvParams.ElementRow(i + 1, Py.Fmt("Pile {0}", i + 1), pairs[i][0], pairs[i][1]));
            return res;
        }

        private static string[] P(string k, string o) { return new[] { k, o }; }

        private static List<List<string>> L(params string[][] rows)
        {
            return rows.Select(r => r.ToList()).ToList();
        }

        // -----------------------------------------------------------------
        // Reading
        // -----------------------------------------------------------------

        [Fact]
        public void test_decoding()
        {
            Assert.Equal("Mark,Load\n", CsvParams.DecodeBytes(new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.ASCII.GetBytes("Mark,Load\n")).ToArray()));
            // u"Mark\n".encode("utf-16"): BOM + little-endian
            Assert.Equal("Mark\n", CsvParams.DecodeBytes(new byte[] { 0xFF, 0xFE }.Concat(Encoding.Unicode.GetBytes("Mark\n")).ToArray()));
            Assert.Equal("caf\u00e9", CsvParams.DecodeBytes(Encoding.UTF8.GetBytes("caf\u00e9")));
            Assert.Equal("12\u00b0", CsvParams.DecodeBytes(new byte[] { 0x31, 0x32, 0xB0 }));     // cp1252 degree
        }

        [Fact]
        public void test_sniffing()
        {
            Assert.Equal(",", CsvParams.SniffDelimiter("a,b,c\n1,2,3"));
            Assert.Equal(";", CsvParams.SniffDelimiter("a;b;c\n1;2;3"));
            Assert.Equal("\t", CsvParams.SniffDelimiter("a\tb\n1\t2"));
            Assert.Equal(",", CsvParams.SniffDelimiter("\n\nMark\n"));
            Assert.Equal(",", CsvParams.SniffDelimiter(""));
        }

        [Fact]
        public void test_parsing()
        {
            var rows = CsvParams.ParseText("Mark,Note\r\nP1,\"a, b\"\r\nP2,\"say \"\"hi\"\"\"\r\n" +
                                           "P3,\"two\nlines\"\r\n\r\n,\r\nP4,x");
            Assert.Equal(L(new[] { "Mark", "Note" }, new[] { "P1", "a, b" },
                           new[] { "P2", "say \"hi\"" }, new[] { "P3", "two\nlines" },
                           new[] { "P4", "x" }), rows);
            Assert.Equal(L(new[] { "a", "b" }, new[] { "1", "2" }), CsvParams.ParseText("a;b\n1;2\n"));
            Assert.Equal(L(new[] { "a", "b" }), CsvParams.ParseText((char)0xFEFF + "a,b"));
            Assert.Empty(CsvParams.ParseText(""));
        }

        [Fact]
        public void test_headers()
        {
            Assert.Equal(new[] { "Mark", "Column 2", "mark (2)", "Load" },
                         CsvParams.UniqueHeaders(new[] { " Mark ", "", "mark", "Load" }));
        }

        [Fact]
        public void test_table()
        {
            var t = CsvParams.TableFromText("Mark,Peak Load\nP1,100\nP2\nP3,300,extra\n");
            Assert.Equal(new[] { "Mark", "Peak Load" }, t.headers);
            Assert.Equal(L(new[] { "P1", "100" }, new[] { "P2", "" }, new[] { "P3", "300" }), t.rows);
            Assert.Throws<ValueError>(() => CsvParams.TableFromText("\n\n"));
        }

        [Fact]
        public void test_read_file()
        {
            string d = Path.Combine(Path.GetTempPath(), "dca_csvp_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            try
            {
                string p = Path.Combine(d, "loads.csv");
                File.WriteAllBytes(p, new byte[] { 0xEF, 0xBB, 0xBF }
                    .Concat(Encoding.ASCII.GetBytes("Mark;Peak Load (kN)\r\nP1604;1250\r\nP1607;980,5\r\n")).ToArray());
                var t = CsvParams.ReadTable(p);
                Assert.Equal(new[] { "Mark", "Peak Load (kN)" }, t.headers);
                Assert.Equal(L(new[] { "P1604", "1250" }, new[] { "P1607", "980,5" }), t.rows);
            }
            finally
            {
                Directory.Delete(d, true);
            }
        }

        [Fact]
        public void test_columns()
        {
            var h = new List<string> { "Mark", "Peak Load (kN)", "Note" };
            Assert.Equal(0, CsvParams.ColumnIndex(h, "mark"));
            Assert.Equal(-1, CsvParams.ColumnIndex(h, "Nope"));
            Assert.Equal(-1, CsvParams.ColumnIndex(h, null));
            Assert.Equal("Mark", CsvParams.GuessColumn(h, "Mark"));
            Assert.Equal("Peak Load (kN)", CsvParams.GuessColumn(h, "Peak Load"));
            Assert.Equal("Peak Load (kN)", CsvParams.GuessColumn(h, "Load_Peak"));
            Assert.Equal("Peak Load (kN)", CsvParams.GuessColumn(h, "Comments", avoid: new[] { "Mark" }));
            Assert.Equal("Mark", CsvParams.GuessColumn(h, ""));
            Assert.Null(CsvParams.GuessColumn(new List<string>(), "Mark"));
        }

        // -----------------------------------------------------------------
        // Values
        // -----------------------------------------------------------------

        [Fact]
        public void test_keys()
        {
            Assert.Equal("p 1604", CsvParams.NormKey("  P 1604 "));
            Assert.Equal("P1604", CsvParams.NormKey("P1604", ignoreCase: false));
            Assert.Equal("1604", CsvParams.NormKey("1604.0"));
            Assert.Equal("1604.5", CsvParams.NormKey("1604.5"));
            Assert.Equal("", CsvParams.NormKey(null));
            Assert.Equal("1604", CsvParams.NormKey(1604));
        }

        [Fact]
        public void test_numbers()
        {
            Assert.Equal(1250.0, CsvParams.ToNumber("1250"));
            Assert.Equal(1250.5, CsvParams.ToNumber("1,250.5"));
            Assert.Equal(150.0, CsvParams.ToNumber("150 kN"));
            Assert.Equal(1250.0, CsvParams.ToNumber("1,250.00 kN"));
            Assert.Equal(12.5, CsvParams.ToNumber("12,5"));
            Assert.Equal(-320.0, CsvParams.ToNumber("-3.2e2"));
            Assert.Equal(0.5, CsvParams.ToNumber(".5"));
            Assert.Null(CsvParams.ToNumber(""));
            Assert.Null(CsvParams.ToNumber("N/A"));
            Assert.Null(CsvParams.ToNumber(null));
        }

        [Fact]
        public void test_integers_and_yesno()
        {
            var a = CsvParams.ToInteger("12");
            Assert.True(a.ok); Assert.Equal(12, (int)a.value.Value); Assert.Equal("", a.why);
            var b = CsvParams.ToInteger("12.0");
            Assert.True(b.ok); Assert.Equal(12, (int)b.value.Value); Assert.Equal("", b.why);
            Assert.False(CsvParams.ToInteger("12.5").ok);
            Assert.Equal("not a number", CsvParams.ToInteger("x").why);
            Assert.Equal((true, (int?)1, ""), CsvParams.ToYesno("Yes"));
            Assert.Equal((true, (int?)0, ""), CsvParams.ToYesno("0"));
            Assert.False(CsvParams.ToYesno("maybe").ok);
            Assert.False(CsvParams.ToYesno("").ok);
        }

        [Fact]
        public void test_same_value()
        {
            Assert.True(CsvParams.SameValue("1,250.00 kN", "1250"));
            Assert.True(CsvParams.SameValue("P1", " p1 "));
            Assert.True(CsvParams.SameValue("", ""));
            Assert.False(CsvParams.SameValue("1250", "1251"));
            Assert.False(CsvParams.SameValue("abc", "abd"));
            Assert.False(CsvParams.SameValue("", "1"));
        }

        // -----------------------------------------------------------------
        // Lookup
        // -----------------------------------------------------------------

        private static readonly List<string> HEAD = new List<string> { "Mark", "Peak Load", "Note" };
        private static readonly List<List<string>> ROWS = L(
            new[] { "P1604", "1250", "" }, new[] { "P1607", "980", "" }, new[] { "P1608", "", "" },
            new[] { "p1609", "700", "" }, new[] { "P1609", "700", "again" },
            new[] { "P1610", "500", "" }, new[] { "P1610", "550", "changed" },
            new[] { "", "1", "no key" }, new[] { "P9999", "1", "no pile" });

        [Fact]
        public void test_lookup()
        {
            var lk = CsvParams.BuildLookup(HEAD, ROWS, "Mark", "Peak Load");
            Assert.Equal("1250", lk.Map["p1604"]);
            Assert.Equal("550", lk.Map["p1610"]);           // last row wins
            Assert.Equal(1, lk.BlankKeys);
            Assert.Equal(9, lk.Rows);
            var dups = lk.Duplicates.ToDictionary(d => d.Key);
            Assert.Equal(new[] { "P1610", "p1609" }, Py.Sorted(dups.Keys));
            Assert.False(dups["p1609"].Conflict);
            Assert.True(dups["P1610"].Conflict);
        }

        [Fact]
        public void test_case_sensitive()
        {
            var lk = CsvParams.BuildLookup(HEAD, ROWS, "Mark", "Peak Load", ignoreCase: false);
            Assert.True(lk.Map.ContainsKey("p1609"));
            Assert.True(lk.Map.ContainsKey("P1609"));
            Assert.Equal("P1610", lk.Duplicates[0].Key);
        }

        [Fact]
        public void test_missing_column()
        {
            Assert.Throws<ValueError>(() => CsvParams.BuildLookup(HEAD, ROWS, "Mark", "Load"));
            Assert.Throws<ValueError>(() => CsvParams.BuildLookup(HEAD, ROWS, "Nope", "Peak Load"));
        }

        // -----------------------------------------------------------------
        // Plan
        // -----------------------------------------------------------------

        private static CsvParams.Lookup Lk() { return CsvParams.BuildLookup(HEAD, ROWS, "Mark", "Peak Load"); }

        [Fact]
        public void test_the_example_from_the_brief()
        {
            // Foundations with a Mark and a Peak Load; the CSV has both.
            var els = Elems(P("P1604", "1,250.00 kN"), P("P1607", "900 kN"),
                            P("P1608", "300 kN"), P("P1609", ""), P("P1610", "500 kN"),
                            P("P1611", "100 kN"), P("", "7 kN"));
            var plan = CsvParams.PlanUpdates(els, Lk());
            Assert.Equal(new[] { "same", "set", "blank", "set", "set", "nomatch", "nokey" },
                         plan.Rows.Select(r => r.Kind));
            Assert.Equal("980", plan.Rows[1].New);
            Assert.Equal("550", plan.Rows[4].New);        // last CSV row for P1610
            Assert.Equal(3, plan.ToSet);
            Assert.Equal(new[] { "P9999" }, plan.Unused);
            Assert.Equal(1, plan.Counts["nomatch"]);
            string text = CsvParams.SummaryText(plan, "foundation(s)");
            Assert.Contains("5 of 7 foundation(s) matched", text);
            Assert.Contains("3 to change", text);
            Assert.Contains("1 already equal", text);
            Assert.Contains("1 blank in the CSV", text);
            Assert.Contains("1 without a CSV row", text);
            Assert.Contains("1 with nothing to match on", text);
            Assert.Contains("1 CSV row(s) without an element", text);
        }

        [Fact]
        public void test_blank_cells_clear_when_asked()
        {
            var plan = CsvParams.PlanUpdates(Elems(P("P1608", "300 kN")), Lk(), skipBlank: false);
            Assert.Equal("set", plan.Rows[0].Kind);
            Assert.Equal("", plan.Rows[0].New);
            var plan2 = CsvParams.PlanUpdates(Elems(P("P1608", "")), Lk(), skipBlank: false);
            Assert.Equal("same", plan2.Rows[0].Kind);
        }

        [Fact]
        public void test_validation()
        {
            var lk = CsvParams.BuildLookup(new List<string> { "Mark", "Count" },
                                           L(new[] { "A", "3" }, new[] { "B", "2.5" }), "Mark", "Count");
            Func<string, string> validate = t => CsvParams.ToInteger(t).why;
            var plan = CsvParams.PlanUpdates(Elems(P("A", "1"), P("B", "1")), lk, validate: validate);
            Assert.Equal(new[] { "set", "invalid" }, plan.Rows.Select(r => r.Kind));
            Assert.Equal("not a whole number", plan.Rows[1].Why);
        }

        [Fact]
        public void test_keys_match_like_excel_writes_them()
        {
            var lk = CsvParams.BuildLookup(new List<string> { "Mark", "V" }, L(new[] { "1604.0", "x" }), "Mark", "V");
            var plan = CsvParams.PlanUpdates(Elems(P("1604", "")), lk);
            Assert.Equal("set", plan.Rows[0].Kind);
        }

        [Fact]
        public void test_same_key_on_two_elements()
        {
            var plan = CsvParams.PlanUpdates(Elems(P("P1604", ""), P("P1604", "")), Lk());
            Assert.Equal(new[] { "1250", "1250" }, plan.Rows.Select(r => r.New));
            Assert.DoesNotContain("P1604", plan.Unused);
        }

        // -----------------------------------------------------------------
        // Preview
        // -----------------------------------------------------------------

        [Fact]
        public void test_page()
        {
            var lk = Lk();
            var els = Elems(P("P1604", "1250"), P("P1607", "900"), P("P1608", "300"),
                            P("P1611", "100"), P("", "7"));
            var plan = CsvParams.PlanUpdates(els, lk);
            string html = CsvParams.PreviewHtml("CSV to Parameter <t>", new[] { ("Model", "A.rvt") }, plan, lk,
                                                matchLabel: "Mark", setLabel: "Peak Load");
            Assert.StartsWith("<!DOCTYPE html>", html);
            Assert.Contains("&lt;t&gt;", html);
            Assert.Contains("Model: A.rvt", html);
            Assert.Contains("<b>1</b>will change", html);
            Assert.Contains("<tr class='set'>", html);
            Assert.Contains("<tr class='same'>", html);
            Assert.Contains("<tr class='blank'>", html);
            Assert.Contains("<tr class='nomatch'>", html);
            Assert.Contains("<tr class='nokey'>", html);
            Assert.Contains("CSV rows without an element (3)", html);   // p1609, P1610, P9999
            Assert.Contains("<tr class='unused'><td>P9999</td><td>1</td></tr>", html);
            Assert.Contains("<tr class='unused'><td>P1610</td><td>550</td></tr>", html);
            Assert.Contains("Keys on more than one CSV row (2)", html);
            Assert.Contains("DIFFERENT VALUES", html);
            Assert.Contains("1 CSV row(s) have no Mark", html);
            Assert.Contains("<th>Peak Load now</th><th>Peak Load from CSV</th>", html);
            Assert.DoesNotContain("src=", html);
            string hidden = CsvParams.PreviewHtml("t", new (string, string)[0], plan, lk, showUnchanged: false);
            Assert.DoesNotContain("<tr class='same'>", hidden);
            Assert.Contains("1 element(s) already equal are hidden", hidden);
        }
    }
}
