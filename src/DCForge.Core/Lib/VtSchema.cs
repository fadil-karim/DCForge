using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DCForge.Core;

namespace DCForge.Lib
{
    /// <summary>
    /// View template / filter transfer - the JSON schema layer (port of
    /// lib/pymep_vt_schema.py). Pure: owns the names both sides must agree
    /// on - the document skeleton, the evaluator vocabulary and the
    /// canonical JSON dump (sorted keys + indent so files diff cleanly in
    /// git). The file format is shared with pyMEP: every key and word here
    /// stays byte-identical.
    /// </summary>
    public static class VtSchema
    {
        public const int SCHEMA_VERSION = 1;

        /// <summary>
        /// FilterStringRuleEvaluator / FilterNumericRuleEvaluator class name
        /// -> the schema's evaluator word (and back). One shared vocabulary for
        /// string, double, integer and element-id rules.
        /// </summary>
        public static readonly IReadOnlyDictionary<string, string> STRING_EVALUATORS = new Dictionary<string, string>
        {
            { "FilterStringEquals", "equals" },
            { "FilterStringContains", "contains" },
            { "FilterStringBeginsWith", "begins" },
            { "FilterStringEndsWith", "ends" },
            { "FilterStringGreater", "greater" },
            { "FilterStringGreaterOrEqual", "greater_or_equal" },
            { "FilterStringLess", "less" },
            { "FilterStringLessOrEqual", "less_or_equal" },
        };

        public static readonly IReadOnlyDictionary<string, string> NUMERIC_EVALUATORS = new Dictionary<string, string>
        {
            { "FilterNumericEquals", "equals" },
            { "FilterNumericGreater", "greater" },
            { "FilterNumericGreaterOrEqual", "greater_or_equal" },
            { "FilterNumericLess", "less" },
            { "FilterNumericLessOrEqual", "less_or_equal" },
        };

        public static readonly IReadOnlyDictionary<string, string> STRING_EVALUATOR_NAMES = Invert(STRING_EVALUATORS);
        public static readonly IReadOnlyDictionary<string, string> NUMERIC_EVALUATOR_NAMES = Invert(NUMERIC_EVALUATORS);

        public static readonly IReadOnlyList<string> RULE_KINDS = new[]
        {
            "string", "double", "integer", "element_id", "has_value", "has_no_value",
        };
        public static readonly IReadOnlyList<string> LOGIC_KINDS = new[] { "and", "or", "rules" };
        public static readonly IReadOnlyList<string> PARAM_KINDS = new[] { "builtin", "shared", "project" };

        private static IReadOnlyDictionary<string, string> Invert(IReadOnlyDictionary<string, string> d)
        {
            var o = new Dictionary<string, string>();
            foreach (var kv in d) o[kv.Value] = kv.Key;
            return o;
        }

        /// <summary>
        /// The top-level JSON skeleton. The timestamp is stamped by the caller
        /// (keeps this pure and testable).
        /// </summary>
        public static JObj MakeDocument(string revitVersion = "", string revitBuild = "")
        {
            return new JObj
            {
                { "schema_version", (long)SCHEMA_VERSION },
                { "revit_version", revitVersion },
                { "revit_build", revitBuild },
                { "exported", "" },
                { "filters", new JArr() },
                { "view_templates", new JArr() },
                { "levels", new JArr() },
                { "fill_patterns", new JArr() },
                { "line_patterns", new JArr() },
                { "line_styles", new JArr() },
            };
        }

        /// <summary>
        /// Last-resort encoder for values json does not know (_coerce): ints
        /// first, then floats, then text. In C# the .NET numerics are JSON
        /// natives already; what is left is anything convertible
        /// (IConvertible) or, failing that, its text.
        /// </summary>
        public static object Coerce(object obj)
        {
            var conv = obj as IConvertible;
            if (conv != null && !(obj is string))
            {
                try { return conv.ToInt64(Py.Inv); }
                catch (Exception) { }
                try { return conv.ToDouble(Py.Inv); }
                catch (Exception) { }
            }
            return Py.Str(obj);
        }

