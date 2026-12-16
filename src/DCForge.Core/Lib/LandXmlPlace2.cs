using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using DCForge.Core;

namespace DCForge.Lib
{
    /// <summary>
    /// Place Revit pipes from a LandXML export - a direct port of the proven
    /// HEL18 Dynamo node (port of lib/pymep_landxml_place2.py). This half is
    /// pure: the survey transform, the choice between the candidate
    /// transforms and the pieces of the placer that need no Revit. The Revit
    /// half lives in src/DCForge/Lib/LandXmlPlace2.Revit.cs.
    ///
    ///   * survey -> internal transform: the explicit survey transform from
    ///     Settings first (falls back to the site defaults baked in below); if
    ///     that leaves coordinates out of Revit's workable range (the offsets
    ///     belong to another site), automatically try the model's OWN survey
    ///     position (ActiveProjectLocation.GetProjectPosition) before giving
    ///     up. The fallback replaces only the plan offsets/rotation - Z always
    ///     keeps the explicit off_z convention so pipes and structures share
    ///     one vertical datum;
    ///   * coordinate-range guard so a non-georeferenced model can never
    ///     trigger the "protect your project from corruption" abort;
    ///   * three isolated transactions - create pipes (+worksets), set Marks,
    ///     set diameters (snapped to the pipe type's available sizes) - so the
    ///     risky diameter step is last and can't lose the pipes/marks;
    ///   * short-curve skip (~0.78 mm), diameter from the LandXML bore, Mark
    ///     from the LandXML pipe name.
    ///
    /// The transform constants are the HEL18 values verified against the
    /// model's Survey Point. If a future site differs, change them in Settings
    /// (or pass them in). ROT_DEG is the one value that flips the network's
    /// rotation.
    /// </summary>
    public static partial class LandXmlPlace2
    {
        // ===================================================================
        // Explicit survey transform (fallback when model isn't georeferenced
        // AND when Settings has no override). These are SITE DEFAULTS - the
        // live values come from Settings (Config.GetLandXmlSurveyTransform),
        // so moving sites needs NO code edit. Current defaults: HNU1A.
        //   E 3,498,151.6589   N 5,554,088.8918   Z0 0.0   True North 40.36 deg
        // ROTATION SIGN unverified: if a network comes in rotated/mirrored
        // wrong, negate the rotation in Settings (landxml_rot_deg).
        // ===================================================================
        public const double HEL18_OFF_E_M = 3498151.6589;
        public const double HEL18_OFF_N_M = 5554088.8918;
        // Z offset = 0: pipes are placed at their TRUE (absolute / AOD)
        // elevations, the same values written into the manholes' rim/invert
        // parameters - so the two reference one datum.
        public const double HEL18_OFF_Z_M = 0.0;
        public const double HEL18_ROT_DEG = 40.36;

        // Transform selection. The model's georeference and the explicit
        // transform can disagree on the VERTICAL datum, which made pipes and
        // structures land on different Z. To guarantee pipes and structures
        // ALWAYS share one transform, prefer the explicit transform. True
        // promotes the model-derived transform to FIRST choice. Either way the
        // OTHER transform is tried automatically when the preferred one leaves
        // the coordinates outside Revit's workable range (see
        // ChooseSurveyTransform). Not a const, so that testing it in an `if`
        // compiles without an unreachable-code warning.
        public static readonly bool USE_MODEL_GEOREFERENCE = false;

        /// <summary>Revit gets unstable beyond ~16 km (~52,500 ft) from the internal origin.</summary>
        public const double LIMIT_FT = 52500.0;

        /// <summary>Revit short-curve tolerance (~0.78 mm); shorter pipes are invalid.</summary>
        public const double MIN_PIPE_LEN_FT = 0.0026;

        private static readonly Regex BracketGroupRe = new Regex(@"\s*\([^)]*\)", RegexOptions.CultureInvariant);

        /// <summary>
        /// Strip the bracketed network suffix (and any other parenthetical
        /// group) from a LandXML name, so 'SW56 (HEL18 - STORM WATER)' becomes
        /// 'SW56'.
        /// </summary>
        public static string CleanMark(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            return Py.Strip(BracketGroupRe.Replace(name, ""));
        }

