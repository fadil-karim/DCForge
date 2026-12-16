using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DCForge.Core;

namespace DCForge.Lib
{
    /// <summary>
    /// Engine for the Project Setup button: worksets, piping system types,
    /// view filters and view templates, all driven by a JSON config (port of
    /// 00_Setup.panel/ProjectSetup.pushbutton/setup_lib.py). This is the
    /// pure half - constants, config reading and the config built from a
    /// dashboard MODEL export; the four stages are in
    /// src/DCForge/Lib/ProjectSetupLib.cs.
    ///
    /// Every project-specific value (names, colours, abbreviations) lives in
    /// the config - nothing in this file names a project. Each stage is one
    /// function taking (doc, config, results); results is a shared list of
    /// (stage, item, status, detail) report rows. Every individual item is
    /// wrapped so one bad entry never kills its stage, and running twice on
    /// the same model yields all 'Skipped (exists)' rows (name compares are
    /// case-insensitive).
    /// </summary>
    public static partial class ProjectSetupLib
    {
        public const string CREATED = "Created";
        public const string SKIPPED = "Skipped (exists)";
        public const string FAILED = "Failed";
        public const string WARNING = "Warning";

        public static readonly string[] EXPECTED_KEYS = { "worksets", "piping_systems", "filters", "view_templates" };

        /// <summary>One report row: (stage, item, status, detail).</summary>
        public sealed class ResultRow
        {
            public ResultRow(string stage, string item, string status, string detail)
            {
                Stage = stage;
                Item = item;
                Status = status;
                Detail = detail;
            }

            public string Stage { get; }
            public string Item { get; }
            public string Status { get; }
            public string Detail { get; }
        }

        /// <summary>Python's AttributeError (a config value used as a dict that is something else).</summary>
        public sealed class AttributeError : Exception
        {
            public AttributeError(string message) : base(message) { }
        }

        /// <summary>Python's TypeError (a config value of the wrong kind).</summary>
        public sealed class TypeError : Exception
        {
            public TypeError(string message) : base(message) { }
        }

        /// <summary>Python's IndexError.</summary>
        public sealed class IndexError : Exception
        {
            public IndexError(string message) : base(message) { }
        }

        // ---------------------------------------------------------------------------
        // shared helpers
        // ---------------------------------------------------------------------------
        private static void AddRow(List<ResultRow> results, string stage, string item, string status, string detail = "")
        {
            results.Add(new ResultRow(stage, item, status, detail));
        }

        /// <summary>_key: str(name or "").strip().lower().</summary>
        public static string Key(object name)
        {
            return Py.Strip(Py.Str(Py.Truthy(name) ? name : "")).ToLowerInvariant();
        }

        /// <summary>
        /// Read + validate the JSON config. Raises ValueError with a
        /// readable message on any problem.
        /// </summary>
        public static JObj LoadConfig(string path)
        {
            byte[] raw;
            try
            {
                raw = File.ReadAllBytes(path);
            }
            catch (Exception ex)
            {
                throw new ValueError(Py.Fmt("Could not read the config file:\n{}", ex.Message));
            }
            object cfg;
            try
            {
                cfg = Json.Parse(DecodeUtf8Sig(raw));
            }
            catch (Exception ex)
            {
                throw new ValueError(Py.Fmt("The config is not valid JSON:\n{}", ex.Message));
            }
            var obj = cfg as JObj;
            if (obj == null)
                throw new ValueError("The config root must be a JSON object.");
            var missing = EXPECTED_KEYS.Where(k => !obj.ContainsKey(k)).ToList();
            if (missing.Count > 0)
                throw new ValueError(Py.Fmt("The config is missing the top-level key(s): {}.",
                                            string.Join(", ", missing)));
            return obj;
        }

        /// <summary>raw.decode("utf-8-sig", "replace").</summary>
        private static string DecodeUtf8Sig(byte[] raw)
        {
            int skip = (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) ? 3 : 0;
            return new UTF8Encoding(false, false).GetString(raw, skip, raw.Length - skip);
        }

