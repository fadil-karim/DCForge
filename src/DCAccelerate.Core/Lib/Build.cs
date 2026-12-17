using System;
using System.Collections.Generic;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Place rectangular Revit ducts from a duct_centrelines CSV (port of
    /// lib/pymep_build.py) - the pure half: reading a centreline row, the
    /// size check and the texts. The Revit half
    /// (BuildDuctsFromCentrelines) is in src/DCAccelerate/Lib/Build.Revit.cs.
    /// </summary>
    public static partial class Build
    {
        /// <summary>The numbers of one duct_centrelines row (mm).</summary>
        public sealed class CentrelineRow
        {
            public double Sx, Sy, Sz, Ex, Ey, Ez;
            public double WidthMm, HeightMm;
        }

        /// <summary>
        /// float(row[key]): a KeyError naming the column when it is missing
        /// (IronPython's str(KeyError) is the bare key); float(None) of a
        /// short row raised IronPython's SystemError "Object reference not
        /// set to an instance of an object.".
        /// </summary>
        public static double FloatCell(IDictionary<string, string> row, string key)
        {
            string v;
            if (!row.TryGetValue(key, out v)) throw new KeyError(key);
            if (v == null) throw new NullReferenceException();
            return Py.Float(v);
        }

        /// <summary>
        /// The first lines of the loop body: the six coordinates, width and
        /// height in that order, then "non-positive W or H".
        /// </summary>
        public static CentrelineRow ParseRow(IDictionary<string, string> row)
        {
            var r = new CentrelineRow();
            r.Sx = FloatCell(row, "StartX_mm"); r.Sy = FloatCell(row, "StartY_mm");
            r.Sz = FloatCell(row, "StartZ_mm");
            r.Ex = FloatCell(row, "EndX_mm"); r.Ey = FloatCell(row, "EndY_mm");
            r.Ez = FloatCell(row, "EndZ_mm");
            r.WidthMm = FloatCell(row, "Width_mm");
            r.HeightMm = FloatCell(row, "Height_mm");

            if (r.WidthMm <= 0 || r.HeightMm <= 0)
                throw new ValueError("non-positive W or H");
            return r;
        }

        /// <summary>mm2ft((sz + ez) / 2.0) - the height the nearest level is chosen for.</summary>
        public static double ZMidFt(CentrelineRow r)
        {
            return RevitUtil.Mm2Ft((r.Sz + r.Ez) / 2.0);
        }

        /// <summary>tol_ft = mm2ft(0.5): abs(w_now - w_ft) &gt; tol_ft or abs(h_now - h_ft) &gt; tol_ft.</summary>
        public static bool OffSize(double wNowFt, double hNowFt, double wFt, double hFt)
        {
            double tolFt = RevitUtil.Mm2Ft(0.5);  // 0.5 mm tolerance
            return Math.Abs(wNowFt - wFt) > tolFt || Math.Abs(hNowFt - hFt) > tolFt;
        }

        /// <summary>
        /// got == want: the SET {W, H} (each rounded to 0.1 mm) must match
        /// what was asked for, in either orientation.
        /// </summary>
        public static bool SizeTook(double wNowFt, double hNowFt, double widthMm, double heightMm)
        {
            var got = new List<double> { Py.Round(RevitUtil.Ft2Mm(wNowFt), 1), Py.Round(RevitUtil.Ft2Mm(hNowFt), 1) };
            var want = new List<double> { Py.Round(widthMm, 1), Py.Round(heightMm, 1) };
            got = Py.Sorted(got);
            want = Py.Sorted(want);
            return got[0] == want[0] && got[1] == want[1];
        }

        /// <summary>The ValueError text when the size did not take.</summary>
        public static string SizeError(double widthMm, double heightMm, double wNowFt, double hNowFt)
        {
            return Py.Fmt("duct size did not take: wanted {:.0f} x {:.0f} mm, "
                          + "got {:.1f} x {:.1f} mm",
                          widthMm, heightMm,
                          RevitUtil.Ft2Mm(wNowFt), RevitUtil.Ft2Mm(hNowFt));
        }

        /// <summary>Mark = "C{collection}-O{order}" from the row's Collection / Order columns (stripped; missing = "").</summary>
        public static string MarkFor(IDictionary<string, string> row)
        {
            string col = Py.Get(row, "Collection");
            string order = Py.Get(row, "Order");
            string colStr = Py.Strip(string.IsNullOrEmpty(col) ? "" : col);
            string orderStr = Py.Strip(string.IsNullOrEmpty(order) ? "" : order);
            return Py.Fmt("C{}-O{}", colStr, orderStr);
        }

        /// <summary>"  Row {}: {} | {:.0f} x {:.0f} mm [OK]".</summary>
        public static string OkLine(int ri, string mark, double widthMm, double heightMm)
        {
            return Py.Fmt("  Row {}: {} | {:.0f} x {:.0f} mm [OK]", ri + 1, mark, widthMm, heightMm);
        }

        /// <summary>"  Row {}: FAILED - {}".</summary>
        public static string FailLine(int ri, string error)
        {
            return Py.Fmt("  Row {}: FAILED - {}", ri + 1, error);
        }
    }
}