        // -------------------------------------------------------------------
        // the survey transform
        // -------------------------------------------------------------------

        /// <summary>
        /// A survey-grid metres -> internal feet transform (what
        /// make_survey_fn returns). The result stands in for the Revit XYZ
        /// the Python built; the Revit half turns it into one with ToXyz.
        /// </summary>
        public delegate (double X, double Y, double Z) SurveyFn(double eM, double nM, double zM);

        // math.radians / math.degrees exactly as IronPython 2.7 computes them
        // (x * (pi / 180) and x / (pi / 180)). Py.Radians and Py.Degrees
        // multiply and divide in another order and land one bit away for about
        // a quarter of all angles - too loose for the one rotation every
        // coordinate goes through.
        private const double DegreesToRadians = Math.PI / 180.0;

        private static double Radians(double degrees)
        {
            return degrees * DegreesToRadians;
        }

        private static double Degrees(double radians)
        {
            double d = radians / DegreesToRadians;
            // IronPython: OverflowError 'math range error' when a finite angle overflows
            if (double.IsInfinity(d) && !double.IsInfinity(radians)) throw new OverflowException("math range error");
            return d;
        }

        /// <summary>
        /// survey-grid metres -> internal-feet transform: subtract the E/N
        /// offset, rotate by rot_deg, drop by z0_m. The ONE formula every
        /// placer uses, whichever source the offsets came from.
        /// </summary>
        public static SurveyFn MakeSurveyFn(double e0M, double n0M, double rotDeg, double z0M)
        {
            double th = Radians(rotDeg);
            double c = Math.Cos(th), s = Math.Sin(th);
            // math.cos of an infinite angle raises in Python (ValueError: math domain error); .NET hands back NaN
            if (double.IsNaN(c) && !double.IsNaN(th)) throw new ValueError("math domain error");

            return (eM, nM, zM) =>
            {
                double dx = eM - e0M;
                double dy = nM - n0M;
                return ((dx * c - dy * s) / 0.3048,
                        (dx * s + dy * c) / 0.3048,
                        (zM - z0M) / 0.3048);
            };
        }

        /// <summary>
        /// The MakeSurveyFn z0_m that measures the export's site levels ABOVE
        /// a datum level at <paramref name="levelElevFt"/> INTERNAL feet:
        /// z_internal = level + z_site, so a 47.85 m invert lands 47.85 m over
        /// the level and displayed elevations read the site values (the same
        /// convention as the Lines to Pipes work-plane datum).
        /// </summary>
        public static double DatumOffZM(double levelElevFt)
        {
            return -levelElevFt * 0.3048;
        }

        // -------------------------------------------------------------------
        // the model's own georeference
        // -------------------------------------------------------------------

        /// <summary>What ModelSurveyPosition reads off a Revit ProjectPosition (shared feet, radians).</summary>
        public interface IProjectPosition
        {
            double EastWest { get; }
            double NorthSouth { get; }
            double Elevation { get; }
            double Angle { get; }
        }

        /// <summary>A Revit ProjectLocation: the shared position of a point given in internal feet (null when it has none).</summary>
        public interface IProjectLocation
        {
            IProjectPosition GetProjectPosition(double x, double y, double z);
        }

        /// <summary>
        /// The one thing ModelSurveyPosition needs of a document. The Revit
        /// half wraps a Document in it (LandXmlPlace2.SurveyDoc); the tests
        /// stand a fake in its place.
        /// </summary>
        public interface ISurveyDoc
        {
            IProjectLocation ActiveProjectLocation { get; }
        }

