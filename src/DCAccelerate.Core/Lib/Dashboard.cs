using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Place chambers from an OttomanLabs utilities-dashboard export (port of
    /// lib/pymep_dashboard.py).
    ///
    /// The 3D dashboard (GBR1-DCZZ viewer) exports a JSON of the structures
    /// that are currently in view - each with its layer (network), shape
    /// (box / cyl), OS coordinates, rim / sump levels and plan dimensions.
    ///
    /// This module drives the Place Structures button (boxes AND cylinders in
    /// one run):
    ///
    ///   * the EXPORT is picked first - it decides which shapes need a family
    ///     (a STRUCTS-*.json or a combined MODEL-*.json both work),
    ///   * one FAMILY per shape present, one TYPE per layer (duplicated from
    ///     the picked type and named exactly after the layer, e.g.
    ///     "SW - Phase 1"),
    ///   * each layer is mapped to a WORKSET exactly like Place Pipes - same
    ///     saved map, one confirm when it already covers every layer,
    ///   * every size / level value is written to INSTANCE parameters - the
    ///     types carry no dimensions, they only tag which layer an instance
    ///     belongs to,
    ///   * placement uses the SAME survey->internal transform as the pipe
    ///     placer (explicit Settings offset first, model project position
    ///     fallback), at Z=0 with the offset-from-level driven to the family's
    ///     vertical origin (sump / rim / mid-height, auto-detected per family).
    ///
    /// The pure half is split over Dashboard.cs (export reading, the vertical
    /// maths, naming), Dashboard.Solve.cs (the transform solver) and
    /// Dashboard.Report.cs (report text and the dialog's pure choices); the
    /// Revit half lives in src/DCAccelerate/Lib/Dashboard.*.Revit.cs.
    /// </summary>
    public static partial class Dashboard
    {
        /// <summary>__version__ of the module.</summary>
        public const string VERSION = "2.0";

        public const string EXPORT_KIND = "ol-utilities-structures";
        public const string MODEL_KIND = "ol-utilities-model";

        /// <summary>
        /// Only these placement types can NEVER be placed at a point -
        /// everything else stays, including Generic Models, Electrical
        /// Fixtures, hosted and face-based.
        /// </summary>
        public static readonly string[] BAD_PLACEMENT =
        {
            "CurveBased", "CurveBasedDetail", "ViewBased", "CurveDrivenStructural", "Adaptive",
        };

        // Candidate INSTANCE parameter names for the plan dimensions and the
        // chamber height. First match wins; every hit is reported so you can
        // see exactly which parameter carried each value.
        public static readonly string[] WIDTH_PARAM_NAMES =
            { "W", "Width", "Internal Width", "Chamber Width", "Plan Width", "Breadth" };
        public static readonly string[] LENGTH_PARAM_NAMES =
            { "L", "Length", "Internal Length", "Chamber Length", "Plan Length" };
        public static readonly string[] DIA_PARAM_NAMES =
            { "DIA", "Dia", "Diameter", "Internal Diameter", "Chamber Diameter", "Nominal Diameter", "D", "OD" };
        public static readonly string[] HEIGHT_PARAM_NAMES =
            { "H", "Height", "Chamber Depth", "Internal Depth", "Chamber Height", "Depth" };
        public static readonly string[] LAYER_PARAM_NAMES = { "Layer", "Network", "System Name" };

        /// <summary>log(msg) when there is a log (_say).</summary>
        public static void Say(Action<string> log, string m)
        {
            if (log != null) log(m);
        }

        // -----------------------------------------------------------------
        // export reading
        // -----------------------------------------------------------------

        /// <summary>
        /// One structure of the export (the Python's row dict). The level and
        /// size values stay as the JSON gave them (a number, or null when
        /// absent) because the Python tested them against None and only
        /// converted them where it used them.
        /// </summary>
        public sealed class StructRow
        {
            /// <summary>name - the JSON value (a string, or "?" when missing / empty).</summary>
            public object Name = "?";
            /// <summary>layer, "(no layer)" when missing / empty.</summary>
            public string Layer = "(no layer)";
            /// <summary>shape: 'box' / 'cyl' (null when absent or not text).</summary>
            public string Shape;
            /// <summary>Easting, metres.</summary>
            public double X;
            /// <summary>Northing, metres.</summary>
            public double Y;
            /// <summary>The level the transform uses (sump, else rim, else 0; rewritten by RunPlace to the family origin's level).</summary>
            public double ZM;
            public double RotDeg;
            public object RimM;
            public object SumpM;
            public object DepthM;
            public object LengthM;
            public object WidthM;
            public object DiaM;
            public object Material;
            public object Desc;
        }

        /// <summary>
        /// Read a dashboard structures export. Returns (meta, rows).
        ///
        /// meta: source / generated / scope / origin / epsg / count /
        /// workset_map (null when absent). rows: name, layer, shape
        /// ('box'|'cyl'), x (easting m), y (northing m), z_m (rim, for the
        /// transform), rim_m, sump_m, depth_m, length_m, width_m, dia_m,
        /// material, desc.
        /// </summary>
        public static (JObj meta, List<StructRow> rows) ReadExport(string path)
        {
            // Binary read + decode (the Python avoided io.open + json.load: the
            // TextIOWrapper path can raise a bare .NET NullReferenceException
            // under IronPython).
            byte[] raw = File.ReadAllBytes(path);
            int skip = (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) ? 3 : 0;
            string text = new UTF8Encoding(false, false).GetString(raw, skip, raw.Length - skip);
            return ParseExport(text);
        }

        /// <summary>ReadExport on text already read (json.loads of the decoded file).</summary>
        public static (JObj meta, List<StructRow> rows) ParseExport(string text)
        {
            object parsed = Json.Parse(text);
            var data = parsed as JObj;
            if (data == null)
                throw new InvalidOperationException(Py.Fmt("'{}' object has no attribute 'get'", PyTypeName(parsed)));
            object kind = data.Get("kind");
            if (!(kind is string) || ((string)kind != EXPORT_KIND && (string)kind != MODEL_KIND))
                throw new ValueError(Py.Fmt(
                    "Not a dashboard structures or model export (kind='{}', " +
                    "expected '{}' or '{}'). Use the Export model / Export " +
                    "structs button in the 3D dashboard.", kind, MODEL_KIND, EXPORT_KIND));
            var rows = new List<StructRow>();
            object structs = data.ContainsKey("structures") ? data["structures"] : new JArr();
            foreach (object item in Iter(structs))
            {
                var s = item as JObj;
                if (s == null)
                    throw new InvalidOperationException(Py.Fmt("'{}' object has no attribute 'get'", PyTypeName(item)));
                object rim = s.Get("rim_m");
                object sump = s.Get("sump_m");
                object z = s.Get("z_m");
                if (z == null)
                    z = sump ?? rim ?? (object)0.0;
                object name = s.Get("name");
                object layer = s.Get("layer");
                object rot = s.Get("rotation_deg");
                var row = new StructRow
                {
                    Name = Py.Truthy(name) ? name : "?",
                    // a layer is a name: the Python used it as text throughout
                    Layer = Py.Truthy(layer) ? Py.Str(layer) : "(no layer)",
                    Shape = s.Get("shape") as string,
                    X = Float(Required(s, "easting")),
                    Y = Float(Required(s, "northing")),
                    ZM = Float(z),
                    RotDeg = Float(Py.Truthy(rot) ? rot : 0.0),
                    RimM = rim,
                    SumpM = s.Get("sump_m"),
                    DepthM = s.Get("depth_m"),
                    LengthM = s.Get("length_m"),
                    WidthM = s.Get("width_m"),
                    DiaM = s.Get("dia_m"),
                    Material = s.Get("material"),
                    Desc = s.Get("desc"),
                };
                rows.Add(row);
            }
            var meta = new JObj();
            foreach (string k in new[] { "source", "generated", "scope", "origin", "epsg", "count", "workset_map" })
                meta[k] = data.Get(k);
            return (meta, rows);
        }

        private static object Required(JObj s, string key)
        {
            if (!s.ContainsKey(key)) throw new KeyError(key);   // IronPython: str(KeyError) is the bare key
            return s[key];
        }

        private static IEnumerable<object> Iter(object o)
        {
            var arr = o as JArr;
            if (arr != null) return arr;
            var obj = o as JObj;
            if (obj != null) return obj.Keys.Cast<object>();   // iterating a dict yields its keys
            var str = o as string;
            if (str != null) return str.Select(c => (object)c.ToString());
            throw new InvalidOperationException(Py.Fmt("'{}' object is not iterable", PyTypeName(o)));
        }

        private static string PyTypeName(object o)
        {
            if (o == null) return "NoneType";
            if (o is string) return "str";
            if (o is bool) return "bool";
            if (o is long || o is int) return "int";
            if (o is double) return "float";
            if (o is JArr) return "list";
            if (o is JObj) return "dict";
            return o.GetType().Name;
        }

        /// <summary>Python float(x): the exact Python 2 messages for a bad string and for None.</summary>
        public static double Float(object o)
        {
            if (o == null) throw new InvalidOperationException("float() argument must be a string or a number");
            var s = o as string;
            if (s != null) return Py.Float(s);
            return Py.Float(o);
        }

        /// <summary>{layer: [rows]} in first-seen order (rows_by_layer).</summary>
        public static Dictionary<string, List<StructRow>> RowsByLayer(IEnumerable<StructRow> rows)
        {
            var output = new Dictionary<string, List<StructRow>>();
            foreach (StructRow r in rows)
            {
                List<StructRow> lst;
                if (!output.TryGetValue(r.Layer, out lst))
                {
                    lst = new List<StructRow>();
                    output[r.Layer] = lst;
                }
                lst.Add(r);
            }
            return output;
        }

        // -----------------------------------------------------------------
        // the vertical maths
        // -----------------------------------------------------------------

        /// <summary>
        /// The chamber height (m) for one row: rim - sump when both ends are
        /// known - the top and the base PIN the height, whatever depth_m
        /// claims. depth_m is only the fallback when an end is missing, and
        /// null means no height can be derived at all (the caller skips the
        /// height write and reports it).
        /// </summary>
        public static double? RowHeightM(StructRow r)
        {
            object rim = r.RimM;
            object sump = r.SumpM;
            if (rim != null && sump != null)
            {
                double h = Float(rim) - Float(sump);
                if (h > 0) return h;
            }
            object d = r.DepthM;
            if (d != null)
            {
                double dv;
                try
                {
                    dv = Float(d);
                }
                catch (Exception)
                {
                    return null;
                }
                if (dv > 0) return dv;
            }
            return null;
        }

        /// <summary>
        /// The level (m) the family ORIGIN must sit at for one row, given where
        /// the family's insertion point is vertically: 'base' (grows up) ->
        /// sump, 'top' (grows down) -> rim, 'center' -> mid-height.
        ///
        /// <paramref name="heightM"/> (the SAME computed H the height write
        /// drives) sharpens the fallbacks when one end is missing: a
        /// top-anchored family with no rim sits at sump + H, a base-anchored
        /// one with no sump at rim - H, and a centred one at the known end
        /// +/- H/2 - so the derived end always lands where the height write
        /// puts it. Without a height the legacy fallbacks apply (missing sump
        /// -> the row's z_m, missing rim -> the sump).
        /// </summary>
        public static double AnchorZ(string anchor, object rimM, object sumpM, double zM, double? heightM = null)
        {
            if (heightM != null)
            {
                if (rimM == null && sumpM != null)
                    rimM = Float(sumpM) + heightM.Value;
                else if (sumpM == null && rimM != null)
                    sumpM = Float(rimM) - heightM.Value;
            }
            object sump = sumpM ?? zM;
            object rim = rimM ?? sump;
            if (anchor == "top") return Float(rim);
            if (anchor == "center") return (Float(rim) + Float(sump)) / 2.0;
            return Float(sump);
        }

        /// <summary>
        /// True when every instance's (top, bottom) bbox error is essentially
        /// the SAME pair of numbers - the family's solid is rigid against its
        /// origin (a fixed frame or cone below the insertion point), so the
        /// family itself needs fixing, not the placement.
        /// </summary>
        public static bool QaConstantDelta(IList<(double top, double bot)> deltasMm, double spreadMm = 5.0)
        {
            if (deltasMm.Count < 2) return false;
            List<double> tops = deltasMm.Select(d => d.top).ToList();
            List<double> bots = deltasMm.Select(d => d.bot).ToList();
            return Max(tops) - Min(tops) <= spreadMm && Max(bots) - Min(bots) <= spreadMm;
        }

        /// <summary>
        /// detect_vertical_anchor's verdict from the probe instance's bbox
        /// (bottom and top in metres relative to the placement point) at the
        /// test height: ('base' | 'top' | 'center', detail) or (null,
        /// "unclassifiable ...").
        /// </summary>
        public static (string anchor, string detail) ClassifyAnchor(double bot, double top, double testHM)
        {
            string detail = Py.Fmt("bbox {:+.2f}..{:+.2f} m at H={:.1f} m", bot, top, testHM);
            double tol = Max(new List<double> { 0.15 * testHM, 0.08 });
            if (Math.Abs(bot) <= tol && Math.Abs(top - testHM) <= tol)
                return ("base", detail);
            if (Math.Abs(bot + testHM) <= tol && Math.Abs(top) <= tol)
                return ("top", detail);
            if (Math.Abs(bot + testHM / 2.0) <= tol && Math.Abs(top - testHM / 2.0) <= tol)
                return ("center", detail);
            return (null, "unclassifiable " + detail);
        }

        // -----------------------------------------------------------------
        // per-layer types
        // -----------------------------------------------------------------

        public const string BAD_TYPE_CHARS = "\\:{}[]|;<>?`~\n\r\t";

        /// <summary>The type name for a layer: characters Revit refuses become '-', stripped, "Layer" when empty.</summary>
        public static string TypeNameForLayer(string layer)
        {
            var sb = new StringBuilder();
            foreach (char ch in layer) sb.Append(BAD_TYPE_CHARS.IndexOf(ch) >= 0 ? '-' : ch);
            string name = Py.Strip(sb.ToString());
            return name.Length > 0 ? name : "Layer";
        }

        // Python's min() / max(): the first value stays unless a later one is
        // strictly smaller / larger.
        internal static double Min(IList<double> values)
        {
            double best = values[0];
            for (int i = 1; i < values.Count; i++)
                if (values[i] < best) best = values[i];
            return best;
        }

        internal static double Max(IList<double> values)
        {
            double best = values[0];
            for (int i = 1; i < values.Count; i++)
                if (values[i] > best) best = values[i];
            return best;
        }
    }
}
