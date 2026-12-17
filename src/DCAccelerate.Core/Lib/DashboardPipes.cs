using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Port of lib/pymep_dashboard_pipes.py - read PIPE exports from the
    /// OttomanLabs utilities dashboard and shape them for the LandXML pipe
    /// placer.
    ///
    /// The dashboard's EXPORT button produces JSON; pipes are expected as
    /// kind "ol-utilities-pipes" with the same envelope as the structures
    /// export (source / generated / epsg / origin / scope / count). This
    /// module is deliberately tolerant about the row schema so viewer
    /// versions can vary:
    ///
    ///   * start/end as nested dicts ({"start": {"easting","northing","z_m"}, ...})
    ///     or flat keys (start_easting/..., sx/sy/sz/ex/ey/ez, x1/y1/z1/x2/y2/z2);
    ///   * diameter as dia_mm / diameter_mm / dia_m / diameter_m; rectangular
    ///     duct banks (shape "box"/"r", width x height) are kept but flagged
    ///     non-circular - the pipe placer only places circular runs (duct
    ///     banks belong to the Encasement workflow);
    ///   * coordinates in absolute survey metres; when every value is small
    ///     and the export carries an origin, they are treated as
    ///     dashboard-local metres and the origin is added.
    ///
    /// Placement itself reuses LandXmlPlace2.PlaceLandXmlPipes unchanged, so
    /// Place Pipes behaves exactly like the LandXML Model Pipes button.
    ///
    /// The whole module is pure (no Revit) - rows are ordered dicts (JObj)
    /// with the Python's keys, so they feed PlaceLandXmlPipes and
    /// PipeSizes.AddSizesToSegment as they are.
    /// </summary>
    public static class DashboardPipes
    {
        public const string PIPES_EXPORT_KIND = "ol-utilities-pipes";
        public const string STRUCTURES_EXPORT_KIND = "ol-utilities-structures";
        public const string MODEL_EXPORT_KIND = "ol-utilities-model";

        /// <summary>
        /// Anything at or below this is 'dashboard-local metres', not a
        /// survey grid coordinate (real eastings/northings are 6+ digits).
        /// </summary>
        public const double LOCAL_COORD_LIMIT_M = 50000.0;

        /// <summary>float(v), or null when v is None or not a number.</summary>
        public static double? Num(object v)
        {
            if (v == null) return null;
            double d;
            if (Py.TryFloat(v, out d)) return d;
            return null;
        }

        /// <summary>The first value of <paramref name="keys"/> in <paramref name="d"/> that is not None.</summary>
        public static object First(IDictionary<string, object> d, IEnumerable<string> keys)
        {
            foreach (string k in keys)
            {
                object v;
                if (d.TryGetValue(k, out v) && v != null) return v;
            }
            return null;
        }

        private static readonly Dictionary<string, string[][]> ENDPOINT_KEYS = new Dictionary<string, string[][]>
        {
            {
                "start", new[]
                {
                    new[] { "start_easting", "sx", "x1", "e1" },
                    new[] { "start_northing", "sy", "y1", "n1" },
                    new[] { "start_z_m", "sz", "z1", "start_z" },
                }
            },
            {
                "end", new[]
                {
                    new[] { "end_easting", "ex", "x2", "e2" },
                    new[] { "end_northing", "ey", "y2", "n2" },
                    new[] { "end_z_m", "ez", "z2", "end_z" },
                }
            },
        };

        private static object Get(IDictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) ? v : null;
        }

        /// <summary>
        /// (e, n, z) in metres for "start" / "end", or null when the row has
        /// no readable coordinates. Missing z reads as 0.0.
        /// </summary>
        public static (double e, double n, double z)? Endpoint(IDictionary<string, object> row, string which)
        {
            var nest = Get(row, which) as IDictionary<string, object>;
            if (nest != null)
            {
                double? e0 = Num(First(nest, new[] { "easting", "e", "x" }));
                double? n0 = Num(First(nest, new[] { "northing", "n", "y" }));
                double? z0 = Num(First(nest, new[] { "z_m", "z", "elevation_m", "elev_m" }));
                if (e0 != null && n0 != null)
                    return (e0.Value, n0.Value, z0 ?? 0.0);
            }
            string[][] keys = ENDPOINT_KEYS[which];
            double? e = Num(First(row, keys[0]));
            double? n = Num(First(row, keys[1]));
            double? z = Num(First(row, keys[2]));
            if (e != null && n != null)
                return (e.Value, n.Value, z ?? 0.0);
            return null;
        }

        /// <summary>The row's diameter in mm (dia_mm / diameter_mm, else dia_m / diameter_m x 1000), or null.</summary>
        public static double? DiaMm(IDictionary<string, object> row)
        {
            double? v = Num(First(row, new[] { "dia_mm", "diameter_mm" }));
            if (v != null && v.Value > 0) return v;
            v = Num(First(row, new[] { "dia_m", "diameter_m" }));
            if (v != null && v.Value > 0) return v.Value * 1000.0;
            return null;
        }

        /// <summary>Whether the row is a round pipe: its shape when it names one, else "has a diameter".</summary>
        public static bool IsCircular(IDictionary<string, object> row, double? diaMm)
        {
            object raw = Get(row, "shape");
            string shape = Py.Strip(Py.Truthy(raw) ? Py.Str(raw) : "").ToLowerInvariant();
            if (new[] { "cyl", "c", "circ", "circular", "round" }.Contains(shape)) return true;
            if (new[] { "box", "r", "rect", "rectangular" }.Contains(shape)) return false;
            return diaMm != null && diaMm.Value > 0;
        }

        private static readonly Regex MultiSpace = new Regex(@"\s{2,}");

        /// <summary>
        /// 'Pipe - (2562) (ELV-P1)' with layer 'ELV-P1' -> 'Pipe - 2562'.
        ///
        /// The trailing '(&lt;layer&gt;)' suffix is dropped and leftover
        /// parentheses removed BEFORE the name reaches the placer, because
        /// the LandXML placer's CleanMark strips EVERY bracketed group -
        /// which would collapse all dashboard pipe names to one duplicate
        /// Mark.
        /// </summary>
        public static string MarkName(object name, object layer)
        {
            string nm = Py.Strip(Py.Truthy(name) ? Py.Str(name) : "");
            if (Py.Truthy(layer))
            {
                string suffix = Py.Fmt("({})", layer);
                if (Py.EndsWith(nm, suffix))
                    nm = Py.Strip(nm.Substring(0, nm.Length - suffix.Length));
            }
            nm = nm.Replace("(", "").Replace(")", "");
            return Py.Strip(MultiSpace.Replace(nm, " "));
        }

        /// <summary>
        /// Read a dashboard pipes export. Returns (meta, rows, notes).
        ///
        /// meta:  source / generated / scope / origin / epsg / count / workset_map.
        /// rows:  name (Mark-ready), raw_name, layer, desc, material,
        ///        is_circular, dia_mm, width_m, height_m, length_m, slope,
        ///        and sx/sy/sz/ex/ey/ez in ABSOLUTE survey metres.
        /// notes: human-readable remarks to log (local-origin shift applied,
        ///        rows skipped, unexpected kind...).
        /// </summary>
        public static (JObj meta, List<JObj> rows, List<string> notes) ReadPipesExport(string path)
        {
            // raw bytes decoded as utf-8-sig with "replace", then json.loads
            byte[] bytes = File.ReadAllBytes(path);
            int skip = (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) ? 3 : 0;
            string text = new UTF8Encoding(false, false).GetString(bytes, skip, bytes.Length - skip);
            return ParsePipesExport(Json.Parse(text));
        }

        /// <summary>type(value).__name__ of a parsed JSON value under IronPython.</summary>
        private static string PyTypeName(object value)
        {
            if (value == null) return "NoneType";
            if (value is string) return "str";
            if (value is bool) return "bool";
            if (value is double) return "float";
            if (value is long || value is int) return "int";
            if (value is IDictionary<string, object>) return "dict";
            if (value is JArr) return "list";
            return value.GetType().Name;
        }

        /// <summary>The AttributeError Python raised calling .get on something that is not a dict.</summary>
        private static ValueError NoGet(object value)
        {
            return new ValueError(Py.Fmt("'{}' object has no attribute 'get'", PyTypeName(value)));
        }

        /// <summary>
        /// The body of ReadPipesExport on an already parsed document (what
        /// json.loads returned). Raises ValueError for a structures export
        /// or an export without a 'pipes' list.
        /// </summary>
        public static (JObj meta, List<JObj> rows, List<string> notes) ParsePipesExport(object parsed)
        {
            var data = parsed as IDictionary<string, object>;
            if (data == null) throw NoGet(parsed);   // data.get(...) on a list / str / number

            object kind = Get(data, "kind");
            if (kind is string && (string)kind == STRUCTURES_EXPORT_KIND)
                throw new ValueError(
                    "This is a dashboard STRUCTURES export - it has no pipe " +
                    "geometry. Export MODEL or PIPES from the dashboard, or use " +
                    "Place Structures for structures.");

            object raw = Get(data, "pipes");
            if (raw == null && Get(data, "rows") is JArr)
                raw = Get(data, "rows");
            var rawList = raw as JArr;
            if (rawList == null || rawList.Count == 0)
                throw new ValueError(Py.Fmt(
                    "No 'pipes' list in this export (kind='{}'). Expected a " +
                    "dashboard pipes export (kind '{}').", kind, PIPES_EXPORT_KIND));

            var notes = new List<string>();
            bool isPipes = kind is string && (string)kind == PIPES_EXPORT_KIND;
            if (kind is string && (string)kind == MODEL_EXPORT_KIND)
                notes.Add(Py.Fmt("Combined MODEL export - reading its 'pipes' list " +
                                 "({} pipes).", rawList.Count));
            else if (!isPipes)
                notes.Add(Py.Fmt("Export kind is '{}' (expected '{}') - reading its " +
                                 "'pipes' list anyway.", kind, PIPES_EXPORT_KIND));

            var rows = new List<JObj>();
            int skippedGeo = 0;
            foreach (object item in rawList)
            {
                var p = item as IDictionary<string, object>;
                if (p == null)
                {
                    skippedGeo += 1;
                    continue;
                }
                (double e, double n, double z)? a = Endpoint(p, "start");
                (double e, double n, double z)? b = Endpoint(p, "end");
                if (a == null || b == null)
                {
                    skippedGeo += 1;
                    continue;
                }
                object layer = Get(p, "layer");
                if (!Py.Truthy(layer)) layer = Get(p, "network");
                if (!Py.Truthy(layer)) layer = "(no layer)";
                double? dia = DiaMm(p);
                object rawName = Get(p, "name");
                var row = new JObj();
                row["raw_name"] = Py.Truthy(rawName) ? rawName : "?";
                row["name"] = MarkName(rawName, layer);
                row["layer"] = layer;
                row["desc"] = Get(p, "desc");
                row["material"] = Get(p, "material");
                row["is_circular"] = IsCircular(p, dia);
                row["dia_mm"] = Box(dia);
                row["width_m"] = Box(Num(First(p, new[] { "width_m", "length_m_1", "w_m" })));
                row["height_m"] = Box(Num(First(p, new[] { "height_m", "h_m" })));
                row["length_m"] = Box(Num(Get(p, "length_m")));
                row["slope"] = Box(Num(Get(p, "slope")));
                row["sx"] = a.Value.e;
                row["sy"] = a.Value.n;
                row["sz"] = a.Value.z;
                row["ex"] = b.Value.e;
                row["ey"] = b.Value.n;
                row["ez"] = b.Value.z;
                rows.Add(row);
            }
            if (skippedGeo != 0)
                notes.Add(Py.Fmt("{} row(s) skipped - no readable start/end " +
                                 "coordinates.", skippedGeo));

            // Dashboard-local coordinates: every |E|/|N| small while the
            // export's origin is a real grid coordinate -> shift by the origin.
            object originRaw = Get(data, "origin");
            IDictionary<string, object> origin;
            if (!Py.Truthy(originRaw)) origin = new JObj();
            else
            {
                origin = originRaw as IDictionary<string, object>;
                if (origin == null) throw NoGet(originRaw);   // origin.get(...) on a non-dict
            }
            double? oe = Num(Get(origin, "easting"));
            double? on = Num(Get(origin, "northing"));
            if (rows.Count > 0 && oe != null && on != null)
            {
                double mAbs = PyMax(rows.Select(r => PyMax(new[]
                {
                    Math.Abs((double)r["sx"]), Math.Abs((double)r["sy"]),
                    Math.Abs((double)r["ex"]), Math.Abs((double)r["ey"]),
                })));
                if (mAbs <= LOCAL_COORD_LIMIT_M &&
                    PyMax(new[] { Math.Abs(oe.Value), Math.Abs(on.Value) }) > LOCAL_COORD_LIMIT_M)
                {
                    foreach (JObj r in rows)
                    {
                        r["sx"] = (double)r["sx"] + oe.Value;
                        r["sy"] = (double)r["sy"] + on.Value;
                        r["ex"] = (double)r["ex"] + oe.Value;
                        r["ey"] = (double)r["ey"] + on.Value;
                    }
                    notes.Add(Py.Fmt("Coordinates were dashboard-local - export origin " +
                                     "E {:.3f}  N {:.3f} added to every point.", oe.Value, on.Value));
                }
            }

            var meta = new JObj();
            foreach (string k in new[] { "source", "generated", "scope", "origin", "epsg", "count", "workset_map" })
                meta[k] = Get(data, k);
            return (meta, rows, notes);
        }

        /// <summary>A nullable number as the row stores it: the float, or None.</summary>
        private static object Box(double? v)
        {
            return v.HasValue ? (object)v.Value : null;
        }

        /// <summary>
        /// Python's max() of floats: the first item, replaced by every later
        /// one that compares greater (so a NaN behaves as it did there).
        /// </summary>
        private static double PyMax(IEnumerable<double> items)
        {
            bool first = true;
            double best = 0.0;
            foreach (double x in items)
            {
                if (first)
                {
                    best = x;
                    first = false;
                }
                else if (x > best)
                {
                    best = x;
                }
            }
            if (first) throw new ValueError("max() arg is an empty sequence");
            return best;
        }

        /// <summary>r[key] on a reader row: KeyError when it is missing.</summary>
        private static object Item(IDictionary<string, object> r, string key)
        {
            object v;
            if (!r.TryGetValue(key, out v)) throw new KeyError(key);
            return v;
        }

        /// <summary>
        /// Shape reader rows for LandXmlPlace2.PlaceLandXmlPipes: name /
        /// network (= layer) / dia_mm / sx,sy,sz / ex,ey,ez. Filters to
        /// circular rows (and to <paramref name="layers"/> when given).
        /// </summary>
        public static List<JObj> PlacementRows(IEnumerable<IDictionary<string, object>> rows, bool onlyCircular = true,
                                               IEnumerable<string> layers = null)
        {
            HashSet<string> lset = layers != null ? new HashSet<string>(layers) : null;
            var output = new List<JObj>();
            foreach (IDictionary<string, object> r in rows)
            {
                if (onlyCircular && !Py.Truthy(Item(r, "is_circular")))
                    continue;
                object layer = Item(r, "layer");
                // a layer that is not text is never one of the chosen names
                if (lset != null && !(layer is string && lset.Contains((string)layer)))
                    continue;
                // Dashboard z = INVERT level (inside bottom of pipe); Revit
                // pipes are CENTERLINE-defined, so without this half-diameter
                // lift every pipe sits D/2 too low (450 mm on a 900 dia main).
                object dia = Item(r, "dia_mm");
                double halfM = Py.Truthy(dia) ? (Py.Float(dia) / 2000.0) : 0.0;
                var o = new JObj();
                o["name"] = Item(r, "name");
                o["network"] = layer;
                o["dia_mm"] = dia;
                o["sx"] = Item(r, "sx");
                o["sy"] = Item(r, "sy");
                o["sz"] = Py.Float(Item(r, "sz")) + halfM;
                o["ex"] = Item(r, "ex");
                o["ey"] = Item(r, "ey");
                o["ez"] = Py.Float(Item(r, "ez")) + halfM;
                output.Add(o);
            }
            return output;
        }

        /// <summary>
        /// Sorted distinct circular sizes across the export, shaped for
        /// PipeSizes.AddSizesToSegment: dicts with nominal_mm / inner_mm /
        /// outer_mm (+ count). The dashboard carries one diameter per pipe,
        /// so nominal == inner == outer (same rule the LandXML reader applies
        /// when no wall thickness is present).
        /// </summary>
        public static List<JObj> DistinctCircularSizes(IEnumerable<IDictionary<string, object>> rows)
        {
            var byKey = new Dictionary<double, JObj>();
            foreach (IDictionary<string, object> r in rows)
            {
                object dia = Item(r, "dia_mm");
                if (!Py.Truthy(Item(r, "is_circular")) || !Py.Truthy(dia) || Py.Float(dia) <= 0)
                    continue;
                double key = Py.Round(Py.Float(dia), 1);
                JObj entry;
                if (!byKey.TryGetValue(key, out entry))
                {
                    entry = new JObj();
                    entry["nominal_mm"] = key;
                    entry["inner_mm"] = key;
                    entry["outer_mm"] = key;
                    entry["count"] = 0;
                    byKey[key] = entry;
                }
                entry["count"] = (int)entry["count"] + 1;
            }
            return Py.Sorted(byKey.Keys).Select(k => byKey[k]).ToList();
        }
    }
}
