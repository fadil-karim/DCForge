using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Export Manholes - the pure parts of the manhole JSON export, shared
    /// with the tests (port of lib/pymep_manhole_export.py). Nothing here
    /// touches the Revit API; the command feeds it plain numbers and strings.
    ///
    /// The JSON contract (the Manhole Plan web tool's importer depends on it,
    /// units millimetres):
    ///
    ///   {"units": "mm", "source": "(document path)",
    ///    "families": [{"family": "(name)",
    ///                  "planes": [{"name": "a1", "axis": "a",
    ///                              "normal": [nx, ny, nz],
    ///                              "offset_mm": (signed distance from the
    ///                                            family origin along normal),
    ///                              "origin_mm": [x, y, z]}],
    ///                  "instances": [{"id": (int), "mark": "(Mark)" | null,
    ///                                 "type": "(type name)",
    ///                                 "origin_mm": [x, y, z],
    ///                                 "family_x_axis": [x, y, z],
    ///                                 "family_y_axis": [x, y, z],
    ///                                 "rotation_deg": (family X in project XY),
    ///                                 "mirrored": true | false,
    ///                                 "params": {"obstacle_around": true|false|null,
    ///                                            "obstacle_under": ...,
    ///                                            "obstacle_over": ...}}],
    ///                  "param_defaults": {same three keys - the family's
    ///                                     default (the "(default)" column of
    ///                                     the Family Types dialog)}}]}
    ///
    /// Planes exported, by exact name (case-insensitive): a1-a7, b1-b7, z1-z6
    /// and the six (axis)_conduit_boundary_(n) planes; every other reference
    /// plane is ignored.
    ///
    /// The obstacle flags are the family's Yes/No instance parameters
    /// obstacle_around / obstacle_under / obstacle_over, matched
    /// case-insensitively; the misspelling "obstable_..." found in the family
    /// is accepted and written under the correct key. A flag the instance does
    /// not carry is null. "params" and "param_defaults" are additions to the
    /// original contract - every earlier key is unchanged.
    ///
    /// Records are JObj / JArr with the keys in the order the Python wrote
    /// them down.
    /// </summary>
    public static class ManholeExport
    {
        // re.I - culture-invariant here, so a Turkish Windows reads "A_CONDUIT_BOUNDARY_1" too
        public static readonly Regex NAME_RE = new Regex(
            @"^(?:[abz]\d+|[abz]_conduit_boundary_\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public const string EXPECTED_PLANES =
            "a1-a7, b1-b7, z1-z6, a_conduit_boundary_1/2, " +
            "b_conduit_boundary_1/2, z_conduit_boundary_1/2";

        public const double MM_PER_FOOT = 304.8;

        public static readonly string[] OBSTACLE_PARAMS = { "obstacle_around", "obstacle_under", "obstacle_over" };

        /// <summary>
        /// The JSON key a family parameter name maps to, or null when it is
        /// not one of the obstacle flags. Case-insensitive; 'obstable_' (the
        /// family's misspelling) counts as 'obstacle_'.
        /// </summary>
        public static string ParamKey(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string key = Py.Strip(Py.Fmt("{0}", name)).ToLowerInvariant().Replace("obstable_", "obstacle_");
            return Array.IndexOf(OBSTACLE_PARAMS, key) >= 0 ? key : null;
        }

        /// <summary>A Yes/No parameter value (int, bool or null) as true / false / null.</summary>
        public static bool? AsFlag(object value)
        {
            if (value == null) return null;
            // int(value) != 0, and bool(value) where int() raises TypeError / ValueError
            if (value is bool) return (bool)value;
            if (value is int) return (int)value != 0;
            if (value is long) return (long)value != 0L;
            if (value is short || value is byte || value is sbyte || value is ushort || value is uint || value is ulong)
                return Convert.ToDecimal(value, Py.Inv) != 0m;
            if (value is double || value is float || value is decimal)
            {
                double d = Convert.ToDouble(value, Py.Inv);
                if (double.IsNaN(d)) return true;            // int(nan): ValueError -> bool(nan)
                // int(inf) is an OverflowError, which the Python does not catch
                if (double.IsInfinity(d)) throw new OverflowException("cannot convert float infinity to integer");
                return Math.Truncate(d) != 0.0;
            }
            var s = value as string;
            if (s != null)
            {
                long n;
                return Py.TryInt(s, out n) ? n != 0L : Py.Truthy(s);
            }
            return Py.Truthy(value);
        }

        /// <summary>
        /// {"obstacle_around": true|false|null, ...} from {parameter name:
        /// value} - every key present, null when the parameter is missing.
        /// </summary>
        public static JObj ObstacleFlags(IEnumerable<KeyValuePair<string, object>> namedValues)
        {
            var res = new JObj();
            foreach (string k in OBSTACLE_PARAMS) res[k] = null;
            if (namedValues == null) return res;
            foreach (KeyValuePair<string, object> kv in namedValues)
            {
                string key = ParamKey(kv.Key);
                if (key != null && res[key] == null) res[key] = AsFlag(kv.Value);
            }
            return res;
        }

        /// <summary>True when a reference plane's name is one the export records.</summary>
        public static bool PlaneWanted(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return NAME_RE.IsMatch(Py.Strip(Py.Fmt("{0}", name)));
        }

        /// <summary>'a', 'b' or 'z' - the first letter of a wanted plane name.</summary>
        public static string PlaneAxis(string name)
        {
            return Py.Strip(Py.Fmt("{0}", name))[0].ToString().ToLowerInvariant();
        }

        public static JArr RoundVec(double x, double y, double z, int places = 6)
        {
            return new JArr { Py.Round(x, places), Py.Round(y, places), Py.Round(z, places) };
        }

        /// <summary>Fallback unit conversion when the command cannot use UnitUtils.</summary>
        public static double FeetToMm(double v, int places = 2)
        {
            return Py.Round(v * MM_PER_FOOT, places);
        }

        /// <summary>
        /// Signed distance of a plane from the family origin along its
        /// normal: origin . normal (same units as origin).
        /// </summary>
        public static double PlaneOffset((double X, double Y, double Z) origin, (double X, double Y, double Z) normal)
        {
            return origin.X * normal.X + origin.Y * normal.Y + origin.Z * normal.Z;
        }

        /// <summary>
        /// One plane entry. origin / normal are (x, y, z) in internal units;
        /// toMm converts one internal length to rounded millimetres.
        /// </summary>
        public static JObj PlaneRecord(string name, (double X, double Y, double Z) origin,
                                       (double X, double Y, double Z) normal, Func<double, double> toMm)
        {
            var r = new JObj();
            r["name"] = Py.Strip(Py.Fmt("{0}", name));
            r["axis"] = PlaneAxis(name);
            r["normal"] = RoundVec(normal.X, normal.Y, normal.Z);
            r["offset_mm"] = toMm(PlaneOffset(origin, normal));
            r["origin_mm"] = new JArr { toMm(origin.X), toMm(origin.Y), toMm(origin.Z) };
            return r;
        }

        /// <summary>
        /// Planes ordered by axis then name - a1..a7, a_conduit_boundary_1..,
        /// b.., z.. - the order the reference script produced.
        /// </summary>
        public static List<JObj> SortPlanes(IEnumerable<JObj> records)
        {
            return Py.Sorted(records, r => (r["axis"], r["name"]));
        }

        /// <summary>Degrees of the family X axis in the project XY plane.</summary>
        public static double RotationDeg((double X, double Y, double Z) basisX)
        {
            return Py.Round(Py.Degrees(Math.Atan2(basisX.Y, basisX.X)), 3);
        }

        /// <summary>
        /// One placed-instance entry from plain values (internal units).
        /// parameters: {parameter name: value} of the instance's parameters,
        /// from which the obstacle flags are picked.
        /// </summary>
        public static JObj InstanceRecord(long elemId, string mark, string typeName,
                                          (double X, double Y, double Z) origin,
                                          (double X, double Y, double Z) basisX,
                                          (double X, double Y, double Z) basisY,
                                          bool mirrored, Func<double, double> toMm,
                                          IEnumerable<KeyValuePair<string, object>> parameters = null)
        {
            var r = new JObj();
            r["id"] = elemId;
            r["mark"] = string.IsNullOrEmpty(mark) ? null : mark;
            r["type"] = Py.Fmt("{0}", typeName);
            r["origin_mm"] = new JArr { toMm(origin.X), toMm(origin.Y), toMm(origin.Z) };
            r["family_x_axis"] = RoundVec(basisX.X, basisX.Y, basisX.Z);
            r["family_y_axis"] = RoundVec(basisY.X, basisY.Y, basisY.Z);
            r["rotation_deg"] = RotationDeg(basisX);
            r["mirrored"] = mirrored;
            r["params"] = ObstacleFlags(parameters);
            return r;
        }

        /// <summary>
        /// paramDefaults: {parameter name: default value} read from the
        /// family document; the obstacle flags are picked from it.
        /// </summary>
        public static JObj FamilyRecord(string name, IEnumerable<JObj> planes, IEnumerable<JObj> instances = null,
                                        IEnumerable<KeyValuePair<string, object>> paramDefaults = null)
        {
            var r = new JObj();
            r["family"] = Py.Fmt("{0}", name);
            r["planes"] = JArr.From(SortPlanes(planes));
            r["instances"] = JArr.From(instances);
            r["param_defaults"] = ObstacleFlags(paramDefaults);
            return r;
        }

        /// <summary>
        /// The whole file: only families that carry at least one wanted
        /// plane are kept.
        /// </summary>
        public static JObj ExportDocument(string source, IEnumerable<JObj> families)
        {
            var kept = new JArr();
            foreach (JObj f in families)
            {
                if (f != null && f.Count > 0 && Py.Truthy(f.Get("planes"))) kept.Add(f);
            }
            var d = new JObj();
            d["units"] = "mm";
            d["source"] = Py.Fmt("{0}", string.IsNullOrEmpty(source) ? "" : source);
            d["families"] = kept;
            return d;
        }

        /// <summary>
        /// '(model name)-manholes.json' from a document title, with a
        /// trailing .rvt / .rfa dropped.
        /// </summary>
        public static string DefaultFileName(string title)
        {
            string name = Py.Strip(Py.Fmt("{0}", string.IsNullOrEmpty(title) ? "model" : title));
            string low = name.ToLowerInvariant();
            foreach (string ext in new[] { ".rvt", ".rfa" })
            {
                if (Py.EndsWith(low, ext))
                {
                    name = Py.Slice(name, null, -ext.Length);
                    break;
                }
            }
            return Py.Fmt("{0}-manholes.json", name.Length > 0 ? name : "model");
        }

        /// <summary>A picked path that lacks .json gets it.</summary>
        public static string EnsureJsonExt(string path)
        {
            string p = Py.Fmt("{0}", string.IsNullOrEmpty(path) ? "" : path);
            if (p.Length == 0) return p;
            return Py.EndsWith(p.ToLowerInvariant(), ".json") ? p : p + ".json";
        }

        /// <summary>The closing alert.</summary>
        public static string SummaryText(int families, int instances, string path, bool familyDoc = false)
        {
            if (families == 0)
            {
                return Py.Fmt("No family with the manhole plane convention was found.\n\n" +
                              "Expected reference planes named: {0}.\n\n" +
                              "Nothing was written.", EXPECTED_PLANES);
            }
            string what = familyDoc ? "family document" : "project";
            return Py.Fmt("Exported from the {0}:\n\n" +
                          "  {1} family(ies) with the plane convention\n" +
                          "  {2} placed instance(s)\n\n" +
                          "{3}", what, families, instances, path);
        }
    }
}
