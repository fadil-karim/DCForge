using System;
using System.Runtime.InteropServices;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Comparing a computed double with a golden value from the Python
    /// original.
    ///
    /// The golden values were produced on Linux. Sums, products, quotients and
    /// square roots are the same on every machine, but sin, cos, atan2, pow
    /// and friends come from the platform's maths library, and Windows and
    /// Linux disagree in the last digit for some inputs. So: on Linux the
    /// value must match to the bit; elsewhere it must match to about nine
    /// significant digits, which still catches every real mistake.
    /// </summary>
    internal static class Ulp
    {
        private static readonly bool Exact = RuntimeInformation.IsOSPlatform(OSPlatform.Linux);

        public static bool IsSame(double expected, double actual)
        {
            if (BitConverter.DoubleToInt64Bits(expected) == BitConverter.DoubleToInt64Bits(actual)) return true;
            if (Exact) return false;
            if (double.IsNaN(expected) || double.IsNaN(actual)) return double.IsNaN(expected) && double.IsNaN(actual);
            if (double.IsInfinity(expected) || double.IsInfinity(actual)) return expected.Equals(actual);
            double scale = Math.Max(Math.Abs(expected), Math.Abs(actual));
            return Math.Abs(expected - actual) <= 1e-9 * scale + 1e-12;
        }

        public static void Same(double expected, double actual, string what = null)
        {
            Assert.True(IsSame(expected, actual),
                (what == null ? "" : what + ": ") + "expected " + expected.ToString("R") + ", got " + actual.ToString("R"));
        }

        /// <summary>The golden value given as its 64 bits (float.hex / struct.pack in the generator).</summary>
        public static void Same(long expectedBits, double actual, string what = null)
        {
            Same(BitConverter.Int64BitsToDouble(expectedBits), actual, what);
        }

        public static void Same(ulong expectedBits, double actual, string what = null)
        {
            Same(BitConverter.Int64BitsToDouble(unchecked((long)expectedBits)), actual, what);
        }
    }
}
