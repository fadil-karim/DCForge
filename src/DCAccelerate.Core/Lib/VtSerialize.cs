using System.Collections.Generic;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// View template / filter transfer - the EXPORT side (port of
    /// lib/pymep_vt_serialize.py). This half holds the pure pieces; the
    /// Revit half is src/DCAccelerate/Lib/VtSerialize.Revit.cs.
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

        /// <summary>
        /// Cross-model reference for an ElementId rule value: category enum
        /// name + element name, and for an element type its family name
        /// (<paramref name="family"/> null for anything else). The family tells
        /// apart types of one name in one category, and a type from the
        /// instances of it, which carry the type's name.
        /// </summary>
        public static JObj ElementRefOf(string category, string name, string family)
        {
            var reference = new JObj { { "category", category }, { "name", name } };
            if (family != null) reference["family"] = family;
            return reference;
        }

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
