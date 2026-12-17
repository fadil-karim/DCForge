using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pure part of Project Data Transfer > Export Project Data
    /// (06_ProjectDataTransfer.panel/ExportProjectData.pushbutton/script.py):
    /// labels, log lines and messages. The summary table and the status
    /// counts are shared with the import, whose script repeats them word for
    /// word.
    /// </summary>
    public static class ExportProjectDataLogic
    {
        /// <summary>A level's picker label: "{}  ({:.3f} m)" of its name and elevation in feet.</summary>
        public static string LevelLabel(object name, double elevationFt)
        {
            return Py.Fmt("{}  ({:.3f} m)", name, elevationFt * 0.3048);
        }

        /// <summary>"Model scanned: ..." - the log line after the scan.</summary>
        public static string ScanLine(int templates, int filters, int levels, int fills, int linePats, int lineStyles)
        {
            return Py.Fmt("Model scanned: {} template(s), {} filter(s), {} level(s), {} " +
                          "fill pattern(s), {} line pattern(s), {} line style(s).",
                          templates, filters, levels, fills, linePats, lineStyles);
        }

        /// <summary>The dialog's info line.</summary>
        public static string DialogInfo(int templates, int filters, int levels, int fills, int linePats, int lineStyles)
        {
            return Py.Fmt("{} template(s), {} filter(s), {} level(s), {} fill pattern(s), " +
                          "{} line pattern(s), {} line style(s) - everything starts " +
                          "selected; refine with the Select buttons.",
                          templates, filters, levels, fills, linePats, lineStyles);
        }

        /// <summary>"Written: **path** (**n,nnn** bytes)".</summary>
        public static string WrittenLine(string path, long size)
        {
            return Py.Fmt("Written: **{}** (**{:,}** bytes)", path, size);
        }

        /// <summary>
        /// The filters the exported templates reference that are NOT in the
        /// file, sorted.
        /// </summary>
        public static List<string> MissingRefs(JObj data)
        {
            var inFile = new HashSet<string>(StringComparer.Ordinal);
            foreach (object fo in Arr(data, "filters"))
            {
                object n = ((JObj)fo).Get("name");
                if (n != null) inFile.Add(Py.Str(n));   // a truthy name never equals None
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var missing = new List<string>();
            foreach (object to in Arr(data, "view_templates"))
            {
                object rows = ((JObj)to).Get("filters");
                if (!Py.Truthy(rows)) continue;
                foreach (object ro in (IEnumerable<object>)rows)
                {
                    var row = (JObj)ro;
                    object name = row.Get("name");
                    if (!Py.Truthy(name)) continue;
                    string s = Py.Str(name);
                    if (inFile.Contains(s)) continue;
                    if (seen.Add(s)) missing.Add(s);
                }
            }
            return Py.Sorted(missing);
        }

        /// <summary>The warning logged when exported templates reference filters left out of the file.</summary>
        public static string MissingRefsLog(IList<string> missingRefs)
        {
            return Py.Fmt("! **{}** filter(s) referenced by the exported templates are " +
                          "NOT in this file - the import will flag every one. " +
                          "Re-export with the auto tick ON (or Tick EVERYTHING) to " +
                          "include them: {}",
                          missingRefs.Count,
                          string.Join(", ", Py.Slice(Py.Sorted(missingRefs), null, 10)) +
                          (missingRefs.Count > 10 ? " ..." : ""));
        }

        /// <summary>The "#### Summary" block: heading, table header and one row per result.</summary>
        public static List<string> SummaryLines(IEnumerable<JObj> results)
        {
            var lines = new List<string>
            {
                "#### Summary",
                "| item | kind | status | notes |",
                "|---|---|---|---|",
            };
            foreach (JObj r in results)
            {
                object reason = r["reason"];
                lines.Add(Py.Fmt("| {} | {} | **{}** | {} |",
                                 r["item"], r["kind"], r["status"], Py.Truthy(reason) ? reason : "-"));
            }
            return lines;
        }

        /// <summary>How many results have each status, sorted by status.</summary>
        public static List<(string status, int count)> Counts(IEnumerable<JObj> results)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var order = new List<string>();
            foreach (JObj r in results)
            {
                string k = Py.Str(r["status"]);
                int c;
                if (!counts.TryGetValue(k, out c)) order.Add(k);
                counts[k] = c + 1;
            }
            return Py.Sorted(order).Select(k => (k, counts[k])).ToList();
        }

        /// <summary>"- status: **n**, ..." - the line under the summary table.</summary>
        public static string CountsLine(IEnumerable<JObj> results)
        {
            return "- " + string.Join(", ", Counts(results).Select(kv => Py.Fmt("{}: **{}**", kv.status, kv.count)));
        }

        /// <summary>The closing message.</summary>
        public static string DoneMessage(JObj data, long size, string path, int missingRefs)
        {
            return Py.Fmt("Exported {} template(s), {} filter(s), {} level(s), {} fill " +
                          "pattern(s), {} line pattern(s), {} line style(s) " +
                          "({:,} bytes) to:\n{}{}",
                          Len(data, "view_templates"), Len(data, "filters"),
                          Len(data, "levels"), Len(data, "fill_patterns"),
                          Len(data, "line_patterns"), Len(data, "line_styles"),
                          size, path,
                          missingRefs > 0
                              ? Py.Fmt("\n\nWARNING: {} filter(s) the templates use are NOT in " +
                                       "this file - the import will flag them. Re-export with the " +
                                       "auto tick ON to include them.", missingRefs)
                              : "");
        }

        private static IEnumerable<object> Arr(JObj data, string key)
        {
            return (IEnumerable<object>)data.GetArr(key) ?? new List<object>();
        }

        private static int Len(JObj data, string key)
        {
            JArr a = data.GetArr(key);
            return a != null ? a.Count : 0;
        }
    }
}
