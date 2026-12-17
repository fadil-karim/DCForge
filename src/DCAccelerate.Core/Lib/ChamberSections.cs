using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Create Chamber Sections dialog helpers (port of
    /// lib/pymep_chamber_sections.py) - PURE (no Revit or WPF) so the test
    /// suite covers them: the remembered settings behind the chamber
    /// dialogs, the mm field parser, the family-type search filter, the
    /// scope box rotation rule and the reference-plane dimension rules and
    /// sets.
    ///
    /// Also home to the chamber NAMING rule shared by Chamber Plans, Create
    /// Sections, Match Sections and Sheet Setup: a chamber's scope box, plan
    /// and sections are named after its KEY, which is the WHOLE Mark,
    /// trimmed - "LV1/Z1" stays "LV1/Z1". The zone part matters: LV numbers
    /// repeat across zones, so the Mark before the slash alone would
    /// collide.
    ///
    /// Shapes: a Python dict is a <see cref="JObj"/> with the same keys, a
    /// list of dicts a <see cref="JArr"/> of JObj, whole numbers inside them
    /// are <c>long</c> (as read from JSON), a Python tuple is a value tuple.
    /// Wherever the Python tested isinstance(x, dict) / isinstance(x, list)
    /// any string-keyed dictionary / any list is accepted.
    /// </summary>
    public static class ChamberSections
    {
        /// <summary>The naming key of a Mark: the whole Mark, trimmed ('LV1/Z1' -> 'LV1/Z1'); blank or null -> empty string.</summary>
        public static string ChamberKey(object mark)
        {
            if (!Py.Truthy(mark)) return "";
            return Py.Strip(Py.Fmt("{0}", mark));
        }

        public const string SETTINGS_SECTION_OFFSET = "chamber_section_offset_mm";
        public const string SETTINGS_SECTION_HEIGHT = "chamber_section_height_mm";
        public const string SETTINGS_SECTION_DEPTH = "chamber_section_depth_mm";
        public const string SETTINGS_SECTION_TYPE = "chamber_section_type";
        public const string SETTINGS_SECTION_SIDE_TYPES = "chamber_section_side_types";
        public const string SETTINGS_SECTION_SAME_TYPE = "chamber_section_same_type";
        public const string SETTINGS_SECTION_CUT_ONLY = "chamber_section_cut_only";

        // Sizing from the chamber - shared by Create Sections and Chamber Plans.
        // Either fixed numbers, or the chamber's own dimension parameters plus a
        // clearance each side.
        public const string SIZE_FIXED = "fixed";
        public const string SIZE_PARAMS = "params";
        public const string SETTINGS_SIZE_MODE = "chamber_size_mode";
        public const string SETTINGS_SIZE_PARAM_X = "chamber_size_param_x";    // plan dim along local X
        public const string SETTINGS_SIZE_PARAM_Y = "chamber_size_param_y";    // plan dim along local Y
        public const string SETTINGS_SIZE_PARAM_H = "chamber_size_param_h";    // height
        public const string SETTINGS_SIZE_CLEAR = "chamber_size_clear_mm";     // clearance each side
        public const string DEFAULT_SIZE_PARAM_X = "Width";
        public const string DEFAULT_SIZE_PARAM_Y = "Length";
        public const string DEFAULT_SIZE_PARAM_H = "Height";
        public const double DEFAULT_SIZE_CLEAR_MM = 500.0;

        // Sheets Full Pipeline dialog
        public const string SETTINGS_PIPE_NUMBER = "pipeline_sheet_number";
        public const string SETTINGS_PIPE_NAME = "pipeline_sheet_name";
        public const string SETTINGS_PIPE_START = "pipeline_sheet_start";
        public const string SETTINGS_PIPE_PER_SHEET = "pipeline_per_sheet";
        public const string SETTINGS_PIPE_TITLEBLOCK = "pipeline_titleblock";
        public const string SETTINGS_PIPE_DIMS = "pipeline_dims";
        public const string DEFAULT_PIPE_NUMBER = "P{n}";
        public const string DEFAULT_PIPE_NAME = "CHAMBERS SHEET {n}";
        public const int DEFAULT_PIPE_PER_SHEET = 2;

        // Dimension Section dialog
        public const string SETTINGS_DIM_TYPE = "dimension_section_dim_type";
        public const string SETTINGS_DIM_Z_PLANES = "dimension_section_z_planes";
        public const string SETTINGS_DIM_Z_MODE = "dimension_section_z_mode";    // Z_CHAIN | Z_DIRECT
        public const string SETTINGS_DIM_Z_SKIP = "dimension_section_z_skip";    // skip planes a view can't take
        public const string SETTINGS_DIM_RULES = "dimension_section_rules";      // list of plane-string rules
        public const string SETTINGS_DIM_SETS = "dimension_section_sets";        // {name: {"rules": [...]}} saved sets
        public static readonly string[] DIM_AXES = { "z", "x", "y" };
        public const string RULE_PLANES = "planes";      // rule kind: reference-plane string
        public const string RULE_PIPES = "pipes";        // rule kind: pipe / conduit / duct centreline strings
        public static readonly string[] PIPE_CATS = { "pipe", "conduit", "duct" };
        public const string Z_CHAIN = "chain";
        public const string Z_DIRECT = "direct";
        public const string DEFAULT_DIM_TYPE_NAME = "RHD_2.5";

        // Chamber Plans dialog
        public const string SETTINGS_PLANS_TEMPLATE = "chamber_plans_template";
        public const string SETTINGS_PLANS_SEED = "chamber_plans_seed";
        public const string SETTINGS_PLANS_EXTENTS = "chamber_plans_extents";  // EXTENTS_SCOPE | _CROP
        public const string SETTINGS_PLANS_WIDTH = "chamber_plans_width_mm";   // fixed crop, local X
        public const string SETTINGS_PLANS_DEPTH = "chamber_plans_depth_mm";   // fixed crop, local Y
        public const string SETTINGS_PLANS_WORKSET = "chamber_plans_workset";  // scope box workset name
        public const string CURRENT_WORKSET = "(current workset)";
        public const string EXTENTS_SCOPE = "scope";
        public const string EXTENTS_CROP = "crop";
        public const double DEFAULT_PLANS_WIDTH_MM = 3000.0;
        public const double DEFAULT_PLANS_DEPTH_MM = 3000.0;
        public const string PLANS_TEMPLATE_ACTIVE = "(same as the active view)";
        public const string PLANS_TEMPLATE_NONE = "(no template)";
        public const string SEED_PREFERRED_NAME = "sample_scope_box";

        public const double DEFAULT_OFFSET_MM = 1500.0;
        public const double DEFAULT_HEIGHT_MM = 3000.0;
        public const double DEFAULT_DEPTH_MM = 3000.0;

        // ------------------------------------------------------------------
        // Python built-ins the functions below lean on
        // ------------------------------------------------------------------

        // _mm(value, default): None-safe float; nan, inf and non-positive give the default
        private static double Mm(object value, double dflt)
        {
            if (value == null) return dflt;
            double v;
            if (!Py.TryFloat(value, out v)) return dflt;
            if (double.IsNaN(v) || double.IsInfinity(v) || v <= 0) return dflt;      // nan, inf, non-positive
            return v;
        }

        // u"{0}".format(value or default)
        private static string TextOr(object value, string dflt)
        {
            return Py.Fmt("{0}", Py.Truthy(value) ? value : dflt);
        }

        // int(value): false where Python raises (text that is not a whole number,
        // nan / inf, a list ...). A float beyond the 64-bit range also gives false -
        // Python would carry on with a long integer there.
        internal static bool TryPyInt(object value, out long result)
        {
            result = 0;
            if (value is long) { result = (long)value; return true; }
            if (value is int) { result = (int)value; return true; }
            if (value is bool) { result = (bool)value ? 1 : 0; return true; }
            if (value is short || value is byte || value is sbyte || value is ushort || value is uint)
            {
                result = Convert.ToInt64(value, Py.Inv);
                return true;
            }
            if (value is float) value = (double)(float)value;
            if (value is double)
            {
                double d = (double)value;
                if (double.IsNaN(d) || double.IsInfinity(d)) return false;
                d = Math.Truncate(d);
                if (d < -9.2233720368547758E+18 || d >= 9.2233720368547758E+18) return false;
                result = (long)d;
                return true;
            }
            var s = value as string;
            if (s != null) return Py.TryInt(s, out result);
            return false;
        }

        // int(value), raising like Python where the value is not a whole number
        internal static long PyInt(object value)
        {
            long v;
            if (!TryPyInt(value, out v))
            {
                if (value is string) return Py.Long((string)value);     // raises IronPython's ValueError
                throw new ValueError("invalid literal for int() with base 10: " + Py.Repr(value));
            }
            return v;
        }

        private static string PyTypeName(object value)
        {
            if (value == null) return "NoneType";
            if (value is bool) return "bool";
            if (value is long || value is int) return "int";
            if (value is double || value is float) return "float";
            return value.GetType().Name;
        }

        // "for x in value": the items of a list, the keys of a dict, the characters
        // of a text; anything else is not iterable (a TypeError in Python)
        private static IEnumerable<object> Iterate(object value)
        {
            var s = value as string;
            if (s != null) return s.Select(c => (object)c.ToString()).ToList();
            var d = value as IDictionary<string, object>;
            if (d != null) return d.Keys.Cast<object>().ToList();
            var e = value as IEnumerable;
            if (e != null) return e.Cast<object>();
            throw new InvalidOperationException(Py.Fmt("'{0}' object is not iterable", PyTypeName(value)));
        }

        private static bool IsNumber(object o)
        {
            return o is long || o is int || o is double || o is bool || o is float || o is short || o is byte;
        }

        // a == b between JSON-shaped values: dicts by key (any order), lists item by
        // item, numbers by value (True == 1, 1 == 1.0), text ordinally
        private static bool PyEquals(object a, object b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null) return false;
            var sa = a as string;
            var sb = b as string;
            if (sa != null || sb != null) return sa != null && sb != null && string.Equals(sa, sb, StringComparison.Ordinal);
            if (IsNumber(a) || IsNumber(b))
            {
                if (!IsNumber(a) || !IsNumber(b)) return false;
                if (a is double || a is float || b is double || b is float)
                    return Convert.ToDouble(a, Py.Inv) == Convert.ToDouble(b, Py.Inv);
                return Convert.ToInt64(a, Py.Inv) == Convert.ToInt64(b, Py.Inv);
            }
            var da = a as IDictionary<string, object>;
            var db = b as IDictionary<string, object>;
            if (da != null || db != null)
            {
                if (da == null || db == null || da.Count != db.Count) return false;
                foreach (var kv in da)
                {
                    object other;
                    if (!db.TryGetValue(kv.Key, out other) || !PyEquals(kv.Value, other)) return false;
                }
                return true;
            }
            var la = a as IList;
            var lb = b as IList;
            if (la != null || lb != null)
            {
                if (la == null || lb == null || la.Count != lb.Count) return false;
                for (int i = 0; i < la.Count; i++)
                    if (!PyEquals(la[i], lb[i])) return false;
                return true;
            }
            return a.Equals(b);
        }

        // ------------------------------------------------------------------
        // remembered dialog values
        // ------------------------------------------------------------------

        /// <summary>
        /// The dialog's remembered values as a dict:
        /// offset / height / depth (mm, double), type (section type name for
        /// 'same type for every side'), side_types ({letter: type name}), same
        /// (bool), cut_only (bool). Missing or broken entries fall back to
        /// defaults.
        /// </summary>
        public static JObj SectionSettings(JObj settings)
        {
            settings = settings ?? new JObj();
            object rawSides = settings.Get(SETTINGS_SECTION_SIDE_TYPES);
            var sideTypes = new JObj();
            var sides = rawSides as IDictionary<string, object>;
            if (sides != null)
            {
                foreach (var kv in sides)
                    if (Py.Truthy(kv.Key) && Py.Truthy(kv.Value))
                        sideTypes[Py.Strip(Py.Fmt("{0}", kv.Key)).ToUpperInvariant()] = kv.Value;
            }
            object type = settings.Get(SETTINGS_SECTION_TYPE);
            return new JObj
            {
                { "offset", Mm(settings.Get(SETTINGS_SECTION_OFFSET), DEFAULT_OFFSET_MM) },
                { "height", Mm(settings.Get(SETTINGS_SECTION_HEIGHT), DEFAULT_HEIGHT_MM) },
                { "depth", Mm(settings.Get(SETTINGS_SECTION_DEPTH), DEFAULT_DEPTH_MM) },
                { "type", Py.Truthy(type) ? type : "" },
                { "side_types", sideTypes },
                { "same", settings.GetBool(SETTINGS_SECTION_SAME_TYPE, true) },
                { "cut_only", settings.GetBool(SETTINGS_SECTION_CUT_ONLY, true) },
            };
        }

        /// <summary>
        /// The Sheets Full Pipeline dialog's remembered values: number and
        /// name patterns (with {n}), start number (long), chambers per sheet
        /// (per_sheet, long), title block label (titleblock) and whether to
        /// dimension (dims).
        /// </summary>
        public static JObj PipelineSettings(JObj settings)
        {
            settings = settings ?? new JObj();
            long start;
            object rawStart = settings.Get(SETTINGS_PIPE_START);
            // "stored or 1": a stored 0 counts as nothing stored, like the Python
            if (!TryPyInt(Py.Truthy(rawStart) ? rawStart : 1L, out start)) start = 1;
            long per;
            object rawPer = settings.Get(SETTINGS_PIPE_PER_SHEET);
            if (!TryPyInt(Py.Truthy(rawPer) ? rawPer : (long)DEFAULT_PIPE_PER_SHEET, out per)) per = DEFAULT_PIPE_PER_SHEET;
            return new JObj
            {
                { "number", TextOr(settings.Get(SETTINGS_PIPE_NUMBER), DEFAULT_PIPE_NUMBER) },
                { "name", TextOr(settings.Get(SETTINGS_PIPE_NAME), DEFAULT_PIPE_NAME) },
                { "start", start >= 0 ? start : 1L },
                { "per_sheet", per >= 1 ? per : (long)DEFAULT_PIPE_PER_SHEET },
                { "titleblock", TextOr(settings.Get(SETTINGS_PIPE_TITLEBLOCK), "") },
                { "dims", settings.GetBool(SETTINGS_PIPE_DIMS, true) },
            };
        }

        /// <summary>
        /// A sheet number / name from a pattern: every {n} becomes the number
        /// ({nn} and {nnn} zero-pad to 2 and 3 digits). A pattern without any
        /// token gets ' {n}' appended so successive sheets still differ.
        /// </summary>
        public static string SheetText(object pattern, long n)
        {
            string text = Py.Strip(TextOr(pattern, ""));
            if (!Py.In("{n}", text) && !Py.In("{nn}", text) && !Py.In("{nnn}", text))
                text = Py.Strip(text + " {n}");
            return text.Replace("{nnn}", Py.Fmt("{0:03d}", n))
                       .Replace("{nn}", Py.Fmt("{0:02d}", n))
                       .Replace("{n}", Py.Fmt("{0}", n));
        }

        /// <summary>items split into runs of <paramref name="size"/> (the last may be shorter; a size below 1 counts as 1).</summary>
        public static List<List<T>> Chunks<T>(IEnumerable<T> items, long size)
        {
            var list = items == null ? new List<T>() : items.ToList();
            int step = (int)Math.Min(Math.Max(1L, size), int.MaxValue);
            var res = new List<List<T>>();
            for (int i = 0; i < list.Count; i += step)
            {
                res.Add(list.GetRange(i, Math.Min(step, list.Count - i)));
                if (list.Count - i <= step) break;
            }
            return res;
        }

        /// <summary>
        /// The Dimension Section dialog's remembered values: the dimension
        /// type name (dim_type) and whether / how to dimension the chamber's z
        /// planes (z_planes, z_mode, z_skip).
        /// </summary>
        public static JObj DimSettings(JObj settings)
        {
            settings = settings ?? new JObj();
            string mode = settings.Get(SETTINGS_DIM_Z_MODE) as string;
            if (mode != Z_CHAIN && mode != Z_DIRECT) mode = Z_CHAIN;
            return new JObj
            {
                { "dim_type", TextOr(settings.Get(SETTINGS_DIM_TYPE), DEFAULT_DIM_TYPE_NAME) },
                { "z_planes", settings.GetBool(SETTINGS_DIM_Z_PLANES, true) },
                { "z_mode", mode },
                { "z_skip", settings.GetBool(SETTINGS_DIM_Z_SKIP, true) },
            };
        }

        private static readonly Regex Z_PLANE_RE = new Regex(@"^\s*[zZ]\s*0*(\d+)\s*$");

        // int(m.group(n)) of a run of digits. A number too long for 64 bits gives
        // null (the name is then not taken as a plane) - Python has no such limit.
        private static long? PlaneInt(string digits)
        {
            long v;
            return Py.TryInt(digits, out v) ? v : (long?)null;
        }

        /// <summary>The number of a chamber reference plane named z1, z2, Z10, z05... null for any other name.</summary>
        public static long? ZPlaneNumber(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            Match m = Z_PLANE_RE.Match(name);
            return m.Success ? PlaneInt(m.Groups[1].Value) : null;
        }

        /// <summary>
        /// The z-plane names sorted by their number, lowest first, duplicates
        /// (z1 and z01) keeping the first seen. Names that are not z planes are
        /// dropped.
        /// </summary>
        public static List<string> ZPlaneOrder(IEnumerable<string> names)
        {
            var seen = new Dictionary<long, string>();
            foreach (string n in names ?? Enumerable.Empty<string>())
            {
                long? k = ZPlaneNumber(n);
                if (k != null && !seen.ContainsKey(k.Value)) seen[k.Value] = n;
            }
            return Py.Sorted(seen.Keys).Select(k => seen[k]).ToList();
        }

        /// <summary>
        /// Which linear dimension type the dialog offers first: the remembered
        /// one if it still exists, else the house default (any case), else the
        /// first name, else null.
        /// </summary>
        public static string PickDimTypeName(IEnumerable<string> names, string remembered = "")
        {
            var list = names == null ? new List<string>() : names.ToList();
            if (!string.IsNullOrEmpty(remembered) && list.Contains(remembered)) return remembered;
            string want = DEFAULT_DIM_TYPE_NAME.ToLowerInvariant();
            foreach (string n in list)
                if (Py.Strip(Py.Fmt("{0}", n)).ToLowerInvariant() == want) return n;
            return list.Count > 0 ? list[0] : null;
        }

        // value in (0, 0.0, "0"): a stored zero, as a number or as that exact text
        private static bool IsStoredZero(object value)
        {
            if (value == null) return false;
            var s = value as string;
            if (s != null) return s == "0";
            if (!IsNumber(value)) return false;
            return Convert.ToDouble(value, Py.Inv) == 0.0;
        }

        /// <summary>
        /// The shared sizing choice: mode (SIZE_FIXED / SIZE_PARAMS), the
        /// three parameter names px / py / ph and the clearance clear (mm).
        /// </summary>
        public static JObj SizeSettings(JObj settings)
        {
            settings = settings ?? new JObj();
            string mode = settings.Get(SETTINGS_SIZE_MODE) as string;
            if (mode != SIZE_FIXED && mode != SIZE_PARAMS) mode = SIZE_FIXED;
            object rawClear = settings.Get(SETTINGS_SIZE_CLEAR);
            return new JObj
            {
                { "mode", mode },
                { "px", TextOr(settings.Get(SETTINGS_SIZE_PARAM_X), DEFAULT_SIZE_PARAM_X) },
                { "py", TextOr(settings.Get(SETTINGS_SIZE_PARAM_Y), DEFAULT_SIZE_PARAM_Y) },
                { "ph", TextOr(settings.Get(SETTINGS_SIZE_PARAM_H), DEFAULT_SIZE_PARAM_H) },
                { "clear", !IsStoredZero(rawClear) ? Mm(rawClear, DEFAULT_SIZE_CLEAR_MM) : 0.0 },
            };
        }

        /// <summary>
        /// One side's section crop from the chamber's dimensions: dx along its
        /// local X, dy along local Y, dh high, with <paramref name="clear"/>
        /// free each side (all in one unit). Sides 0 and 2 look along local X,
        /// 1 and 3 along local Y. Returns (plane_offset, half_w, half_h,
        /// depth): the plane sits plane_offset from the chamber centre, the
        /// crop is half_w / half_h each way of the centre, and depth is the far
        /// clip from the plane inward - right through the chamber and
        /// <paramref name="clear"/> past its far face.
        /// </summary>
        public static (double planeOffset, double halfW, double halfH, double depth) SectionBoxFromDims(
            int sideIdx, double dx, double dy, double dh, double clear)
        {
            double along, across;
            if (sideIdx == 0 || sideIdx == 2) { along = dx; across = dy; }
            else { along = dy; across = dx; }
            return (along * 0.5 + clear, across * 0.5 + clear, dh * 0.5 + clear, along + 2.0 * clear);
        }

        /// <summary>(half_x, half_y) of a plan crop around a chamber dx by dy in plan with <paramref name="clear"/> free each side.</summary>
        public static (double halfX, double halfY) PlanCropFromDims(double dx, double dy, double clear)
        {
            return (dx * 0.5 + clear, dy * 0.5 + clear);
        }

        /// <summary>
        /// The Chamber Plans dialog's remembered values: template (the
        /// dropdown label - PLANS_TEMPLATE_ACTIVE, PLANS_TEMPLATE_NONE or a
        /// template name), seed (scope box name, '' for the default pick),
        /// extents (EXTENTS_SCOPE / EXTENTS_CROP), the fixed crop width /
        /// depth (mm) and the scope box workset name (workset).
        /// </summary>
        public static JObj PlansSettings(JObj settings)
        {
            settings = settings ?? new JObj();
            string ext = settings.Get(SETTINGS_PLANS_EXTENTS) as string;
            if (ext != EXTENTS_SCOPE && ext != EXTENTS_CROP) ext = EXTENTS_CROP;
            return new JObj
            {
                { "template", TextOr(settings.Get(SETTINGS_PLANS_TEMPLATE), PLANS_TEMPLATE_ACTIVE) },
                { "seed", TextOr(settings.Get(SETTINGS_PLANS_SEED), "") },
                { "extents", ext },
                { "width", Mm(settings.Get(SETTINGS_PLANS_WIDTH), DEFAULT_PLANS_WIDTH_MM) },
                { "depth", Mm(settings.Get(SETTINGS_PLANS_DEPTH), DEFAULT_PLANS_DEPTH_MM) },
                { "workset", TextOr(settings.Get(SETTINGS_PLANS_WORKSET), "") },
            };
        }

        /// <summary>
        /// Which scope box the Chamber Plans dialog should offer first: the
        /// remembered one if it still exists, else 'sample_scope_box' (any
        /// case), else the only box, else null (the user picks).
        /// </summary>
        public static string PickSeedName(IEnumerable<string> names, string remembered = "")
        {
            var list = names == null ? new List<string>() : names.ToList();
            if (!string.IsNullOrEmpty(remembered) && list.Contains(remembered)) return remembered;
            foreach (string n in list)
                if (Py.Strip(Py.Fmt("{0}", n)).ToLowerInvariant() == SEED_PREFERRED_NAME) return n;
            if (list.Count == 1) return list[0];
            return null;
        }

        /// <summary>
        /// A positive mm value typed into a field, or null. Tolerates a
        /// trailing 'mm', spaces and a decimal comma.
        /// </summary>
        public static double? ParseMm(string text)
        {
            if (text == null) return null;
            string s = Py.Strip(text);
            if (Py.EndsWith(s.ToLowerInvariant(), "mm")) s = Py.Strip(s.Substring(0, s.Length - 2));
            s = s.Replace(",", ".");
            if (s.Length == 0) return null;
            double v;
            if (!Py.TryFloat(s, out v)) return null;
            if (double.IsNaN(v) || double.IsInfinity(v) || v <= 0) return null;      // nan, inf, non-positive
            return v;
        }

        /// <summary>A mm value as field text: 1500.0 -> '1500', 1234.5 -> '1234.5'; '' for anything that is not a number.</summary>
        public static string MmText(object value)
        {
            double v;
            if (!Py.TryFloat(value, out v)) return "";
            return Py.Fmt("{0:g}", v);
        }

        /// <summary>
        /// Indexes of the labels matching a search box: every whitespace-
        /// separated word of the query must appear (case-insensitive). An
        /// empty query keeps everything.
        /// </summary>
        public static List<int> FilterLabels(IEnumerable<string> labels, string query)
        {
            List<string> words = Py.Split((query ?? "").ToLowerInvariant());
            var keep = new List<int>();
            int i = 0;
            foreach (string label in labels)
            {
                string low = (label ?? "").ToLowerInvariant();
                bool ok = true;
                foreach (string w in words)
                {
                    if (!Py.In(w, low))
                    {
                        ok = false;
                        break;
                    }
                }
                if (ok) keep.Add(i);
                i++;
            }
            return keep;
        }

        // ------------------------------------------------------------------
        // Scope box rotation: which chamber face goes to the top of the plan
        // ------------------------------------------------------------------

        public const double RIGHT_ANGLE = Math.PI / 2.0;

        /// <summary><paramref name="a"/> folded into (-period/2, period/2].</summary>
        public static double WrapAngle(double a, double period)
        {
            double half = period / 2.0;
            // math.fmod: a domain error for an infinite angle or a zero period
            if (!double.IsNaN(a) && !double.IsNaN(period) && (double.IsInfinity(a) || period == 0.0))
                throw new ValueError("math domain error");
            a = a % period;
            if (a <= -half) a += period;
            else if (a > half) a -= period;
            return a;
        }

        /// <summary>
        /// Where a scope box of a fixed height should START (its bottom Z) so
        /// it wraps the chamber from chamber_bottom - chamber_margin upward
        /// while the plan's cut plane still passes through it. Revit only shows
        /// a scope box in a plan - and only lets the plan take it - when the
        /// cut plane intersects the box, and the API cannot resize a box, only
        /// move it.
        ///
        /// Returns (bottom, reaches): reaches is false when the box is too
        /// short to hold both the chamber and the cut plane, in which case it
        /// sits as low as the cut plane allows (top = cut_plane + cut_margin).
        /// </summary>
        public static (double bottom, bool reaches) BoxBottom(double chamberBottom, double boxHeight, double cutPlane,
                                                              double chamberMargin, double cutMargin)
        {
            double want = chamberBottom - chamberMargin;
            double lowestOk = cutPlane + cutMargin - boxHeight;    // top clears the plane
            double highestOk = cutPlane - cutMargin;               // bottom stays under it
            if (want >= lowestOk) return (Math.Min(want, highestOk), true);
            return (lowestOk, false);
        }

        /// <summary>
        /// The rotation to give a chamber's scope box so that the chamber face
        /// most aligned with 'up' sits at the top of the plan.
        ///
        /// chamberAngle: the instance's plan rotation (radians, anticlockwise
        /// from project X). upReference: the rotation of the direction that
        /// counts as 'up' relative to project north - 0 for a Project North
        /// plan, the project's angle to True North for a True North plan.
        ///
        /// A rotated scope box turns its plan view with it, so of the four
        /// rotations that align the box to the chamber (the angle plus any
        /// quarter turn) the one within 45 degrees of the up reference is
        /// chosen: the view stays as close to north-up as the chamber allows.
        /// </summary>
        public static double UprightRotation(double chamberAngle, double upReference = 0.0)
        {
            return upReference + WrapAngle(chamberAngle - upReference, RIGHT_ANGLE);
        }

        // ------------------------------------------------------------------
        // Reference-plane dimension RULES: "z 1-5 chain", "x all", "y 2,3,5 direct"
        // ------------------------------------------------------------------

        private static readonly Regex PLANE_RE = new Regex(@"^\s*([xyzXYZ])\s*0*(\d+)\s*$");
        private static readonly Regex SPEC_FROM_RE = new Regex(@"^(\d+)\s*-\s*$");
        private static readonly Regex SPEC_SPLIT_RE = new Regex(@"[,;\s]+");
        private static readonly Regex SPEC_RANGE_RE = new Regex(@"^(\d+)\s*-\s*(\d+)$");
        private static readonly Regex NAMES_SPLIT_RE = new Regex(@"[,\s;/]+");
        private static readonly Regex NAME_RE = new Regex(@"^([xyzXYZ])(\d+)$");

        /// <summary>
        /// The number of a reference plane named &lt;axis&gt;&lt;number&gt; (x1, Y02,
        /// z 5 ...) for the given axis letter, else null.
        /// </summary>
        public static long? PlaneNumber(string name, string axis)
        {
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(axis)) return null;
            Match m = PLANE_RE.Match(name);
            if (!m.Success || m.Groups[1].Value.ToLowerInvariant() != axis.ToLowerInvariant()) return null;
            return PlaneInt(m.Groups[2].Value);
        }

        private static JObj PlaneSpec(string kind, long? start, JArr nums)
        {
            return new JObj { { "kind", kind }, { "start", start == null ? null : (object)start.Value }, { "nums", nums } };
        }

        /// <summary>
        /// Which plane numbers a rule wants. Accepts:
        ///     'all' or ''   -> every plane found, in number order
        ///     '1-'          -> from 1 up to the highest found
        ///     '1-5'         -> 1, 2, 3, 4, 5 (a descending range is reversed)
        ///     '2,3,5'       -> exactly those (commas, spaces or semicolons)
        ///     '1-3,5'       -> ranges and numbers mixed
        /// Returns {"kind": "all" | "from" | "exact", "start": long or null,
        /// "nums": [long..]} or null when the text makes no sense.
        /// </summary>
        public static JObj ParsePlaneSpec(object spec)
        {
            string text = Py.Strip(TextOr(spec, "")).ToLowerInvariant();
            if (text == "" || text == "all" || text == "*") return PlaneSpec("all", null, new JArr());
            Match m = SPEC_FROM_RE.Match(text);
            if (m.Success)
            {
                long? start = PlaneInt(m.Groups[1].Value);
                if (start == null) return null;
                return PlaneSpec("from", start, new JArr());
            }
            var nums = new JArr();
            var seen = new HashSet<long>();
            foreach (string part in SPEC_SPLIT_RE.Split(text))
            {
                if (part.Length == 0) continue;
                m = SPEC_RANGE_RE.Match(part);
                if (m.Success)
                {
                    long? a = PlaneInt(m.Groups[1].Value), b = PlaneInt(m.Groups[2].Value);
                    if (a == null || b == null) return null;
                    long step = b.Value >= a.Value ? 1 : -1;
                    for (long n = a.Value; n != b.Value + step; n += step)
                        if (seen.Add(n)) nums.Add(n);
                    continue;
                }
                if (!Py.IsDigit(part)) return null;
                long? one = PlaneInt(part);
                if (one == null) return null;
                if (seen.Add(one.Value)) nums.Add(one.Value);
            }
            if (nums.Count == 0) return null;
            return PlaneSpec("exact", null, nums);
        }

        /// <summary>
        /// The plane numbers a parsed spec asks for, given the numbers that
        /// exist on the chamber (any order). 'all' and 'from' only ever name
        /// planes that exist; 'exact' names what was typed, missing or not.
        /// </summary>
        public static List<long> WantedNumbers(JObj parsed, IEnumerable available)
        {
            var set = new HashSet<long>();
            if (available != null)
                foreach (object n in available) set.Add(PyInt(n));
            List<long> have = Py.Sorted(set);
            if (parsed == null) return new List<long>();
            string kind = parsed["kind"] as string;
            if (kind == "all") return have;
            if (kind == "from")
            {
                long start = PyInt(parsed["start"]);
                return have.Where(n => n >= start).ToList();
            }
            var res = new List<long>();
            foreach (object n in Iterate(parsed["nums"])) res.Add(PyInt(n));
            return res;
        }

        /// <summary>
        /// 'x1, y1' -> [('x', 1), ('y', 1)]. An empty list for blank text; null
        /// when a token is not &lt;axis&gt;&lt;number&gt; (axis x, y or z).
        /// </summary>
        public static List<(string axis, long n)> ParsePlaneNames(object text)
        {
            var res = new List<(string axis, long n)>();
            foreach (string tok in NAMES_SPLIT_RE.Split(Py.Strip(TextOr(text, ""))))
            {
                if (tok.Length == 0) continue;
                Match m = NAME_RE.Match(tok);
                if (!m.Success) return null;
                long? n = PlaneInt(m.Groups[2].Value);
                if (n == null) return null;
                res.Add((m.Groups[1].Value.ToLowerInvariant(), n.Value));
            }
            return res;
        }

        /// <summary>[('x', 1), ('y', 1)] -> 'x1, y1'.</summary>
        public static string PlaneNamesText(IEnumerable<(string axis, long n)> pairs)
        {
            if (pairs == null) return "";
            return string.Join(", ", pairs.Select(p => Py.Fmt("{0}{1}", p.axis, p.n)));
        }

        /// <summary>
        /// A centreline-string rule: which categories (default all three),
        /// which strings (column spacing above the bank, row spacing left of
        /// it) and, with setout, the named planes a setting-out dimension runs
        /// from to the nearest run: across ('x1, y1' - the first this view can
        /// take) on the column line, up ('z1') on the row line. null when
        /// nothing is left to draw.
        /// </summary>
        public static JObj PipesRule(object cats = null, bool cols = true, bool rows = true, bool setout = false,
                                     object across = null, object up = null)
        {
            return NormaliseRule(new JObj
            {
                { "kind", RULE_PIPES }, { "cats", cats }, { "cols", cols }, { "rows", rows },
                { "setout", setout }, { "across", across }, { "up", up },
            });
        }

        /// <summary>
        /// A rule dict cleaned up. Kind 'planes' (the default): axis in
        /// DIM_AXES, spec text, mode 'chain' | 'direct', skip and inside bools.
        /// Kind 'pipes': cats (subset of PIPE_CATS in that order), cols and
        /// rows bools, setout bool with its across / up plane names. null when
        /// the rule is unusable.
        /// </summary>
        public static JObj NormaliseRule(object rule)
        {
            var d = rule as IDictionary<string, object>;
            if (d == null) return null;
            string kind = Py.Strip(TextOr(Py.Get(d, "kind"), RULE_PLANES)).ToLowerInvariant();
            if (kind == RULE_PIPES)
            {
                object raw = Py.Get(d, "cats");
                IEnumerable<object> given;
                if (raw == null) given = PIPE_CATS;
                else if (raw is string) given = new[] { raw };        // one name given as text
                else given = Iterate(raw);
                var have = new HashSet<string>(StringComparer.Ordinal);
                foreach (object c in given) have.Add(Py.Strip(Py.Fmt("{0}", c)).ToLowerInvariant());
                var cats = new JArr();
                foreach (string c in PIPE_CATS)
                    if (have.Contains(c)) cats.Add(c);
                bool cols = Py.Truthy(Py.Get(d, "cols", (object)true));
                bool rows = Py.Truthy(Py.Get(d, "rows", (object)true));
                string across = PlaneNamesText(ParsePlaneNames(Py.Get(d, "across")));
                string upward = PlaneNamesText(ParsePlaneNames(Py.Get(d, "up")));
                bool setout = Py.Truthy(Py.Get(d, "setout", (object)false)) && (across.Length > 0 || upward.Length > 0);
                if (cats.Count == 0 || !(cols || rows || setout)) return null;
                return new JObj
                {
                    { "kind", RULE_PIPES }, { "cats", cats }, { "cols", cols }, { "rows", rows },
                    { "setout", setout }, { "across", setout ? across : "" }, { "up", setout ? upward : "" },
                };
            }
            if (kind != RULE_PLANES) return null;
            string axis = Py.Strip(TextOr(Py.Get(d, "axis"), "")).ToLowerInvariant();
            if (Array.IndexOf(DIM_AXES, axis) < 0) return null;
            object rawSpec = Py.Get(d, "spec");
            string spec = Py.Strip(Py.Fmt("{0}", rawSpec != null ? rawSpec : "all"));
            if (ParsePlaneSpec(spec) == null) return null;
            string mode = Py.Get(d, "mode") as string;
            if (mode != Z_CHAIN && mode != Z_DIRECT) mode = Z_CHAIN;
            return new JObj
            {
                { "kind", RULE_PLANES }, { "axis", axis }, { "spec", spec.Length > 0 ? spec : "all" },
                { "mode", mode }, { "skip", Py.Truthy(Py.Get(d, "skip", (object)true)) },
                { "inside", Py.Truthy(Py.Get(d, "inside", (object)true)) },
            };
        }

        /// <summary>
        /// 'z  1-5  chain  (skip missing)' or 'pipes + conduits  centrelines:
        /// columns above + rows left' for the list box.
        /// </summary>
        public static string RuleLabel(object rule)
        {
            JObj r = NormaliseRule(rule);
            if (r == null) return "(invalid rule)";
            if ((string)r["kind"] == RULE_PIPES)
            {
                var strings = new List<string>();
                if ((bool)r["cols"]) strings.Add("columns above");
                if ((bool)r["rows"]) strings.Add("rows left");
                if ((bool)r["setout"])
                {
                    strings.Add(Py.Fmt("setting-out from {0}", string.Join(
                        " / ", new[] { (string)r["across"], (string)r["up"] }.Where(x => x.Length > 0))));
                }
                return Py.Fmt("{0}  centrelines: {1}",
                              string.Join(" + ", ((JArr)r["cats"]).Select(c => (string)c + "s")),
                              string.Join(" + ", strings));
            }
            return Py.Fmt("{0}  {1}  {2}{3}{4}",
                          r["axis"], r["spec"],
                          (string)r["mode"] == Z_CHAIN ? "chain" : "direct",
                          (bool)r["skip"] ? "  (skip missing)" : "  (all or nothing)",
                          (bool)r["inside"] ? "  (inside the outline)" : "");
        }

        /// <summary>
        /// The rule list to start from when none is saved: the old single z
        /// setting carried over (z, from 1 to the highest, its chain / direct
        /// and skip choices), or nothing when the old z string was turned off.
        /// </summary>
        public static JArr DefaultRules(JObj settings = null)
        {
            JObj old = DimSettings(settings);
            var res = new JArr();
            if (!(bool)old["z_planes"]) return res;
            res.Add(new JObj
            {
                { "kind", RULE_PLANES }, { "axis", "z" }, { "spec", "1-" },
                { "mode", old["z_mode"] }, { "skip", old["z_skip"] }, { "inside", true },
            });
            return res;
        }

        /// <summary>
        /// The saved plane-string rules, cleaned; the carried-over default
        /// when nothing is saved yet.
        /// </summary>
        public static JArr DimRules(JObj settings)
        {
            settings = settings ?? new JObj();
            object raw = settings.Get(SETTINGS_DIM_RULES);
            if (raw is string || raw is IDictionary<string, object> || !(raw is IList)) return DefaultRules(settings);
            var res = new JArr();
            foreach (object r in (IList)raw)
            {
                JObj n = NormaliseRule(r);
                if (n != null) res.Add(n);
            }
            return res;
        }

        public const string CUSTOM_SET_LABEL = "(custom - the list below)";

        // Where a string sits: this far off the chamber's extent ON PAPER (times
        // the view scale in the model), each further string on the same side one
        // step further out.
        public const double STRING_GAP_PAPER_MM = 10.0;
        public const double STRING_STEP_PAPER_MM = 7.0;

        /// <summary>
        /// Model-mm offset of the slot-th string (0 = first) on one side of
        /// the chamber in a view drawn at 1:scale. A bad scale counts as 1:1,
        /// a bad slot as the first.
        /// </summary>
        public static double StringOffsetMm(object scale, object slot, double gap = STRING_GAP_PAPER_MM,
                                            double step = STRING_STEP_PAPER_MM)
        {
            double sc;
            if (!Py.TryFloat(scale, out sc)) sc = 1.0;
            if (sc <= 0) sc = 1.0;
            double k;
            if (slot is float) slot = (double)(float)slot;
            if (slot is double)
            {
                double d = (double)slot;
                // int(inf) is an OverflowError, which the Python does not catch
                if (double.IsInfinity(d)) throw new OverflowException("cannot convert float infinity to integer");
                k = d >= 1.0 ? Math.Truncate(d) : 0.0;      // max(0, int(d)); int(nan) is a ValueError -> 0
            }
            else
            {
                long whole;
                if (!TryPyInt(slot, out whole)) whole = 0;
                k = Math.Max(0L, whole);
            }
            return sc * (gap + step * k);
        }

        /// <summary>
        /// A saved dimension set cleaned: {'rules': [rule...]}. A set saved
        /// when the pipe strings were a separate tick ('pipes': true) gets a
        /// centreline rule put first, so it still draws what it did. null when
        /// it is not a dict.
        /// </summary>
        public static JObj NormaliseDimSet(object raw)
        {
            var d = raw as IDictionary<string, object>;
            if (d == null) return null;
            var rules = new JArr();
            object rawRules = Py.Get(d, "rules");
            if (Py.Truthy(rawRules))
            {
                foreach (object r in Iterate(rawRules))
                {
                    JObj n = NormaliseRule(r);
                    if (n != null) rules.Add(n);
                }
            }
            if (Py.Truthy(Py.Get(d, "pipes")) && !rules.Any(r => (string)((JObj)r)["kind"] == RULE_PIPES))
                rules.Insert(0, PipesRule());
            return new JObj { { "rules", rules } };
        }

        /// <summary>The set name trimmed to one line; "" when there is nothing in it.</summary>
        public static string CleanSetName(object name)
        {
            if (name == null) return "";
            return string.Join(" ", Py.Split(Py.Fmt("{0}", name)));
        }

        /// <summary>
        /// {name: set} of the saved dimension sets, cleaned; bad entries and
        /// blank names dropped.
        /// </summary>
        public static JObj DimSets(JObj settings)
        {
            object raw = settings == null ? null : settings.Get(SETTINGS_DIM_SETS);
            var res = new JObj();
            var d = raw as IDictionary<string, object>;
            if (d != null)
            {
                foreach (var kv in d)
                {
                    string key = CleanSetName(kv.Key);
                    JObj n = NormaliseDimSet(kv.Value);
                    if (key.Length > 0 && n != null) res[key] = n;
                }
            }
            return res;
        }

        /// <summary>The set names in dropdown order (case-insensitive alphabetical).</summary>
        public static List<string> DimSetNames(JObj sets)
        {
            if (sets == null) return new List<string>();
            return Py.Sorted(sets.Keys, n => (n.ToLowerInvariant(), n));
        }

        /// <summary>True when two sets ask for the same dimensions.</summary>
        public static bool SameDimSet(object a, object b)
        {
            JObj na = NormaliseDimSet(a);
            JObj nb = NormaliseDimSet(b);
            if (na == null || nb == null) return false;
            return PyEquals(na["rules"], nb["rules"]);
        }

        // {"rules": rules}
        private static JObj SetOf(IEnumerable<object> rules)
        {
            return new JObj { { "rules", rules == null ? null : JArr.From(rules) } };
        }

        /// <summary>
        /// The name of the saved set equal to this rule list, or null: what
        /// the dropdown shows when the dialog opens with the last-used list.
        /// </summary>
        public static string MatchingDimSet(JObj sets, IEnumerable<object> rules)
        {
            JObj want = SetOf(rules);
            foreach (string name in DimSetNames(sets))
                if (SameDimSet(sets[name], want)) return name;
            return null;
        }

        // JSON-friendly copy for the settings file
        private static JObj PlainSets(JObj sets)
        {
            var res = new JObj();
            foreach (var kv in sets)
            {
                var rules = new JArr();
                foreach (object r in (JArr)((JObj)kv.Value)["rules"]) rules.Add(new JObj((JObj)r));
                res[kv.Key] = new JObj { { "rules", rules } };
            }
            return res;
        }

        /// <summary>
        /// Save the rule list under name in settings. Returns (name, replaced)
        /// with the cleaned name, or (null, false) when the name is blank.
        /// </summary>
        public static (string name, bool replaced) StoreDimSet(JObj settings, object name, IEnumerable<object> rules)
        {
            string key = CleanSetName(name);
            if (key.Length == 0) return (null, false);
            JObj sets = DimSets(settings);
            bool replaced = sets.ContainsKey(key);
            sets[key] = NormaliseDimSet(SetOf(rules));
            settings[SETTINGS_DIM_SETS] = PlainSets(sets);
            return (key, replaced);
        }

        /// <summary>Remove a saved set; true when there was one to remove.</summary>
        public static bool DropDimSet(JObj settings, object name)
        {
            string key = CleanSetName(name);
            JObj sets = DimSets(settings);
            if (!sets.ContainsKey(key)) return false;
            sets.Remove(key);
            settings[SETTINGS_DIM_SETS] = PlainSets(sets);
            return true;
        }

        /// <summary>
        /// Where a chain dimension's references sit along an axis.
        ///
        /// origins / values: each segment's midpoint (3-tuples) and length, in
        /// any order (they are put in geometric order along lineDir, a unit
        /// 3-tuple, first: Revit lists a dimension's segments in the order of
        /// its references, which need not run along the line); along: a
        /// function mapping a 3-tuple to the axis coordinate of interest.
        /// Returns the N+1 reference positions on that axis, in geometric
        /// order along lineDir. A two-reference dimension has one segment (its
        /// own origin and value).
        /// </summary>
        public static List<double> PositionsFromSegments(
            IEnumerable<(double x, double y, double z)> origins, IEnumerable<double> values,
            (double x, double y, double z) lineDir, Func<(double x, double y, double z), double> along)
        {
            return PositionsFromSegments(origins, values.Select(v => (double?)v), lineDir, along);
        }

        /// <summary>
        /// PositionsFromSegments for Revit's Dimension.Value / DimensionSegment.Value
        /// (a double?): a missing length counts as 0 (the Python's float(v or 0.0)).
        /// </summary>
        public static List<double> PositionsFromSegments(
            IEnumerable<(double x, double y, double z)> origins, IEnumerable<double?> values,
            (double x, double y, double z) lineDir, Func<(double x, double y, double z), double> along)
        {
            var segs = new List<((double x, double y, double z) o, double? v)>();
            using (var eo = origins.GetEnumerator())
            using (var ev = values.GetEnumerator())
            {
                while (eo.MoveNext() && ev.MoveNext())
                    segs.Add((eo.Current, ev.Current));
            }
            segs = Py.Sorted(segs, s => s.o.x * lineDir.x + s.o.y * lineDir.y + s.o.z * lineDir.z);
            var pts = new List<double>();
            for (int i = 0; i < segs.Count; i++)
            {
                var o = segs[i].o;
                double half = 0.5 * (segs[i].v ?? 0.0);
                var start = (o.x - lineDir.x * half, o.y - lineDir.y * half, o.z - lineDir.z * half);
                var end = (o.x + lineDir.x * half, o.y + lineDir.y * half, o.z + lineDir.z * half);
                if (i == 0) pts.Add(along(start));
                pts.Add(along(end));
            }
            return pts;
        }

        /// <summary>
        /// Indexes (into positions, sorted ascending first) that fall outside
        /// [low - tol, high + tol] - the planes a chain reaches to that lie
        /// beyond the chamber's visible box.
        /// </summary>
        public static List<int> OutsideSpan(IList<double> positions, double low, double high, double tol = 0.0)
        {
            List<int> order = Py.Sorted(Enumerable.Range(0, positions.Count), i => positions[i]);
            var res = new List<int>();
            for (int rank = 0; rank < order.Count; rank++)
            {
                double p = positions[order[rank]];
                if (p < low - tol || p > high + tol) res.Add(rank);
            }
            return res;
        }
    }
}