        /// <summary>
        /// (e0_m, n0_m, rot_deg, elev0_m) for MakeSurveyFn, from the model's
        /// own georeference: the survey coordinates of the internal origin,
        /// the rotation that maps survey deltas onto the internal axes, and
        /// the SHARED elevation of the internal origin in metres (the model's
        /// own vertical georeference - how far the shared coordinate system
        /// already lifts internal Z=0).
        ///
        /// The rotation direction is MEASURED, never assumed:
        /// GetProjectPosition is evaluated at the internal origin AND at a
        /// probe point on the internal +X axis, which pins the
        /// internal->shared angle down unambiguously. MakeSurveyFn rotates
        /// survey deltas INTO the internal frame, so it needs the negation of
        /// that measured angle - feeding +ProjectPosition.Angle straight in
        /// spun the site the wrong way round the internal origin. Null when
        /// unavailable (no location, or the call fails).
        /// </summary>
        public static (double e0M, double n0M, double rotDeg, double elev0M)? ModelSurveyPosition(ISurveyDoc doc)
        {
            try
            {
                IProjectLocation loc = doc.ActiveProjectLocation;
                if (loc == null) return null;
                IProjectPosition pos = loc.GetProjectPosition(0.0, 0.0, 0.0);
                if (pos == null) return null;
                double thFwd = pos.Angle;   // documented internal->shared rotation
                try
                {
                    IProjectPosition px = loc.GetProjectPosition(1000.0, 0.0, 0.0);
                    if (px != null)
                        thFwd = Math.Atan2(px.NorthSouth - pos.NorthSouth, px.EastWest - pos.EastWest);
                }
                catch (Exception) { }
                return (pos.EastWest * 0.3048, pos.NorthSouth * 0.3048,
                        -Degrees(thFwd), pos.Elevation * 0.3048);
            }
            catch (Exception)
            {
                return null;
            }
        }

        // -------------------------------------------------------------------
        // choosing between the candidate transforms
        // -------------------------------------------------------------------

        /// <summary>
        /// Try the candidate survey->internal transforms in order and return
        /// (pts, max_abs, mode, tried) for the first one that lands every
        /// coordinate inside Revit's workable range (~16 km from the origin).
        ///
        /// Order: the explicit Settings transform first (the verified site
        /// frame), then the transform derived from the model's own survey
        /// position as an automatic fallback for models whose Settings offsets
        /// belong to another site. USE_MODEL_GEOREFERENCE (or
        /// <paramref name="preferModel"/>) promotes the model-derived
        /// transform to first choice instead.
        ///
        /// Used by BOTH the pipe placer and the structure placer so the two
        /// always make the same choice for the same data. When nothing fits,
        /// the result of the closest attempt is returned (the caller raises
        /// via SurveyTransformError); tried lists every (mode, max_abs)
        /// attempt. <paramref name="transformAll"/> maps a transform to
        /// (its points, the largest absolute coordinate in feet).
        /// </summary>
        public static (TPts pts, double maxAbs, string mode, List<(string mode, double maxAbs)> tried)
            ChooseSurveyTransform<TPts>(Func<SurveyFn, (TPts pts, double maxAbs)> transformAll,
                                        SurveyFn toModel, SurveyFn toExplicit, bool hasModel,
                                        bool? preferModel = null)
        {
            bool useModelFirst = preferModel == null ? USE_MODEL_GEOREFERENCE : preferModel.Value;
            var attempts = new List<(string mode, SurveyFn fn)>();
            if (hasModel && useModelFirst)
                attempts.Add(("model project position (Manage > Coordinates)", toModel));
            attempts.Add(("explicit survey transform (Settings)", toExplicit));
            if (hasModel && !useModelFirst)
                attempts.Add(("model project position (auto fallback - the Settings E/N " +
                              "offset doesn't match this model)", toModel));

            var tried = new List<(string mode, double maxAbs)>();
            bool haveBest = false;
            TPts bestPts = default(TPts);
            double bestAbs = 0.0;
            string bestMode = null;
            foreach ((string mode, SurveyFn fn) in attempts)
            {
                (TPts pts, double maxAbs) = transformAll(fn);
                tried.Add((mode, maxAbs));
                if (!haveBest || maxAbs < bestAbs)
                {
                    haveBest = true;
                    bestPts = pts;
                    bestAbs = maxAbs;
                    bestMode = mode;
                }
                if (maxAbs <= LIMIT_FT) return (pts, maxAbs, mode, tried);
            }
            return (bestPts, bestAbs, bestMode, tried);
        }

