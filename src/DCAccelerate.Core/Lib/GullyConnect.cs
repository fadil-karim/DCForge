using System;
using System.Collections.Generic;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Draw a downpipe from a gully, a 90 deg bend, and a horizontal pipe into
    /// the centre of a manhole - from two selected Revit family instances
    /// (port of lib/pymep_gully_connect.py). This half holds the pure
    /// decisions (name keywords, diameter snapping); the Revit half lives in
    /// src/DCAccelerate/Lib/GullyConnect.Revit.cs.
    /// </summary>
    public static partial class GullyConnect
    {
        // --------------------------------------------------------------------------
        // diameter snapping
        // --------------------------------------------------------------------------

        /// <summary>
        /// The routing size nearest to <paramref name="diaFt"/> (the FIRST
        /// nearest when two are equally close), or diaFt itself when the pipe
        /// type offers no sizes.
        /// </summary>
        public static double SnapDiaFt(IEnumerable<double> sizes, double diaFt)
        {
            bool any = false;
            double best = diaFt, bestKey = 0.0;
            foreach (double s in sizes)
            {
                double key = Math.Abs(s - diaFt);
                if (!any || key < bestKey) { best = s; bestKey = key; any = true; }
            }
            return best;
        }

        // --------------------------------------------------------------------------
        // element identification (gully vs manhole)
        // --------------------------------------------------------------------------

        /// <summary>The lower-cased "name family ..." text the keyword tests read.</summary>
        public static string NameBlob(IEnumerable<string> parts)
        {
            return string.Join(" ", parts).ToLowerInvariant();
        }

        /// <summary>True when a name blob (see NameBlob) reads like a gully.</summary>
        public static bool BlobLooksLikeGully(string b)
        {
            string s = Py.Strip(b);
            return Py.In("gully", b) || Py.StartsWith(s, "fg ") || s == "fg"
                   || Py.In(" fg", b) || Py.StartsWith(s, "fg:");
        }

        /// <summary>True when a name blob (see NameBlob) reads like a manhole.</summary>
        public static bool BlobLooksLikeManhole(string b)
        {
            return Py.In("manhole", b) || Py.In("concentric", b) || Py.In("chamber", b)
                   || Py.In("cylindrical structure", b);
        }
    }
}
