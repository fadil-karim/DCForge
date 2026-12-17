using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Replicate Parameter's unit tidy-up (port of tests/test_replicate.py):
    /// angles converted to degrees snap onto the standard bend series -
    /// 11.25 / 22.5 / 45 / 90 print exactly, with their natural decimals -
    /// while anything genuinely off the series keeps its value at 2 dp.
    /// </summary>
    public class ReplicateParameterTests
    {
        private static double Snap(double v) { return ReplicateParameterLogic.SnapStdAngle(v); }
        private static string NumText(double v) { return ReplicateParameterLogic.NumText(v); }

        // -- StandardAngles ---------------------------------------------------

        [Fact]
        public void test_the_four_asked_for()
        {
            // 11.25 -> 2 dp, 22.5 -> 1 dp, 45 and 90 -> 0 dp
            Assert.Equal("11.25", NumText(Snap(11.25)));
            Assert.Equal("22.5", NumText(Snap(22.5)));
            Assert.Equal("45", NumText(Snap(45.0)));
            Assert.Equal("90", NumText(Snap(90.0)));
        }

        [Fact]
        public void test_radians_round_trip_noise_snaps()
        {
            // what radians -> degrees actually produces in floating point
            foreach (double deg in new[] { 11.25, 22.5, 45.0, 90.0, 33.75, 67.5 })
            {
                double noisy = Py.Degrees(Py.Radians(deg));
                Assert.Equal(deg, Snap(noisy));
            }
            Assert.Equal("22.5", NumText(Snap(22.499999999999996)));
        }

        [Fact]
        public void test_whole_five_degree_steps()
        {
            Assert.Equal("30", NumText(Snap(30.0000004)));
            Assert.Equal("15", NumText(Snap(15.0)));
            Assert.Equal("0", NumText(Snap(0.0)));
        }

        [Fact]
        public void test_far_values_stay_as_they_are()
        {
            // not near any standard angle - keep the value (2 dp)
            Assert.Equal(12.5, Snap(12.5));
            Assert.Equal("12.5", NumText(Snap(12.5)));
            Assert.Equal(23.4, Snap(23.4));
            Assert.Equal(44.0, Snap(44.0));
            Assert.Equal("37.12", NumText(Snap(37.123456)));
            // 1.25 off 11.25 is a different angle, not noise
            Assert.Equal(10.0, Snap(10.0));     // a 5-step itself
            Assert.Equal(11.0, Snap(11.0));
        }

        [Fact]
        public void test_tolerance_is_tight()
        {
            Assert.Equal(45.0, Snap(45.009));
            Assert.Equal(45.02, Snap(45.02));
        }

        // -- AngleUnitDetection -----------------------------------------------

        private sealed class Forge
        {
            public Forge(string tid) { TypeId = tid; }
            public string TypeId { get; private set; }
        }

        [Fact]
        public void test_degrees_forge_and_legacy()
        {
            Assert.True(ReplicateParameterLogic.IsAngleUnit(new Forge("autodesk.unit.unit:degrees-1.0.1")));
            Assert.True(ReplicateParameterLogic.IsAngleUnit("DUT_DECIMAL_DEGREES"));
        }

        [Fact]
        public void test_lengths_are_not()
        {
            Assert.False(ReplicateParameterLogic.IsAngleUnit(new Forge("autodesk.unit.unit:millimeters-1.0.1")));
            Assert.False(ReplicateParameterLogic.IsAngleUnit("DUT_MILLIMETERS"));
        }

        // -- extra: NumText edge cases (IronPython 2.7 golden values) ----------

        [Fact]
        public void Num_text_edges()
        {
            Assert.Equal("0", NumText(-0.001));      // "-0.00" -> "-0" -> "0"
            Assert.Equal("-1.5", NumText(-1.5));
            Assert.Equal("1234567.89", NumText(1234567.891));
            Assert.Equal("0.13", NumText(0.125000001));
            Assert.Equal("abc", ReplicateParameterLogic.NumText("abc"));   // float() fails -> str(v)
        }
    }
}
