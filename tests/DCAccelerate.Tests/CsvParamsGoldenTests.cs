using System.Collections.Generic;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Differential checks of CsvParams against values the Python original
    /// (pymep_csv_params.py) produces for the same input - number and key
    /// reading, column guessing, and the whole preview page byte for byte.
    /// </summary>
    public class CsvParamsGoldenTests
    {
        public static IEnumerable<object[]> Numbers()
        {
            yield return new object[] { "1250", (double?)1250.0 };
            yield return new object[] { "1,250.5", (double?)1250.5 };
            yield return new object[] { "150 kN", (double?)150.0 };
            yield return new object[] { "1,250.00 kN", (double?)1250.0 };
            yield return new object[] { "12,5", (double?)12.5 };
            yield return new object[] { "-3.2e2", (double?)-320.0 };
            yield return new object[] { ".5", (double?)0.5 };
            yield return new object[] { "", null };
            yield return new object[] { "N/A", null };
            yield return new object[] { "  42  ", (double?)42.0 };
            yield return new object[] { "+7", (double?)7.0 };
            yield return new object[] { "-", null };
            yield return new object[] { "1e3 mm", (double?)1000.0 };
            yield return new object[] { "12,345", (double?)12345.0 };
            yield return new object[] { "12,34", (double?)12.34 };
            yield return new object[] { "-0,5", (double?)-0.5 };
            yield return new object[] { "3.", null };
            yield return new object[] { "abc 12", null };
            yield return new object[] { "5%", (double?)5.0 };
            yield return new object[] { "1.2.3", null };
            yield return new object[] { "1,2,3", (double?)123.0 };
            yield return new object[] { "0x10", null };
            yield return new object[] { "7 kN/m2", null };
            yield return new object[] { "-.25e-1", (double?)-0.025 };
            yield return new object[] { "1 000", null };
        }

        [Theory, MemberData(nameof(Numbers))]
        public void To_number(string text, double? expected)
        {
            Assert.Equal(expected, CsvParams.ToNumber(text));
        }

        [Theory]
        [InlineData("  P 1604 ", "p 1604", "P 1604")]
        [InlineData("1604.0", "1604", "1604")]
        [InlineData("-0.00", "0", "0")]
        [InlineData("-0", "0", "0")]
        [InlineData("1604.5", "1604.5", "1604.5")]
        [InlineData("A\t\tB", "a b", "A B")]
        [InlineData("007", "007", "007")]
        [InlineData("-12.000", "-12", "-12")]
        [InlineData("P1604", "p1604", "P1604")]
        public void Norm_key(string text, string folded, string cased)
        {
            Assert.Equal(folded, CsvParams.NormKey(text));
            Assert.Equal(cased, CsvParams.NormKey(text, false));
        }

        [Theory]
        [InlineData("12", true, 12, "")]
        [InlineData("12.0", true, 12, "")]
        [InlineData("12.5", false, null, "not a whole number")]
        [InlineData("x", false, null, "not a number")]
        [InlineData("-3", true, -3, "")]
        [InlineData("1e3", true, 1000, "")]
        [InlineData("2.0000000001", true, 2, "")]
        [InlineData("", false, null, "not a number")]
        [InlineData("2147483647", true, 2147483647, "")]
        [InlineData("-2147483648", true, -2147483648, "")]
        [InlineData("2147483648", false, null, "too large for an Integer parameter")]
        [InlineData("1e20", false, null, "too large for an Integer parameter")]
        [InlineData("-2147483649", false, null, "too small for an Integer parameter")]
        public void To_integer(string text, bool ok, int? value, string why)
        {
            var r = CsvParams.ToInteger(text);
            Assert.Equal(ok, r.ok);
            Assert.Equal(value, r.value.HasValue ? (int?)(int)r.value.Value : null);
            Assert.Equal(why, r.why);
        }

        [Theory]
        [InlineData("Yes", true, 1, "")]
        [InlineData("0", true, 0, "")]
        [InlineData("maybe", false, null, "not yes/no")]
        [InlineData("", false, null, "not yes/no")]
        [InlineData(" TRUE ", true, 1, "")]
        [InlineData("x", true, 1, "")]
        [InlineData("unchecked", true, 0, "")]
        [InlineData("off", true, 0, "")]
        public void To_yesno(string text, bool ok, int? value, string why)
        {
            Assert.Equal((ok, value, why), CsvParams.ToYesno(text));
        }

        [Theory]
        [InlineData("1,250.00 kN", "1250", true)]
        [InlineData("P1", " p1 ", true)]
        [InlineData("", "", true)]
        [InlineData("1250", "1251", false)]
        [InlineData("1000000", "1000000.5", true)]
        [InlineData("12,5", "12.5", true)]
        [InlineData("a b", "A  B", true)]
        public void Same_value(string old, string @new, bool expected)
        {
            Assert.Equal(expected, CsvParams.SameValue(old, @new));
        }

        [Theory]
        [InlineData("Mark", "", "Mark")]
        [InlineData("peak", "", "Peak Load (kN)")]
        [InlineData("Type", "", "Type Mark")]
        [InlineData("xx", "Mark", "Peak Load (kN)")]
        [InlineData("Load", "", "Peak Load (kN)")]
        [InlineData("type_mark_value", "", "Mark")]
        [InlineData("", "Mark|Peak Load (kN)", "Note")]
        [InlineData(null, "", "Mark")]
        public void Guess_column(string wanted, string avoid, string expected)
        {
            var h = new List<string> { "Mark", "Peak Load (kN)", "Note", "Type Mark" };
            string[] av = avoid.Length > 0 ? avoid.Split('|') : new string[0];
            Assert.Equal(expected, CsvParams.GuessColumn(h, wanted, av));
        }

        [Theory]
        [InlineData("a|b|c", "|")]
        [InlineData("a;b,c;d", ";")]
        [InlineData("a\tb;c", ";")]
        [InlineData("x", ",")]
        [InlineData("a,b;c|d", ",")]
        public void Sniff(string text, string expected)
        {
            Assert.Equal(expected, CsvParams.SniffDelimiter(text));
        }

        private static List<List<string>> Rows(params string[][] rows)
        {
            var res = new List<List<string>>();
            foreach (string[] r in rows) res.Add(new List<string>(r));
            return res;
        }

        [Fact]
        public void Preview_page_byte_for_byte()
        {
            var head = new List<string> { "Mark", "Peak Load", "Note" };
            var rows = Rows(new[] { "P1604", "1250", "" }, new[] { "P1607", "980", "" }, new[] { "P1608", "", "" },
                            new[] { "p1609", "700", "" }, new[] { "P1609", "700", "again" },
                            new[] { "P1610", "500", "" }, new[] { "P1610", "550", "changed" },
                            new[] { "", "1", "no key" }, new[] { "P9999", "1", "no pile" }, new[] { "Q<1>", "a&b", "" });
            var lk = CsvParams.BuildLookup(head, rows, "Mark", "Peak Load");
            var pairs = new[] { new[] { "P1604", "1250" }, new[] { "P1607", "900" }, new[] { "P1608", "300" },
                                new[] { "P1611", "100" }, new[] { "", "7" }, new[] { "P1610", "x" }, new[] { "p1604", "1,250 kN" } };
            var els = new List<CsvParams.ElementRow>();
            for (int i = 0; i < pairs.Length; i++)
                els.Add(new CsvParams.ElementRow((long)(i + 1), Py.Fmt("Pile \"{0}\"", i + 1), pairs[i][0], pairs[i][1]));
            var plan = CsvParams.PlanUpdates(els, lk, validate: t => CsvParams.ToInteger(t).why);
            var meta = new[] { ("Model", "A&B.rvt"), ("Elements", "Piles <sel>") };
            Assert.Equal("5 of 7 piles matched; 2 to change; 2 already equal; 1 blank in the CSV (left alone); 1 without a CSV row; 1 with nothing to match on; 3 CSV row(s) without an element.", CsvParams.SummaryText(plan, "piles"));
            Assert.Equal("<!DOCTYPE html><html><head><meta charset='utf-8'><title>CSV to Parameter - A</title><style>\nbody{font-family:Segoe UI,Arial,sans-serif;font-size:13px;color:#222;margin:0;background:#fff}\nheader{background:#f4f4f4;padding:14px 20px;border-bottom:1px solid #ddd}\nh1{font-size:18px;margin:0 0 4px 0}\nh2{font-size:14px;margin:22px 0 6px 0}\n.meta{color:#666;font-size:12px}\n.sum{display:flex;flex-wrap:wrap;gap:10px;padding:12px 20px}\n.sum div{border:1px solid #ddd;border-radius:4px;padding:6px 10px;min-width:110px}\n.sum b{display:block;font-size:18px}\n.legend{padding:0 20px 8px 20px;font-size:12px;color:#444}\n.legend span{display:inline-block;padding:2px 8px;margin-right:8px;border-radius:3px}\nmain{padding:0 20px 30px 20px}\ntable{border-collapse:collapse;width:100%;margin-top:6px}\nth,td{border:1px solid #e3e3e3;padding:4px 8px;text-align:left;vertical-align:top}\nth{background:#f7f7f7;position:sticky;top:0}\ntr.set td{background:#fff3b0}\ntr.same td{color:#555}\ntr.blank td{color:#777;font-style:italic;background:#fafafa}\ntr.invalid td{background:#fde2e4;color:#b00020;font-weight:600}\ntr.nomatch td{color:#999;font-style:italic}\ntr.nokey td{color:#b00020;font-style:italic}\ntr.unused td{color:#555}\ntr.dupsame td{color:#555}\ntd.num{text-align:right}\np.note{color:#666;font-size:12px}\n</style></head><body><header><h1>CSV to Parameter - A</h1><div class='meta'>Model: A&amp;B.rvt &nbsp;|&nbsp; Elements: Piles &lt;sel&gt;</div></header><div class='sum'><div><b>2</b>will change</div><div><b>2</b>already equal</div><div><b>1</b>blank in CSV</div><div><b>0</b>cannot take</div><div><b>1</b>no CSV row</div><div><b>1</b>no key</div><div><b>3</b>CSV rows unused</div><div><b>2</b>duplicate keys in CSV</div></div><div class='legend'><span style='background:#fff3b0'>will change</span><span style='background:#fde2e4;color:#b00020'>cannot take the value</span><span style='color:#999;font-style:italic'>no CSV row</span><span style='color:#b00020;font-style:italic'>nothing to match on</span></div><main><h2>Elements</h2><table><tr><th>Element</th><th>Mark</th><th>Peak Load now</th><th>Peak Load from CSV</th><th>Change</th><th>Element id</th></tr><tr class='same'><td>Pile &quot;1&quot;</td><td>P1604</td><td>1250</td><td>1250</td><td>already equal</td><td class='num'>1</td></tr><tr class='set'><td>Pile &quot;2&quot;</td><td>P1607</td><td>900</td><td>980</td><td>will change</td><td class='num'>2</td></tr><tr class='blank'><td>Pile &quot;3&quot;</td><td>P1608</td><td>300</td><td></td><td>blank in the CSV - left alone</td><td class='num'>3</td></tr><tr class='nomatch'><td>Pile &quot;4&quot;</td><td>P1611</td><td>100</td><td></td><td>no CSV row</td><td class='num'>4</td></tr><tr class='nokey'><td>Pile &quot;5&quot;</td><td></td><td>7</td><td></td><td>nothing to match on</td><td class='num'>5</td></tr><tr class='set'><td>Pile &quot;6&quot;</td><td>P1610</td><td>x</td><td>550</td><td>will change</td><td class='num'>6</td></tr><tr class='same'><td>Pile &quot;7&quot;</td><td>p1604</td><td>1,250 kN</td><td>1250</td><td>already equal</td><td class='num'>7</td></tr></table><h2>CSV rows without an element (3)</h2><p class='note'>No element's Mark reads any of these.</p><table><tr><th>Mark</th><th>Peak Load</th></tr><tr class='unused'><td>p1609</td><td>700</td></tr><tr class='unused'><td>P9999</td><td>1</td></tr><tr class='unused'><td>Q&lt;1&gt;</td><td>a&amp;b</td></tr></table><h2>Keys on more than one CSV row (2)</h2><p class='note'>The last row wins. Rows whose values differ are marked.</p><table><tr><th>Mark</th><th>Values</th><th></th></tr><tr class='dupsame'><td>p1609</td><td>'700', '700'</td><td>same value</td></tr><tr class='invalid'><td>P1610</td><td>'500', '550'</td><td>DIFFERENT VALUES</td></tr></table><p class='note'>1 CSV row(s) have no Mark and were skipped.</p></main></body></html>",
                         CsvParams.PreviewHtml("CSV to Parameter - A", meta, plan, lk, matchLabel: "Mark", setLabel: "Peak Load"));
            Assert.Equal("<!DOCTYPE html><html><head><meta charset='utf-8'><title>t</title><style>\nbody{font-family:Segoe UI,Arial,sans-serif;font-size:13px;color:#222;margin:0;background:#fff}\nheader{background:#f4f4f4;padding:14px 20px;border-bottom:1px solid #ddd}\nh1{font-size:18px;margin:0 0 4px 0}\nh2{font-size:14px;margin:22px 0 6px 0}\n.meta{color:#666;font-size:12px}\n.sum{display:flex;flex-wrap:wrap;gap:10px;padding:12px 20px}\n.sum div{border:1px solid #ddd;border-radius:4px;padding:6px 10px;min-width:110px}\n.sum b{display:block;font-size:18px}\n.legend{padding:0 20px 8px 20px;font-size:12px;color:#444}\n.legend span{display:inline-block;padding:2px 8px;margin-right:8px;border-radius:3px}\nmain{padding:0 20px 30px 20px}\ntable{border-collapse:collapse;width:100%;margin-top:6px}\nth,td{border:1px solid #e3e3e3;padding:4px 8px;text-align:left;vertical-align:top}\nth{background:#f7f7f7;position:sticky;top:0}\ntr.set td{background:#fff3b0}\ntr.same td{color:#555}\ntr.blank td{color:#777;font-style:italic;background:#fafafa}\ntr.invalid td{background:#fde2e4;color:#b00020;font-weight:600}\ntr.nomatch td{color:#999;font-style:italic}\ntr.nokey td{color:#b00020;font-style:italic}\ntr.unused td{color:#555}\ntr.dupsame td{color:#555}\ntd.num{text-align:right}\np.note{color:#666;font-size:12px}\n</style></head><body><header><h1>t</h1><div class='meta'></div></header><div class='sum'><div><b>2</b>will change</div><div><b>2</b>already equal</div><div><b>1</b>blank in CSV</div><div><b>0</b>cannot take</div><div><b>1</b>no CSV row</div><div><b>1</b>no key</div><div><b>3</b>CSV rows unused</div><div><b>2</b>duplicate keys in CSV</div></div><div class='legend'><span style='background:#fff3b0'>will change</span><span style='background:#fde2e4;color:#b00020'>cannot take the value</span><span style='color:#999;font-style:italic'>no CSV row</span><span style='color:#b00020;font-style:italic'>nothing to match on</span></div><main><h2>Elements</h2><table><tr><th>Element</th><th>key</th><th>value now</th><th>value from CSV</th><th>Change</th><th>Element id</th></tr><tr class='set'><td>Pile &quot;2&quot;</td><td>P1607</td><td>900</td><td>980</td><td>will change</td><td class='num'>2</td></tr><tr class='blank'><td>Pile &quot;3&quot;</td><td>P1608</td><td>300</td><td></td><td>blank in the CSV - left alone</td><td class='num'>3</td></tr><tr class='nomatch'><td>Pile &quot;4&quot;</td><td>P1611</td><td>100</td><td></td><td>no CSV row</td><td class='num'>4</td></tr><tr class='nokey'><td>Pile &quot;5&quot;</td><td></td><td>7</td><td></td><td>nothing to match on</td><td class='num'>5</td></tr><tr class='set'><td>Pile &quot;6&quot;</td><td>P1610</td><td>x</td><td>550</td><td>will change</td><td class='num'>6</td></tr></table><p class='note'>2 element(s) already equal are hidden.</p><h2>CSV rows without an element (3)</h2><p class='note'>No element's key reads any of these.</p><table><tr><th>key</th><th>value</th></tr><tr class='unused'><td>p1609</td><td>700</td></tr><tr class='unused'><td>P9999</td><td>1</td></tr><tr class='unused'><td>Q&lt;1&gt;</td><td>a&amp;b</td></tr></table><h2>Keys on more than one CSV row (2)</h2><p class='note'>The last row wins. Rows whose values differ are marked.</p><table><tr><th>key</th><th>Values</th><th></th></tr><tr class='dupsame'><td>p1609</td><td>'700', '700'</td><td>same value</td></tr><tr class='invalid'><td>P1610</td><td>'500', '550'</td><td>DIFFERENT VALUES</td></tr></table><p class='note'>1 CSV row(s) have no key and were skipped.</p></main></body></html>",
                         CsvParams.PreviewHtml("t", new (string, string)[0], plan, lk, showUnchanged: false));
        }
    }
}
