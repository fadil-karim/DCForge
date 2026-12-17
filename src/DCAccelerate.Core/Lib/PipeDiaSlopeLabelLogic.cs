using System;
using System.Collections.Generic;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pure half of Pipe Dia+Slope
    /// (06_Annotate.panel/03_PipeDiaSlopeLabel.pushbutton/script.py): the
    /// label text and the closing summary. PipeDiaSlopeLabelCommand reads the
    /// pipes and writes the parameter.
    /// </summary>
    public static class PipeDiaSlopeLabelLogic
    {
        public const string PARAM = "MEP_pipe_dia_slope_label";
        public const double TOL = 1e-9;    // slope magnitudes below this -> 'level'

        /// <summary>
        /// make_label() once the pipe's two parameters are read:
        /// <paramref name="diaFt"/> is RBS_PIPE_DIAMETER_PARAM in Revit feet
        /// and <paramref name="slopeValue"/> is RBS_PIPE_SLOPE (rise/run),
        /// each null when the pipe has no such parameter.
        /// </summary>
        public static string LabelText(double? diaFt, double? slopeValue)
        {
            // Diameter: Revit internal feet -> mm
            double diaMm = diaFt != null ? diaFt.Value * 304.8 : 0.0;
            int diaTxt = Py.RoundInt(diaMm);

            // Slope: rise/run decimal (e.g. 0.01 == 1:100)
            double slope = slopeValue != null ? slopeValue.Value : 0.0;

            if (Math.Abs(slope) > TOL)
            {
                int ratio = Py.RoundInt(1.0 / Math.Abs(slope));
                return Py.Fmt("{}mm @ 1:{}", diaTxt, ratio);
            }
            return Py.Fmt("{}mm @ level", diaTxt);
        }

        /// <summary>The closing alert: what was written and what was skipped, and why.</summary>
        public static string Summary(int pipes, int written, int skippedMissing, int skippedRo,
                                     int skippedError, string lastErrorMsg)
        {
            var lines = new List<string>
            {
                Py.Fmt("Pipes processed: {}", pipes),
                Py.Fmt("Labels written:  {}", written),
            };
            if (skippedMissing != 0)
                lines.Add(Py.Fmt("Skipped (no '{}' param): {}",
                                 PARAM, skippedMissing));
            if (skippedRo != 0)
                lines.Add(Py.Fmt("Skipped (param is read-only): {}", skippedRo));
            if (skippedError != 0)
                lines.Add(Py.Fmt("Skipped (Set() threw): {}  (last: {})",
                                 skippedError, lastErrorMsg));
            return string.Join("\n", lines);
        }
    }
}