        /// <summary>
        /// Canonical JSON text: sorted keys, 2-space indent, no trailing spaces -
        /// identical input produces byte-identical output, so two exports diff
        /// cleanly in git. Unknown values are coerced, never fatal. Pure ASCII
        /// (accented names become \uXXXX escapes).
        /// </summary>
        public static string Dumps(object data)
        {
            return Json.Dumps(CoerceTree(data), indent: 2, sortKeys: true, itemSeparator: ",", keySeparator: ": ");
        }

        /// <summary>json.loads(text).</summary>
        public static object Loads(string text)
        {
            return Json.Parse(text);
        }

        // json's default= hook, applied up front: Json.Dumps refuses what it
        // does not know, Python called default() for exactly those values
        private static object CoerceTree(object v)
        {
            if (v == null || v is string || v is bool || v is double || v is float || v is decimal || v is char) return v;
            if (v is int || v is long || v is short || v is byte || v is sbyte || v is ushort || v is uint || v is ulong) return v;
            if (v is Enum) return Coerce(v);       // int(enum) works under IronPython
            var sd = v as IEnumerable<KeyValuePair<string, object>>;
            if (sd != null)
            {
                var o = new JObj();
                foreach (var kv in sd) o[kv.Key] = CoerceTree(kv.Value);
                return o;
            }
            var d = v as IDictionary;
            if (d != null)
            {
                // json writes non-text keys as text: True -> "true", None -> "null", 1.5 -> "1.5"
                var o = new JObj();
                foreach (DictionaryEntry e in d)
                {
                    string key = e.Key == null ? "null"
                        : e.Key is bool ? ((bool)e.Key ? "true" : "false")
                        : e.Key is double ? Py.ReprFloat((double)e.Key)
                        : Py.Str(e.Key);
                    o[key] = CoerceTree(e.Value);
                }
                return o;
            }
            if (IsTuple(v))
            {
                var a = new JArr();
                foreach (var f in v.GetType().GetFields()) a.Add(CoerceTree(f.GetValue(v)));
                return a;
            }
            var en = v as IEnumerable;
            if (en != null)
            {
                var a = new JArr();
                foreach (var x in en) a.Add(CoerceTree(x));
                return a;
            }
            return Coerce(v);
        }

        private static bool IsTuple(object o)
        {
            var t = o.GetType();
            if (!t.IsGenericType) return false;
            var n = t.FullName ?? "";
            return n.StartsWith("System.ValueTuple`", StringComparison.Ordinal) ||
                   n.StartsWith("System.Tuple`", StringComparison.Ordinal);
        }

        /// <summary>
        /// Human-readable problems with a loaded file - schema version, missing
        /// sections, unknown rule/logic kinds. Empty list = usable.
        /// </summary>
        public static List<string> ValidateDocument(JObj data)
        {
            var notes = new List<string>();
            long ver;
            if (!TryPyInt(data.Get("schema_version", -1L), out ver)) ver = -1;
            if (ver != SCHEMA_VERSION)
                notes.Add(Py.Fmt("schema_version {} (this build reads {})", data.Get("schema_version"), SCHEMA_VERSION));
            if (!IsList(data.Get("filters"))) notes.Add("no 'filters' list");
            if (!IsList(data.Get("view_templates"))) notes.Add("no 'view_templates' list");

            void Walk(object nodeObj, string where)
            {
                JObj node = AsDict(nodeObj);
                object logic = node.Get("logic");
                if (!(logic is string) || !LOGIC_KINDS.Contains((string)logic))
                {
                    notes.Add(Py.Fmt("{}: unknown logic '{}'", where, logic));
                    return;
                }
                if ((string)logic == "rules")
                {
                    foreach (object ro in Iter(node.Get("rules", new JArr())))
                    {
                        JObj r = AsDict(ro);
                        object rk = r.Get("rule");
                        if (!(rk is string) || !RULE_KINDS.Contains((string)rk))
                            notes.Add(Py.Fmt("{}: unknown rule kind '{}'", where, rk));
                        object po = r.Get("parameter");
                        JObj p = Py.Truthy(po) ? AsDict(po) : new JObj();
                        object pk = p.Get("kind");
                        if (!(pk is string) || !PARAM_KINDS.Contains((string)pk))
                            notes.Add(Py.Fmt("{}: unknown parameter kind '{}'", where, pk));
                    }
                }
                else
                {
                    foreach (object c in Iter(node.Get("children", new JArr())))
                        Walk(c, where);
                }
            }

            foreach (object fo in Iter(OrEmpty(data.Get("filters"))))
            {
                JObj f = AsDict(fo);
                if (!Py.Truthy(f.Get("name")))
                {
                    notes.Add("a filter with no name");
                    continue;
                }
                object ef = f.Get("element_filter");
                if (Py.Truthy(ef))
                    Walk(ef, Py.Fmt("filter '{}'", f.Get("name")));
            }
            foreach (object to in Iter(OrEmpty(data.Get("view_templates"))))
            {
                JObj t = AsDict(to);
                if (!Py.Truthy(t.Get("name")))
                    notes.Add("a view template with no name");
            }
            return notes;
        }