        /// <summary>
        /// Build the RuntimeError raised when no transform brings
        /// <paramref name="what"/> (e.g. 'pipe coordinates') into range.
        /// Reports every attempt, the data extents and a concrete suggested
        /// E/N offset so the fix is one paste in Settings instead of
        /// guesswork. The caller throws it.
        /// </summary>
        public static RuntimeError SurveyTransformError(string what, IEnumerable<(string mode, double maxAbs)> tried,
                                                        IEnumerable<(double e, double n)> enPairs,
                                                        double offEM, double offNM)
        {
            var lines = new List<string>
            {
                Py.Fmt("No survey transform brings the {} inside Revit's workable " +
                       "range (~16 km from the internal origin):", what),
            };
            foreach ((string mode, double maxAbs) in tried)
                lines.Add(Py.Fmt("  - {}: {:.0f} km from the origin", mode, maxAbs * 0.0003048));
            List<(double e, double n)> pairs = enPairs == null ? new List<(double e, double n)>() : enPairs.ToList();
            if (pairs.Count > 0)
            {
                List<double> es = pairs.Select(p => p.e).ToList();
                List<double> ns = pairs.Select(p => p.n).ToList();
                lines.Add("");
                lines.Add("LandXML data extents (survey metres):");
                lines.Add(Py.Fmt("  E {:.1f} .. {:.1f}   N {:.1f} .. {:.1f}",
                                 Min(es), Max(es), Min(ns), Max(ns)));
                lines.Add("Suggested E/N offset (data midpoint):");
                lines.Add(Py.Fmt("  E {:.4f}   N {:.4f}",
                                 (Min(es) + Max(es)) / 2.0, (Min(ns) + Max(ns)) / 2.0));
            }
            lines.Add("");
            lines.Add(Py.Fmt(
                "Fix: open Settings > Pipes-Coordinates > Set LandXML survey origin " +
                "and set the E/N offset to this model's Project Base Point (survey " +
                "E/N in metres), or to the suggested offset above. Alternatively " +
                "georeference the model (Project Base Point at the real site survey " +
                "E/N) and the fallback above will pick it up. Current offset: " +
                "E {:.4f}  N {:.4f}.", offEM, offNM));
            return new RuntimeError(string.Join("\n", lines));
        }

        // Python's min() / max(): the first value stays unless a later one is
        // strictly smaller / larger (so a NaN behaves as it did there).
        private static double Min(List<double> values)
        {
            double best = values[0];
            for (int i = 1; i < values.Count; i++)
                if (values[i] < best) best = values[i];
            return best;
        }

        private static double Max(List<double> values)
        {
            double best = values[0];
            for (int i = 1; i < values.Count; i++)
                if (values[i] > best) best = values[i];
            return best;
        }

        /// <summary>log(msg) when there is a log.</summary>
        public static void Say(Action<string> log, string msg)
        {
            if (log != null) log(msg);
        }

        // -------------------------------------------------------------------
        // the Revit-free steps of place_landxml_pipes
        // (rows are the dicts of DashboardPipes.PlacementRows: name, network,
        //  dia_mm, sx, sy, sz, ex, ey, ez - survey-grid metres)
        // -------------------------------------------------------------------

