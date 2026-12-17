using System.Collections.Generic;

using P3 = (double x, double y, double z);

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Replace a cylinder structure (a Generic Cylinder Plumbing Fixture with
    /// DIA + H parameters, standing in for a vertical pipe) with a real Revit
    /// pipe of the SAME diameter and length, at the same place, carrying the
    /// same system type - then delete the original.
    /// (Port of lib/pymep_replace_structure.py.)
    ///
    /// The cylinder is vertical: its bore is the DIA parameter, its length the
    /// H parameter. The replacement pipe spans the cylinder's exact vertical
    /// extent - XY from the instance location, base Z from the instance's
    /// bounding box (robust to whatever vertical origin the family uses), top
    /// one H above the base - so it lands exactly where the cylinder was.
    ///
    /// This half is the pure geometry; the Revit half lives in
    /// src/DCAccelerate/Lib/ReplaceStructure.Revit.cs.
    /// </summary>
    public static partial class ReplaceStructure
    {
        public static readonly List<string> DIA_NAMES = new List<string> { "DIA", "Diameter", "dia", "Nominal Diameter", "D" };
        public static readonly List<string> H_NAMES = new List<string> { "H", "Height", "h", "Length", "Depth" };

        // ---------------------------------------------------------------------------
        // pure geometry (unit-tested without Revit)
        // ---------------------------------------------------------------------------

        /// <summary>
        /// The pipe's two ends: straight up from (x, y, base_z) by
        /// <paramref name="heightFt"/>. Returns ((x, y, z0), (x, y, z1)) with
        /// the EXACT input coordinates - nothing rounded.
        /// </summary>
        public static (P3 p0, P3 p1) VerticalEndpoints(double x, double y, double baseZ, double heightFt)
        {
            return ((x, y, baseZ), (x, y, baseZ + heightFt));
        }
    }
}
