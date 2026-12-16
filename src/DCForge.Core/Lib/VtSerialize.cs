using System.Collections.Generic;
using DCForge.Core;

namespace DCForge.Lib
{
    /// <summary>
    /// View template / filter transfer - the EXPORT side (port of
    /// lib/pymep_vt_serialize.py). This half holds the pure pieces; the
    /// Revit half is src/DCForge/Lib/VtSerialize.Revit.cs.
    /// </summary>
    public static partial class VtSerialize
    {
        /// <summary>(JSON key, PlanViewPlane member) for the four view-range planes, in export order.</summary>
        public static readonly IReadOnlyList<(string key, string plane)> VIEW_RANGE_PLANES = new[]
        {
            ("top", "TopClipPlane"),
            ("cut", "CutPlane"),
            ("bottom", "BottomClipPlane"),
            ("view_depth", "ViewDepthPlane"),
        };

        /// <summary>One results row: {'item', 'kind', 'status', 'reason'}.</summary>
        internal static JObj ResultRow(object item, string kind, string status, string reason)
        {
            return new JObj
            {
                { "item", item },
                { "kind", kind },
                { "status", status },
                { "reason", reason },
            };
        }
    }
}
