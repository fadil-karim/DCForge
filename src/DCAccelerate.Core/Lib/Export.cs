using System;
using System.Collections.Generic;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Export pipework data from a Revit selection to two CSVs (port of
    /// lib/pymep_export.py) - the pure half: the CSV headers, the row text
    /// and the timestamp. The Revit half (ExportPipework) is in
    /// src/DCAccelerate/Lib/Export.Revit.cs.
    ///
    /// The pipes_&lt;TS&gt;.csv / fittings_&lt;TS&gt;.csv pair is read back by
    /// ConduitAnalysis, so the text stays exactly as pymep_export wrote it.
    /// </summary>
    public static partial class Export
    {
        public const string PIPES_HEADER = "ID,Type,Start_X,Start_Y,Start_Z,End_X,End_Y,End_Z,Length_mm,OD_mm,ID_mm";
        public const string FITTINGS_HEADER = "ID,Type,Start_X,Start_Y,Start_Z,End_X,End_Y,End_Z,OD_mm,BendRadius_mm,BendAngle_deg";

        /// <summary>The summary dict export_pipework returns: 'timestamp', 'folder', 'files', 'pipe_count', 'fit_count'.</summary>
        public sealed class ExportResult
        {
            public string Timestamp;
            public string Folder;
            public List<string> Files = new List<string>();
            public int PipeCount;
            public int FitCount;
        }

        /// <summary>datetime.datetime.now().strftime("%Y%m%d_%H%M%S").</summary>
        public static string Timestamp(DateTime now)
        {
            return now.ToString("yyyyMMdd_HHmmss", Py.Inv);
        }

        /// <summary>
        /// The text _pipe_row returns: coordinates and the length come in feet
        /// (the element's end points and its curve length, or the distance
        /// between its first two connectors), OD and ID in mm or null.
        /// </summary>
        public static string PipeRowText(long eid, string tname,
                                         double spX, double spY, double spZ,
                                         double epX, double epY, double epZ,
                                         double lengthFt, double? od, double? idVal)
        {
            return Py.Fmt("{},{},{},{},{},{},{},{},{},{},{}",
                          eid, tname,
                          Csv.Fmt(RevitUtil.Ft2Mm(spX)), Csv.Fmt(RevitUtil.Ft2Mm(spY)), Csv.Fmt(RevitUtil.Ft2Mm(spZ)),
                          Csv.Fmt(RevitUtil.Ft2Mm(epX)), Csv.Fmt(RevitUtil.Ft2Mm(epY)), Csv.Fmt(RevitUtil.Ft2Mm(epZ)),
                          Csv.Fmt(RevitUtil.Ft2Mm(lengthFt)), Csv.Fmt(od), Csv.Fmt(idVal));
        }

        /// <summary>
        /// bend_r of _fitting_row: the arc radius (feet) in mm when it is
        /// truthy, else the "Bend Radius" parameter (mm) when that is truthy,
        /// else None.
        /// </summary>
        public static double? BendRadiusMm(double? radiusFt, double? brParam)
        {
            if (radiusFt.HasValue && radiusFt.Value != 0.0) return RevitUtil.Ft2Mm(radiusFt.Value);
            if (brParam.HasValue && brParam.Value != 0.0) return brParam.Value;
            return null;
        }

        /// <summary>bend_a = angle if angle and angle > 0.5 else 0.0.</summary>
        public static double BendAngle(double? angle)
        {
            // a truthy angle that is > 0.5 - NaN is truthy but fails the comparison
            if (angle.HasValue && angle.Value != 0.0 && angle.Value > 0.5) return angle.Value;
            return 0.0;
        }

        /// <summary>
        /// The text _fitting_row returns: connector origins in feet, OD in mm
        /// or null, the arc radius in feet or null, the bend angle in degrees
        /// or null, the "Bend Radius" parameter in mm or null.
        /// </summary>
        public static string FittingRowText(long eid, string tname,
                                            double spX, double spY, double spZ,
                                            double epX, double epY, double epZ,
                                            double? od, double? radiusFt, double? angle, double? brParam)
        {
            double? bendR = BendRadiusMm(radiusFt, brParam);
            double bendA = BendAngle(angle);
            return Py.Fmt("{},{},{},{},{},{},{},{},{},{},{}",
                          eid, tname,
                          Csv.Fmt(RevitUtil.Ft2Mm(spX)), Csv.Fmt(RevitUtil.Ft2Mm(spY)), Csv.Fmt(RevitUtil.Ft2Mm(spZ)),
                          Csv.Fmt(RevitUtil.Ft2Mm(epX)), Csv.Fmt(RevitUtil.Ft2Mm(epY)), Csv.Fmt(RevitUtil.Ft2Mm(epZ)),
                          Csv.Fmt(od), Csv.Fmt(bendR), Csv.Fmt(bendA));
        }

        /// <summary>os.path.join(output_folder, "pipes_{}.csv".format(ts)).</summary>
        public static string PipesPath(string outputFolder, string ts)
        {
            return System.IO.Path.Combine(outputFolder, Py.Fmt("pipes_{}.csv", ts));
        }

        /// <summary>os.path.join(output_folder, "fittings_{}.csv".format(ts)).</summary>
        public static string FittingsPath(string outputFolder, string ts)
        {
            return System.IO.Path.Combine(outputFolder, Py.Fmt("fittings_{}.csv", ts));
        }
    }
}
