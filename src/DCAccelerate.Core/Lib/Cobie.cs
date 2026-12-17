using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// COBie / Uniclass parameter population - the PURE half (port of
    /// lib/pymep_cobie.py; no Revit or WPF types) so the test suite
    /// exercises it. The COBie panel's buttons do the Revit side: collecting
    /// facts about each element, binding shared parameters, writing values.
    ///
    /// THE MODEL
    ///   * A RULE says which elements it is for - categories, a family-name
    ///     pattern, a type-name pattern, a system pattern (plain substring or
    ///     regex, case-insensitive) - and what to write: Uniclass codes on the
    ///     Pr / Ss / EF axes and a table of parameter -> value template.
    ///   * Every matching rule applies, in list order; a later rule overrides
    ///     an earlier one for the same parameter. So "all pipes get this Ss
    ///     code" can sit above "this family gets that Pr code".
    ///   * A value TEMPLATE may carry tokens: {family} {type} {category}
    ///     {mark} {system} {level} {id} {pr} {pr_title} {ss} {ss_title} {ef}
    ///     {ef_title} and {uniclass} (= "{pr} : {pr_title}"). A template that
    ///     expands to blank is skipped unless write_blanks is on.
    ///   * PARAMETER KIND (instance / type) and TYPE (text / yesno) follow the
    ///     conventional names - COBie.Type.* and Classification.Uniclass.Pr/EF.*
    ///     on the type, COBie, COBie.Component.* and
    ///     Classification.Uniclass.Ss.* on the instance - and can be
    ///     overridden per parameter.
    ///   * UNICLASS TABLES are read from CSV exports of the official tables (a
    ///     'Code' column and a 'Title' column, anything else ignored); the
    ///     table letter is the code's prefix (Pr_, Ss_, EF_, ...). Nothing is
    ///     bundled: a wrong code in a deliverable is worse than none.
    ///   * A shared parameter created by the tool gets a GUID derived from its
    ///     name, so the same parameter has the same GUID in every project.
    ///
    /// The rule set travels as JSON ({"kind": "pymep-cobie-rules"}) so it can
    /// be kept per project and shared between offices.
    ///
    /// Shapes, as in the Python: a rule, a facts record and a check row are
    /// string-keyed dictionaries (JObj); lists are JArr / List.
    /// </summary>
    public static class Cobie
    {
        public const string RULES_FILENAME = "cobie_rules.json";
        public const string RULES_KIND = "pymep-cobie-rules";
        public const int RULES_VERSION = 1;

        public const string SETTINGS_TABLES_FOLDER = "cobie_uniclass_folder";
        public const string SETTINGS_SCOPE = "cobie_scope";
        public const string SETTINGS_BIND = "cobie_bind_missing";
        public const string SETTINGS_WRITE_BLANKS = "cobie_write_blanks";

        public const string SCOPE_MODEL = "model";
        public const string SCOPE_VIEW = "view";
        public const string SCOPE_SELECTION = "selection";
        public static readonly string[] SCOPES = { SCOPE_MODEL, SCOPE_VIEW, SCOPE_SELECTION };

        public static readonly string[] AXES = { "Pr", "Ss", "EF" };
        public static readonly string[] TOKENS =
        {
            "family", "type", "category", "mark", "system", "level", "id",
            "pr", "pr_title", "ss", "ss_title", "ef", "ef_title", "uniclass"
        };

        /// <summary>Group name in the shared parameter file (a data identifier - never rebranded).</summary>
        public const string PARAM_GROUP = "pyMEP COBie";

        // uuid.UUID("5a2c1f4e-9b7d-4c3a-8e61-0d2f7b9c4a15").bytes
        private static readonly byte[] GUID_NAMESPACE =
        {
            0x5a, 0x2c, 0x1f, 0x4e, 0x9b, 0x7d, 0x4c, 0x3a, 0x8e, 0x61, 0x0d, 0x2f, 0x7b, 0x9c, 0x4a, 0x15
        };

        /// <summary>
        /// The namespace for names with a character above U+00FF, hashed as
        /// UTF-8: uuid5(GUID_NAMESPACE, "utf-8"), e7874c1a-a8ab-53f5-b617-6737a10bcffb.
        /// A different namespace means a different hash input, so these GUIDs
        /// cannot repeat one made for a name of one byte per character.
        /// </summary>
        private static readonly byte[] GUID_NAMESPACE_UTF8 = Uuid5(GUID_NAMESPACE, Encoding.ASCII.GetBytes("utf-8"));

        /// <summary>
        /// The conventional parameter names (Autodesk COBie Extension for
        /// Revit and the NBS / Classification Manager Uniclass set) with the
        /// value template a new rule starts from.
        /// </summary>
        public static readonly (string Name, string Template)[] DEFAULT_VALUES =
        {
            ("COBie", "Yes"),
            ("COBie.Type.Category", "{uniclass}"),
            ("COBie.Type.Name", "{family} : {type}"),
            ("COBie.Type.AssetType", "Fixed"),
            ("COBie.Component.Name", "{mark}"),
            ("COBie.Component.Description", "{type}"),
            ("Classification.Uniclass.Pr.Number", "{pr}"),
            ("Classification.Uniclass.Pr.Description", "{pr_title}"),
            ("Classification.Uniclass.Ss.Number", "{ss}"),
            ("Classification.Uniclass.Ss.Description", "{ss_title}"),
            ("Classification.Uniclass.EF.Number", "{ef}"),
            ("Classification.Uniclass.EF.Description", "{ef_title}"),
        };

        // (name prefix, kind, type) - first match wins; unknown names are
        // instance text parameters.
        private static readonly (string Prefix, string Kind, string Type)[] KIND_TABLE =
        {
            ("cobie.type.", "type", "text"),
            ("cobie.component.", "instance", "text"),
            ("cobie", "instance", "yesno"),
            ("classification.uniclass.ss.", "instance", "text"),
            ("classification.uniclass.", "type", "text"),
            ("classification.", "type", "text"),
        };

        public static readonly string[] KINDS = { "instance", "type" };
        public static readonly string[] TYPES = { "text", "yesno" };

        private static readonly string[] PATTERN_KEYS = { "family", "type", "system" };
        private const char BOM = (char)0xFEFF;

        // -----------------------------------------------------------------
        // Python shapes: dictionaries, iteration, unpacking
        // -----------------------------------------------------------------

        /// <summary>isinstance(o, dict): any .NET dictionary.</summary>
        private static bool IsDict(object o)
        {
            return o is IDictionary<string, object> || o is IDictionary;
        }

        /// <summary>d.get(key, default) on whatever IsDict accepts.</summary>
        private static object Get(object dict, string key, object dflt = null)
        {
            var sd = dict as IDictionary<string, object>;
            if (sd != null)
            {
                object v;
                return sd.TryGetValue(key, out v) ? v : dflt;
            }
            var d = (IDictionary)dict;
            return d.Contains(key) ? d[key] : dflt;
        }

        /// <summary>d.items() on whatever IsDict accepts, in the dictionary's own order.</summary>
        private static List<KeyValuePair<object, object>> Items(object dict)
        {
            var res = new List<KeyValuePair<object, object>>();
            var sd = dict as IDictionary<string, object>;
            if (sd != null)
            {
                foreach (var kv in sd) res.Add(new KeyValuePair<object, object>(kv.Key, kv.Value));
                return res;
            }
            foreach (DictionaryEntry e in (IDictionary)dict) res.Add(new KeyValuePair<object, object>(e.Key, e.Value));
            return res;
        }

        private static string TypeName(object o)
        {
            if (o == null) return "NoneType";
            if (o is string) return "str";
            if (o is bool) return "bool";
            if (o is int || o is long || o is short || o is byte) return "int";
            if (o is double || o is float) return "float";
            return o.GetType().Name;
        }

        /// <summary>
        /// Python's "for x in o": a dictionary gives its keys, text its
        /// characters, a list its items; anything else is Python's TypeError
        /// (there is no TypeError class in Core, so an InvalidCastException).
        /// </summary>
        private static List<object> Iter(object o)
        {
            var res = new List<object>();
            var s = o as string;
            if (s != null)
            {
                foreach (char c in s) res.Add(c.ToString());
                return res;
            }
            var sd = o as IDictionary<string, object>;
            if (sd != null)
            {
                foreach (var kv in sd) res.Add(kv.Key);
                return res;
            }
            var d = o as IDictionary;
            if (d != null)
            {
                foreach (DictionaryEntry e in d) res.Add(e.Key);
                return res;
            }
            var en = o as IEnumerable;
            if (en != null)
            {
                foreach (object x in en) res.Add(x);
                return res;
            }
            throw new InvalidCastException("iteration over non-sequence of type " + TypeName(o));
        }

        /// <summary>The items of a C# tuple or key/value pair, or null when the value is neither.</summary>
        private static List<object> TupleItems(object o)
        {
            if (o == null) return null;
            Type t = o.GetType();
            if (!t.IsGenericType) return null;
            string n = t.GetGenericTypeDefinition().FullName ?? "";
            var res = new List<object>();
            if (n.StartsWith("System.Collections.Generic.KeyValuePair`", StringComparison.Ordinal))
            {
                res.Add(t.GetProperty("Key").GetValue(o, null));
                res.Add(t.GetProperty("Value").GetValue(o, null));
                return res;
            }
            bool valueTuple = n.StartsWith("System.ValueTuple`", StringComparison.Ordinal);
            if (!valueTuple && !n.StartsWith("System.Tuple`", StringComparison.Ordinal)) return null;
            for (int i = 1; i <= 7; i++)
            {
                string item = "Item" + i.ToString(Py.Inv);
                if (valueTuple)
                {
                    var fi = t.GetField(item);
                    if (fi == null) break;
                    res.Add(fi.GetValue(o));
                }
                else
                {
                    var pi = t.GetProperty(item);
                    if (pi == null) break;
                    res.Add(pi.GetValue(o, null));
                }
            }
            return res;
        }

        /// <summary>Python's "a, b = item": exactly two items, or ValueError.</summary>
        private static KeyValuePair<object, object> Unpack2(object item)
        {
            List<object> parts = TupleItems(item);
            if (parts == null)
            {
                if (!(item is IEnumerable))
                    throw new InvalidCastException(Py.Fmt("'{0}' object is not iterable", TypeName(item)));
                parts = Iter(item);
            }
            if (parts.Count < 2) throw new ValueError(Py.Fmt("need more than {0} values to unpack", parts.Count));
            if (parts.Count > 2) throw new ValueError("too many values to unpack");
            return new KeyValuePair<object, object>(parts[0], parts[1]);
        }

        // -----------------------------------------------------------------
        // text helpers
        // -----------------------------------------------------------------

        public static string Text(object v)
        {
            if (v == null) return "";
            return Py.Strip(Py.Fmt("{0}", v));
        }

        /// <summary>
        /// 'Yes' / 'No' / '1' / '0' / 'true' / 'false' -> 1 / 0; null when
        /// the text is neither.
        /// </summary>
        public static int? ToYesno(object text)
        {
            string t = Text(text).ToLowerInvariant();
            if (t == "yes" || t == "y" || t == "1" || t == "true" || t == "on" || t == "x")
                return 1;
            if (t == "no" || t == "n" || t == "0" || t == "false" || t == "off" || t == "")
                return t.Length > 0 ? 0 : (int?)null;
            return null;
        }

        // -----------------------------------------------------------------
        // parameters
        // -----------------------------------------------------------------

        public static (string Kind, string Type) LookupKind(object name)
        {
            string low = Text(name).ToLowerInvariant();
            foreach (var row in KIND_TABLE)
            {
                if (low == Py.RStrip(row.Prefix, ".") || Py.StartsWith(low, row.Prefix))
                    return (row.Kind, row.Type);
            }
            return ("instance", "text");
        }

        /// <summary>(overrides or {}).get(_text(name)) or {} - a truthy entry that is not a dictionary raises, as in Python.</summary>
        private static object Override(IDictionary<string, object> overrides, object name)
        {
            object ov = Py.Get(overrides, Text(name));
            if (!Py.Truthy(ov)) return null;
            if (!IsDict(ov))
                throw new InvalidCastException(Py.Fmt("'{0}' object has no attribute 'get'", TypeName(ov)));
            return ov;
        }

        /// <summary>'instance' or 'type' for a parameter name (overrides win).</summary>
        public static string ParamKind(object name, IDictionary<string, object> overrides = null)
        {
            object ov = Override(overrides, name);
            string k = ov == null ? null : Get(ov, "kind") as string;
            if (k != null && Array.IndexOf(KINDS, k) >= 0) return k;
            return LookupKind(name).Kind;
        }

        /// <summary>'text' or 'yesno' for a parameter name (overrides win).</summary>
        public static string ParamType(object name, IDictionary<string, object> overrides = null)
        {
            object ov = Override(overrides, name);
            string t = ov == null ? null : Get(ov, "type") as string;
            if (t != null && Array.IndexOf(TYPES, t) >= 0) return t;
            return LookupKind(name).Type;
        }

        /// <summary>
        /// A stable GUID for a parameter name (case-insensitive), so a
        /// parameter the tool creates has the same GUID in every project:
        /// str(uuid.uuid5(_GUID_NAMESPACE, name.lower())), the name hashed one
        /// byte per character as pyMEP did. A name with a character above
        /// U+00FF, which that cannot hash, is hashed as UTF-8 in
        /// GUID_NAMESPACE_UTF8.
        /// </summary>
        public static string ParamGuid(object name)
        {
            string low = Text(name).ToLowerInvariant();
            byte[] ns = GUID_NAMESPACE;
            byte[] bytes = new byte[low.Length];
            for (int i = 0; i < low.Length; i++)
            {
                if (low[i] > 0xFF)
                {
                    ns = GUID_NAMESPACE_UTF8;
                    bytes = new UTF8Encoding(false, false).GetBytes(low);
                    break;
                }
                bytes[i] = (byte)low[i];
            }
            byte[] uuid = Uuid5(ns, bytes);
            var sb = new StringBuilder(36);
            for (int i = 0; i < 16; i++)
            {
                if (i == 4 || i == 6 || i == 8 || i == 10) sb.Append('-');
                sb.Append(uuid[i].ToString("x2", Py.Inv));
            }
            return sb.ToString();
        }

        /// <summary>The 16 bytes of uuid.uuid5(namespace, name) for a name given as bytes.</summary>
        private static byte[] Uuid5(byte[] ns, byte[] name)
        {
            var data = new byte[ns.Length + name.Length];
            Array.Copy(ns, data, ns.Length);
            Array.Copy(name, 0, data, ns.Length, name.Length);
            byte[] hash;
            using (var sha = SHA1.Create()) hash = sha.ComputeHash(data);
            hash[6] = (byte)((hash[6] & 0x0f) | 0x50);       // version 5
            hash[8] = (byte)((hash[8] & 0x3f) | 0x80);       // RFC 4122 variant
            var uuid = new byte[16];
            Array.Copy(hash, uuid, 16);
            return uuid;
        }

        /// <summary>{name: {'kind', 'type'}} cleaned; unknown kinds / types dropped.</summary>
        public static JObj NormaliseParams(object raw)
        {
            var res = new JObj();
            if (!IsDict(raw)) return res;
            foreach (var kv in Items(raw))
            {
                string key = Text(kv.Key);
                object spec = kv.Value;
                if (key.Length == 0 || !IsDict(spec)) continue;
                var entry = new JObj();
                string kind = Get(spec, "kind") as string;
                if (kind != null && Array.IndexOf(KINDS, kind) >= 0) entry["kind"] = kind;
                string type = Get(spec, "type") as string;
                if (type != null && Array.IndexOf(TYPES, type) >= 0) entry["type"] = type;
                if (entry.Count > 0) res[key] = entry;
            }
            return res;
        }

        /// <summary>Every parameter name the rules write, first appearance first.</summary>
        public static List<string> ParametersIn(IEnumerable rules)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var res = new List<string>();
            if (rules == null) return res;
            foreach (object r in rules)
            {
                object values = Get(r, "values");
                if (!Py.Truthy(values)) continue;
                foreach (object item in Iter(values))
                {
                    string name = (string)item;
                    if (seen.Add(name)) res.Add(name);
                }
            }
            return res;
        }

        // -----------------------------------------------------------------
        // rules
        // -----------------------------------------------------------------

        // Python's re module keeps the patterns it compiled (a rule is normalised again
        // for every element and every value), so this keeps them too - and forgets them
        // all at 100, as re does.
        private static readonly Dictionary<string, Regex> RegexCache = new Dictionary<string, Regex>(StringComparer.Ordinal);

        /// <summary>
        /// re.compile(pattern), ready for a case-insensitive search; null when
        /// the pattern is not a valid expression (re.error). The expression
        /// dialect is .NET's, which is also what IronPython's re ran on.
        /// </summary>
        private static Regex Compile(string pattern)
        {
            lock (RegexCache)
            {
                Regex rx;
                if (RegexCache.TryGetValue(pattern, out rx)) return rx;
                try
                {
                    rx = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                }
                catch (ArgumentException)
                {
                    rx = null;
                }
                if (RegexCache.Count >= 100) RegexCache.Clear();
                RegexCache[pattern] = rx;
                return rx;
            }
        }

        public static bool PatternOk(string pattern, bool regex)
        {
            if (!regex || string.IsNullOrEmpty(pattern)) return true;
            return Compile(pattern) != null;
        }

        /// <summary>A rule dict cleaned, or null when it is unusable.</summary>
        public static JObj NormaliseRule(object rule)
        {
            if (!IsDict(rule)) return null;
            string name = Text(Get(rule, "name"));
            var cats = new JArr();
            object rawCats = Get(rule, "categories");
            if (Py.Truthy(rawCats))
            {
                foreach (object item in Iter(rawCats))
                {
                    string c = Text(item);
                    if (c.Length > 0 && !cats.Contains(c)) cats.Add(c);
                }
            }
            bool regex = Py.Truthy(Get(rule, "regex", false));
            var pats = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string key in PATTERN_KEYS)
            {
                pats[key] = Text(Get(rule, key));
                if (!PatternOk(pats[key], regex)) return null;
            }
            var uni = new JObj();
            object rawUni = Get(rule, "uniclass");
            if (!Py.Truthy(rawUni)) rawUni = new JObj();
            foreach (string axis in AXES)
            {
                object one = IsDict(rawUni) ? Get(rawUni, axis) : null;
                string code, title;
                if (IsDict(one))
                {
                    code = Text(Get(one, "code"));
                    title = Text(Get(one, "title"));
                }
                else
                {
                    code = Text(one);
                    title = "";
                }
                uni[axis] = new JObj { { "code", code }, { "title", title } };
            }
            var values = new JObj();
            object rawVals = Get(rule, "values");
            var items = new List<KeyValuePair<object, object>>();
            if (IsDict(rawVals))
                items = Items(rawVals);
            else if (rawVals is IEnumerable && !(rawVals is string))
                foreach (object pair in (IEnumerable)rawVals) items.Add(Unpack2(pair));
            foreach (var kv in items)
            {
                string k = Text(kv.Key);
                if (k.Length > 0) values[k] = Text(kv.Value);
            }
            if (name.Length == 0 && cats.Count == 0 && !pats.Values.Any(p => p.Length > 0))
                name = "(all elements)";
            return new JObj
            {
                { "name", name.Length > 0 ? name : "(unnamed)" },
                { "categories", cats },
                { "family", pats["family"] },
                { "type", pats["type"] },
                { "system", pats["system"] },
                { "regex", regex },
                { "uniclass", uni },
                { "values", values },
                { "enabled", Py.Truthy(Get(rule, "enabled", true)) },
            };
        }

        /// <summary>A new rule with the conventional parameter set filled in.</summary>
        public static JObj StarterRule(string name = "", IEnumerable<string> categories = null)
        {
            var values = new JArr();
            foreach (var pair in DEFAULT_VALUES) values.Add(pair);
            return NormaliseRule(new JObj
            {
                { "name", name },
                { "categories", categories == null ? new JArr() : JArr.From(categories) },
                { "values", values },
            });
        }

        private static string Code(JObj rule, string axis)
        {
            return (string)((JObj)((JObj)rule["uniclass"])[axis])["code"];
        }

        private static string Title(JObj rule, string axis)
        {
            return (string)((JObj)((JObj)rule["uniclass"])[axis])["title"];
        }

        public static string RuleLabel(object rule)
        {
            JObj r = NormaliseRule(rule);
            if (r == null) return "(invalid rule)";
            var where = new List<string>();
            var cats = (JArr)r["categories"];
            if (cats.Count > 0)
                where.Add(string.Join(", ", cats.Take(3).Cast<string>())
                          + (cats.Count > 3 ? Py.Fmt(" +{0}", cats.Count - 3) : ""));
            foreach (string key in PATTERN_KEYS)          // the tag shown is the key itself
            {
                if (((string)r[key]).Length > 0) where.Add(Py.Fmt("{0}~{1}", key, r[key]));
            }
            var codes = AXES.Select(a => Code(r, a)).Where(c => c.Length > 0).ToList();
            var bits = new List<string> { (string)r["name"] };
            if (where.Count > 0) bits.Add("[" + string.Join("; ", where) + "]");
            if (codes.Count > 0) bits.Add(string.Join(" ", codes));
            bits.Add(Py.Fmt("{0} value(s)", ((JObj)r["values"]).Count));
            if (!(bool)r["enabled"]) bits.Add("(off)");
            return string.Join("  ", bits);
        }

        public static bool Matches(string pattern, object text, bool regex)
        {
            if (string.IsNullOrEmpty(pattern)) return true;
            string t = Text(text);
            if (regex)
            {
                Regex rx = Compile(pattern);
                return rx != null && rx.IsMatch(t);
            }
            return Py.In(pattern.ToLowerInvariant(), t.ToLowerInvariant());
        }

        /// <summary>
        /// Does the rule apply to an element described by facts
        /// {category, family, type, system, ...}?
        /// </summary>
        public static bool RuleMatches(object rule, IDictionary<string, object> facts)
        {
            JObj r = NormaliseRule(rule);
            if (r == null || !(bool)r["enabled"]) return false;
            var cats = (JArr)r["categories"];
            if (cats.Count > 0)
            {
                string cat = Text(Py.Get(facts, "category")).ToLowerInvariant();
                if (!cats.Cast<string>().Any(c => c.ToLowerInvariant() == cat)) return false;
            }
            foreach (string key in PATTERN_KEYS)
            {
                if (!Matches((string)r[key], Py.Get(facts, key), (bool)r["regex"])) return false;
            }
            return true;
        }

        /// <summary>
        /// The template with its tokens filled from facts and the rule's
        /// Uniclass codes. Unknown tokens stay as typed.
        /// </summary>
        public static string Expand(object template, IDictionary<string, object> facts, object rule = null)
        {
            JObj r = Py.Truthy(rule) ? NormaliseRule(rule) : null;
            var values = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "family", Text(Py.Get(facts, "family")) },
                { "type", Text(Py.Get(facts, "type")) },
                { "category", Text(Py.Get(facts, "category")) },
                { "mark", Text(Py.Get(facts, "mark")) },
                { "system", Text(Py.Get(facts, "system")) },
                { "level", Text(Py.Get(facts, "level")) },
                { "id", Text(Py.Get(facts, "id")) },
                { "pr", r != null ? Code(r, "Pr") : "" },
                { "pr_title", r != null ? Title(r, "Pr") : "" },
                { "ss", r != null ? Code(r, "Ss") : "" },
                { "ss_title", r != null ? Title(r, "Ss") : "" },
                { "ef", r != null ? Code(r, "EF") : "" },
                { "ef_title", r != null ? Title(r, "EF") : "" },
            };
            values["uniclass"] = (values["pr"].Length > 0 && values["pr_title"].Length > 0)
                ? Py.Fmt("{0} : {1}", values["pr"], values["pr_title"])
                : values["pr"];
            string res = Text(template);
            foreach (string tok in TOKENS) res = res.Replace("{" + tok + "}", values[tok]);
            return Py.Strip(res);
        }

        /// <summary>
        /// {parameter: (value text, rule name)} for one element: every
        /// matching rule in order, later rules overriding earlier ones. Blank
        /// expansions are dropped unless writeBlanks.
        /// </summary>
        public static Dictionary<string, (string Value, string Rule)> PlanElement(
            IDictionary<string, object> facts, IEnumerable rules, bool writeBlanks = false)
        {
            var res = new Dictionary<string, (string Value, string Rule)>(StringComparer.Ordinal);
            if (rules == null) return res;
            foreach (object raw in rules)
            {
                JObj r = NormaliseRule(raw);
                if (r == null || !RuleMatches(r, facts)) continue;
                foreach (var kv in (JObj)r["values"])
                {
                    string value = Expand(kv.Value, facts, r);
                    if (value.Length == 0 && !writeBlanks) continue;
                    res[kv.Key] = (value, (string)r["name"]);
                }
            }
            return res;
        }

        public static List<JObj> CleanRules(object raw)
        {
            var res = new List<JObj>();
            if (!Py.Truthy(raw)) return res;
            foreach (object r in Iter(raw))
            {
                JObj n = NormaliseRule(r);
                if (n != null) res.Add(n);
            }
            return res;
        }

        // -----------------------------------------------------------------
        // rule sets on disk
        // -----------------------------------------------------------------

        public static string RulesToJson(object rules, object @params = null)
        {
            var doc = new JObj
            {
                { "kind", RULES_KIND },
                { "version", RULES_VERSION },
                { "rules", CleanRules(rules) },
                { "params", NormaliseParams(@params) },
            };
            // json.dumps(doc, indent=2, sort_keys=True) - Python 2 keeps the ", " item
            // separator when it indents, so every line that ends in a comma ends ", ".
            // NOT reproduced: IronPython's json.dumps died on a Latin-1 letter (an accented
            // e in a rule name) and left an empty file behind; here the letter is written as
            // its \u00XX escape, as characters above U+00FF always were.
            // The stdlib's ensure_ascii path also escapes DEL (U+007F), which Json.Dumps
            // (pymep_json's writer) leaves as it is.
            return Json.Dumps(doc, 2, sortKeys: true).Replace(((char)0x7f).ToString(), "\\u007f");
        }

        /// <summary>
        /// (rules, params) from a rule-set file; raises ValueError when the
        /// text is not a pyMEP COBie rule set.
        /// </summary>
        public static (List<JObj> Rules, JObj Params) RulesFromJson(string text)
        {
            object data;
            try
            {
                data = Json.Parse(text);
            }
            catch (Exception ex)
            {
                throw new ValueError(Py.Fmt("not JSON: {0}", ex.Message));
            }
            if (!IsDict(data) || !Equals(Get(data, "kind"), RULES_KIND))
                throw new ValueError(Py.Fmt("not a pyMEP COBie rule set (kind must be '{0}')", RULES_KIND));
            return (CleanRules(Get(data, "rules")), NormaliseParams(Get(data, "params")));
        }

        // -----------------------------------------------------------------
        // Uniclass tables
        // -----------------------------------------------------------------

        private static readonly Regex CODE_RE = new Regex("^([A-Za-z]{2})_[0-9A-Za-z_]+$", RegexOptions.CultureInvariant);

        /// <summary>'Pr_65_52_63' -> 'Pr'; '' when the text is not a Uniclass code.</summary>
        public static string TableOf(object code)
        {
            Match m = CODE_RE.Match(Text(code));
            if (!m.Success) return "";
            string g = m.Groups[1].Value;
            return g.Substring(0, 1).ToUpperInvariant() + g.Substring(1);
        }

        /// <summary>The lines iterating io.StringIO(text) gives: split after every "\n".</summary>
        private static List<string> Lines(string text)
        {
            var lines = new List<string>();
            int start = 0;
            while (start < text.Length)
            {
                int nl = text.IndexOf('\n', start);
                if (nl < 0)
                {
                    lines.Add(text.Substring(start));
                    break;
                }
                lines.Add(text.Substring(start, nl - start + 1));
                start = nl + 1;
            }
            return lines;
        }

        /// <summary>
        /// [(code, title), ...] from a CSV export of a Uniclass table. The
        /// header row is the first row holding a 'code' column and a 'title'
        /// column (case-insensitive); other columns are ignored. Rows whose
        /// code is not shaped like a Uniclass code are dropped.
        /// </summary>
        public static List<(string Code, string Title)> ParseTableCsv(string text)
        {
            text = text.TrimStart(BOM);
            List<List<string>> rows = PyCsv.Reader(Lines(text));
            int codeI = -1, titleI = -1, start = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                List<string> low = rows[i].Select(c => Text(c).ToLowerInvariant()).ToList();
                if (low.Contains("code") && low.Contains("title"))
                {
                    codeI = low.IndexOf("code");
                    titleI = low.IndexOf("title");
                    start = i + 1;
                    break;
                }
            }
            var res = new List<(string Code, string Title)>();
            if (codeI < 0) return res;
            for (int i = start; i < rows.Count; i++)
            {
                List<string> row = rows[i];
                if (row.Count <= Math.Max(codeI, titleI)) continue;
                string code = Text(row[codeI]), title = Text(row[titleI]);
                if (TableOf(code).Length > 0) res.Add((code, title));
            }
            return res;
        }

        /// <summary>
        /// The same from the bytes of a file, decoded as UTF-8 (a leading
        /// byte-order mark dropped). Bytes that are not UTF-8 - an older
        /// export in a Windows code page - are read one character per byte,
        /// so their accented titles keep their letters.
        /// </summary>
        public static List<(string Code, string Title)> ParseTableCsv(byte[] data)
        {
            int skip = (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF) ? 3 : 0;
            string text;
            try
            {
                text = new UTF8Encoding(false, true).GetString(data, skip, data.Length - skip);
            }
            catch (DecoderFallbackException)
            {
                var sb = new StringBuilder(data.Length - skip);
                for (int i = skip; i < data.Length; i++) sb.Append((char)data[i]);
                text = sb.ToString();
            }
            return ParseTableCsv(text);
        }

        /// <summary>One {code: title} from several parsed tables (first title wins).</summary>
        public static Dictionary<string, string> MergeTables(IEnumerable<IEnumerable<(string Code, string Title)>> entryLists)
        {
            var res = new Dictionary<string, string>(StringComparer.Ordinal);
            if (entryLists == null) return res;
            foreach (var entries in entryLists)
            {
                foreach (var e in entries)
                {
                    if (!res.ContainsKey(e.Code)) res[e.Code] = e.Title;
                }
            }
            return res;
        }

        /// <summary>Sorted (code, title) pairs of one axis from a merged table.</summary>
        public static List<(string Code, string Title)> CodesForAxis(IDictionary<string, string> table, string axis)
        {
            var res = new List<(string Code, string Title)>();
            if (table == null) return res;
            foreach (var kv in table)
            {
                if (TableOf(kv.Key) == axis) res.Add((kv.Key, kv.Value));
            }
            return Py.Sorted(res);
        }

        /// <summary>
        /// Entries whose code starts with the query or whose title holds
        /// every word of it (case-insensitive), in code order, capped.
        /// </summary>
        public static List<(string Code, string Title)> SearchCodes(IEnumerable<(string Code, string Title)> entries,
                                                                    object query, int limit = 60)
        {
            string q = Text(query).ToLowerInvariant();
            List<string> words = Regex.Split(q, @"\s+", RegexOptions.CultureInvariant).Where(w => w.Length > 0).ToList();
            var res = new List<(string Code, string Title)>();
            if (entries == null) return res;
            foreach (var e in Py.Sorted(entries))
            {
                string lc = e.Code.ToLowerInvariant(), lt = e.Title.ToLowerInvariant();
                if (words.Count == 0 || Py.StartsWith(lc, q) || words.All(w => Py.In(w, lt) || Py.In(w, lc)))
                {
                    res.Add((e.Code, e.Title));
                    if (res.Count >= limit) break;        // after the append: a limit of 0 still gives one
                }
            }
            return res;
        }

        public static string TitleFor(IDictionary<string, string> table, object code)
        {
            return Text(Py.Get(table, Text(code), ""));
        }

        // -----------------------------------------------------------------
        // checks
        // -----------------------------------------------------------------

        /// <summary>
        /// Issues over rows [{id, category, family, type, mark, cobie, pr,
        /// ss}]: cobie true / false / null, codes as text. Returns
        /// (issues [(id, text)], summary dict).
        /// </summary>
        public static (List<(object Id, string Text)> Issues, Dictionary<string, int> Summary) CheckRows(
            IEnumerable<IDictionary<string, object>> rows)
        {
            var issues = new List<(object Id, string Text)>();
            List<IDictionary<string, object>> all = rows == null
                ? new List<IDictionary<string, object>>() : rows.ToList();
            // "is True" / "is False": only a real bool counts, 1 and 0 do not
            var flagged = all.Where(r => Py.Get(r, "cobie") is bool && (bool)Py.Get(r, "cobie")).ToList();
            var marks = new Dictionary<string, List<object>>(StringComparer.Ordinal);
            foreach (var r in flagged)
            {
                string m = Text(Py.Get(r, "mark"));
                if (m.Length > 0)
                    Py.SetDefault(marks, m, new List<object>()).Add(Py.Get(r, "id"));
                else
                    issues.Add((Py.Get(r, "id"), "COBie element without a Mark"));
                if (Text(Py.Get(r, "pr")).Length == 0)
                    issues.Add((Py.Get(r, "id"), "COBie element without a Uniclass Pr code"));
                if (Text(Py.Get(r, "ss")).Length == 0)
                    issues.Add((Py.Get(r, "id"), "COBie element without a Uniclass Ss code"));
            }
            foreach (string m in Py.Sorted(marks.Keys))
            {
                List<object> ids = marks[m];
                if (ids.Count > 1)
                {
                    foreach (object i in ids)
                        issues.Add((i, Py.Fmt("Mark '{0}' shared by {1} COBie elements", m, ids.Count)));
                }
            }
            var summary = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                { "elements", all.Count },
                { "cobie_yes", flagged.Count },
                { "cobie_no", all.Count(r => Py.Get(r, "cobie") is bool && !(bool)Py.Get(r, "cobie")) },
                { "cobie_unset", all.Count(r => Py.Get(r, "cobie") == null) },
                { "issues", issues.Count },
            };
            return (issues, summary);
        }
    }
}
