using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The pure halves of TopoAlign (lib/pymep_topo_align.py) and of the Align to Topo button.
    /// pyMEP has no tests for these: the expected values are golden values from the ORIGINAL
    /// functions, run on stand-in Revit objects under IronPython 2.7 and CPython 3.
    /// </summary>
    public class TopoAlignTests
    {
        private static double D(string hex) { return BitConverter.Int64BitsToDouble(Convert.ToInt64(hex, 16)); }

        [Fact]
        public void tolerance_is_half_a_millimetre()
        {
            Assert.Equal(BitConverter.DoubleToInt64Bits(D("3f5ae06b81ae06b8")), BitConverter.DoubleToInt64Bits(TopoAlign.TOL));
        }

        public static IEnumerable<object[]> AlignCases()
        {
            yield return new object[] { "unchanged_exact", D("401b000000000000"), D("4059900000000000"), D("4057e00000000000"), null };
            yield return new object[] { "unchanged_at_tol", D("401b01ae06b81ae0"), D("4059900000000000"), D("4057e00000000000"), null };
            yield return new object[] { "unchanged_below_tol", D("401afe52675e185a"), D("4059900000000000"), D("4057e00000000000"), null };
            yield return new object[] { "adjust_just_over_tol", D("401b01ae74ce4e1b"), D("4059900000000000"), D("4057e00000000000"), D("401b000000000000") };
            yield return new object[] { "adjust_just_under", D("401afe518b31b1e5"), D("4059900000000000"), D("4057e00000000000"), D("401b000000000000") };
            yield return new object[] { "adjust_host_offset", D("0000000000000000"), D("4059800000000000"), D("4057e00000000000"), D("401a000000000000") };
            yield return new object[] { "adjust_elevation_param", D("3ff0000000000000"), D("4059e00000000000"), D("c00a000000000000"), D("405ab00000000000") };
            yield return new object[] { "level_from_param", D("0000000000000000"), D("4059300000000000"), D("c00a000000000000"), D("405a000000000000") };
        }

        [Theory]
        [MemberData(nameof(AlignCases))]
        public void offset_and_tolerance(string name, double current, double z, double elev, double? set)
        {
            // align_instances_to_surfaces: offset = z - level elevation; written unless within TOL
            double offset = TopoAlign.LevelOffset(z, elev);
            double? got = TopoAlign.WithinTol(current, offset) ? (double?)null : offset;
            Assert.True(Equals(set, got), name);
        }

        [Fact]
        public void ray_tops()
        {
            // no target with a bounding box: the rays start at 0.0 + 100.0
            Assert.Equal(D("4059000000000000"), TopoAlign.RayTop(null));
            Assert.Equal(D("c062c00000000000"), TopoAlign.RayTop(TopoAlign.HigherTop(null, -250.0)));
            // the align run: box tops 140.75, (none), 250.5, (broken), 250.25, (missing)
            double? top = null;
            foreach (double z in new[] { 140.75, 250.5, 250.25 }) top = TopoAlign.HigherTop(top, z);
            Assert.Equal(D("4075e80000000000"), TopoAlign.RayTop(top));
            // the drape: box tops 35.5 and 33.0 in any order, shot from 10 ft above the higher
            foreach (double[] order in new[] { new[] { 35.5, 33.0 }, new[] { 33.0, 35.5 } })
            {
                double? t = null;
                foreach (double z in order) t = TopoAlign.HigherTop(t, z);
                Assert.Equal(D("4046c00000000000"), TopoAlign.ShootFrom(t.Value));
            }
        }

        [Fact]
        public void leveled_types_sort_by_lower_case_label()
        {
            var rows = new List<(string label, long symbolId, int count)>
            {
                ("Bollard : Standard", 500123L, 5),
                ("bollard light : 600mm", 17L, 1),
                ("Access Chamber : 1200 x 750", 300045L, 6),
                ("access Chamber : 450 dia", 9L, 2),
                ("Zebra : A", 123456789012L, 1),
                ("ZEBRA2 : b", 42L, 4),
                ("_Marker : x", 7000001L, 2),
                ("Tree : Oak - 5m", 3L, 7),
            };
            TopoAlign.SortTypes(rows);
            var want = new List<(string label, long symbolId, int count)>
            {
                ("_Marker : x", 7000001L, 2),
                ("Access Chamber : 1200 x 750", 300045L, 6),
                ("access Chamber : 450 dia", 9L, 2),
                ("Bollard : Standard", 500123L, 5),
                ("bollard light : 600mm", 17L, 1),
                ("Tree : Oak - 5m", 3L, 7),
                ("Zebra : A", 123456789012L, 1),
                ("ZEBRA2 : b", 42L, 4),
            };
            Assert.Equal(want, rows);
        }

        [Fact]
        public void labels()
        {
            Assert.Equal("Bollard : Standard", TopoAlign.TypeLabel("Bollard", "Standard"));
            Assert.Equal("Bollard : Standard   (5 placed)", AlignToTopoLogic.OptionName("Bollard : Standard", 5));
        }

        [Fact]
        public void log_line_of_the_align_run()
        {
            // (adjusted, missed, skipped, unchanged) = (6, 2, 6, 3)
            Assert.Equal("Adjusted **6**, already on surface 3, no surface under XY 2, skipped 6.", Py.Fmt("Adjusted **{}**, already on surface {}, no surface under " +
                                       "XY {}, skipped {}.", 6, 3, 2, 6));
        }
        [Fact]
        public void error_dialog_names_errors_as_ironpython_did()
        {
            // type(ex).__name__ under IronPython 2.7 (probed with the real interpreter)
            Assert.Equal("ValueError", AlignToTopoLogic.ExcTypeName(new ValueError("m")));
            Assert.Equal("RuntimeError", AlignToTopoLogic.ExcTypeName(new RuntimeError("m")));
            Assert.Equal("KeyError", AlignToTopoLogic.ExcTypeName(new KeyError("m")));
            Assert.Equal("IOError", AlignToTopoLogic.ExcTypeName(new System.IO.IOException("m")));
            Assert.Equal("IOError", AlignToTopoLogic.ExcTypeName(new System.IO.FileNotFoundException("m")));
            Assert.Equal("EOFError", AlignToTopoLogic.ExcTypeName(new System.IO.EndOfStreamException("m")));
            Assert.Equal("Exception", AlignToTopoLogic.ExcTypeName(new Exception("m")));
            Assert.Equal("StandardError", AlignToTopoLogic.ExcTypeName(new ApplicationException("m")));
            Assert.Equal("SystemError", AlignToTopoLogic.ExcTypeName(new InvalidOperationException("m")));
            Assert.Equal("SystemError", AlignToTopoLogic.ExcTypeName(new NullReferenceException("m")));
            Assert.Equal("ValueError", AlignToTopoLogic.ExcTypeName(new ArgumentException("m")));
            Assert.Equal("ValueError", AlignToTopoLogic.ExcTypeName(new ArgumentOutOfRangeException("m")));
            Assert.Equal("TypeError", AlignToTopoLogic.ExcTypeName(new ArgumentNullException("m")));
            Assert.Equal("TypeError", AlignToTopoLogic.ExcTypeName(new InvalidCastException("m")));
            Assert.Equal("IndexError", AlignToTopoLogic.ExcTypeName(new IndexOutOfRangeException("m")));
            Assert.Equal("KeyError", AlignToTopoLogic.ExcTypeName(new KeyNotFoundException("m")));
            Assert.Equal("NotImplementedError", AlignToTopoLogic.ExcTypeName(new NotImplementedException("m")));
            Assert.Equal("MemoryError", AlignToTopoLogic.ExcTypeName(new OutOfMemoryException("m")));
            Assert.Equal("MemoryError", AlignToTopoLogic.ExcTypeName(new InsufficientMemoryException("m")));
            Assert.Equal("ZeroDivisionError", AlignToTopoLogic.ExcTypeName(new DivideByZeroException("m")));
            Assert.Equal("OverflowError", AlignToTopoLogic.ExcTypeName(new OverflowException("m")));
            Assert.Equal("ArithmeticError", AlignToTopoLogic.ExcTypeName(new ArithmeticException("m")));
            Assert.Equal("ArithmeticError", AlignToTopoLogic.ExcTypeName(new NotFiniteNumberException("m")));
            Assert.Equal("AttributeError", AlignToTopoLogic.ExcTypeName(new MissingMemberException("m")));
            Assert.Equal("AttributeError", AlignToTopoLogic.ExcTypeName(new MissingMethodException("m")));
            Assert.Equal("SystemError", AlignToTopoLogic.ExcTypeName(new MemberAccessException("m")));
            Assert.Equal("SystemError", AlignToTopoLogic.ExcTypeName(new FormatException("m")));
            Assert.Equal("EnvironmentError", AlignToTopoLogic.ExcTypeName(new System.Runtime.InteropServices.COMException("m")));
            Assert.Equal("WindowsError", AlignToTopoLogic.ExcTypeName(new System.ComponentModel.Win32Exception("m")));
            Assert.Equal("UnicodeDecodeError", AlignToTopoLogic.ExcTypeName(new System.Text.DecoderFallbackException("m")));
            Assert.Equal("UnicodeEncodeError", AlignToTopoLogic.ExcTypeName(new System.Text.EncoderFallbackException("m")));
            Assert.Equal("Exception", AlignToTopoLogic.ExcTypeName(new System.Threading.LockRecursionException("m")));
            Assert.Equal("Exception", AlignToTopoLogic.ExcTypeName(new RevitLikeException("m")));
            Assert.Equal("Exception", AlignToTopoLogic.ExcTypeName(new RevitLikeArgumentException("m")));
        }

        // Revit's exceptions derive straight from System.Exception (Autodesk.Revit.Exceptions.ApplicationException)
        private class RevitLikeException : Exception { public RevitLikeException(string m) : base(m) { } }
        private class RevitLikeArgumentException : RevitLikeException { public RevitLikeArgumentException(string m) : base(m) { } }
    }
}