        // ---------------------------------------------------------------------------
        // config built from a dashboard MODEL export (one piping system per pipe
        // layer, exact layer names; worksets + isolation templates from the
        // workset map; classification per layer - automatic or user-chosen)
        // ---------------------------------------------------------------------------
        public static readonly string[] PIPE_CLASSIFICATIONS =
        {
            "Sanitary", "Vent", "DomesticColdWater", "DomesticHotWater",
            "FireProtectWet", "FireProtectDry", "FireProtectPreaction",
            "FireProtectOther", "SupplyHydronic", "ReturnHydronic", "OtherPipe",
        };

        /// <summary>
        /// Keyword table for the AUTOMATIC per-layer classification (generic MEP
        /// naming conventions, checked in order - first hit wins; hydronic runs
        /// get Supply/Return split on a RETURN/...R marker).
        /// </summary>
        public static readonly (string[] keys, string cls)[] AUTO_CLASS_KEYWORDS =
        {
            (new[] { "SVP", "VENT" }, "Vent"),
            (new[] { "CHW", "LTHW", "MTHW", "HTHW", "HYDRONIC", "HTG", "HEATING" }, "SupplyHydronic"),
            (new[] { "SPR", "SPRINKLER", "FIRE", "WET RISER" }, "FireProtectWet"),
            (new[] { "DRY RISER" }, "FireProtectDry"),
            (new[] { "FW", "SW", "FOUL", "STORM", "RWD", "RAINWATER", "SAN", "DRAIN",
                     "CND", "CONDENSATE", "SOIL" }, "Sanitary"),
            (new[] { "DHW", "HWS", "HOT WATER" }, "DomesticHotWater"),
            (new[] { "DCW", "BCW", "CWS", "COLD WATER", "WATER MAIN", "POTABLE" }, "DomesticColdWater"),
        };

        public const string DEFAULT_CLASSIFICATION = "Sanitary";

        /// <summary>
        /// Automatic MEP classification for one layer name. Unrecognised
        /// names fall back to DEFAULT_CLASSIFICATION (drainage-dominated
        /// utilities exports; ducts-modelled-as-pipes do not care).
        /// </summary>
        public static string ClassifyLayer(object layer)
        {
            string up = Py.Str(Py.Truthy(layer) ? layer : "").ToUpperInvariant();
            foreach (var (keys, cls) in AUTO_CLASS_KEYWORDS)
            {
                foreach (string k in keys)
                {
                    if (Py.In(k, up))
                    {
                        if (cls == "SupplyHydronic" && (Py.In("RETURN", up) || Py.In(k + "R", up)))
                            return "ReturnHydronic";
                        return cls;
                    }
                }
            }
            return DEFAULT_CLASSIFICATION;
        }

        /// <summary>
        /// Categories the per-layer filters target: pipework plus the chamber
        /// categories the placer can use.
        /// </summary>
        public static readonly string[] LAYER_FILTER_CATEGORIES =
        {
            "OST_PipeCurves", "OST_PipeFitting", "OST_PipeAccessory",
            "OST_FlexPipeCurves", "OST_PipeInsulations",
            "OST_PlumbingFixtures", "OST_GenericModel",
        };

        /// <summary>
        /// [r, g, b] for a layer: the export's embedded colour when present
        /// (the dashboard's own palette), else the SAME 31-multiplier hash -&gt;
        /// HSL(h, 62%, 62%) fallback the dashboard uses - so the colour is
        /// consistent everywhere, for any layer name. The items are longs
        /// (JSON whole numbers).
        /// </summary>
        public static JArr LayerColor(string name, JObj layerColors = null)
        {
            if (layerColors != null && layerColors.Count > 0)
            {
                object c = name == null ? null : layerColors.Get(name);
                if (c != null && PyLen(c) == 3)
                {
                    try
                    {
                        return new JArr { PyInt(PyIndex(c, 0)), PyInt(PyIndex(c, 1)), PyInt(PyIndex(c, 2)) };
                    }
                    catch (Exception) { }
                }
            }
            long h = 0;
            foreach (char ch in Py.Str(!string.IsNullOrEmpty(name) ? name : ""))
                h = (h * 31 + ch) & 0xFFFFFFFFL;
            var (r, g, b) = HlsToRgb(Py.Mod(h, 360L) / 360.0, 0.62, 0.62);
            return new JArr { (long)Py.RoundInt(r * 255), (long)Py.RoundInt(g * 255), (long)Py.RoundInt(b * 255) };
        }

