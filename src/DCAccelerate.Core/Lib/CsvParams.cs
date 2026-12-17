using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// CSV to Parameter - the pure part (no Revit): reading the CSV file,
    /// matching its rows to elements on a key, planning the values to write
    /// and the preview page. (pymep_csv_params.py)
    ///
    /// The Revit side (Commands/Parameters/CsvToParameterCommand) collects
    /// the elements of a category, reads the match parameter and the current
    /// value of the parameter to set from each, and hands them here as plain
    /// records; what comes back is a plan of rows it then writes in one
    /// transaction.
    ///
    /// Where the Python took "any value" and turned it into text with
    /// u"{0}".format(x), the parameter here is an <c>object</c>.
    /// </summary>
    public static class CsvParams
    {
        public static readonly string[] DELIMITERS = { ",", ";", "\t", "|" };

        /// <summary>u"{0}".format(x): a string as it is, anything else the way Python prints it.</summary>
        private static string U(object o)
        {
            var s = o as string;
            return s != null ? s : Py.Fmt("{0}", new object[] { o });
        }

        // -----------------------------------------------------------------
        // the records the Python passed around as dicts
        // -----------------------------------------------------------------

        /// <summary>One element handed to <see cref="PlanUpdates"/>: the dict with id, label, key and old.</summary>
        public sealed class ElementRow
        {
            /// <summary>Whatever identifies the element to the caller (the CSV tool passes the element id as a long); may be null.</summary>
            public object Id { get; set; }
            public string Label { get; set; }
            /// <summary>The match parameter as text.</summary>
            public string Key { get; set; }
            /// <summary>The parameter to set, as it reads now.</summary>
            public string Old { get; set; }

            public ElementRow() { }

            public ElementRow(object id, string label, string key, string old)
            {
                Id = id; Label = label; Key = key; Old = old;
            }
        }

        /// <summary>A CSV key that sits on more than one row: {"key", "values", "conflict"}.</summary>
        public sealed class Duplicate
        {
            /// <summary>The key as the file shows it (first row carrying it).</summary>
            public string Key { get; set; }
            /// <summary>The value of every row carrying the key, in file order.</summary>
            public List<string> Values { get; set; }
            /// <summary>True when those values differ.</summary>
            public bool Conflict { get; set; }
        }

        /// <summary>What <see cref="BuildLookup"/> returns: {"map", "shown", "duplicates", "blank_keys", "rows", "key_col", "value_col", "ignore_case"}.</summary>
        public sealed class Lookup
        {
            /// <summary>Normalised key -> value (the LAST row carrying the key wins).</summary>
            public Dictionary<string, string> Map { get; set; }
            /// <summary>Normalised key -> the key as the file shows it (first row carrying it).</summary>
            public Dictionary<string, string> Shown { get; set; }
            public List<Duplicate> Duplicates { get; set; }
            /// <summary>Rows with no key.</summary>
            public int BlankKeys { get; set; }
            /// <summary>len(rows)</summary>
            public int Rows { get; set; }
            public string KeyCol { get; set; }
            public string ValueCol { get; set; }
            /// <summary>Read as lookup.get("ignore_case", True): true unless set otherwise.</summary>
            public bool IgnoreCase { get; set; }

            public Lookup()
            {
                Map = new Dictionary<string, string>();
                Shown = new Dictionary<string, string>();
                Duplicates = new List<Duplicate>();
                IgnoreCase = true;
            }
        }

        /// <summary>One row of a plan: {"id", "label", "key", "old", "new", "kind", "why"}.</summary>
        public sealed class PlanRow
        {
            public object Id { get; set; }
            public string Label { get; set; }
            public string Key { get; set; }
            public string Old { get; set; }
            public string New { get; set; }
            /// <summary>set / same / blank / invalid / nokey / nomatch</summary>
            public string Kind { get; set; }
            public string Why { get; set; }
        }

        /// <summary>What <see cref="PlanUpdates"/> returns: {"rows", "unused", "counts", "to_set", "elements"}.</summary>
        public sealed class Plan
        {
            public List<PlanRow> Rows { get; set; }
            /// <summary>The CSV keys no element claimed, as the file shows them.</summary>
            public List<string> Unused { get; set; }
            /// <summary>Kind -> number of rows of that kind (only kinds that occur).</summary>
            public Dictionary<string, int> Counts { get; set; }
            public int ToSet { get; set; }
            public int Elements { get; set; }

            public Plan()
            {
                Rows = new List<PlanRow>();
                Unused = new List<string>();
                Counts = new Dictionary<string, int>();
            }

            /// <summary>counts.get(kind, 0)</summary>
            public int Count(string kind)
            {
                int n;
                return Counts != null && kind != null && Counts.TryGetValue(kind, out n) ? n : 0;
            }
        }

        // -----------------------------------------------------------------
        // 1. Reading the file
        // -----------------------------------------------------------------

        // Windows-1252 for the bytes 0x80..0x9F. The five bytes the code page leaves
        // undefined (81, 8D, 8F, 90, 9D) read as the control characters of the same
        // number - what .NET's code page 1252 gives IronPython.
        private static readonly int[] CP1252_HIGH =
        {
            0x20AC, 0x0081, 0x201A, 0x0192, 0x201E, 0x2026, 0x2020, 0x2021,
            0x02C6, 0x2030, 0x0160, 0x2039, 0x0152, 0x008D, 0x017D, 0x008F,
            0x0090, 0x2018, 0x2019, 0x201C, 0x201D, 0x2022, 0x2013, 0x2014,
            0x02DC, 0x2122, 0x0161, 0x203A, 0x0153, 0x009D, 0x017E, 0x0178,
        };

        /// <summary>
        /// Text from the raw bytes of a CSV: BOM-marked UTF-8 / UTF-16, then
        /// plain UTF-8, then Windows-1252 (what Excel writes without a BOM).
        /// </summary>
        public static string DecodeBytes(byte[] data)
        {
            int n = data.Length;
            if (n >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
                return new UTF8Encoding(false, false).GetString(data, 3, n - 3);     // "replace"
            if (n >= 2 && data[0] == 0xFF && data[1] == 0xFE)
                return new UnicodeEncoding(false, false, false).GetString(data, 2, n - 2);
            // big-endian: read the way the Python says (and CPython does) - IronPython 2.7's own
            // "utf-16" codec ignores this BOM and returns little-endian garbage
            if (n >= 2 && data[0] == 0xFE && data[1] == 0xFF)
                return new UnicodeEncoding(true, false, false).GetString(data, 2, n - 2);
            try
            {
                return new UTF8Encoding(false, true).GetString(data);               // strict
            }
            catch (DecoderFallbackException) { }
            // cp1252 never fails under IronPython (see CP1252_HIGH), so the Python's
            // last resort - latin-1 for the whole file - is never reached
            var sb = new StringBuilder(n);
            for (int i = 0; i < n; i++)
            {
                byte b = data[i];
                sb.Append(b >= 0x80 && b <= 0x9F ? (char)CP1252_HIGH[b - 0x80] : (char)b);
            }
            return sb.ToString();
        }

        /// <summary>The delimiter the first line uses most - comma when in doubt.</summary>
        public static string SniffDelimiter(string text)
        {
            if (text == null) throw new ArgumentNullException("text");
            foreach (string line in Py.SplitLines(text))
            {
                if (Py.Strip(line).Length == 0) continue;
                // sorted (count, -index) descending: the highest count, the earlier delimiter on a tie
                int best = 0, bestCount = Py.Count(line, DELIMITERS[0]);
                for (int i = 1; i < DELIMITERS.Length; i++)
                {
                    int c = Py.Count(line, DELIMITERS[i]);
                    if (c > bestCount) { best = i; bestCount = c; }
                }
                return bestCount > 0 ? DELIMITERS[best] : ",";
            }
            return ",";
        }

        /// <summary>
        /// Rows (lists of cells) from CSV text: quoted cells may hold the
        /// delimiter, doubled quotes and line breaks; CR, LF and CRLF all end a
        /// row; rows that are blank throughout are dropped.
        /// </summary>
        public static List<List<string>> ParseText(object text, string delimiter = null)
        {
            string s = U(text);
            if (s.Length > 0 && s[0] == (char)0xFEFF) s = s.Substring(1);
            string delim = !string.IsNullOrEmpty(delimiter) ? delimiter : SniffDelimiter(s);
            var rows = new List<List<string>>();
            var row = new List<string>();
            var cell = new StringBuilder();
            bool quoted = false;
            int i = 0;
            int n = s.Length;
            while (i < n)
            {
                char ch = s[i];
                if (quoted)
                {
                    if (ch == '"')
                    {
                        if (i + 1 < n && s[i + 1] == '"')
                        {
                            cell.Append('"');
                            i += 1;
                        }
                        else
                        {
                            quoted = false;
                        }
                    }
                    else
                    {
                        cell.Append(ch);
                    }
                }
                else if (ch == '"')
                {
                    quoted = true;
                }
                else if (delim.Length == 1 && ch == delim[0])       // ch == delim: one character against the delimiter text
                {
                    row.Add(cell.ToString());
                    cell.Length = 0;
                }
                else if (ch == '\r' || ch == '\n')
                {
                    if (ch == '\r' && i + 1 < n && s[i + 1] == '\n') i += 1;
                    row.Add(cell.ToString());
                    rows.Add(row);
                    row = new List<string>();
                    cell.Length = 0;
                }
                else
                {
                    cell.Append(ch);
                }
                i += 1;
            }
            if (cell.Length > 0 || row.Count > 0)
            {
                row.Add(cell.ToString());
                rows.Add(row);
            }
            var res = new List<List<string>>();
            foreach (List<string> r in rows)
            {
                bool any = false;
                foreach (string c in r)
                    if (Py.Strip(c).Length > 0) { any = true; break; }
                if (any) res.Add(r);
            }
            return res;
        }

        /// <summary>
        /// Header names made usable: stripped, blanks named by position and
        /// repeats numbered - 'Mark', 'Mark (2)'.
        /// </summary>
        public static List<string> UniqueHeaders(IEnumerable<string> cells)
        {
            var res = new List<string>();
            var seen = new Dictionary<string, int>();
            int i = 0;
            foreach (string c in cells)
            {
                string name = Py.Strip(U(c));
                if (name.Length == 0) name = Py.Fmt("Column {0}", i + 1);
                string @base = name;
                string low = @base.ToLowerInvariant();
                int k = Py.Get(seen, low, 0);
                if (k != 0) name = Py.Fmt("{0} ({1})", @base, k + 1);
                seen[low] = k + 1;
                res.Add(name);
                i++;
            }
            return res;
        }

        /// <summary>
        /// (headers, rows) from a CSV file; every row is padded or trimmed to
        /// the header width. ValueError when the file has no header row.
        /// </summary>
        public static (List<string> headers, List<List<string>> rows) ReadTable(string path)
        {
            byte[] data;
            // shared for reading and writing, as IronPython's io.open(path, "rb") opens it:
            // a CSV that is still open in Excel reads all the same
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var ms = new MemoryStream())
            {
                f.CopyTo(ms);
                data = ms.ToArray();
            }
            return TableFromText(DecodeBytes(data));
        }

        public static (List<string> headers, List<List<string>> rows) TableFromText(object text, string delimiter = null)
        {
            List<List<string>> rows = ParseText(text, delimiter);
            if (rows.Count == 0) throw new ValueError("the file is empty");
            List<string> headers = UniqueHeaders(rows[0]);
            int width = headers.Count;
            var body = new List<List<string>>();
            for (int ri = 1; ri < rows.Count; ri++)
            {
                var r = new List<string>();
                foreach (string c in rows[ri]) r.Add(Py.Strip(U(c)));
                while (r.Count < width) r.Add("");
                if (r.Count > width) r.RemoveRange(width, r.Count - width);
                body.Add(r);
            }
            return (headers, body);
        }

        /// <summary>Index of a header, matched exactly then without case; -1 if none.</summary>
        public static int ColumnIndex(IList<string> headers, object name)
        {
            if (name == null) return -1;
            string text = U(name);
            int at = headers.IndexOf(text);
            if (at >= 0) return at;
            string low = Py.Strip(text).ToLowerInvariant();
            for (int i = 0; i < headers.Count; i++)
                if (Py.Strip(headers[i]).ToLowerInvariant() == low) return i;
            return -1;
        }

        private static readonly Regex NOT_WORD = new Regex("[^a-z0-9]+", RegexOptions.CultureInvariant);

        /// <summary>
        /// The header that best matches a parameter name (same text, then one
        /// containing it, then containing any of its words), else the first
        /// header not in avoid, else the first; null with no headers.
        /// </summary>
        public static string GuessColumn(IList<string> headers, object wanted, IEnumerable<string> avoid = null)
        {
            if (headers == null || headers.Count == 0) return null;
            var avoided = new HashSet<string>(avoid ?? new string[0]);
            int i = ColumnIndex(headers, wanted);
            if (i >= 0) return headers[i];
            string low = Py.Strip(U(Py.Truthy(wanted) ? wanted : "")).ToLowerInvariant();
            if (low.Length > 0)
            {
                foreach (string h in headers)
                {
                    string hl = h.ToLowerInvariant();
                    if (Py.In(low, hl) || Py.In(hl, low)) return h;
                }
                var words = new List<string>();
                foreach (string w in NOT_WORD.Split(low))
                    if (w.Length > 2) words.Add(w);
                foreach (string h in headers)
                {
                    string hl = h.ToLowerInvariant();
                    foreach (string w in words)
                        if (Py.In(w, hl)) return h;
                }
            }
            foreach (string h in headers)
                if (!avoided.Contains(h)) return h;
            return headers[0];
        }

        // -----------------------------------------------------------------
        // 2. Keys and values
        // -----------------------------------------------------------------

        private static readonly Regex INT_LIKE = new Regex(@"^-?\d+(?:\.0+)?$", RegexOptions.CultureInvariant);
        private static readonly Regex NUMBER = new Regex(
            @"^\s*([-+]?(?:\d[\d,]*)?(?:\.\d+)?(?:[eE][-+]?\d+)?)\s*" +
            @"([^\d\s,.][^\d]*)?\s*$", RegexOptions.CultureInvariant);
        private static readonly Regex WS = new Regex(@"\s+", RegexOptions.CultureInvariant);
        private static readonly Regex DECIMAL_COMMA = new Regex(@"^[-+]?\d+,\d{1,2}$", RegexOptions.CultureInvariant);

        /// <summary>
        /// A match key: trimmed, inner runs of whitespace collapsed, a whole
        /// number written as 1604.0 (Excel) read as 1604, case folded when
        /// ignoreCase.
        /// </summary>
        public static string NormKey(object text, bool ignoreCase = true)
        {
            if (text == null) return "";
            string s = Py.Strip(WS.Replace(U(text), " "));
            if (INT_LIKE.IsMatch(s))
            {
                s = Py.Split(s, ".")[0];
                if (s == "-0") s = "0";
            }
            return ignoreCase ? s.ToLowerInvariant() : s;
        }

        /// <summary>
        /// float(num) the way IronPython 2.7 reads the digits the NUMBER
        /// pattern let through: Arabic-Indic digits count as digits (others
        /// do not) and "-0" keeps its sign.
        /// </summary>
        private static bool IpyFloat(string num, out double value)
        {
            StringBuilder sb = null;
            for (int i = 0; i < num.Length; i++)
            {
                if (num[i] >= (char)0x0660 && num[i] <= (char)0x0669)
                {
                    if (sb == null) sb = new StringBuilder(num);
                    sb[i] = (char)(num[i] - 0x0660 + '0');
                }
            }
            string t = sb != null ? sb.ToString() : num;
            if (!Py.TryFloat(t, out value)) return false;
            if (value == 0.0 && t.StartsWith("-", StringComparison.Ordinal)) value = -0.0;
            return true;
        }

        /// <summary>
        /// A float from a cell such as '1250', '1,250.5', '150 kN', '-3.2e2'
        /// or '12,5' (a lone comma followed by 1-2 digits is a decimal comma);
        /// null when there is no number in it.
        /// </summary>
        public static double? ToNumber(object text)
        {
            if (text == null) return null;
            string s = Py.Strip(U(text));
            if (s.Length == 0) return null;
            if (DECIMAL_COMMA.IsMatch(s)) s = s.Replace(",", ".");
            Match m = NUMBER.Match(s);
            if (!m.Success) return null;
            string g1 = m.Groups[1].Value;
            if (g1.Length == 0 || g1 == "-" || g1 == "+" || g1 == ".") return null;
            string num = g1.Replace(",", "");
            double v;
            if (!IpyFloat(num, out v)) return null;
            return v;
        }

        /// <summary>
        /// (ok, value, why) for a whole-number parameter. A Revit Integer
        /// parameter holds 32 bits, so a whole number outside that range is
        /// refused with the reason. An infinite value ("1e400") raises, as
        /// int(round(v)) does.
        /// </summary>
        public static (bool ok, int? value, string why) ToInteger(object text)
        {
            double? n = ToNumber(text);
            if (n == null) return (false, null, "not a number");
            double v = n.Value;
            if (Math.Abs(v - Py.Round(v)) > 1e-9) return (false, null, "not a whole number");
            double whole = Py.Round(v);
            if (double.IsInfinity(whole)) throw new OverflowException("cannot convert float infinity to integer");
            if (whole > int.MaxValue) return (false, null, "too large for an Integer parameter");
            if (whole < int.MinValue) return (false, null, "too small for an Integer parameter");
            return (true, (int)whole, "");
        }

        private static readonly string[] YES = { "yes", "y", "true", "t", "1", "on", "x", "checked" };
        private static readonly string[] NO = { "no", "n", "false", "f", "0", "off", "", "unchecked" };

        /// <summary>(ok, 1 or 0, why) for a Yes/No parameter.</summary>
        public static (bool ok, int? value, string why) ToYesno(object text)
        {
            string s = Py.Strip(U(text != null ? text : "")).ToLowerInvariant();
            if (Array.IndexOf(YES, s) >= 0) return (true, 1, "");
            if (Array.IndexOf(NO, s) >= 0 && s != "") return (true, 0, "");
            return (false, null, "not yes/no");
        }

        /// <summary>
        /// True when the current value already reads as the CSV cell: same
        /// text (whitespace and case aside) or the same number - '1,250.00 kN'
        /// on the element against '1250' in the file.
        /// </summary>
        public static bool SameValue(object old, object @new)
        {
            if (NormKey(old) == NormKey(@new)) return true;
            double? a = ToNumber(old);
            double? b = ToNumber(@new);
            if (a == null || b == null) return false;
            double scale = Math.Max(Math.Max(Math.Abs(a.Value), Math.Abs(b.Value)), 1.0);
            return Math.Abs(a.Value - b.Value) <= 1e-6 * scale;
        }

        // -----------------------------------------------------------------
        // 3. The lookup and the plan
        // -----------------------------------------------------------------

        /// <summary>
        /// The CSV as {key: value} plus what was odd about it:
        /// duplicates - keys on more than one row (a conflict when the values
        /// differ; the LAST row wins), blank_keys - rows with no key.
        /// </summary>
        public static Lookup BuildLookup(IList<string> headers, IEnumerable<IList<string>> rows, string keyCol,
                                         string valueCol, bool ignoreCase = true)
        {
            int ki = ColumnIndex(headers, keyCol);
            int vi = ColumnIndex(headers, valueCol);
            if (ki < 0) throw new ValueError(Py.Fmt("no column called '{0}'", keyCol));
            if (vi < 0) throw new ValueError(Py.Fmt("no column called '{0}'", valueCol));
            var mapping = new Dictionary<string, string>();
            var shown = new Dictionary<string, string>();
            var seen = new Dictionary<string, List<string>>();
            int blank = 0;
            int count = 0;
            foreach (IList<string> r in rows)
            {
                count++;
                string key = NormKey(r[ki], ignoreCase);
                if (key.Length == 0)
                {
                    blank += 1;
                    continue;
                }
                Py.SetDefault(seen, key, new List<string>()).Add(r[vi]);
                mapping[key] = r[vi];
                Py.SetDefault(shown, key, Py.Strip(U(r[ki])));
            }
            var duplicates = new List<Duplicate>();
            foreach (string key in Py.Sorted(seen.Keys))
            {
                List<string> vals = seen[key];
                if (vals.Count > 1)
                {
                    duplicates.Add(new Duplicate
                    {
                        Key = shown[key],
                        Values = vals,
                        Conflict = new HashSet<string>(vals).Count > 1,
                    });
                }
            }
            return new Lookup
            {
                Map = mapping,
                Shown = shown,
                Duplicates = duplicates,
                BlankKeys = blank,
                Rows = count,
                KeyCol = keyCol,
                ValueCol = valueCol,
                IgnoreCase = ignoreCase,
            };
        }

        /// <summary>
        /// What the run would write.
        ///
        /// elements: records with id, label, key (the match parameter as text)
        ///           and old (the parameter to set, as it reads now).
        /// validate: optional callable(text) -> error text or "" / null, for
        ///           the parameter's type (whole number, yes/no).
        ///
        /// Rows get a kind: set (a new value), same (already reads that),
        /// blank (CSV cell empty and skipBlank), invalid (validate refused),
        /// nokey (the element has nothing to match on), nomatch (no CSV row).
        /// unused lists the CSV keys no element claimed.
        /// </summary>
        public static Plan PlanUpdates(IEnumerable<ElementRow> elements, Lookup lookup, bool skipBlank = true,
                                       Func<string, string> validate = null)
        {
            Dictionary<string, string> mapping = lookup.Map;
            bool ignoreCase = lookup.IgnoreCase;
            var rows = new List<PlanRow>();
            var claimed = new HashSet<string>();
            foreach (ElementRow e in elements)
            {
                string key = NormKey(e.Key, ignoreCase);
                var row = new PlanRow
                {
                    Id = e.Id,
                    Label = !string.IsNullOrEmpty(e.Label) ? e.Label : "",
                    Key = Py.Strip(U(!string.IsNullOrEmpty(e.Key) ? e.Key : "")),
                    Old = U(e.Old != null ? e.Old : ""),
                    New = "",
                    Kind = "",
                    Why = "",
                };
                if (key.Length == 0)
                {
                    row.Kind = "nokey";
                }
                else if (!mapping.ContainsKey(key))
                {
                    row.Kind = "nomatch";
                }
                else
                {
                    claimed.Add(key);
                    string @new = Py.Strip(U(mapping[key] != null ? mapping[key] : ""));
                    row.New = @new;
                    if (@new.Length == 0 && skipBlank)
                    {
                        row.Kind = "blank";
                    }
                    else if (SameValue(row.Old, @new))
                    {
                        row.Kind = "same";
                    }
                    else
                    {
                        string why = validate != null ? validate(@new) : null;
                        if (!string.IsNullOrEmpty(why))
                        {
                            row.Kind = "invalid";
                            row.Why = U(why);
                        }
                        else
                        {
                            row.Kind = "set";
                        }
                    }
                }
                rows.Add(row);
            }
            var unused = new List<string>();
            foreach (string k in Py.Sorted(mapping.Keys))
                if (!claimed.Contains(k)) unused.Add(lookup.Shown[k]);
            var counts = new Dictionary<string, int>();
            foreach (PlanRow r in rows)
                counts[r.Kind] = Py.Get(counts, r.Kind, 0) + 1;
            return new Plan
            {
                Rows = rows,
                Unused = unused,
                Counts = counts,
                ToSet = Py.Get(counts, "set", 0),
                Elements = rows.Count,
            };
        }

        public static string SummaryText(Plan plan, string noun = "element(s)")
        {
            var bits = new List<string>();
            bits.Add(Py.Fmt("{0} of {1} {2} matched",
                plan.Elements - plan.Count("nomatch") - plan.Count("nokey"),
                plan.Elements, noun));
            bits.Add(Py.Fmt("{0} to change", plan.Count("set")));
            if (plan.Count("same") != 0)
                bits.Add(Py.Fmt("{0} already equal", plan.Count("same")));
            if (plan.Count("blank") != 0)
                bits.Add(Py.Fmt("{0} blank in the CSV (left alone)", plan.Count("blank")));
            if (plan.Count("invalid") != 0)
                bits.Add(Py.Fmt("{0} with a value the parameter cannot take", plan.Count("invalid")));
            if (plan.Count("nomatch") != 0)
                bits.Add(Py.Fmt("{0} without a CSV row", plan.Count("nomatch")));
            if (plan.Count("nokey") != 0)
                bits.Add(Py.Fmt("{0} with nothing to match on", plan.Count("nokey")));
            if (plan.Unused.Count > 0)
                bits.Add(Py.Fmt("{0} CSV row(s) without an element", plan.Unused.Count));
            return string.Join("; ", bits) + ".";
        }

        // -----------------------------------------------------------------
        // 4. The preview page
        // -----------------------------------------------------------------

        public static string Esc(object s)
        {
            return U(s != null ? s : "")
                .Replace("&", "&amp;").Replace("<", "&lt;")
                .Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        private const string CSS = "\n" +
            "body{font-family:Segoe UI,Arial,sans-serif;font-size:13px;color:#222;margin:0;background:#fff}\n" +
            "header{background:#f4f4f4;padding:14px 20px;border-bottom:1px solid #ddd}\n" +
            "h1{font-size:18px;margin:0 0 4px 0}\n" +
            "h2{font-size:14px;margin:22px 0 6px 0}\n" +
            ".meta{color:#666;font-size:12px}\n" +
            ".sum{display:flex;flex-wrap:wrap;gap:10px;padding:12px 20px}\n" +
            ".sum div{border:1px solid #ddd;border-radius:4px;padding:6px 10px;min-width:110px}\n" +
            ".sum b{display:block;font-size:18px}\n" +
            ".legend{padding:0 20px 8px 20px;font-size:12px;color:#444}\n" +
            ".legend span{display:inline-block;padding:2px 8px;margin-right:8px;border-radius:3px}\n" +
            "main{padding:0 20px 30px 20px}\n" +
            "table{border-collapse:collapse;width:100%;margin-top:6px}\n" +
            "th,td{border:1px solid #e3e3e3;padding:4px 8px;text-align:left;vertical-align:top}\n" +
            "th{background:#f7f7f7;position:sticky;top:0}\n" +
            "tr.set td{background:#fff3b0}\n" +
            "tr.same td{color:#555}\n" +
            "tr.blank td{color:#777;font-style:italic;background:#fafafa}\n" +
            "tr.invalid td{background:#fde2e4;color:#b00020;font-weight:600}\n" +
            "tr.nomatch td{color:#999;font-style:italic}\n" +
            "tr.nokey td{color:#b00020;font-style:italic}\n" +
            "tr.unused td{color:#555}\n" +
            "tr.dupsame td{color:#555}\n" +
            "td.num{text-align:right}\n" +
            "p.note{color:#666;font-size:12px}\n";

        private static readonly string[][] KINDS =
        {
            new[] { "set", "will change" }, new[] { "same", "already equal" },
            new[] { "blank", "blank in the CSV - left alone" },
            new[] { "invalid", "value the parameter cannot take" },
            new[] { "nomatch", "no CSV row" }, new[] { "nokey", "nothing to match on" },
        };

        /// <summary>
        /// A self-contained page: summary tiles, every element with its key,
        /// current and new value, then the CSV rows no element claimed and the
        /// duplicate keys in the file.
        /// </summary>
        public static string PreviewHtml(object title, IEnumerable<(string key, string value)> meta, Plan plan,
                                         Lookup lookup, bool showUnchanged = true, string matchLabel = "key",
                                         string setLabel = "value")
        {
            var metaBits = new List<string>();
            if (meta != null)
                foreach ((string key, string value) kv in meta)
                    metaBits.Add(Py.Fmt("{0}: {1}", Esc(kv.key), Esc(kv.value)));
            var res = new StringBuilder();
            res.Append("<!DOCTYPE html><html><head><meta charset='utf-8'><title>");
            res.Append(Esc(title)).Append("</title><style>").Append(CSS).Append("</style></head><body>");
            res.Append("<header><h1>").Append(Esc(title)).Append("</h1><div class='meta'>");
            res.Append(string.Join(" &nbsp;|&nbsp; ", metaBits));
            res.Append("</div></header>");

            List<Duplicate> dups = lookup.Duplicates ?? new List<Duplicate>();
            var tiles = new List<(int n, string lbl)>
            {
                (plan.Count("set"), "will change"), (plan.Count("same"), "already equal"),
                (plan.Count("blank"), "blank in CSV"), (plan.Count("invalid"), "cannot take"),
                (plan.Count("nomatch"), "no CSV row"), (plan.Count("nokey"), "no key"),
                (plan.Unused.Count, "CSV rows unused"),
                (dups.Count, "duplicate keys in CSV"),
            };
            res.Append("<div class='sum'>");
            foreach ((int n, string lbl) t in tiles)
                res.Append(Py.Fmt("<div><b>{0}</b>{1}</div>", t.n, Esc(t.lbl)));
            res.Append("</div>");
            res.Append("<div class='legend'>" +
                       "<span style='background:#fff3b0'>will change</span>" +
                       "<span style='background:#fde2e4;color:#b00020'>cannot take the value</span>" +
                       "<span style='color:#999;font-style:italic'>no CSV row</span>" +
                       "<span style='color:#b00020;font-style:italic'>nothing to match on</span>" +
                       "</div><main>");
            res.Append(Py.Fmt("<h2>Elements</h2><table><tr><th>Element</th><th>{0}</th>" +
                              "<th>{1} now</th><th>{1} from CSV</th><th>Change</th>" +
                              "<th>Element id</th></tr>", Esc(matchLabel), Esc(setLabel)));
            var labels = new Dictionary<string, string>();
            foreach (string[] kind in KINDS) labels[kind[0]] = kind[1];
            int shown = 0;
            foreach (PlanRow r in plan.Rows)
            {
                if (r.Kind == "same" && !showUnchanged) continue;
                shown += 1;
                string why = Py.Get(labels, r.Kind ?? "", r.Kind);
                if (r.Kind == "invalid" && !string.IsNullOrEmpty(r.Why))
                    why = Py.Fmt("{0} - {1}", why, r.Why);
                res.Append(Py.Fmt("<tr class='{0}'><td>{1}</td><td>{2}</td><td>{3}</td><td>{4}</td>" +
                                  "<td>{5}</td><td class='num'>{6}</td></tr>",
                    r.Kind, Esc(r.Label), Esc(r.Key), Esc(r.Old),
                    r.Kind != "nomatch" && r.Kind != "nokey" ? Esc(r.New) : "",
                    Esc(why), Esc(r.Id != null ? r.Id : "")));
            }
            res.Append("</table>");
            if (!showUnchanged && plan.Count("same") != 0)
                res.Append(Py.Fmt("<p class='note'>{0} element(s) already equal are hidden.</p>",
                    plan.Count("same")));
            if (shown == 0)
                res.Append("<p class='note'>No elements.</p>");
            if (plan.Unused.Count > 0)
            {
                res.Append(Py.Fmt("<h2>CSV rows without an element ({0})</h2><p class='note'>" +
                                  "No element's {1} reads any of these.</p><table><tr><th>{1}</th>" +
                                  "<th>{2}</th></tr>", plan.Unused.Count, Esc(matchLabel),
                                  Esc(setLabel)));
                Dictionary<string, string> mp = lookup.Map;
                foreach (string k in plan.Unused)
                    res.Append(Py.Fmt("<tr class='unused'><td>{0}</td><td>{1}</td></tr>",
                        Esc(k), Esc(Py.Get(mp, NormKey(k, lookup.IgnoreCase), ""))));
                res.Append("</table>");
            }
            if (dups.Count > 0)
            {
                res.Append(Py.Fmt("<h2>Keys on more than one CSV row ({0})</h2><p class='note'>" +
                                  "The last row wins. Rows whose values differ are marked.</p>" +
                                  "<table><tr><th>{1}</th><th>Values</th><th></th></tr>",
                                  dups.Count, Esc(matchLabel)));
                foreach (Duplicate d in dups)
                {
                    var quotedValues = new List<string>();
                    foreach (string v in d.Values) quotedValues.Add(Py.Fmt("'{0}'", v));
                    res.Append(Py.Fmt("<tr class='{0}'><td>{1}</td><td>{2}</td><td>{3}</td></tr>",
                        d.Conflict ? "invalid" : "dupsame", Esc(d.Key),
                        Esc(string.Join(", ", quotedValues)),
                        d.Conflict ? "DIFFERENT VALUES" : "same value"));
                }
                res.Append("</table>");
            }
            if (lookup.BlankKeys != 0)
                res.Append(Py.Fmt("<p class='note'>{0} CSV row(s) have no {1} and were skipped.</p>",
                    lookup.BlankKeys, Esc(matchLabel)));
            res.Append("</main></body></html>");
            return res.ToString();
        }
    }
}