        /// <summary>d[key]: KeyError when the row has no such key.</summary>
        private static object Item(IDictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v)) throw new KeyError(key);
            return v;
        }

        /// <summary>d.get(key).</summary>
        private static object GetOrNone(IDictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) ? v : null;
        }

        /// <summary>
        /// A row value used in arithmetic. Any number passes (a bool counts,
        /// as in Python); text or None is the TypeError Python raised - a
        /// ValueError here, the framework has no TypeError.
        /// </summary>
        private static double Number(object v)
        {
            double d;
            if (v == null || v is string || !Py.TryFloat(v, out d))
            {
                string kind = v == null ? "NoneType" : v is string ? "str" : v.GetType().Name;
                throw new ValueError("unsupported operand type(s) for -: '" + kind + "' and 'float'");
            }
            return d;
        }

        /// <summary>
        /// The rows place_landxml_pipes works on: all of them, or only those
        /// whose network is in <paramref name="netFilter"/> (null = no filter).
        /// </summary>
        public static List<IDictionary<string, object>> WorkRows(IEnumerable<IDictionary<string, object>> rows,
                                                                ICollection<string> netFilter)
        {
            var work = new List<IDictionary<string, object>>();
            foreach (IDictionary<string, object> r in rows)
            {
                object net = GetOrNone(r, "network");
                if (!Py.Truthy(net)) net = "";
                // a network that is not text can never be one of the chosen names
                if (netFilter != null && !(net is string && netFilter.Contains((string)net))) continue;
                work.Add(r);
            }
            return work;
        }

        /// <summary>
        /// The transform_all step of place_landxml_pipes: every row's two
        /// ends through <paramref name="fn"/>, with its diameter, name and
        /// network (name and network "" when empty), and the largest absolute
        /// coordinate reached, in feet.
        /// </summary>
        public static (List<((double X, double Y, double Z) p0, (double X, double Y, double Z) p1, object dia, object name, object net)> pts, double maxAbs)
            TransformAll(IEnumerable<IDictionary<string, object>> work, SurveyFn fn)
        {
            var pts = new List<((double X, double Y, double Z) p0, (double X, double Y, double Z) p1, object dia, object name, object net)>();
            double mAbs = 0.0;
            foreach (IDictionary<string, object> r in work)
            {
                object sx = Item(r, "sx"), sy = Item(r, "sy"), sz = Item(r, "sz");
                (double X, double Y, double Z) p0 = fn(Number(sx), Number(sy), Number(sz));
                object ex = Item(r, "ex"), ey = Item(r, "ey"), ez = Item(r, "ez");
                (double X, double Y, double Z) p1 = fn(Number(ex), Number(ey), Number(ez));
                object name = GetOrNone(r, "name");
                object net = GetOrNone(r, "network");
                pts.Add((p0, p1, GetOrNone(r, "dia_mm"), Py.Truthy(name) ? name : "", Py.Truthy(net) ? net : ""));
                foreach ((double X, double Y, double Z) p in new[] { p0, p1 })
                {
                    // max(abs(p.X), abs(p.Y), abs(p.Z)) the way Python picks it
                    double mm = Math.Abs(p.X);
                    if (Math.Abs(p.Y) > mm) mm = Math.Abs(p.Y);
                    if (Math.Abs(p.Z) > mm) mm = Math.Abs(p.Z);
                    if (mm > mAbs) mAbs = mm;
                }
            }
            return (pts, mAbs);
        }

        /// <summary>The survey (E, N) of every row's start, then of every row's end - the extents SurveyTransformError reports.</summary>
        public static List<(double e, double n)> EnPairs(IEnumerable<IDictionary<string, object>> work)
        {
            List<IDictionary<string, object>> rows = work.ToList();
            var pairs = new List<(double e, double n)>();
            foreach (IDictionary<string, object> r in rows) pairs.Add((Number(Item(r, "sx")), Number(Item(r, "sy"))));
            foreach (IDictionary<string, object> r in rows) pairs.Add((Number(Item(r, "ex")), Number(Item(r, "ey"))));
            return pairs;
        }

        /// <summary>
        /// The snap_ft step of place_landxml_pipes: the available size (ft)
        /// nearest to a LandXML bore in mm - the FIRST of two equally near
        /// ones, in the order of <paramref name="avail"/>. Null when there is
        /// no bore or nothing to snap to; a bore that is not a number is a
        /// ValueError, exactly where float() raised.
        /// </summary>
        public static double? SnapFt(object diaMm, IList<double> avail)
        {
            if (!Py.Truthy(diaMm) || avail == null || avail.Count == 0) return null;
            double raw = RevitUtil.Mm2Ft(Py.Float(diaMm));
            double? best = null;
            double? bd = null;
            foreach (double sz in avail)
            {
                double d = Math.Abs(sz - raw);
                if (bd == null || d < bd.Value)
                {
                    bd = d;
                    best = sz;
                }
            }
            return best;
        }

        // -------------------------------------------------------------------
        // IronPython's set order
        // -------------------------------------------------------------------
        // _routing_sizes_ft collects the pipe type's sizes in a Python set and
        // snap_ft walks that set: between two sizes exactly as far from the
        // bore, the one the set yields first wins. A set of numbers is NOT
        // walked in insertion order, so the order is reproduced here from
        // IronPython 2.7's own set (SetStorage): an open-addressing table of
        // 8 slots, slot = hash & (slots - 1), linear probing, doubled (and
        // refilled in slot order) once more than 70 % full; iteration is slot
        // order.

        /// <summary>
        /// The order IronPython 2.7 iterates a set of floats that was filled
        /// by adding <paramref name="items"/> one by one (duplicates dropped).
        /// </summary>
        public static List<double> SetOrder(IEnumerable<double> items)
        {
            return SetOrderOf(items, HashOf, (a, b) => a == b);
        }

        /// <summary>
        /// The order IronPython 2.7 iterates a set of ints that was filled by
        /// adding <paramref name="items"/> one by one (duplicates dropped).
        /// </summary>
        public static List<long> SetOrder(IEnumerable<long> items)
        {
            return SetOrderOf(items, HashOf, (a, b) => a == b);
        }

        /// <summary>hash(x) of a Python float under IronPython 2.7.</summary>
        private static int HashOf(double d)
        {
            if (d % 1.0 == 0.0)
            {
                // a whole number hashes like the int / long it equals
                if (-2147483648.0 <= d && d <= 2147483647.0) return (int)d;
                if (-9223372036854775808.0 <= d && d < 9223372036854775808.0) return HashOf((long)d);
                if (0.0 < d && d < 18446744073709551616.0)
                {
                    ulong u = (ulong)d;
                    return unchecked((int)u + (int)(u >> 32));
                }
                // wider still, IronPython hashes a BigInteger - different on every .NET runtime, and no pipe is 10^19 ft wide
            }
            if (double.IsInfinity(d)) return d > 0.0 ? 314159 : -271828;
            if (double.IsNaN(d)) return 0;
            long bits = BitConverter.DoubleToInt64Bits(d);
            return unchecked((int)bits ^ (int)(bits >> 32));
        }

        /// <summary>hash(x) of a Python int / long under IronPython 2.7.</summary>
        private static int HashOf(long x)
        {
            if (int.MinValue <= x && x <= int.MaxValue) return (int)x;
            unchecked
            {
                long num = x;
                if (num < 0) num *= -1;
                int h = (int)num + (int)(num >> 32);
                return x < 0 ? -h : h;
            }
        }

        private static List<T> SetOrderOf<T>(IEnumerable<T> items, Func<T, int> hash, Func<T, T, bool> same)
        {
            T[] slots = null;
            int[] hashes = null;
            bool[] used = null;
            int count = 0, maxCount = 0;
            foreach (T item in items)
            {
                if (slots == null)
                {
                    slots = new T[8];
                    hashes = new int[8];
                    used = new bool[8];
                    maxCount = 5;
                }
                if (!SetPut(slots, hashes, used, item, hash(item), same)) continue;
                count++;
                if (count <= maxCount) continue;
                // grow: twice the slots, refilled in slot order
                int n = slots.Length << 1;
                var slots2 = new T[n];
                var hashes2 = new int[n];
                var used2 = new bool[n];
                for (int i = 0; i < slots.Length; i++)
                    if (used[i]) SetPut(slots2, hashes2, used2, slots[i], hashes[i], same);
                slots = slots2;
                hashes = hashes2;
                used = used2;
                maxCount = (int)(n * 0.7);
            }
            var res = new List<T>();
            if (slots != null)
                for (int i = 0; i < slots.Length; i++)
                    if (used[i]) res.Add(slots[i]);
            return res;
        }

        /// <summary>Put one item into the table; false when it is already there.</summary>
        private static bool SetPut<T>(T[] slots, int[] hashes, bool[] used, T item, int hashCode, Func<T, T, bool> same)
        {
            int index = hashCode & (slots.Length - 1);
            for (int probes = 0; probes < slots.Length; probes++)
            {
                if (!used[index])
                {
                    hashes[index] = hashCode;
                    slots[index] = item;
                    used[index] = true;
                    return true;
                }
                if (hashes[index] == hashCode && same(item, slots[index])) return false;
                index++;
                if (index == slots.Length) index = 0;
            }
            return false;   // never reached: the table grows long before it is full
        }
    }
}
