using System;
using System.Collections.Generic;
using DCForge.Core;

namespace DCForge.Lib
{
    /// <summary>
    /// Path - roads and paving helpers (port of lib/pymep_path.py). PURE: the
    /// kerb settings keys and the ground-slope angle maths.
    ///
    /// The Angled Kerb button lays kerb units end-to-end along a picked line,
    /// draped onto the terrain like a fence: each piece sits at its bay's
    /// CENTRE, rotated to the line's plan tangent (the chord of the
    /// tessellated curve, so curved lines get the curve's tangent), and the
    /// terrain's slope ALONG the line at that point is written to the
    /// family's angle parameter as a value between -90 and +90 degrees -
    /// positive climbs in the line's direction.
    ///
    /// The Flat Kerb button lays the same units LEVEL: nothing is tilted, so
    /// it has no angle parameter and no slope fit, and its family and unit
    /// length are remembered separately.
    /// </summary>
    public static class PathLib
    {
        public const string SETTINGS_KERB_FAMILY = "path_kerb_family";
        public const string SETTINGS_KERB_LENGTH = "path_kerb_length_mm";
        public const string SETTINGS_KERB_ANGLE_PARAM = "path_kerb_angle_param";
        public const string SETTINGS_KERB_LENGTH_PARAM = "path_kerb_length_param";
        public const string SETTINGS_KERB_SLOPE_FIT = "path_kerb_slope_fit";

        // FLAT kerb - its own family and unit length: a flat-laid kerb is a
        // different product from an angled one, so the two buttons never
        // overwrite each other's pick
        public const string SETTINGS_FLAT_KERB_FAMILY = "path_flat_kerb_family";
        public const string SETTINGS_FLAT_KERB_LENGTH = "path_flat_kerb_length_mm";
        public const string SETTINGS_FLAT_KERB_LENGTH_PARAM = "path_flat_kerb_length_param";

        public const string KERB_ANGLE_PARAM = "Angle";           // default parameter name

        // a kerb may come from these categories
        public static readonly string[] KERB_CATEGORIES = { "OST_GenericModel", "OST_StructuralFraming", "OST_Site" };

        // pieces shorter than this are not worth a unit
        public const double KERB_MIN_MM = 50.0;

        private static object Get(IDictionary<string, object> d, string key, object dflt = null)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) ? v : dflt;
        }

        /// <summary>str(v or dflt).</summary>
        private static string S(object v, string dflt = "")
        {
            return Py.Truthy(v) ? Py.Str(v) : dflt;
        }

        /// <summary>
        /// (family label, piece length mm, angle parameter, length parameter,
        /// slope fit) - the Kerb dialog's remembered values.
        /// </summary>
        public static (string Family, double LengthMm, string AngleParam, string LengthParam, bool SlopeFit) KerbSettings(
            IDictionary<string, object> settings)
        {
            double ln;
            try
            {
                object v = Get(settings, SETTINGS_KERB_LENGTH);
                ln = Py.Float(Py.Truthy(v) ? v : (object)915.0);
            }
            catch (Exception)
            {
                ln = 915.0;
            }
            string angle = Py.Strip(S(Get(settings, SETTINGS_KERB_ANGLE_PARAM), KERB_ANGLE_PARAM));
            if (angle.Length == 0) angle = KERB_ANGLE_PARAM;
            return (S(Get(settings, SETTINGS_KERB_FAMILY)),
                    ln,
                    angle,
                    Py.Strip(S(Get(settings, SETTINGS_KERB_LENGTH_PARAM))),
                    Py.Truthy(Get(settings, SETTINGS_KERB_SLOPE_FIT, false)));
        }

        /// <summary>
        /// (family label, piece length mm, length parameter) - the Flat Kerb
        /// dialog's remembered values. A flat unit is laid LEVEL, so it has no
        /// angle parameter and no slope fit; it steps with the ground instead
        /// of tilting onto it.
        /// </summary>
        public static (string Family, double LengthMm, string LengthParam) FlatKerbSettings(IDictionary<string, object> settings)
        {
            double ln;
            try
            {
                object v = Get(settings, SETTINGS_FLAT_KERB_LENGTH);
                ln = Py.Float(Py.Truthy(v) ? v : (object)915.0);
                if (ln <= 0) ln = 915.0;
            }
            catch (Exception)
            {
                ln = 915.0;
            }
            return (S(Get(settings, SETTINGS_FLAT_KERB_FAMILY)),
                    ln,
                    Py.Strip(S(Get(settings, SETTINGS_FLAT_KERB_LENGTH_PARAM))));
        }

        /// <summary>
        /// SLOPE FIT: the PLAN advance of one unit lying ON the slope. The unit
        /// is the HYPOTENUSE, its rise over the step is <paramref name="dz"/> -
        /// the horizontal leg is sqrt(unit^2 - dz^2) (Pythagoras), so the next
        /// unit starts exactly where this one ends and they TOUCH. A rise
        /// steeper than the unit itself caps the advance at a tenth of the
        /// unit, so the walk always moves forward.
        /// </summary>
        public static double SlopeFitAdvance(double unit, double dz)
        {
            double d = unit * unit - dz * dz;
            double floor2 = Math.Pow(0.1 * unit, 2);
            if (d <= floor2) return 0.1 * unit;
            return Math.Sqrt(d);
        }

        /// <summary>
        /// The ground's slope ALONG the travel direction as DEGREES in
        /// [-90, 90]: <paramref name="dz"/> = rise over the horizontal
        /// <paramref name="run"/> (same units). Positive climbs, negative
        /// falls; a vertical face caps at +/-90.
        /// </summary>
        public static double SlopeAngleDeg(double dz, double? run)
        {
            if (run == null || run.Value <= 1e-12)
            {
                if (dz > 0) return 90.0;
                if (dz < 0) return -90.0;
                return 0.0;
            }
            // IronPython's math.degrees is r / (pi / 180) - not quite Py.Degrees' r * 180 / pi
            double a = Math.Atan2(dz, run.Value) / (Math.PI / 180.0);
            return Math.Max(-90.0, Math.Min(90.0, a));
        }
    }
}
