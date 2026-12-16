using System;
using System.Collections.Generic;
using System.Linq;
using DCForge.Core;

namespace DCForge.Lib
{
    /// <summary>
    /// Conduits - pure helpers (no Revit) so the test suite covers them: the
    /// size-matching maths behind Pipes to Conduits and the dialog's
    /// remembered settings (port of lib/pymep_conduit.py).
    ///
    /// The button turns each selected PIPE into a CONDUIT on the same line
    /// with the same nominal diameter. Conduit diameters are not free values
    /// - Revit only accepts nominals that exist in the conduit type's
    /// STANDARD (Electrical Settings > Conduit Settings > Sizes), so the
    /// dialog offers to CREATE the missing sizes on the standard the picked
    /// type follows: the TRADE SIZE and the OUTER diameter are both the
    /// pipe's size, and the INNER diameter is trade minus twice the conduit
    /// thickness entered in the dialog. Only when size creation is off (or
    /// the standard refuses) does a conduit snap to the nearest existing
    /// size.
    /// </summary>
    public static class ConduitLib
    {
        public const string SETTINGS_CONDUIT_TYPE = "conduit_type_name";
        public const string SETTINGS_CONDUIT_ADD_SIZES = "conduit_add_sizes";
        public const string SETTINGS_CONDUIT_WALL = "conduit_wall_mm";

        // a size within this of an available nominal counts as that size
        public const double SIZE_TOL_MM = 0.1;

        public const double DEFAULT_WALL_MM = 2.0;

        /// <summary>
        /// (type name, create missing sizes, conduit thickness mm) - the
        /// Pipes to Conduits dialog's remembered values.
        /// </summary>
        public static (string TypeName, bool AddSizes, double WallMm) ConduitSettings(IDictionary<string, object> settings)
        {
            double wall;
            try
            {
                object raw = Py.Get(settings, SETTINGS_CONDUIT_WALL);
                wall = Py.Truthy(raw) ? Py.Float(raw) : DEFAULT_WALL_MM;
                if (wall <= 0) wall = DEFAULT_WALL_MM;
            }
            catch (Exception)
            {
                wall = DEFAULT_WALL_MM;
            }
            object type = Py.Get(settings, SETTINGS_CONDUIT_TYPE);
            object add;
            bool addSizes = settings.TryGetValue(SETTINGS_CONDUIT_ADD_SIZES, out add) ? Py.Truthy(add) : true;
            return (Py.Truthy(type) ? Py.Str(type) : "", addSizes, wall);
        }

        /// <summary>
        /// The conduit-size-settings standard KEY that a type's reported
        /// Standard text means: exact match first, then case-insensitive and
        /// whitespace-tolerant. Null when nothing matches (the dialog then
        /// leaves the pick to the user).
        /// </summary>
        public static string MatchStandard(IEnumerable<string> names, string want)
        {
            if (want == null) return null;
            string w = Py.Strip(want);
            if (w.Length == 0) return null;
            List<string> all = names.ToList();
            foreach (string n in all)
            {
                if (n == w) return n;
            }
            string wl = w.ToLowerInvariant();
            foreach (string n in all)
            {
                if (Py.Strip(Py.Str(n)).ToLowerInvariant() == wl) return n;
            }
            return null;
        }

        /// <summary>
        /// The INNER diameter of a created conduit size: the trade size
        /// (= outer diameter) minus the wall thickness on BOTH sides. Floored
        /// at a tenth of the trade so an over-thick wall can never collapse
        /// or invert the size.
        /// </summary>
        public static double InnerFromTrade(double tradeMm, double wallMm)
        {
            double inner = tradeMm - 2.0 * wallMm;
            double floorV = 0.1 * tradeMm;
            if (inner < floorV) return floorV;
            return inner;
        }

        /// <summary>
        /// The closest available nominal to wantMm; null when the list is
        /// empty. Ties go to the first listed.
        /// </summary>
        public static double? NearestSize(IEnumerable<double> availableMm, double wantMm)
        {
            double? best = null;
            foreach (double a in availableMm)
            {
                if (best == null || Math.Abs(a - wantMm) < Math.Abs(best.Value - wantMm)) best = a;
            }
            return best;
        }

        /// <summary>
        /// The distinct wanted nominals with NO available size within tolMm
        /// - the sizes the standard must gain before the conduits can take
        /// them. Sorted ascending, duplicates collapsed.
        /// </summary>
        public static List<double> MissingSizes(IEnumerable<double> availableMm, IEnumerable<double> wantedMm,
                                                double tolMm = SIZE_TOL_MM)
        {
            List<double> available = availableMm.ToList();
            var res = new List<double>();
            foreach (double w in Py.Sorted(wantedMm.Distinct()))
            {
                bool hit = false;
                foreach (double a in available)
                {
                    if (Math.Abs(a - w) <= tolMm)
                    {
                        hit = true;
                        break;
                    }
                }
                if (!hit) res.Add(w);
            }
            return res;
        }

        /// <summary>
        /// (size to use, exact) - the available nominal a conduit should take
        /// for a pipe of wantMm: the within-tolerance match when one exists
        /// (exact = true), else the nearest available (exact = false, the
        /// caller reports the snap). (null, false) when nothing is available.
        /// </summary>
        public static (double? Size, bool Exact) PickSize(IEnumerable<double> availableMm, double wantMm,
                                                          double tolMm = SIZE_TOL_MM)
        {
            List<double> available = availableMm.ToList();
            foreach (double a in available)
            {
                if (Math.Abs(a - wantMm) <= tolMm) return (a, true);
            }
            return (NearestSize(available, wantMm), false);
        }
    }
}