        // colorsys (Python 2.7) ---------------------------------------------------
        private const double ONE_THIRD = 1.0 / 3.0;
        private const double ONE_SIXTH = 1.0 / 6.0;
        private const double TWO_THIRD = 2.0 / 3.0;

        /// <summary>colorsys.hls_to_rgb(h, l, s).</summary>
        public static (double r, double g, double b) HlsToRgb(double h, double l, double s)
        {
            if (s == 0.0)
                return (l, l, l);
            double m2 = l <= 0.5 ? l * (1.0 + s) : l + s - (l * s);
            double m1 = 2.0 * l - m2;
            return (HlsV(m1, m2, h + ONE_THIRD), HlsV(m1, m2, h), HlsV(m1, m2, h - ONE_THIRD));
        }

        private static double HlsV(double m1, double m2, double hue)
        {
            hue = Py.Mod(hue, 1.0);
            if (hue < ONE_SIXTH)
                return m1 + (m2 - m1) * hue * 6.0;
            if (hue < 0.5)
                return m2;
            if (hue < TWO_THIRD)
                return m1 + (m2 - m1) * (TWO_THIRD - hue) * 6.0;
            return m1;
        }

        /// <summary>
        /// -&gt; (layers, worksets, layer_colors) out of a dashboard
        /// MODEL-*.json (or PIPES-*.json). Worksets come from the embedded
        /// workset_map, falling back to <paramref name="fallbackWorksetMap"/>
        /// ({layer: workset}) when the export carries none. Raises ValueError
        /// on anything unusable.
        /// </summary>
        public static (List<string> layers, List<string> worksets, JObj colors) ReadModelExport(
            string path, JObj fallbackWorksetMap = null)
        {
            object data;
            try
            {
                byte[] raw = File.ReadAllBytes(path);
                data = Json.Parse(DecodeUtf8Sig(raw));
            }
            catch (Exception ex)
            {
                throw new ValueError(Py.Fmt("Could not read the export:\n{}", ex.Message));
            }
            var obj = data as JObj;
            if (obj == null || !(obj.Get("pipes") is JArr))
                throw new ValueError(Py.Fmt(
                    "This is not a dashboard model/pipes export - it has no " +
                    "'pipes' list (kind='{}').",
                    obj != null ? obj.Get("kind") : "?"));

            var layers = new List<string>();
            var seen = new HashSet<string>();
            foreach (object p in (JArr)obj.Get("pipes"))
            {
                string lay;
                try
                {
                    object v = PyGet(p, "layer");
                    lay = Py.Strip(Py.Str(Py.Truthy(v) ? v : ""));
                }
                catch (Exception)
                {
                    continue;
                }
                if (lay.Length > 0 && !seen.Contains(lay.ToLowerInvariant()))
                {
                    seen.Add(lay.ToLowerInvariant());
                    layers.Add(lay);
                }
            }
            Py.Sort(layers, s => s.ToLowerInvariant());
            if (layers.Count == 0)
                throw new ValueError("The export has no pipe layers to build piping " +
                                     "systems from.");

            var worksets = new List<string>();
            JObj wmap = obj.Get("workset_map") as JObj;
            if (!(wmap != null && wmap.Count > 0))
                wmap = fallbackWorksetMap;
            if (wmap != null)
            {
                var wseen = new HashSet<string>();
                foreach (object v in wmap.Values)
                {
                    string nm = Py.Strip(Py.Str(Py.Truthy(v) ? v : ""));
                    if (nm.Length > 0 && !wseen.Contains(nm.ToLowerInvariant()))
                    {
                        wseen.Add(nm.ToLowerInvariant());
                        worksets.Add(nm);
                    }
                }
                Py.Sort(worksets, s => s.ToLowerInvariant());
            }
            JObj colors = obj.Get("layer_colors") as JObj ?? new JObj();
            return (layers, worksets, colors);
        }

