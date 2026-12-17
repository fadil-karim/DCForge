using System;
using System.Collections.Generic;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Align family instances to the top of a Toposolid / Topography / Floor
    /// (port of lib/pymep_topo_align.py). This half is pure - the numbers
    /// and the picker rows; the Revit half lives in
    /// src/DCAccelerate/Lib/TopoAlign.Revit.cs.
    ///
    /// Used by Topography > Align to Topo: for every instance of the chosen
    /// family types, the instance's plan position (X,Y) is projected
    /// straight down onto the top of the chosen surface elements (a vertical
    /// ray from above, nearest hit wins - so stacked surfaces resolve to the
    /// TOP one), and the instance's 'Elevation from Level' / 'Offset from
    /// Host' is set so the instance sits exactly on the surface at that
    /// point:
    ///
    ///     offset = surface_Z(x, y) - host_level_elevation
    ///
    /// The projection uses ReferenceIntersector, which needs a
    /// (non-template) 3D view but works identically for Toposolids, legacy
    /// TopographySurfaces and Floors - including curved / slabbed tops.
    /// </summary>
    public static partial class TopoAlign
    {
        /// <summary>
        /// 0.5 mm in ft: an instance whose offset is already this close to
        /// the surface is left as it is.
        /// </summary>
        public const double TOL = 0.5 / 304.8;

        /// <summary>The picker's label of a placed family type: "Family : Type".</summary>
        public static string TypeLabel(string familyName, string typeName)
        {
            return Py.Fmt("{} : {}", familyName, typeName);
        }

        /// <summary>
        /// The order list_leveled_family_types hands its rows out in: by
        /// label, upper and lower case alike. Rows whose labels differ in
        /// case only keep the order they came in.
        /// </summary>
        public static void SortTypes<TId>(List<(string label, TId symbolId, int count)> rows)
        {
            Py.Sort(rows, t => t.label.ToLowerInvariant());
        }

        /// <summary>
        /// The top of the targets' bounding boxes so far, taking one more
        /// box top into account: the higher of the two (the first box sets
        /// it).
        /// </summary>
        public static double? HigherTop(double? top, double boxTopZ)
        {
            return top == null || boxTopZ > top ? boxTopZ : top;
        }

        /// <summary>
        /// Where Align to Topo shoots its vertical rays from: well above
        /// every target (0.0 stands in when no target has a bounding box).
        /// </summary>
        public static double RayTop(double? top)
        {
            if (top == null) top = 0.0;
            return top.Value + 100.0;
        }

        /// <summary>Where the floor drape shoots its vertical rays from, above the targets' top.</summary>
        public static double ShootFrom(double top)
        {
            return top + 10.0;
        }

        /// <summary>offset = surface_Z(x, y) - host_level_elevation</summary>
        public static double LevelOffset(double z, double levelElevation)
        {
            return z - levelElevation;
        }

        /// <summary>True when the instance's current offset is already within 0.5 mm of the wanted one.</summary>
        public static bool WithinTol(double current, double offset)
        {
            return Math.Abs(current - offset) <= TOL;
        }
    }
}
