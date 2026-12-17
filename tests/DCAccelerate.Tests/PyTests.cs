using System.Collections.Generic;
using DCAccelerate.Core;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Python 2 (IronPython) behaviour that differs from Python 3 and from
    /// .NET - the production semantics the ported tools must keep.
    /// </summary>
    public class PyTests
    {
        [Fact]
        public void Str_of_float_uses_twelve_significant_digits()
        {
            Assert.Equal("1.0", Py.Str(1.0));
            Assert.Equal("0.3", Py.Str(0.1 + 0.2));
            Assert.Equal("0.333333333333", Py.Str(1.0 / 3));
            Assert.Equal("1e+16", Py.Str(1e16));
            Assert.Equal("123456789012.0", Py.Str(123456789012.0));
            Assert.Equal("1.23456789012e+12", Py.Str(1234567890123.0));
            Assert.Equal("100.0", Py.Str(100.0));
            Assert.Equal("1e-05", Py.Str(1e-5));
            Assert.Equal("0.0001", Py.Str(0.0001));
            Assert.Equal("-0.0", Py.Str(-0.0));
            Assert.Equal("2.5e-07", Py.Str(2.5e-7));
            Assert.Equal("3498151.65890", Py.Str(3498151.6589));   // IronPython 2.7.12 on .NET 8 ("%.12g" keeps the trailing zero)
            Assert.Equal("nan", Py.Str(double.NaN));
            Assert.Equal("inf", Py.Str(double.PositiveInfinity));
            Assert.Equal("-inf", Py.Str(double.NegativeInfinity));
        }

        [Fact]
        public void Integer_with_a_precision_formats_as_a_float_deliberately()
        {
            // IronPython 2.7.12 raises ValueError("Precision not allowed in integer
            // format specifier") here; DCAccelerate formats float(n) instead
            // (docs/PORTING.md section 7).
            Assert.Equal("5.000", Py.Fmt("{:.3f}", 5));
            Assert.Equal("5.0", Py.Fmt("{:.1f}", 5L));
            Assert.Equal("  -12.00", Py.Fmt("{:8.2f}", -12));
            Assert.Equal("1,234,567.00", Py.Fmt("{:,.2f}", 1234567));
            Assert.Equal("500.0%", Py.Fmt("{:.1%}", 5));
            // the rest stays IronPython's: bools, 'd' with a precision, floats with 'd'
            Assert.Equal("1", Py.Fmt("{:.2f}", true));
            Assert.Equal("Precision not allowed in integer format specifier",
                Assert.Throws<ValueError>(() => Py.Fmt("{:.2d}", 5)).Message);
            Assert.Equal("Unknown format code 'd' for object of type 'float'",
                Assert.Throws<ValueError>(() => Py.Fmt("{:d}", 5.0)).Message);
            Assert.Equal("5", Py.Pct("%d", 5.7));
            Assert.Equal("1,234,567", Py.Fmt("{:,}", 1234567));
        }

        [Fact]
        public void Format_without_a_spec_prints_like_str()
        {
            Assert.Equal("1.0", Py.Fmt("{}", 1.0));
            Assert.Equal("0.3 mm", Py.Fmt("{} mm", 0.1 + 0.2));
            Assert.Equal("x=2.5 n=3 ok=True none=None", Py.Fmt("x={} n={} ok={} none={}", 2.5, 3, true, null));
            Assert.Equal("3.14", Py.Fmt("{:.3}", 3.14159));
            Assert.Equal("3.0", Py.Fmt("{:.3}", 3.0));
            Assert.Equal("       1.5", Py.Fmt("{:10}", 1.5));
            Assert.Equal("0.1", Py.Pct("%s", 0.1));
            Assert.Equal("1.0", Py.Pct("%s", 1.0));
            Assert.Equal("0.333333333333", Py.Pct("%s", 1.0 / 3));
            Assert.Equal("None", Py.Fmt("{}", (object)null));
        }

        [Fact]
        public void Named_fields_and_mapping_keys()
        {
            var kw = new Dictionary<string, object> { { "name", "pipe" }, { "n", 3 }, { "len", 12.3456 } };
            Assert.Equal("pipe x3 (12.35 m)", Py.FmtKw("{name} x{n} ({len:.2f} m)", kw));
            Assert.Equal("pipe 3", Py.Pct("%(name)s %(n)d", kw));
            Assert.Equal("7 of 9", Py.FmtKw("{value} of {max_value}", new Dictionary<string, object> { { "value", 7 }, { "max_value", 9 } }));
        }

        [Fact]
        public void Round_is_half_away_from_zero_and_returns_a_float()
        {
            Assert.Equal(1.0, Py.Round(0.5));
            Assert.Equal(2.0, Py.Round(1.5));
            Assert.Equal(3.0, Py.Round(2.5));
            Assert.Equal(-1.0, Py.Round(-0.5));
            Assert.Equal(-3.0, Py.Round(-2.5));
            Assert.Equal(2.68, Py.Round(2.675, 2));       // IronPython scales then rounds (CPython 2 says 2.67)
            Assert.Equal(0.13, Py.Round(0.125, 2));
            Assert.Equal(1230.0, Py.Round(1234.5, -1));
            Assert.Equal(1200.0, Py.Round(1234.5, -2));
            Assert.Equal(3, Py.RoundInt(2.5));
            Assert.Equal("3.0", Py.Str(Py.Round(2.5)));
        }

        [Fact]
        public void Int_and_float_parsing_follow_python()
        {
            Assert.Equal(12, Py.Int(" 12 "));
            Assert.Equal(-7, Py.Int("-7"));
            Assert.Equal(3, Py.Int(3.99));
            Assert.Equal(-3, Py.Int(-3.99));
            Assert.Throws<ValueError>(() => Py.Int("12.5"));
            Assert.Throws<ValueError>(() => Py.Int(""));
            Assert.Throws<ValueError>(() => Py.Int("1 2"));

            Assert.Equal(1.5, Py.Float(" 1.5 "));
            Assert.Equal(1e5, Py.Float("1e5"));
            Assert.Equal(0.5, Py.Float(".5"));
            Assert.Equal(1.0, Py.Float("1."));
            Assert.Equal(-2.0, Py.Float("-2"));
            Assert.True(double.IsPositiveInfinity(Py.Float("inf")));
            Assert.True(double.IsNaN(Py.Float("nan")));
            Assert.Throws<ValueError>(() => Py.Float("1,5"));
            Assert.Throws<ValueError>(() => Py.Float("abc"));
            Assert.Throws<ValueError>(() => Py.Float(""));
            Assert.Throws<ValueError>(() => Py.Float("1 000"));
            Assert.Throws<ValueError>(() => Py.Float("0x10"));
            Assert.Throws<ValueError>(() => Py.Float("1e"));
            double d;
            Assert.False(Py.TryFloat((string)null, out d));
            Assert.True(Py.TryFloat((object)3L, out d));
            Assert.Equal(3.0, d);
            Assert.Equal(9.5, Py.FloatOr("x", 9.5));
        }

        [Fact]
        public void Floor_division_and_modulo_follow_python()
        {
            Assert.Equal(-4, Py.FloorDiv(-7, 2));
            Assert.Equal(3, Py.FloorDiv(7, 2));
            Assert.Equal(-4, Py.FloorDiv(7, -2));
            Assert.Equal(1, Py.Mod(-7, 2));
            Assert.Equal(-1, Py.Mod(7, -2));
            Assert.Equal(1, Py.Mod(7, 2));
            Assert.Equal(350.0, Py.Mod(-10.0, 360.0));
            Assert.Equal(10.0, Py.Mod(370.0, 360.0));
            Assert.Equal(-4.0, Py.FloorDiv(-7.0, 2.0));
        }

        [Fact]
        public void String_helpers_follow_python()
        {
            Assert.Equal(new List<string> { "a", "b", "c" }, Py.Split("  a  b\tc\n"));
            Assert.Equal(new List<string> { "a", "", "b" }, Py.Split("a,,b", ","));
            Assert.Equal(new List<string> { "a", "b,c" }, Py.Split("a,b,c", ",", 1));
            Assert.Equal(new List<string> { "a,b", "c" }, Py.RSplit("a,b,c", ",", 1));
            Assert.Equal(new List<string> { "" }, Py.Split("", ","));
            Assert.Equal(new List<string> { "a", "b", "", "c" }, Py.SplitLines("a\nb\r\n\rc\n"));
            Assert.Equal(new[] { "a", "=", "b=c" }, Py.Partition("a=b=c", "="));
            Assert.Equal(new[] { "abc", "", "" }, Py.Partition("abc", "="));
            Assert.Equal(new[] { "a=b", "=", "c" }, Py.RPartition("a=b=c", "="));
            Assert.Equal("abc", Py.Strip("xxabcyy", "xy"));
            Assert.Equal("bcd", Py.Slice("abcde", 1, 4));
            Assert.Equal("de", Py.Slice("abcde", -2));
            Assert.Equal("abc", Py.Slice("abcde", null, -2));
            Assert.Equal("", Py.Slice("abc", 5, 9));
            Assert.Equal(new List<int> { 2, 3 }, Py.Slice(new List<int> { 1, 2, 3, 4 }, 1, 3));
            Assert.Equal(4, Py.At(new List<int> { 1, 2, 3, 4 }, -1));
            Assert.Equal("-0042", Py.ZFill("-42", 5));
            Assert.Equal("Hello world", Py.Capitalize("hELLO WORLD"));
            Assert.Equal("Hello World", Py.Title("hello world"));
            Assert.Equal("ababab", Py.Mul("ab", 3));
            Assert.Equal(2, Py.Count("banana", "an"));
            Assert.True(Py.IsDigit("123"));
            Assert.False(Py.IsDigit(""));
            Assert.Equal("'abc'", Py.Repr("abc"));
            Assert.Equal("\"it's\"", Py.Repr("it's"));
            Assert.Equal("['a', 1, 2.5, None, True]", Py.Repr(new List<object> { "a", 1, 2.5, null, true }));
            Assert.Equal("[1, 2]", Py.Str(new List<int> { 1, 2 }));
            Assert.Equal("(1, 'a')", Py.Repr((1, "a")));
        }

        [Fact]
        public void Sorting_is_stable_and_ordinal()
        {
            var items = new List<string> { "b", "B", "a", "_x", "A", "10", "9" };
            Assert.Equal(new List<string> { "10", "9", "A", "B", "_x", "a", "b" }, Py.Sorted(items));
            var pairs = new List<KeyValuePair<string, int>>
            {
                new KeyValuePair<string, int>("x", 2), new KeyValuePair<string, int>("y", 1),
                new KeyValuePair<string, int>("z", 2), new KeyValuePair<string, int>("w", 1),
            };
            Py.Sort(pairs, p => p.Value);
            Assert.Equal("ywxz", string.Concat(pairs.ConvertAll(p => p.Key)));
            Py.Sort(pairs, p => p.Value, true);
            Assert.Equal("xzyw", string.Concat(pairs.ConvertAll(p => p.Key)));
            Assert.Equal("y", Py.MinBy(new List<KeyValuePair<string, int>>
            {
                new KeyValuePair<string, int>("x", 2), new KeyValuePair<string, int>("y", 1),
                new KeyValuePair<string, int>("w", 1),
            }, p => p.Value).Key);
        }

        [Fact]
        public void Truthiness()
        {
            Assert.False(Py.Truthy(null));
            Assert.False(Py.Truthy(""));
            Assert.False(Py.Truthy(0L));
            Assert.False(Py.Truthy(0.0));
            Assert.False(Py.Truthy(new JArr()));
            Assert.False(Py.Truthy(new JObj()));
            Assert.True(Py.Truthy("0"));
            Assert.True(Py.Truthy(new JArr { 0L }));
        }

        // ---------------------------------------------------------------
        // ordering: sort keys behave like Python's
        // ---------------------------------------------------------------

        [Fact]
        public void Sort_keys_compare_like_python()
        {
            // strings ordinally: capitals before lower case, whatever the machine's language
            Assert.Equal(new[] { "B", "Z", "a", "b" }, Py.Sorted(new[] { "b", "Z", "a", "B" }));
            // tuple keys item by item, strings inside them ordinally too
            var rows = new List<(string name, int size)> { ("b", 2), ("B", 9), ("a", 5), ("a", 1) };
            Assert.Equal(new[] { ("B", 9), ("a", 1), ("a", 5), ("b", 2) }, Py.Sorted(rows, r => (r.name, r.size)));
            // stable, in both directions
            var words = new List<string> { "bb", "a", "cc", "d", "ee" };
            Py.Sort(words, w => w.Length);
            Assert.Equal(new[] { "a", "d", "bb", "cc", "ee" }, words);
            Py.Sort(words, w => w.Length, reverse: true);
            Assert.Equal(new[] { "bb", "cc", "ee", "a", "d" }, words);
            // None sorts first
            Assert.Equal(new double?[] { null, 1.0, 2.0 }, Py.Sorted(new double?[] { 2.0, null, 1.0 }));
            Assert.Equal(new[] { (null, 1), ("a", 0) }, Py.Sorted(new List<(string, int)> { ("a", 0), (null, 1) }, r => r));
        }

        [Fact]
        public void Min_and_max_take_the_first_winner()
        {
            var rows = new List<(string name, double d)> { ("x", 2.0), ("y", 1.0), ("z", 1.0), ("w", 2.0) };
            Assert.Equal("y", Py.MinBy(rows, r => r.d).name);
            Assert.Equal("x", Py.MaxBy(rows, r => r.d).name);
            Assert.Equal("B", Py.MinBy(new[] { "a", "B" }, s => s));
            Assert.Equal(("a", 2), Py.MaxBy(new[] { ("a", 1), ("a", 2), ("B", 7) }, r => r));
            Assert.Throws<ValueError>(() => Py.MinBy(new int[0], i => i));
        }

        [Fact]
        public void Cmp_orders_mixed_values()
        {
            Assert.Equal(-1, Py.Cmp(1, 2.5));
            Assert.Equal(0, Py.Cmp(2, 2.0));
            Assert.Equal(1, Py.Cmp("b", "B"));
            Assert.Equal(-1, Py.Cmp(null, 0));
            Assert.Equal(-1, Py.Cmp(new List<object> { 1, 2 }, new List<object> { 1, 2, 0 }));
            Assert.Equal(1, Py.Cmp(new object[] { 1, "b" }, new object[] { 1, "a", 5 }));
        }
    }
}