        /// <summary>
        /// Build the Project Setup config from [(layer, classification), ...]
        /// pairs + a workset list: systems grouped per classification (exact
        /// layer names), one view filter per layer (System Type equals the
        /// layer, coloured with the dashboard's palette), and Coarse view
        /// templates - one isolation template per workset plus the full-model
        /// one - all carrying the same filter colours.
        /// </summary>
        public static JObj ConfigFromLayers(IList<(string layer, string cls)> layerClassifications,
                                            IList<string> worksets, JObj layerColors = null)
        {
            var groups = new Dictionary<string, JArr>();
            var order = new List<string>();
            foreach (var (lay, cls) in layerClassifications)
            {
                if (!groups.ContainsKey(cls))
                {
                    groups[cls] = new JArr();
                    order.Add(cls);
                }
                groups[cls].Add(new JObj { { "name", lay } });
            }
            var allLayers = layerClassifications.Select(pc => pc.layer).ToList();
            var filters = new JArr();
            foreach (string lay in allLayers)
                filters.Add(new JObj
                {
                    { "name", lay },
                    { "categories", JArr.From(LAYER_FILTER_CATEGORIES) },
                    { "rules", new JArr { new JObj
                        {
                            { "parameter", "RBS_PIPING_SYSTEM_TYPE_PARAM" },
                            { "rule", "equals" },
                            { "value", lay },
                        } } },
                });
            // one list shared by every template, as in the Python
            var tmplFilters = new JArr();
            foreach (string lay in allLayers)
                tmplFilters.Add(new JObj
                {
                    { "filter", lay },
                    { "visible", true },
                    { "projection_line_color", LayerColor(lay, layerColors) },
                    { "solid_fill_color", LayerColor(lay, layerColors) },
                    { "halftone", false },
                });

            var pipingSystems = new JArr();
            foreach (string cls in order)
                pipingSystems.Add(new JObj { { "group", cls }, { "classification", cls }, { "systems", groups[cls] } });

            // one isolation template per workset (named exactly after it:
            // ONLY that workset on, every other user workset hidden), plus a
            // Full Model template with every workset visible
            var templates = new JArr();
            foreach (string ws in worksets)
                templates.Add(new JObj
                {
                    { "name", ws }, { "base_view_type", "FloorPlan" },
                    { "detail_level", "Coarse" }, { "solo_workset", ws },
                    { "filters", tmplFilters },
                });
            templates.Add(new JObj
            {
                { "name", "Civil 3D XML Import" }, { "base_view_type", "FloorPlan" },
                { "detail_level", "Coarse" }, { "all_worksets_visible", true },
                { "filters", tmplFilters },
            });

            return new JObj
            {
                { "worksets", JArr.From(worksets) },
                { "piping_systems", pipingSystems },
                { "filters", filters },
                { "view_templates", templates },
            };
        }

        /// <summary>
        /// One-classification-for-everything convenience wrapper around
        /// ReadModelExport + ConfigFromLayers.
        /// </summary>
        public static JObj ConfigFromModelExport(string path, string classification = "Sanitary",
                                                 JObj fallbackWorksetMap = null)
        {
            var (layers, worksets, colors) = ReadModelExport(path, fallbackWorksetMap);
            return ConfigFromLayers(layers.Select(lay => (lay, classification)).ToList(),
                                    worksets, layerColors: colors);
        }