        /// <summary>The filter names a template dict references.</summary>
        public static List<object> FiltersUsedBy(JObj template)
        {
            var res = new List<object>();
            foreach (object fo in Iter(template.Get("filters", new JArr())))
            {
                JObj f = AsDict(fo);
                if (Py.Truthy(f.Get("name"))) res.Add(f.Get("name"));
            }
            return res;
        }

        private static readonly Dictionary<string, string> FAMILY_LABELS = new Dictionary<string, string>
        {
            { "ThreeD", "3D" },
            { "DraftingView", "Drafting" },
            { "EngineeringPlan", "Structural Plan" },
        };

        /// <summary>
        /// Human label for a view_family value (str(ViewType) names): the JSON
        /// keeps the machine name, people see '3D' and 'Floor Plan'.
        /// </summary>
        public static string FamilyLabel(object viewFamily)
        {
            if (!Py.Truthy(viewFamily)) return "Other";
            var s = viewFamily as string;
            if (s == null)
                throw new InvalidOperationException(Py.Fmt("'{}' object is not iterable", PyTypeName(viewFamily)));
            string lbl;
            if (FAMILY_LABELS.TryGetValue(s, out lbl)) return lbl;
            var sb = new StringBuilder();
            foreach (char ch in s)
            {
                if (sb.Length > 0 && char.IsUpper(ch)) sb.Append(' ');
                sb.Append(ch);
            }
            return sb.ToString();
        }

        // =================================================================
        // Python dict / list semantics on parsed JSON (shared with the
        // serialize / deserialize halves)
        // =================================================================

        /// <summary>The value as a dict; a non-dict raises the way x.get(..) did ('list' object has no attribute 'get').</summary>
        internal static JObj AsDict(object v)
        {
            var o = v as JObj;
            if (o != null) return o;
            var sd = v as IDictionary<string, object>;
            if (sd != null) return new JObj(sd);
            throw new InvalidOperationException(Py.Fmt("'{}' object has no attribute 'get'", PyTypeName(v)));
        }

        /// <summary>Python iteration of a JSON value: lists give items, dicts keys, strings characters; None / numbers raise.</summary>
        internal static IEnumerable<object> Iter(object v)
        {
            if (v == null || v is bool || v is long || v is int || v is double)
                throw new InvalidOperationException(Py.Fmt("'{}' object is not iterable", PyTypeName(v)));
            var s = v as string;
            if (s != null) return s.Select(c => (object)c.ToString()).ToList();
            var sd = v as IDictionary<string, object>;
            if (sd != null) return sd.Keys.Cast<object>().ToList();
            var en = v as IEnumerable;
            if (en != null) return en.Cast<object>().ToList();
            throw new InvalidOperationException(Py.Fmt("'{}' object is not iterable", PyTypeName(v)));
        }

        /// <summary>x or [] - a falsy value becomes an empty list.</summary>
        internal static object OrEmpty(object v)
        {
            return Py.Truthy(v) ? v : new JArr();
        }

        /// <summary>isinstance(v, list).</summary>
        internal static bool IsList(object v)
        {
            return v is List<object>;
        }

