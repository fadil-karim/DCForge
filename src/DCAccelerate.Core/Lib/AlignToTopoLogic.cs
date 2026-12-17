using System;
using System.Collections.Generic;
using System.IO;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pure bits of the Align to Topo button
    /// (03_Topography.panel/00_AlignToTopo.pushbutton/script.py).
    /// </summary>
    public static class AlignToTopoLogic
    {
        /// <summary>The picker text of one family type: "Family : Type   (N placed)".</summary>
        public static string OptionName(string label, int count)
        {
            return Py.Fmt("{}   ({} placed)", label, count);
        }

        /// <summary>type(ex).__name__ as the script's error dialog showed it (Py.ExcName).</summary>
        public static string ExcTypeName(Exception ex)
        {
            return Py.ExcName(ex);
        }
    }
}
