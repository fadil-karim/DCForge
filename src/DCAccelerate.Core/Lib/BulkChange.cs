using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Bulk Change - the pure part (no Revit): the category / family / type
    /// filter, the parameter keys and search, the one-column check on the
    /// selected cells, and the plan of what a new value would change.
    /// (pymep_bulk_change.py)
    ///
    /// The Revit side (Commands/Parameters/BulkChangeCommand and
    /// UI/BulkChangeWindow) lists the elements as rows, reads the chosen
    /// parameters into a grid, and when cells in one column are selected and
    /// a value typed, asks PlanChange which elements (or types) to write.
    ///
    /// The Python passed rows, parameters, schedule fields, plans and filters
    /// around as dicts; here each is a small class with the dict's keys as
    /// properties.
    /// </summary>
    public static partial class BulkChange
    {
        public const string ALL_FAMILIES = "(all families)";
        public const string ALL_TYPES = "(all types)";
        public const string NO_TYPE = "(no type)";
        public const string INSTANCE = "i";
        public const string TYPE = "t";
        public const string ID_KEY = "__id";            // the fixed Element Id column
        public const string LABEL_KEY = "__label";      // the fixed Family : Type column

        // -----------------------------------------------------------------
        // the records the Python passed around as dicts
        // -----------------------------------------------------------------

        /// <summary>One element: {"id", "category", "family", "type", "type_id"}.</summary>
        public sealed class Row
        {
            public long Id { get; set; }
            public string Category { get; set; }
            public string Family { get; set; }
            public string Type { get; set; }
            /// <summary>The element's type id, null when it has none.</summary>
            public long? TypeId { get; set; }

            public Row() { }

            public Row(long id, string category, string family, string type, long? typeId)
            {
                Id = id; Category = category; Family = family; Type = type; TypeId = typeId;
            }
        }

        /// <summary>
        /// A parameter as build_params / schedule_params make it: key, scope,
        /// name, label, storage, readonly, yesno, editable - and for one from
        /// a schedule also heading, pid, hidden and from_schedule.
        /// </summary>
        public sealed class Param : ParamRw.IParamInfo
        {
            public string Key { get; set; }
            /// <summary>INSTANCE or TYPE.</summary>
            public string Scope { get; set; }
            public string Name { get; set; }
            public string Label { get; set; }
            /// <summary>"String" / "Integer" / "Double" / "ElementId", null when unknown.</summary>
            public string Storage { get; set; }
            public bool Readonly { get; set; }
            public bool Yesno { get; set; }
            public bool Editable { get; set; }
            /// <summary>The schedule's column heading (p.get("heading")), null when not from a schedule.</summary>
            public string Heading { get; set; }
            /// <summary>The schedule field's parameter id (p.get("pid")), null when none.</summary>
            public long? Pid { get; set; }
            public bool Hidden { get; set; }
            public bool FromSchedule { get; set; }
        }

        /// <summary>A schedule field: {"name", "heading", "kind", "hidden", "pid"}.</summary>
        public sealed class ScheduleField
        {
            public string Name { get; set; }
            public string Heading { get; set; }
            /// <summary>The field type - Instance, ElementType, Count, Formula, Room, ...</summary>
            public string Kind { get; set; }
            public bool Hidden { get; set; }
            public long? Pid { get; set; }

            public ScheduleField() { }

            public ScheduleField(string name, string heading, string kind, bool hidden, long? pid)
            {
                Name = name; Heading = heading; Kind = kind; Hidden = hidden; Pid = pid;
            }
        }

        /// <summary>A usable schedule field: {"key", "scope", "name", "heading", "hidden", "pid"}.</summary>
        public sealed class UsableField
        {
            public string Key { get; set; }
            public string Scope { get; set; }
            public string Name { get; set; }
            public string Heading { get; set; }
            public bool Hidden { get; set; }
            public long? Pid { get; set; }
        }

        /// <summary>One element (or type) to write: {"owner", "rows", "old", "new", "same"}.</summary>
        public sealed class Target
        {
            /// <summary>The element id - or, for a type parameter, the type id (null when the row has no type).</summary>
            public long? Owner { get; set; }
            public List<long> Rows { get; set; }
            public string Old { get; set; }
            public string New { get; set; }
            public bool Same { get; set; }
        }

        /// <summary>What <see cref="PlanChange"/> returns: {"targets", "counts", "skipped", "cells", "new", "types_hit"}.</summary>
        public sealed class ChangePlan
        {
            public List<Target> Targets { get; set; }
            /// <summary>set / same / missing / invalid -> count.</summary>
            public Dictionary<string, int> Counts { get; set; }
            public List<(long rid, string kind, string why)> Skipped { get; set; }
            public int Cells { get; set; }
            public string New { get; set; }
            public int TypesHit { get; set; }
        }

        /// <summary>A column filter: {"key", "op", "values"} (+ "number" for the number conditions).</summary>
        public sealed class Filter
        {
            public string Key { get; set; }
            public string Op { get; set; }
            public List<string> Values { get; set; }
            /// <summary>Set for gt / lt / ge / le only.</summary>
            public double? Number { get; set; }
        }

        /// <summary>u"{0}".format(x)</summary>
        private static string U(object o)
        {
            var s = o as string;
            return s != null ? s : Py.Fmt("{0}", new object[] { o });
        }

        private static string Low(object s)
        {
            return U(s).ToLowerInvariant();
        }

        // ---------------------------------------------------------------------------
        // 1. The filter
        // ---------------------------------------------------------------------------

        /// <summary>[(category, count)], most elements first.</summary>
        public static List<(string category, int count)> Categories(IEnumerable<Row> rows)
        {
            var counts = new Dictionary<string, int>();
            foreach (Row r in rows)
                counts[r.Category] = Py.Get(counts, r.Category, 0) + 1;
            return Py.Sorted(counts.Select(kv => (kv.Key, kv.Value)), kv => (-kv.Item2, Low(kv.Item1)));
        }

        // set(...) then sorted(key=_low): the set's own order decides between names
        // that differ only in case; here that is first-seen order.
        private static List<string> SortedUnique(IEnumerable<string> items)
        {
            var seen = new HashSet<string>();
            var list = new List<string>();
            foreach (string s in items)
                if (seen.Add(s)) list.Add(s);
            return Py.Sorted(list, s => Low(s));
        }

        public static List<string> FamilyOptions(IEnumerable<Row> rows, string category)
        {
            var res = new List<string> { ALL_FAMILIES };
            res.AddRange(SortedUnique(rows.Where(r => r.Category == category).Select(r => r.Family)));
            return res;
        }

        private static bool AnyFamily(string family)
        {
            return family == null || family == "" || family == ALL_FAMILIES;
        }

        private static bool AnyType(string type)
        {
            return type == null || type == "" || type == ALL_TYPES;
        }

        public static List<string> TypeOptions(IEnumerable<Row> rows, string category, string family = null)
        {
            var res = new List<string> { ALL_TYPES };
            res.AddRange(SortedUnique(rows.Where(r => r.Category == category
                                                      && (AnyFamily(family) || r.Family == family))
                                          .Select(r => r.Type)));
            return res;
        }

        /// <summary>
        /// The rows of one category, narrowed to a family and a type when
        /// given (ALL_* or null means any), and to a set of element ids when
        /// given (the Revit selection).
        /// </summary>
        public static List<Row> FilterRows(IEnumerable<Row> rows, string category, string family = null,
                                           string typeName = null, ICollection<long> ids = null)
        {
            var @out = new List<Row>();
            foreach (Row r in rows)
            {
                if (r.Category != category)
                    continue;
                if (!AnyFamily(family) && r.Family != family)
                    continue;
                if (!AnyType(typeName) && r.Type != typeName)
                    continue;
                if (ids != null && !ids.Contains(r.Id))
                    continue;
                @out.Add(r);
            }
            return @out;
        }

        /// <summary>
        /// Up to cap rows for reading the parameter list: one of each type
        /// first, so a parameter only one family has is still found, then the
        /// rest in order.
        /// </summary>
        public static List<Row> SampleRows(IEnumerable<Row> rows, int cap = 400)
        {
            var seen = new HashSet<long?>();
            var first = new List<Row>();
            var rest = new List<Row>();
            foreach (Row r in rows)
            {
                long? key = r.TypeId;
                if (!seen.Contains(key))
                {
                    seen.Add(key);
                    first.Add(r);
                }
                else
                {
                    rest.Add(r);
                }
            }
            return Py.Slice(first.Concat(rest).ToList(), null, cap);
        }

        // ---------------------------------------------------------------------------
        // 2. Parameters
        // ---------------------------------------------------------------------------

        public static string ParamKey(string scope, string name)
        {
            return Py.Fmt("{0}:{1}", scope, name);
        }

        public static (string scope, string name) SplitKey(object key)
        {
            string[] parts = Py.Partition(U(key), ":");
            return (parts[0], parts[2]);
        }

        public static string ParamLabel(string scope, string name)
        {
            return scope == INSTANCE ? name : Py.Fmt("{0} [type]", name);
        }

        private static bool EditableStorage(string storage)
        {
            return storage == "String" || storage == "Integer" || storage == "Double";
        }

        /// <summary>
        /// One list of parameters - key, scope, name, label, storage,
        /// readonly, yesno, editable - instance parameters first, then type
        /// ones, each alphabetical. Element-id parameters are listed but not
        /// editable here.
        /// </summary>
        public static List<Param> BuildParams(IDictionary<string, ParamRw.ParamInfo> instanceCatalog,
                                              IDictionary<string, ParamRw.ParamInfo> typeCatalog)
        {
            var @out = new List<Param>();
            var scopes = new[]
            {
                (INSTANCE, instanceCatalog ?? new Dictionary<string, ParamRw.ParamInfo>()),
                (TYPE, typeCatalog ?? new Dictionary<string, ParamRw.ParamInfo>()),
            };
            foreach (var (scope, cat) in scopes)
            {
                // sorted(cat, key=_low): names equal but for case keep the dict's order
                foreach (string name in Py.Sorted(cat.Keys, n => Low(n)))
                {
                    ParamRw.ParamInfo info = cat[name];
                    bool editable = !info.Readonly && EditableStorage(info.Storage);
                    @out.Add(new Param
                    {
                        Key = ParamKey(scope, name), Scope = scope, Name = name,
                        Label = ParamLabel(scope, name), Storage = info.Storage,
                        Readonly = info.Readonly, Yesno = info.Yesno, Editable = editable,
                    });
                }
            }
            return @out;
        }

        /// <summary>The parameters whose label holds every word typed, case aside.</summary>
        public static List<Param> SearchParams(IEnumerable<Param> @params, string text)
        {
            List<string> words = Py.Split(Low(!string.IsNullOrEmpty(text) ? text : "")).Where(w => w.Length > 0).ToList();
            return @params.Where(p => words.All(w => Py.In(w, Low(p.Label)))).ToList();
        }

        // ---------------------------------------------------------------------------
        // 2b. A schedule as the source
        // ---------------------------------------------------------------------------

        public static readonly Dictionary<string, string> SCHEDULE_SCOPES = new Dictionary<string, string>
        {
            { "Instance", INSTANCE },
            { "ElementType", TYPE },
        };

        /// <summary>
        /// The schedule fields that are element parameters, in schedule
        /// order, and the ones that are not. Returns (usable, skipped):
        /// usable fields key, scope, name, heading, hidden, pid; skipped
        /// [(heading, why)]. A parameter listed twice is kept once.
        /// </summary>
        public static (List<UsableField> usable, List<(string heading, string why)> skipped) ScheduleFields(
            IEnumerable<ScheduleField> fields)
        {
            var usable = new List<UsableField>();
            var skipped = new List<(string, string)>();
            var seen = new HashSet<string>();
            foreach (ScheduleField f in fields)
            {
                string heading = Py.Strip(U(!string.IsNullOrEmpty(f.Heading) ? f.Heading
                                            : !string.IsNullOrEmpty(f.Name) ? f.Name : ""));
                string scope = Py.Get(SCHEDULE_SCOPES, U(f.Kind), null);
                if (scope == null)
                {
                    skipped.Add((heading, Py.Fmt("{0} field - not an element parameter", f.Kind)));
                    continue;
                }
                string name = U(!string.IsNullOrEmpty(f.Name) ? f.Name : "");
                if (name.Length == 0)
                {
                    skipped.Add((heading, "no parameter name"));
                    continue;
                }
                string key = ParamKey(scope, name);
                if (seen.Contains(key))
                    continue;
                seen.Add(key);
                usable.Add(new UsableField
                {
                    Key = key, Scope = scope, Name = name,
                    Heading = heading.Length > 0 ? heading : name, Hidden = f.Hidden, Pid = f.Pid,
                });
            }
            return (usable, skipped);
        }

        /// <summary>
        /// Parameters (as BuildParams makes them) for the usable schedule
        /// fields, with the column heading and parameter id kept.
        /// infoByKey[key] = {storage, readonly, yesno} for the fields found
        /// on the schedule's elements; a field found on none is listed but
        /// not editable.
        /// </summary>
        public static List<Param> ScheduleParams(IEnumerable<UsableField> usable,
                                                 IDictionary<string, ParamRw.ParamInfo> infoByKey)
        {
            var @out = new List<Param>();
            foreach (UsableField f in usable)
            {
                ParamRw.ParamInfo info = Py.Get(infoByKey, f.Key, null);
                string storage = info != null ? info.Storage : null;
                bool @readonly = info != null ? info.Readonly : true;
                bool editable = !@readonly && EditableStorage(storage);
                string label = ParamLabel(f.Scope, f.Name);
                @out.Add(new Param
                {
                    Key = f.Key, Scope = f.Scope, Name = f.Name, Label = label,
                    Heading = f.Heading, Pid = f.Pid, Hidden = f.Hidden,
                    Storage = storage, Readonly = @readonly,
                    Yesno = info != null ? info.Yesno : false,
                    Editable = editable, FromSchedule = true,
                });
            }
            return @out;
        }

        /// <summary>first in its own order, then the rest not already in it.</summary>
        public static List<Param> MergeParams(IEnumerable<Param> first, IEnumerable<Param> rest)
        {
            var firstList = first.ToList();
            var keys = new HashSet<string>(firstList.Select(p => p.Key));
            return firstList.Concat(rest.Where(p => !keys.Contains(p.Key))).ToList();
        }

        /// <summary>
        /// What a grid column is headed: the schedule's heading when it has
        /// one that differs from the parameter name, else the label.
        /// </summary>
        public static string ColumnHeader(Param p)
        {
            string heading = p.Heading;
            string text;
            if (!string.IsNullOrEmpty(heading) && heading != p.Name)
                text = Py.Fmt("{0} ({1})", heading, p.Label);
            else
                text = p.Label;
            return p.Editable ? text : Py.Fmt("{0} (read-only)", text);
        }

        private static readonly string[] DEFAULT_WANTED = { "Mark", "Comments" };

        public static List<string> DefaultKeys(IEnumerable<Param> @params, IEnumerable<string> wanted = null)
        {
            var keys = new HashSet<string>(@params.Select(p => p.Key));
            return (wanted ?? DEFAULT_WANTED).Where(w => keys.Contains(ParamKey(INSTANCE, w)))
                                             .Select(w => ParamKey(INSTANCE, w)).ToList();
        }

        // ---------------------------------------------------------------------------
        // 3. The selection and the plan
        // ---------------------------------------------------------------------------

        /// <summary>
        /// (param key, "") when every selected cell is in one parameter
        /// column, else (null, why). cells: [(row id, key or null)] - null for
        /// the fixed Element Id / Family : Type columns.
        /// </summary>
        public static (string key, string why) SelectionColumn(IList<(long rid, string key)> cells)
        {
            if (cells == null || cells.Count == 0)
                return (null, "Select the cells to change - click, Shift+click or drag down one column.");
            var keys = new List<string>();
            foreach (var c in cells)
                if (!keys.Contains(c.key)) keys.Add(c.key);
            if (keys.Contains(null))
                return (null, "The Element Id and Family : Type columns cannot be changed.");
            if (keys.Count > 1)
                return (null, Py.Fmt("The selection spans {0} columns - select cells in one column "
                                     + "only.", keys.Count));
            return (keys[0], "");
        }

        /// <summary>"" when text can go into the parameter, else why not.</summary>
        public static string CheckValue(Param param, object text)
        {
            if (param == null)
                return "unknown parameter";
            if (param.Readonly)
                return Py.Fmt("'{0}' is read-only", param.Label);
            string st = param.Storage;
            string t = Py.Strip(U(text != null ? text : ""));
            if (st == "String")
                return "";
            if (st == "Integer")
            {
                if (param.Yesno)
                    return CsvParams.ToYesno(t).why;
                return CsvParams.ToInteger(t).why;
            }
            if (st == "Double")
                return CsvParams.ToNumber(t) != null ? "" : "type a number";
            return Py.Fmt("'{0}' refers to another element and cannot be typed here", param.Label);
        }

        /// <summary>
        /// True when the current value already is the new one: exact text
        /// for text parameters (so case can be fixed), the same number for
        /// numeric ones.
        /// </summary>
        public static bool Unchanged(string old, string @new, string storage)
        {
            if (old == null)
                return false;
            if (storage == "String")
                return U(old) == U(@new);
            return CsvParams.SameValue(old, @new);
        }

        /// <summary>
        /// What writing newText into the selected cells would do.
        ///
        /// cells:     [(row id, key)] all in param's column.
        /// rowsById:  {row id: row}.
        /// values:    {(row id, key): current text, or null when the element
        ///            has no such parameter}.
        ///
        /// Instance parameters are written per element; a type parameter is
        /// written once per type, which changes every instance of it.
        /// </summary>
        public static ChangePlan PlanChange(IList<(long rid, string key)> cells, IDictionary<long, Row> rowsById,
                                            Param param, object newText,
                                            IDictionary<(long, string), string> values)
        {
            string @new = U(newText != null ? newText : "");
            if (param.Storage != "String")
                @new = Py.Strip(@new);
            string why = CheckValue(param, @new);
            var targets = new List<Target>();
            // by_owner: the owner may be None (a type parameter on a row with no type)
            var byOwner = new Dictionary<(bool, long), Target>();
            var skipped = new List<(long, string, string)>();
            var counts = new Dictionary<string, int> { { "set", 0 }, { "same", 0 }, { "missing", 0 }, { "invalid", 0 } };
            foreach (var (rid, key) in cells)
            {
                Row row = Py.Get(rowsById, rid, null);
                if (row == null)
                    continue;
                string cur = Py.Get(values, (rid, key), null);
                long? owner = param.Scope == TYPE ? row.TypeId : rid;
                var ok = (owner.HasValue, owner ?? 0);
                if (cur == null)
                {
                    counts["missing"] += 1;
                    skipped.Add((rid, "missing", Py.Fmt("no '{0}' on this element", param.Label)));
                    continue;
                }
                if (!string.IsNullOrEmpty(why))
                {
                    counts["invalid"] += 1;
                    skipped.Add((rid, "invalid", why));
                    continue;
                }
                Target existing;
                if (byOwner.TryGetValue(ok, out existing))
                {
                    existing.Rows.Add(rid);
                    continue;
                }
                if (Unchanged(cur, @new, param.Storage))
                {
                    counts["same"] += 1;
                    byOwner[ok] = new Target { Owner = owner, Rows = new List<long> { rid }, Old = cur, New = @new, Same = true };
                    continue;
                }
                var t = new Target { Owner = owner, Rows = new List<long> { rid }, Old = cur, New = @new, Same = false };
                byOwner[ok] = t;
                targets.Add(t);
                counts["set"] += 1;
            }
            return new ChangePlan
            {
                Targets = targets, Counts = counts, Skipped = skipped,
                Cells = cells.Count, New = @new,
                TypesHit = param.Scope == TYPE ? targets.Count : 0,
            };
        }

        // ---------------------------------------------------------------------------
        // 4. Sorting and filtering the table
        // ---------------------------------------------------------------------------

        private static readonly Regex DIGITS = new Regex(@"\d+", RegexOptions.CultureInvariant);

        /// <summary>
        /// A text key that sorts like a person would: numbers (with or
        /// without a unit - 20 kN before 100 kN) by value first, then text with
        /// the numbers inside it compared by value (P2 before P10), blanks
        /// last.
        /// </summary>
        public static string SortKey(object text)
        {
            string t = text == null ? "" : Py.Strip(U(text));
            if (t.Length == 0)
                return "3";
            double? n = CsvParams.ToNumber(t);
            if (n != null && Math.Abs(n.Value) < 1e15)
                return Py.Fmt("1{0:032.9f}", n.Value + 1e15);
            return "2" + DIGITS.Replace(t.ToLowerInvariant(), m => m.Value.PadLeft(15, '0'));
        }

        public static readonly (string op, string label)[] OPS =
        {
            ("contains", "contains"), ("notcontains", "does not contain"),
            ("equals", "equals"), ("notequals", "does not equal"),
            ("starts", "starts with"), ("gt", "greater than"), ("lt", "less than"),
            ("ge", "at least"), ("le", "at most"),
            ("blank", "is blank"), ("notblank", "is not blank"),
        };

        public static readonly Dictionary<string, string> OP_LABELS = OPS.ToDictionary(o => o.op, o => o.label);
        public static readonly string[] NUMERIC_OPS = { "gt", "lt", "ge", "le" };
        public static readonly string[] VALUELESS_OPS = { "blank", "notblank" };

        private static readonly Dictionary<string, string> SYMBOL = new Dictionary<string, string>
        {
            { "gt", ">" }, { "lt", "<" }, { "ge", ">=" }, { "le", "<=" },
        };

        /// <summary>
        /// A filter on one column. text may hold alternatives separated by
        /// ';' (contains 16;17 = contains 16 or 17); values gives them as a
        /// list instead (Filter to selected values). ValueError when the
        /// filter cannot work.
        /// </summary>
        public static Filter MakeFilter(string key, string op, object text = null, IEnumerable<object> values = null)
        {
            if (text == null && values == null)
                text = "";                    // the Python default text=u""
            if (op == null || !OP_LABELS.ContainsKey(op))
                throw new ValueError(Py.Fmt("unknown condition '{0}'", op));
            if (VALUELESS_OPS.Contains(op))
                return new Filter { Key = key, Op = op, Values = new List<string>() };
            if (NUMERIC_OPS.Contains(op))
            {
                double? n = CsvParams.ToNumber(text);
                if (n == null)
                    throw new ValueError("type a number to compare with");
                return new Filter { Key = key, Op = op, Values = new List<string> { Py.Strip(U(text)) }, Number = n };
            }
            List<object> vals;
            if (values == null)
                vals = Py.Split(U(Py.Truthy(text) ? text : ""), ";").Select(v => (object)Py.Strip(v)).ToList();
            else
                vals = values.ToList();
            List<string> kept = vals.Where(v => Py.Strip(U(v)) != "").Select(v => U(v)).ToList();
            if (kept.Count == 0)
                throw new ValueError("type a value to filter on (or use 'is blank')");
            return new Filter { Key = key, Op = op, Values = kept };
        }

        public static string FilterLabel(Filter f, string columnLabel)
        {
            string op = f.Op;
            if (VALUELESS_OPS.Contains(op))
                return Py.Fmt("{0} {1}", columnLabel, OP_LABELS[op]);
            if (NUMERIC_OPS.Contains(op))
                return Py.Fmt("{0} {1} {2}", columnLabel, SYMBOL[op], f.Values[0]);
            List<string> vals = Py.Slice(f.Values, null, 3).Select(v => Py.Fmt("'{0}'", v)).ToList();
            int more = f.Values.Count - 3;
            string joined = op == "contains" || op == "equals" || op == "starts"
                ? string.Join(" or ", vals) : string.Join(" nor ", vals);
            return Py.Fmt("{0} {1} {2}{3}", columnLabel, OP_LABELS[op], joined,
                          more > 0 ? Py.Fmt(" (+{0} more)", more) : "");
        }

        /// <summary>
        /// True when a cell's text passes the filter. Text is compared
        /// without case; equals with a plain number also matches the same
        /// number written another way (1250 = 1,250.00 kN); number conditions
        /// skip cells with no number.
        /// </summary>
        public static bool Matches(object text, Filter f)
        {
            string t = text == null ? "" : Py.Strip(U(text));
            string tl = t.ToLowerInvariant();
            string op = f.Op;
            if (op == "blank")
                return t == "";
            if (op == "notblank")
                return t != "";
            if (NUMERIC_OPS.Contains(op))
            {
                double? n = CsvParams.ToNumber(t);
                if (n == null)
                    return false;
                double @ref = f.Number.Value;
                switch (op)
                {
                    case "gt": return n.Value > @ref;
                    case "lt": return n.Value < @ref;
                    case "ge": return n.Value >= @ref;
                    default: return n.Value <= @ref;
                }
            }
            List<string> vals = f.Values.Select(v => Py.Strip(U(v)).ToLowerInvariant()).ToList();
            if (op == "contains")
                return vals.Any(v => Py.In(v, tl));
            if (op == "notcontains")
                return !vals.Any(v => Py.In(v, tl));
            if (op == "starts")
                return vals.Any(v => Py.StartsWith(tl, v));
            bool hit = vals.Any(v => tl == v || (BARE_NUMBER.IsMatch(v) && SameNumber(t, v)));
            return op == "equals" ? hit : !hit;
        }

        private static readonly Regex BARE_NUMBER = new Regex(@"^[-+]?(?:\d[\d,]*)?\.?\d+(?:e[-+]?\d+)?$",
                                                              RegexOptions.CultureInvariant);

        private static bool SameNumber(string a, string b)
        {
            double? x = CsvParams.ToNumber(a);
            double? y = CsvParams.ToNumber(b);
            if (x == null || y == null)
                return false;
            return Math.Abs(x.Value - y.Value) <= 1e-6 * Math.Max(Math.Max(Math.Abs(x.Value), Math.Abs(y.Value)), 1.0);
        }

        /// <summary>
        /// The rows that pass every filter. get(row, key) gives a cell's
        /// text (null when the element has no such parameter).
        /// </summary>
        public static List<T> ApplyFilters<T>(IEnumerable<T> rows, Func<T, string, string> get, IList<Filter> filters)
        {
            if (filters == null || filters.Count == 0)
                return rows.ToList();
            return rows.Where(r => filters.All(f => Matches(get(r, f.Key), f))).ToList();
        }

        /// <summary>One line for the status bar.</summary>
        public static string PlanText(ChangePlan plan, Param param, int? rowsInTable = null)
        {
            Dictionary<string, int> c = plan.Counts;
            var bits = new List<string> { Py.Fmt("{0} cell(s) selected in '{1}'", plan.Cells, param.Label) };
            if (param.Scope == TYPE)
            {
                bits.Add(Py.Fmt("{0} type(s) to change - every instance of them changes{1}",
                                c["set"], rowsInTable != null
                                    ? Py.Fmt(" ({0} row(s) in the table)", rowsInTable.Value) : ""));
            }
            else
            {
                bits.Add(Py.Fmt("{0} to change", c["set"]));
            }
            if (c["same"] != 0)
                bits.Add(Py.Fmt("{0} already that value", c["same"]));
            if (c["missing"] != 0)
                bits.Add(Py.Fmt("{0} without the parameter", c["missing"]));
            if (c["invalid"] != 0)
            {
                List<string> why = plan.Skipped.Where(s => s.kind == "invalid").Select(s => s.why).ToList();
                bits.Add(Py.Fmt("{0} refused - {1}", c["invalid"], why.Count > 0 ? why[0] : ""));
            }
            return string.Join("; ", bits) + ".";
        }
    }
}