        internal static string PyTypeName(object v)
        {
            if (v == null) return "NoneType";
            if (v is string) return "str";
            if (v is bool) return "bool";
            if (v is long || v is int) return "int";
            if (v is double) return "float";
            if (v is IDictionary<string, object> || v is IDictionary) return "dict";
            if (v is IList) return "list";
            return v.GetType().Name;
        }

        /// <summary>Python int(v) without the exception: whole numbers, floats (truncated), numeric text, bools.</summary>
        internal static bool TryPyInt(object v, out long value)
        {
            value = 0;
            if (v == null) return false;
            if (v is bool) { value = (bool)v ? 1 : 0; return true; }
            if (v is long) { value = (long)v; return true; }
            if (v is int) { value = (int)v; return true; }
            if (v is double)
            {
                double d = (double)v;
                if (double.IsNaN(d) || double.IsInfinity(d) || Math.Abs(d) >= 9.2e18) return false;
                value = (long)Math.Truncate(d);
                return true;
            }
            var s = v as string;
            if (s != null) return Py.TryInt(s, out value);
            return false;
        }

        /// <summary>Python int(v): raises on anything int() refuses.</summary>
        internal static long PyInt(object v)
        {
            long l;
            if (TryPyInt(v, out l)) return l;
            if (v is string) throw new ValueError("invalid literal for int() with base 10: " + Py.Repr(v));
            if (v is double && double.IsNaN((double)v)) throw new ValueError("cannot convert float NaN to integer");
            throw new InvalidOperationException(Py.Fmt("int() argument must be a string or a number, not '{}'", PyTypeName(v)));
        }

        /// <summary>Python int(v) handed to an Int32 .NET argument: overflow raises.</summary>
        internal static int PyInt32(object v)
        {
            return checked((int)PyInt(v));
        }

        /// <summary>
        /// System.Byte(v) the way IronPython converts it: ints wrap modulo 256
        /// (300 -> 44, -1 -> 255), floats truncate and wrap, digit text parses,
        /// None / bool / anything else raises.
        /// </summary>
        internal static byte PyByte(object v)
        {
            if (v == null || v is bool) throw new ValueError("invalid value for Byte.__new__");
            if (v is long || v is int)
            {
                long l = Convert.ToInt64(v, Py.Inv);
                if (l < int.MinValue || l > int.MaxValue)
                    throw new OverflowException("Value was either too large or too small for an Int32.");
                return unchecked((byte)l);
            }
            if (v is double)
            {
                double d = (double)v;
                if (double.IsNaN(d) || double.IsInfinity(d) || Math.Abs(d) >= 9.2e18) return 0;
                return unchecked((byte)(long)Math.Truncate(d));
            }
            var s = v as string;
            if (s != null) return byte.Parse(s, System.Globalization.NumberStyles.Integer, Py.Inv);
            throw new ValueError("invalid value for Byte.__new__");
        }

        /// <summary>Python == between two JSON values (1 == 1.0 == True, dicts and lists item by item).</summary>
        internal static bool PyEq(object a, object b)
        {
            if (a == null || b == null) return a == null && b == null;
            if (IsNum(a) && IsNum(b)) return Convert.ToDouble(a, Py.Inv) == Convert.ToDouble(b, Py.Inv);
            var sa = a as string;
            var sb = b as string;
            if (sa != null || sb != null) return sa != null && sb != null && string.Equals(sa, sb, StringComparison.Ordinal);
            var da = a as IDictionary<string, object>;
            var db = b as IDictionary<string, object>;
            if (da != null || db != null)
            {
                if (da == null || db == null || da.Count != db.Count) return false;
                foreach (var kv in da)
                {
                    object bv;
                    if (!db.TryGetValue(kv.Key, out bv) || !PyEq(kv.Value, bv)) return false;
                }
                return true;
            }
            var la = a as IList;
            var lb = b as IList;
            if (la != null || lb != null)
            {
                if (la == null || lb == null || la.Count != lb.Count) return false;
                for (int i = 0; i < la.Count; i++) if (!PyEq(la[i], lb[i])) return false;
                return true;
            }
            return Equals(a, b);
        }

        private static bool IsNum(object o)
        {
            return o is bool || o is int || o is long || o is double || o is float || o is short || o is byte;
        }
    }
}
