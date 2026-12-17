using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;
using CA = DCAccelerate.Lib.ConduitAnalysis;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The conduit analysis engine and the export checker ran under CPython 3,
    /// not IronPython: their number text must stay CPython 3's even where the
    /// shared Py / Json helpers (IronPython 2.7.12) print something else.
    /// Expected values from python3.
    /// </summary>
    public class CPython3TextTests
    {
        [Fact]
        public void Fixed_fields_round_the_exact_value_half_to_even()
        {
            // the CSV writers and the run summary go through Num.Fixed / Num.Fmt
            Assert.Equal("0.12", CA.Num.Fixed(0.125, 2));
            Assert.Equal("2.67", CA.Num.Fixed(2.675, 2));
            Assert.Equal("-0.00", CA.Num.Fixed(-0.001, 2));
            Assert.Equal("325.12", CA.Num.Fixed(325.125, 2));
            Assert.Equal("1000000000000000.50", CA.Num.Fixed(1e15 + 0.5, 2));
            Assert.Equal("0.2", CA.Num.Fmt("{:.1f}", 0.25));
            // IronPython prints these differently
            Assert.Equal("325.13", Py.Fmt("{:.2f}", 325.125));
            Assert.Equal("0.3", Py.Fmt("{:.1f}", 0.25));
        }

        [Fact]
        public void Floats_print_in_the_shortest_form()
        {
            Assert.Equal("1e-05", CA.Num.Fmt("{}", 1e-05));
            Assert.Equal("0.30000000000000004", CA.Num.Str(0.1 + 0.2));
            Assert.Equal("[0.1, 304.8, 1e-05]", CA.JsonDumps(new JArr { 0.1, 304.8, 1e-05 }));
            // the checker's tolerance in its PASS / FAIL lines
            Assert.Equal("rim_m == elevRim +-0.005 for all rows (bad: [])",
                         CA.Num.Fmt("rim_m == elevRim +-{} for all rows (bad: {})", VerifyExports.TOL, "[]"));
            Assert.Equal("0.10000000000000001", Py.Repr(0.1));
            Assert.Equal("0.3", Py.Str(0.1 + 0.2));
        }

        [Fact]
        public void Round_is_half_to_even_on_the_exact_value()
        {
            Ulp.Same(0.12, VerifyExports.Round(0.125, 2));
            Ulp.Same(2.67, VerifyExports.Round(2.675, 2));
            Ulp.Same(2.0, CA.Num.Round(2.5));
        }
    }
}
