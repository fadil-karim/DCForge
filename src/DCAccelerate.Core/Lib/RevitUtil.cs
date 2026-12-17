namespace DCAccelerate.Lib
{
    /// <summary>
    /// Unit conversions, element helpers and Revit element extractors
    /// (port of lib/pymep_revit.py). This half is pure; the Revit half
    /// lives in src/DCAccelerate/Lib/RevitUtil.Revit.cs.
    /// </summary>
    public static partial class RevitUtil
    {
        public static double Ft2Mm(double ft) { return ft * 304.8; }
        public static double Mm2Ft(double mm) { return mm / 304.8; }
    }
}