        // ---------------------------------------------------------------------------
        // Python behaviour on config values of any JSON kind
        // ---------------------------------------------------------------------------

        /// <summary>type(value).__name__ of a JSON value under IronPython.</summary>
        public static string TypeName(object value)
        {
            if (value == null) return "NoneType";
            if (value is bool) return "bool";
            if (value is long l) return l >= int.MinValue && l <= int.MaxValue ? "int" : "long";
            if (value is int) return "int";
            if (value is double) return "float";
            if (value is string) return "str";
            if (value is JArr) return "list";
            if (value is JObj) return "dict";
            return value.GetType().Name;
        }

        /// <summary>value.get(key, dflt): a dict's value, else Python's AttributeError.</summary>
        public static object PyGet(object value, string key, object dflt = null)
        {
            var o = value as JObj;
            if (o == null)
                throw new AttributeError(Py.Fmt("'{}' object has no attribute 'get'", TypeName(value)));
            return o.Get(key, dflt);
        }

        /// <summary>for x in value: a list's items, a dict's keys, a string's characters; else TypeError.</summary>
        public static IEnumerable<object> PyIter(object value)
        {
            if (value is JArr a) return a.ToList();
            if (value is JObj o) return o.Keys.Cast<object>().ToList();
            if (value is string s) return s.Select(ch => (object)ch.ToString()).ToList();
            throw new TypeError(Py.Fmt("'{}' object is not iterable", TypeName(value)));
        }

        /// <summary>len(value).</summary>
        public static int PyLen(object value)
        {
            if (value is JArr a) return a.Count;
            if (value is JObj o) return o.Count;
            if (value is string s) return s.Length;
            throw new TypeError(Py.Fmt("object of type '{}' has no len()", TypeName(value)));
        }

        /// <summary>value[index] with an int index.</summary>
        public static object PyIndex(object value, int index)
        {
            if (value is JArr a)
            {
                if (index < -a.Count || index >= a.Count) throw new IndexError("list index out of range");
                return a[index < 0 ? index + a.Count : index];
            }
            if (value is string s)
            {
                if (index < -s.Length || index >= s.Length) throw new IndexError("string index out of range");
                return s[index < 0 ? index + s.Length : index].ToString();
            }
            if (value is JObj o)
                throw new KeyError(Py.Str(index));
            throw new TypeError(Py.Fmt("'{}' object is not subscriptable", TypeName(value)));
        }

        /// <summary>value[key] with a key of any kind (a dict lookup when value is a dict).</summary>
        public static object PySub(object value, object key)
        {
            if (value is JObj o)
            {
                object v;
                if (key is string k && o.TryGetValue(k, out v)) return v;
                throw new KeyError(Py.Repr(key));
            }
            if ((value is JArr || value is string) && key is long n && n >= int.MinValue && n <= int.MaxValue)
                return PyIndex(value, (int)n);
            if (value is JArr || value is string)
                throw new TypeError(Py.Fmt("{} indices must be integers, not {}",
                                           value is JArr ? "list" : "string", TypeName(key)));
            throw new TypeError(Py.Fmt("'{}' object is not subscriptable", TypeName(value)));
        }

        /// <summary>int(value) for a JSON value: whole numbers as they are, floats truncated, text parsed.</summary>
        public static long PyInt(object value)
        {
            switch (value)
            {
                case bool b: return b ? 1L : 0L;
                case long l: return l;
                case int i: return i;
                case double d:
                    if (double.IsNaN(d)) throw new ValueError("cannot convert float NaN to integer");
                    if (double.IsInfinity(d)) throw new OverflowException("cannot convert float infinity to integer");
                    return checked((long)Math.Truncate(d));
                case string s:
                    long v;
                    if (!Py.TryInt(s, out v))
                        throw new ValueError("invalid literal for int() with base 10: " + Py.ReprString(s));
                    return v;
            }
            throw new TypeError(Py.Fmt("int() argument must be a string or a number, not '{}'", TypeName(value)));
        }
    }
}
