using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace DCForge.Core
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
            var lines = text.Split('\n').Where(l => l.Trim().Length > 0);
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

        /// <summary>One CSV record as text (no line terminator): fields quoted only when they need it.</summary>
        public static string FormatRow(IEnumerable<object> fields, char delimiter = ',')
        {
            var sb = new StringBuilder();
            bool first = true;
            int count = 0;
            string only = null;
            foreach (var f in fields)
            {
                if (!first) sb.Append(delimiter);
                first = false;
                string s = f == null ? "" : (f is double ? Py.ReprFloat((double)f) : Py.Str(f));
                only = s; count++;
                bool quote = s.IndexOf(delimiter) >= 0 || s.IndexOf('"') >= 0 || s.IndexOf('\n') >= 0 || s.IndexOf('\r') >= 0;
                if (quote) sb.Append('"').Append(s.Replace("\"", "\"\"")).Append('"');
                else sb.Append(s);
            }
            // a record holding one empty field is written as "" so it is not read back as a blank line
            if (count == 1 && only.Length == 0) return "\"\"";
            return sb.ToString();
        }

        /// <summary>csv.writer(...).writerows(rows) as one string, "\r\n" after every record.</summary>
        public static string FormatRows(IEnumerable<IEnumerable<object>> rows, char delimiter = ',')
        {
            var sb = new StringBuilder();
            foreach (var r in rows) sb.Append(FormatRow(r, delimiter)).Append("\r\n");
            return sb.ToString();
        }
    }
}
