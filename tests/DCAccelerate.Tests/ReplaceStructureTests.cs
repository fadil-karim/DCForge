using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The cylinder-to-pipe geometry (port of tests/test_replace_structure.py):
    /// the pipe stands straight up from the cylinder base by its H, keeping
    /// the EXACT input coordinates (the replacement must match the
    /// structure's position).
    /// </summary>
    public class ReplaceStructureTests
    {
        private static void AlmostEqual(double expected, double actual, int places)
        {
            Assert.True(Py.Round(actual - expected, places) == 0.0, Py.Repr(actual) + " != " + Py.Repr(expected));
        }

        [Fact]
        public void VerticalEndpoints_spans_h_from_base()
        {
            var (p0, p1) = ReplaceStructure.VerticalEndpoints(3.5, -2.0, 10.0, 6.4567);
            Assert.Equal((3.5, -2.0, 10.0), p0);
            Assert.Equal((3.5, -2.0), (p1.x, p1.y));
            AlmostEqual(16.4567, p1.z, 9);
        }

        [Fact]
        public void VerticalEndpoints_xy_preserved_exactly()
        {
            double x = 123.456789, y = -987.654321;
            var (p0, p1) = ReplaceStructure.VerticalEndpoints(x, y, 0.0, 5.0);
            Assert.Equal((x, y), (p0.x, p0.y));
            Assert.Equal((x, y), (p1.x, p1.y));
        }

        [Fact]
        public void VerticalEndpoints_length_is_h()
        {
            var (p0, p1) = ReplaceStructure.VerticalEndpoints(0, 0, 4.0, 6.0);
            AlmostEqual(6.0, p1.z - p0.z, 9);
        }
    }
}
