using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The pure steps of pymep_pipesizes.add_sizes_to_segment (no Python
    /// tests exist for the module): the de-duplication by nominal and the
    /// inner / outer defaults and clamp.
    /// </summary>
    public class PipeSizesTests
    {
        private static Dictionary<string, object> Size(object nominal, object count = null, object inner = null, object outer = null)
        {
            var d = new Dictionary<string, object> { { "nominal_mm", nominal } };
            if (count != null) d["count"] = count;
            if (inner != null) d["inner_mm"] = inner;
            if (outer != null) d["outer_mm"] = outer;
            return d;
        }

        [Fact]
        public void Tolerance_is_half_a_millimetre_in_feet()
        {
            Assert.Equal(0.5 / 304.8, PipeSizes.SIZE_TOL_FT);
        }

        [Fact]
        public void WantedSizes_dedupes_by_nominal_prefers_larger_count_and_sorts()
        {
            var a = Size(150.0, 2L);
            var b = Size(150.004, 5L);      // rounds onto 150.0 and carries the larger count
            var c = Size(100L, 1L);
            var d = Size(0.0);              // dropped: not positive
            var e = Size(-5.0);             // dropped
            var f = Size("225");            // float("225")
            var g = Size(225.0, 0L);        // same count as f (missing = 0): the first stays
            List<IDictionary<string, object>> wanted = PipeSizes.WantedSizes(new[] { a, b, c, d, e, f, g });
            Assert.Equal(3, wanted.Count);
            Assert.Same(c, wanted[0]);
            Assert.Same(b, wanted[1]);
            Assert.Same(f, wanted[2]);
        }

        [Fact]
        public void WantedSizes_needs_a_nominal()
        {
            Assert.Throws<KeyError>(() => PipeSizes.WantedSizes(new[] { new Dictionary<string, object> { { "inner_mm", 1.0 } } }));
            Assert.Throws<ValueError>(() => PipeSizes.WantedSizes(new[] { Size("abc") }));
        }

        [Fact]
        public void SizeMm_defaults_and_clamps()
        {
            Assert.Equal((150.0, 150.0, 150.0), PipeSizes.SizeMm(Size(150.0)));
            Assert.Equal((150.0, 141.0, 160.0), PipeSizes.SizeMm(Size(150L, inner: 141.0, outer: "160")));
            // a corrupt outer below inner: outer = inner (no wall)
            Assert.Equal((150.0, 141.0, 141.0), PipeSizes.SizeMm(Size(150.0, inner: 141.0, outer: 120.0)));
            // inner above the nominal is left alone (only outer < inner is clamped)
            Assert.Equal((150.0, 155.0, 155.0), PipeSizes.SizeMm(Size(150.0, inner: 155.0)));
        }
    }
}
