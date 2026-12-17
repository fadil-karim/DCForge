using System;
using System.Reflection;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pure helpers of Parameters > Replicate Parameter
    /// (ReplicateParameter.pushbutton/script.py) - the unit tidy-up that
    /// tests/test_replicate.py pulls out of the script: angles converted to
    /// degrees snap onto the standard bend series, numbers print to 2 dp
    /// with trailing zeros dropped.
    /// </summary>
    public static class ReplicateParameterLogic
    {
        public const int DISPLAY_DP = 2;      // converted "as shown" values round to this

        // ANGLES snap to the standard bend series - multiples of 11.25 deg
        // (11.25, 22.5, 33.75, 45, ... 90) - and to whole 5 deg steps, when
        // the converted value sits within this of one. Radians -> degrees
        // lands at 22.499999999999996, which must read 22.5, not 22.5 to 2 dp
        // by luck; a value genuinely off the series stays as it is.
        public static readonly double[] ANGLE_SNAP_STEPS = { 11.25, 5.0 };
        public const double ANGLE_SNAP_TOL = 0.01;

        /// <summary>
        /// True when a display unit is an angle in degrees. Takes what the
        /// Python took: a unit with a TypeId (ForgeTypeId) or anything else,
        /// read as its text (a DisplayUnitType name).
        /// </summary>
        public static bool IsAngleUnit(object unit)
        {
            object tid;
            PropertyInfo prop = unit != null ? unit.GetType().GetProperty("TypeId") : null;
            if (prop != null)
                tid = prop.GetValue(unit, null);      // ForgeTypeId (2021+)
            else
                tid = Py.Str(unit);                   // DisplayUnitType (<=2020)
            return Py.In("degree", Py.Str(tid).ToLowerInvariant());
        }

        /// <summary>
        /// A degrees value snapped onto the standard bend angles when it
        /// is within ANGLE_SNAP_TOL of one (11.25, 22.5, 45, 90 ...) -
        /// exactly, so it prints with its natural decimals - else the value
        /// rounded to DISPLAY_DP.
        /// </summary>
        public static double SnapStdAngle(double v)
        {
            foreach (double step in ANGLE_SNAP_STEPS)
            {
                double cand = Py.Round(v / step) * step;
                if (Math.Abs(v - cand) <= ANGLE_SNAP_TOL)
                    return cand;
            }
            return Py.Round(v, DISPLAY_DP);
        }

        /// <summary>
        /// A float as tidy text for a TEXT target, to 2 dp with trailing
        /// zeros dropped: 45 not 45.000000, 22.5 not 22.499999999, 12.34.
        /// </summary>
        public static string NumText(object v)
        {
            try
            {
                string txt = Py.Fmt("{0:.{1}f}", Py.Float(v), DISPLAY_DP);
                if (Py.In(".", txt))
                    txt = Py.RStrip(Py.RStrip(txt, "0"), ".");
                return txt != "" && txt != "-" && txt != "-0" ? txt : "0";
            }
            catch (Exception)
            {
                return Py.Str(v);
            }
        }
    }
}
