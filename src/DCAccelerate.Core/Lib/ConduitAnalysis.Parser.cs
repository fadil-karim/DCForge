using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    public static partial class ConduitAnalysis
    {
        /// <summary>Port of conduit_analysis/parser.py: parse pipe and fitting CSV data.</summary>
        public static class Parser
        {
            /// <summary>
            /// parse_csv(text): CSV text with blank-line tolerance -> rows with the
            /// "_sp" / "_ep" points (<see cref="CsvRow.Sp"/>, <see cref="CsvRow.Ep"/>).
            /// </summary>
            public static List<CsvRow> ParseCsv(string text)
            {
                // lines = [l.strip() for l in text.strip().splitlines() if l.strip()]
                var lines = new List<string>();
                foreach (string l in Num.SplitLines(Num.Strip(text)))
                    if (Num.Strip(l).Length > 0) lines.Add(Num.Strip(l));
                // csv.DictReader(io.StringIO("\n".join(lines)))
                var rows = new List<CsvRow>();
                List<string> names = null;
                foreach (List<string> rec in PyCsv.Reader(lines))
                {
                    if (names == null) { names = rec; continue; }
                    if (rec.Count == 0) continue;                  // DictReader skips empty records
                    var r = new CsvRow();
                    int n = Math.Min(names.Count, rec.Count);
                    for (int i = 0; i < n; i++) r.Fields[names[i]] = rec[i];
                    if (names.Count < rec.Count) r.Rest = rec.GetRange(names.Count, rec.Count - names.Count);
                    else for (int i = rec.Count; i < names.Count; i++) r.Fields[names[i]] = null;
                    r.Sp = new[] { FloatOf(r["Start_X"]), FloatOf(r["Start_Y"]), FloatOf(r["Start_Z"]) };
                    r.Ep = new[] { FloatOf(r["End_X"]), FloatOf(r["End_Y"]), FloatOf(r["End_Z"]) };
                    rows.Add(r);
                }
                return rows;
            }

            /// <summary>parse_file(filepath): read and parse a CSV file.</summary>
            public static List<CsvRow> ParseFile(string filepath)
            {
                if (filepath == null)
                    throw new InvalidCastException("expected str, bytes or os.PathLike object, not NoneType");
                return ParseCsv(ReadText(filepath));
            }

            /// <summary>
            /// get_od(pipes): a single fallback OD in mm - the first OD_mm that is
            /// there and parses - else 205.0.
            /// </summary>
            public static double GetOd(IEnumerable<CsvRow> pipes)
            {
                foreach (CsvRow p in pipes)
                {
                    string val = p.Get("OD_mm", "");
                    if (!IsBlank(val))
                    {
                        double v;
                        if (TryFloatOf(val, out v)) return v;
                    }
                }
                return 205.0;
            }

            /// <summary>
            /// get_od_map(pipes): (od_by_id, default_od) - each pipe's element ID to
            /// its own OD in mm (pipes without a usable ID or OD_mm are left out), and
            /// the network default from get_od().
            /// </summary>
            public static (Dictionary<string, double> odById, double defaultOd) GetOdMap(IList<CsvRow> pipes)
            {
                var odById = new Dictionary<string, double>(StringComparer.Ordinal);
                foreach (CsvRow p in pipes)
                {
                    string pid = Num.Strip(Or(p.Get("ID"), Or(p.Get("Id"), Or(p.Get("id"), ""))));
                    string val = p.Get("OD_mm", "");
                    if (IsBlank(val)) continue;
                    double od;
                    if (!TryFloatOf(val, out od)) continue;
                    if (pid.Length > 0) odById[pid] = od;
                }
                return (odById, GetOd(pipes));
            }

            /// <summary>a or b for two str-or-None values.</summary>
            private static string Or(string a, string b)
            {
                return string.IsNullOrEmpty(a) ? b : a;
            }

            /// <summary>
            /// open(path).read() of CPython 3 in text mode: universal newlines
            /// ("\r\n" and "\r" read as "\n"). The text is decoded as UTF-8, a
            /// byte-order mark kept as U+FEFF like the "utf-8" codec does; bytes
            /// that are not UTF-8 are read as Latin-1 (where Python would have used
            /// the Windows code page or raised UnicodeDecodeError).
            /// </summary>
            internal static string ReadText(string path)
            {
                byte[] bytes = File.ReadAllBytes(path);
                string text;
                try
                {
                    text = new UTF8Encoding(false, true).GetString(bytes);
                }
                catch (DecoderFallbackException)
                {
                    var sb = new StringBuilder(bytes.Length);
                    foreach (byte b in bytes) sb.Append((char)b);
                    text = sb.ToString();
                }
                return text.Replace("\r\n", "\n").Replace('\r', '\n');
            }
        }
    }
}
