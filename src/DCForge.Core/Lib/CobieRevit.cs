using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DCForge.Core;

namespace DCForge.Lib
{
    /// <summary>
    /// COBie / Uniclass - the Revit-bound half shared by the two COBie
    /// buttons (port of lib/pymep_cobie_revit.py). This file is its pure
    /// tail - loading Uniclass CSV tables and writing CSV reports - so the
    /// tests reach it; the Revit part (facts, parameters, binding) is in
    /// src/DCForge/Lib/CobieRevit.Revit.cs.
    /// </summary>
    public static partial class CobieRevit
    {
        /// <summary>The shared parameter file beside the settings (a data identifier - never rebranded).</summary>
        public const string SPF_NAME = "pyMEP_shared_parameters.txt";

        private static string Text(object v)
        {
            return Py.Strip(Py.Fmt("{0}", v ?? ""));
        }

        // -----------------------------------------------------------------
        // tables and reports
        // -----------------------------------------------------------------

        /// <summary>({code: title}, info text) from every *.csv in the folder.</summary>
        public static (Dictionary<string, string> Table, string Info) LoadTables(string folder)
        {
            var table = new Dictionary<string, string>(StringComparer.Ordinal);
            var perAxis = new Dictionary<string, int>(StringComparer.Ordinal);
            int files = 0;
            var bad = new List<string>();
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                return (new Dictionary<string, string>(StringComparer.Ordinal),
                        Py.Fmt("Folder not found: {0}", string.IsNullOrEmpty(folder) ? "(blank)" : folder));
            List<string> names = Directory.GetFileSystemEntries(folder).Select(Path.GetFileName).ToList();
            foreach (string name in Py.Sorted(names))
            {
                if (!name.ToLowerInvariant().EndsWith(".csv", StringComparison.Ordinal)) continue;
                string path = Path.Combine(folder, name);
                List<(string Code, string Title)> entries;
                try
                {
                    // open(path, "rb").read() under IronPython is a str holding one
                    // character per byte, and that str (not bytes) reaches
                    // parse_table_csv: no UTF-8 decoding and no BOM stripping, so a
                    // UTF-8 title arrives as mojibake and a BOM-headed file has no
                    // 'code' column - kept as pyMEP did it
                    byte[] data = File.ReadAllBytes(path);
                    var sb = new StringBuilder(data.Length);
                    foreach (byte b in data) sb.Append((char)b);
                    entries = Cobie.ParseTableCsv(sb.ToString());
                }
                catch (Exception ex)
                {
                    bad.Add(Py.Fmt("{0} ({1})", name, ex.Message));
                    continue;
                }
                if (entries.Count == 0)
                {
                    bad.Add(Py.Fmt("{0} (no Code / Title columns)", name));
                    continue;
                }
                files += 1;
                foreach (var e in entries)
                {
                    if (!table.ContainsKey(e.Code))
                    {
                        table[e.Code] = e.Title;
                        string ax = Cobie.TableOf(e.Code);
                        perAxis[ax] = Py.Get(perAxis, ax, 0) + 1;
                    }
                }
            }
            var parts = new List<string> { Py.Fmt("{0} file(s), {1} code(s)", files, table.Count) };
            if (perAxis.Count > 0)
                parts.Add(string.Join(", ", Py.Sorted(perAxis.Keys).Select(k => Py.Fmt("{0} {1}", k, perAxis[k]))));
            if (bad.Count > 0)
                parts.Add("skipped: " + string.Join("; ", bad));
            return (table, string.Join(" - ", parts));
        }

        private static string Cell(object v)
        {
            string s = Py.Fmt("{0}", v ?? "");
            if (s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0)
                s = "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        /// <summary>
        /// A timestamped CSV in folder; the path, or null when it could not
        /// be written.
        /// </summary>
        public static string WriteReport(string folder, string stem, IEnumerable<object> header,
                                         IEnumerable<IEnumerable<object>> rows)
        {
            try
            {
                if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", Py.Inv);
                string path = Path.Combine(folder, Py.Fmt("{0}_{1}.csv", stem, stamp));
                var sb = new StringBuilder();
                sb.Append(string.Join(",", header.Select(Cell)) + "\r\n");
                foreach (var row in rows)
                    sb.Append(string.Join(",", row.Select(Cell)) + "\r\n");
                PyFile.Write(path, sb.ToString(), "");
                return path;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
