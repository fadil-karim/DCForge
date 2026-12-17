// The csv writer's quoting rules in this file are derived from IronPython
// 2.7.12 (_csv.cs), Copyright (c) .NET Foundation and Contributors, licensed
// under the Apache License, Version 2.0, and modified for DCAccelerate. See
// THIRD-PARTY-NOTICES.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace DCAccelerate.Core
{
    /// <summary>CSV I/O and numeric rounding helpers (port of pymep_csv.py).</summary>
    public static class Csv
    {
        /// <summary>"{:.{}f}".format(val, decimals); "" for a missing value.</summary>
        public static string Fmt(double? val, int decimals = 1)
        {
            if (val == null) return "";
            return Py.F(val.Value, decimals);
        }

        /// <summary>Write a header line and the given row lines (text mode), no trailing blank lines.</summary>
        public static void WriteCsv(string filepath, string header, IEnumerable<string> rows)
        {
            var sb = new StringBuilder();
            sb.Append(header).Append('\n');
            foreach (var row in rows) sb.Append(row).Append('\n');
            PyFile.Write(filepath, sb.ToString());
        }

        /// <summary>Read a CSV into a list of {column: value} rows. Tolerates CRLF and blank lines.</summary>
        public static List<Dictionary<string, string>> ReadCsvDicts(string filepath)
        {
            string text = PyFile.ReadRaw(filepath).Replace("\r", "");
            var lines = text.Split('\n').Where(l => Py.Strip(l).Length > 0);
            return PyCsv.DictReader(lines);
        }

        /// <summary>Round UP to the nearest 50 mm.</summary>
        public static double CeilTo50(double v)
        {
            return Math.Ceiling(v / 50.0) * 50.0;
        }
    }

    /// <summary>
    /// Python's csv module (default "excel" dialect): comma delimiter,
    /// double-quote quoting with "" as the escaped quote, QUOTE_MINIMAL on
    /// write and "\r\n" between written rows.
    /// </summary>
    public static class PyCsv
    {
        /// <summary>csv.reader(lines): one list of fields per record. A blank line gives an empty record.</summary>
        public static List<List<string>> Reader(IEnumerable<string> lines, char delimiter = ',')
        {
            var rows = new List<List<string>>();
            List<string> row = null;
            var field = new StringBuilder();
            bool inQuotes = false, fieldStarted = false, wasQuoted = false;
            foreach (var raw in lines)
            {
                string line = raw ?? "";
                // a reader fed physical lines never sees their terminators
                line = line.TrimEnd('\r', '\n');
                if (!inQuotes)
                {
                    row = new List<string>();
                    field.Length = 0;
                    fieldStarted = false;
                    wasQuoted = false;
                    if (line.Length == 0) { rows.Add(row); row = null; continue; }
                }
                else field.Append('\n');                 // a quoted field running over a line break

                int i = 0, n = line.Length;
                while (i < n)
                {
                    char c = line[i];
                    if (inQuotes)
                    {
                        if (c == '"')
                        {
                            if (i + 1 < n && line[i + 1] == '"') { field.Append('"'); i += 2; continue; }
                            inQuotes = false; i++; continue;
                        }
                        field.Append(c); i++; continue;
                    }
                    if (c == '"' && !fieldStarted) { inQuotes = true; fieldStarted = true; wasQuoted = true; i++; continue; }
                    if (c == delimiter)
                    {
                        row.Add(field.ToString());
                        field.Length = 0; fieldStarted = false; wasQuoted = false;
                        i++;
                        if (i == n) { fieldStarted = true; }     // trailing delimiter: one more empty field
                        continue;
                    }
                    field.Append(c); fieldStarted = true; i++;
                }
                if (inQuotes) continue;
                if (fieldStarted || wasQuoted || field.Length > 0 || row.Count > 0) row.Add(field.ToString());
                rows.Add(row);
                row = null;
            }
            if (row != null)
            {
                row.Add(field.ToString());
                rows.Add(row);
            }
            return rows;
        }

        /// <summary>
        /// csv.DictReader(lines): the first record names the columns; blank
        /// records are skipped; a short record leaves its missing columns
        /// null; extra fields beyond the header are dropped.
        /// </summary>
        public static List<Dictionary<string, string>> DictReader(IEnumerable<string> lines, char delimiter = ',')
        {
            var res = new List<Dictionary<string, string>>();
            List<string> names = null;
            foreach (var rec in Reader(lines, delimiter))
            {
                if (names == null)
                {
                    if (rec.Count == 0) continue;
                    names = rec;
                    continue;
                }
                if (rec.Count == 0) continue;
                var d = new Dictionary<string, string>(StringComparer.Ordinal);
                for (int i = 0; i < names.Count; i++) d[names[i]] = i < rec.Count ? rec[i] : null;
                res.Add(d);
            }
            return res;
        }

        /// <summary>The header of a DictReader input (its first non-blank record), or an empty list.</summary>
        public static List<string> FieldNames(IEnumerable<string> lines, char delimiter = ',')
        {
            foreach (var rec in Reader(lines, delimiter))
                if (rec.Count > 0) return rec;
            return new List<string>();
        }

        /// <summary>
        /// One CSV record as text (no line terminator), as IronPython 2.7's
        /// csv.writer builds it (excel dialect, QUOTE_MINIMAL): a str as is, a
        /// float with repr() (17 significant digits), None as an empty field,
        /// anything else with .NET's ToString() (True / False, digits); a field
        /// is quoted when it holds the delimiter or a character of the line
        /// terminator, and a quote inside it is doubled (and quoted). A record
        /// of one empty field is written as "".
        /// </summary>
        public static string FormatRow(IEnumerable<object> fields, char delimiter = ',', string lineterminator = "\r\n")
        {
            var items = new List<object>(fields);
            var sb = new StringBuilder();
            bool quoteEmpty = items.Count == 1;
            char[] special = (lineterminator + delimiter).ToCharArray();
            for (int i = 0; i < items.Count; i++)
            {
                if (i > 0) sb.Append(delimiter);
                object f = items[i];
                string field;
                if (f is string) field = (string)f;
                else if (f is double) field = Py.ReprFloat((double)f);
                else if (f is float) field = Py.ReprFloat(Py.Float(f));
                else if (f == null) field = string.Empty;
                else if (f is bool) field = (bool)f ? "True" : "False";
                else if (f is IFormattable) field = ((IFormattable)f).ToString(null, Py.Inv);
                else field = f.ToString();
                bool quoted = field.IndexOfAny(special) >= 0;
                if (field.IndexOf('"') >= 0)
                {
                    field = field.Replace("\"", "\"\"");
                    quoted = true;
                }
                if (field.Length == 0 && quoteEmpty) quoted = true;
                if (quoted) field = "\"" + field + "\"";
                sb.Append(field);
            }
            return sb.ToString();
        }

        /// <summary>csv.writer(...).writerows(rows) as one string, the line terminator ("\r\n") after every record.</summary>
        public static string FormatRows(IEnumerable<IEnumerable<object>> rows, char delimiter = ',', string lineterminator = "\r\n")
        {
            var sb = new StringBuilder();
            foreach (var r in rows) sb.Append(FormatRow(r, delimiter, lineterminator)).Append(lineterminator);
            return sb.ToString();
        }
    }
}
