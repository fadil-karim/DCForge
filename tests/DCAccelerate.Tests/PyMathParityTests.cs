using System;
using DCAccelerate.Core;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Py.Radians / Degrees / Hypot are IronPython 2.7's arithmetic, operation
    /// for operation. Bridge, Annotate, LandXML placing, fences and the
    /// dashboard placer call them in place of private copies, so they must give
    /// the very bits those copies gave (d * (pi / 180), r / (pi / 180), the
    /// larger side times sqrt(1 + ratio^2)) for every finite result.
    /// </summary>
    public class PyMathParityTests
    {
        private static double OldHypot(double x, double y)
        {
            if (double.IsInfinity(x) || double.IsInfinity(y)) return double.PositiveInfinity;
            if (x < 0.0) x = -x;
            if (y < 0.0) y = -y;
            if (x == 0.0) return y;
            if (y == 0.0) return x;
            if (x < y) { double temp = y; y = x; x = temp; }
            y /= x;
            return x * Math.Sqrt(1 + y * y);
        }

        private static double Any(Random r)
        {
            switch (r.Next(4))
            {
                case 0: return (r.NextDouble() - 0.5) * 720.0;                       // angles
                case 1: return (r.NextDouble() - 0.5) * 2e6;                          // coordinates
                case 2: return (r.NextDouble() - 0.5) * Math.Pow(10, r.Next(-12, 12));
                default: return BitConverter.Int64BitsToDouble((long)(r.NextDouble() * long.MaxValue) & 0x7FEFFFFFFFFFFFFFL)
                                * (r.Next(2) == 0 ? 1 : -1);
            }
        }

        [Fact]
        public void Same_bits_as_the_private_copies_they_replaced()
        {
            var r = new Random(20261216);
            const double k = Math.PI / 180.0;
            for (int i = 0; i < 200000; i++)
            {
                double a = Any(r), b = Any(r);
                double rad = a * k;
                if (!double.IsInfinity(rad)) Assert.Equal(BitConverter.DoubleToInt64Bits(rad), BitConverter.DoubleToInt64Bits(Py.Radians(a)));
                double deg = a / k;
                if (!double.IsInfinity(deg)) Assert.Equal(BitConverter.DoubleToInt64Bits(deg), BitConverter.DoubleToInt64Bits(Py.Degrees(a)));
                double h = OldHypot(a, b);
                if (!double.IsInfinity(h)) Assert.Equal(BitConverter.DoubleToInt64Bits(h), BitConverter.DoubleToInt64Bits(Py.Hypot(a, b)));
            }
        }

        [Fact]
        public void A_finite_angle_that_overflows_raises_as_in_ironpython()
        {
            Assert.Throws<OverflowError>(() => Py.Degrees(1e308));
            Assert.Throws<OverflowError>(() => Py.Hypot(1.5e308, 1.5e308));
            Ulp.Same(1.4142135623730951e+308, Py.Hypot(1e308, 1e308));
            Assert.Equal(double.PositiveInfinity, Py.Hypot(double.NegativeInfinity, 1.0));
            Assert.True(double.IsNaN(Py.Radians(double.NaN)));
        }
    }
}
