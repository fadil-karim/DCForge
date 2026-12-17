using DCAccelerate.Core;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// int(text) and float(text): the value or the ValueError text, as
    /// IronPython 2.7.12 gives them (tools show these texts in alerts and
    /// report lines). Expected values computed by running int() / float()
    /// under IronPython 2.7.12.
    /// </summary>
    public class PyNumberParseTests
    {
        public static TheoryData<string, string, string> Ints = new TheoryData<string, string, string>
        {
            { "x1", "ValueError", "invalid literal for int() with base 10: 'x1'" },
            { "", "ValueError", "invalid literal for int() with base 10: ''" },
            { "  ", "ValueError", "invalid literal for int() with base 10: '  '" },
            { "1.5", "ValueError", "invalid integer number literal" },
            { "1e3", "ValueError", "invalid literal for int() with base 10: '1e3'" },
            { "12a", "ValueError", "invalid literal for int() with base 10: '12a'" },
            { "a12", "ValueError", "invalid literal for int() with base 10: 'a12'" },
            { "+", "ValueError", "invalid literal for int() with base 10: '+'" },
            { "-", "ValueError", "invalid literal for int() with base 10: '-'" },
            { "1 2", "ValueError", "invalid integer number literal" },
            { " -7 ", "ok", "-7" },
            { "+7", "ok", "7" },
            { "\u0661", "ok", "1" },
            { "\u0661\u0662", "ok", "12" },
            { "\uff11", "ValueError", "invalid integer number literal" },
            { "1_0", "ValueError", "invalid integer number literal" },
            { "0x10", "ValueError", "invalid literal for int() with base 10: '0x10'" },
            { "010", "ok", "10" },
            { "1.", "ValueError", "invalid integer number literal" },
            { ".5", "ValueError", "invalid integer number literal" },
            { "1,5", "ValueError", "invalid integer number literal" },
            { "--1", "ValueError", "invalid integer number literal" },
            { "abc\n", "ValueError", "invalid literal for int() with base 10: 'abc\\n'" },
            { "\t1\t", "ok", "1" },
            { "caf\u00e9", "ValueError", "invalid literal for int() with base 10: u'caf\\xe9'" },
            { "1.5x", "ValueError", "invalid integer number literal" },
            { "0.0", "ValueError", "invalid integer number literal" },
            { "5.", "ValueError", "invalid integer number literal" },
            { "-1.5", "ValueError", "invalid integer number literal" },
            { "1e", "ValueError", "invalid literal for int() with base 10: '1e'" },
            { "1.2.3", "ValueError", "invalid integer number literal" },
            { "- 7", "ok", "-7" },
            { "+ 7 ", "ok", "7" },
            { "1L", "ValueError", "invalid integer number literal" },
            { "12l", "ValueError", "invalid integer number literal" },
            { "7\u001c", "ValueError", "invalid integer number literal" },
            { "\u001c7", "ValueError", "invalid integer number literal" },
            { "2147483647", "ok", "2147483647" },
            { "-2147483648", "ok", "-2147483648" },
            { "\u00a07", "ok", "7" },
            { "7\u3000", "ok", "7" },
            { "it's", "ValueError", "invalid literal for int() with base 10: \"it's\"" },
            { "1\u0663", "ok", "13" },
            { "0", "ok", "0" },
            { "-0", "ok", "0" },
            { "00012", "ok", "12" },
            { "1 L", "ValueError", "invalid integer number literal" },
        };

        public static TheoryData<string, string, string> Floats = new TheoryData<string, string, string>
        {
            { "x1", "ValueError", "invalid literal for float(): x1" },
            { "", "ValueError", "invalid literal for float(): " },
            { "  ", "ValueError", "invalid literal for float():   " },
            { "\u0661", "ok", "1.0" },
            { "\u0661\u0662", "ok", "12.0" },
            { "1,5", "ValueError", "invalid literal for float(): 1,5" },
            { " 1.5x ", "ValueError", "invalid literal for float():  1.5x " },
            { "inf ", "ValueError", "invalid literal for float(): inf " },
            { " inf", "ok", "inf" },
            { "nan x", "ValueError", "invalid literal for float(): nan x" },
            { "caf\u00e9", "ValueError", "invalid literal for float(): caf\u00e9" },
            { "1e", "ValueError", "invalid literal for float(): 1e" },
            { "--1", "ValueError", "invalid literal for float(): --1" },
            { "0x10", "ValueError", "invalid literal for float(): 0x10" },
            { "\uff11", "ValueError", "invalid literal for float(): \uff11" },
            { "1_0", "ValueError", "invalid literal for float(): 1_0" },
            { "\t", "ValueError", "invalid literal for float(): \t" },
            { "abc\n", "ValueError", "invalid literal for float(): abc\n" },
            { "1.5", "ok", "1.5" },
            { " -2.25e3 ", "ok", "-2250.0" },
            { "1e400", "ok", "inf" },
            { "-inf", "ok", "-inf" },
            { "NaN", "ok", "nan" },
            { "Infinity", "ok", "inf" },
            { "1.", "ok", "1.0" },
            { ".5", "ok", "0.5" },
            { "+.5e-3", "ok", "0.00050000000000000001" },
            { "1 2", "ValueError", "invalid literal for float(): 1 2" },
            { "1.5\u001c", "ValueError", "invalid literal for float(): 1.5\u001c" },
            { "\u00a01.5", "ValueError", "invalid literal for float(): \u00a01.5" },
            { "1d", "ValueError", "invalid literal for float(): 1d" },
            { "1f", "ValueError", "invalid literal for float(): 1f" },
            { "0012.50", "ok", "12.5" },
            { "it's", "ValueError", "invalid literal for float(): it's" },
        };

        [Theory]
        [MemberData(nameof(Ints))]
        public void Int_of_text_as_ironpython(string text, string kind, string want)
        {
            if (kind == "ok")
            {
                Assert.Equal(want, Py.Str(Py.Int(text)));
                Assert.True(Py.TryInt(text, out long v));
                Assert.Equal(want, Py.Str(v));
            }
            else
            {
                var ex = Assert.Throws<ValueError>(() => Py.Int(text));
                Assert.Equal(want, ex.Message);
                Assert.False(Py.TryInt(text, out long _));
            }
        }

        [Theory]
        [MemberData(nameof(Floats))]
        public void Float_of_text_as_ironpython(string text, string kind, string want)
        {
            if (kind == "ok")
            {
                Assert.Equal(want, Py.Repr(Py.Float(text)));
                Assert.True(Py.TryFloat(text, out double v));
                Assert.Equal(want, Py.Repr(v));
            }
            else
            {
                var ex = Assert.Throws<ValueError>(() => Py.Float(text));
                Assert.Equal(want, ex.Message);
                Assert.False(Py.TryFloat(text, out double _));
            }
        }
    }
}
