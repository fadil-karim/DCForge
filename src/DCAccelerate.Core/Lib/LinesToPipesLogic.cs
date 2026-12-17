using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;

using P2 = (double x, double y);

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pure helpers of the Lines to Pipes button script
    /// (07_PipeNetworks.panel/01_LinesToPipes.pushbutton/script.py) and of
    /// its dialog. Update Pipes (02_UpdatePipes) carries a byte-identical
    /// copy of the dialog and of these helpers in Python; DCAccelerate has the one
    /// dialog (DCAccelerate.UI.LinesToPipesWindow), and both commands call the
    /// helpers here. What only Update Pipes does lives in UpdatePipesLogic.
    /// </summary>
    public static class LinesToPipesLogic
    {
        public const string ANY_STYLE = "(any line style)";
        public const string PREFIX_STYLES = "(styles starting with the prefix)";
        /// <summary>The pre-v1.99 sentinel, still possible in stored settings.</summary>
        public const string SLOPE_STYLES = "(all slope-named styles - Pipe 1-n / Custom)";
        public const string ANY_WORKSET = "(any workset)";
        public const string AUTO_TYPE = "(automatic)";
        public const string NO_SEGMENT = "(from pipe type)";

        /// <summary>The count line when nothing matches and no better reason is known.</summary>
        public const string NO_LINES_TEXT = "0 straight model line(s) match.";

        /// <summary>
        /// slope_breakdown: (styled, custom, defaulted) counts over the
        /// matched lines' style names - where each gradient will come from.
        /// </summary>
        public static (int styled, int custom, int defaulted) SlopeBreakdown(IEnumerable<string> styleNames)
        {
            int styled = 0, custom = 0, defaulted = 0;
            foreach (string name in styleNames)
            {
                object got = LinesToPipes.ParseStyleSlope(name);
                if (got is string s && s == "custom")
                    custom += 1;
                else if (got != null)
                    styled += 1;
                else
                    defaulted += 1;
            }
            return (styled, custom, defaulted);
        }

        /// <summary>
        /// The style half of gather_lines, applied to the rows
        /// collect_lines(doc, None, workset) returned. PREFIX_STYLES takes
        /// every line whose style name STARTS WITH the prefix ('Slope'
        /// matches 'Slope 1-80', 'Slope Custom', ...) - the whole named
        /// network in one go; an empty prefix falls back to any style whose
        /// name parses.
        /// </summary>
        public static List<T> FilterLines<T>(IList<T> rows, Func<T, string> styleOf, string styleSel, string prefix)
        {
            if (styleSel == ANY_STYLE)
                return new List<T>(rows);
            if (styleSel == PREFIX_STYLES || styleSel == SLOPE_STYLES)
            {
                string p = Py.Strip(prefix ?? "").ToLowerInvariant();
                if (p.Length > 0)
                    return rows.Where(r => Py.StartsWith((styleOf(r) ?? "").ToLowerInvariant(), p)).ToList();
                return rows.Where(r => LinesToPipes.ParseStyleSlope(styleOf(r)) != null).ToList();
            }
            return rows.Where(r => styleOf(r) == styleSel).ToList();
        }

        /// <summary>The line style the dialog opens on, from the stored "lines_style".</summary>
        public static string InitialStyle(object stored, IList<string> styles)
        {
            string want = stored as string;          // a non-text value matches nothing
            if (want == SLOPE_STYLES)
                want = PREFIX_STYLES;
            if (want != null && (styles.Contains(want) || want == ANY_STYLE || want == PREFIX_STYLES))
                return want;
            return PREFIX_STYLES;
        }

        /// <summary>The workset the dialog opens on, from the stored "lines_workset".</summary>
        public static string InitialWorkset(object stored, IList<string> worksets)
        {
            string want = stored as string;
            return want != null && worksets.Contains(want) ? want : ANY_WORKSET;
        }

        /// <summary>
        /// The dialog's opening relaxation: the model may have changed since
        /// the last run - when the remembered filters find nothing, relax
        /// them instead of opening on a stale zero. <paramref name="any"/>
        /// (style, workset or null) says whether gather_lines finds lines.
        /// Returns the style to select (null = keep) and whether the
        /// workset goes to ANY_WORKSET.
        /// </summary>
        public static (string style, bool anyWorkset) RelaxFilters(string style, string ws, Func<string, string, bool> any)
        {
            if (any(style, ws))
                return (null, false);
            if (!string.IsNullOrEmpty(ws) && any(style, null))
                return (null, true);
            if (style != PREFIX_STYLES && any(PREFIX_STYLES, ws))
                return (PREFIX_STYLES, false);
            if (any(PREFIX_STYLES, null))
                return (PREFIX_STYLES, true);
            if (any(ANY_STYLE, null))
                return (ANY_STYLE, true);
            return (null, false);
        }

        /// <summary>The count line for n &gt; 0 matched lines.</summary>
        public static string CountText(int n, int styled, int custom, int defaulted)
        {
            var bits = new List<string>();
            if (styled != 0)
                bits.Add(Py.Fmt("{} sloped by their style name", styled));
            if (custom != 0)
                bits.Add(Py.Fmt("{} 'Slope Custom' (asked after OK)", custom));
            if (defaulted != 0)
                bits.Add(Py.Fmt("{} with NO slope in the style - the default gradient applies", defaulted));
            return Py.Fmt("{} line(s): {}.", n, string.Join("; ", bits));
        }

        /// <summary>
        /// The count line when the workset filter is what hides the lines:
        /// <paramref name="homes"/> are the workset names of the lines the
        /// style finds on any workset (null = no workset).
        /// </summary>
        public static string WrongWorksetText(IEnumerable<string> homes, string ws)
        {
            var seen = new HashSet<string>();
            var names = new List<string>();
            foreach (string h in homes)
            {
                string nm = string.IsNullOrEmpty(h) ? "(none)" : h;     // name or "(none)"
                if (seen.Add(nm))
                    names.Add(nm);
            }
            names = Py.Sorted(names);
            return Py.Fmt("0 match - those lines sit on workset(s) {}, not '{}'.",
                          string.Join(", ", names.Select(h => Py.Fmt("'{}'", h))), ws);
        }

        /// <summary>The count line when no straight model line carries the chosen style.</summary>
        public static string WrongStyleText(string style)
        {
            return Py.Fmt("0 match - no straight model line carries the style '{}'.", style);
        }

        /// <summary>
        /// The per-line slopes from the line style names: {line_index: n}
        /// for the styled and defaulted lines, the indices of the 'Slope
        /// Custom' lines, and the styled / defaulted counts.
        /// </summary>
        public static (Dictionary<int, double> slopes, List<int> customIdx, int styled, int defaulted) StyleSlopes(
            IList<string> styleNames, double defaultSlope)
        {
            var slopes = new Dictionary<int, double>();
            var customIdx = new List<int>();
            int styled = 0, defaulted = 0;
            for (int i = 0; i < styleNames.Count; i++)
            {
                object got = LinesToPipes.ParseStyleSlope(styleNames[i]);
                if (got is string s && s == "custom")
                    customIdx.Add(i);
                else if (got != null)
                {
                    slopes[i] = (double)got;
                    styled += 1;
                }
                else
                {
                    slopes[i] = defaultSlope;
                    defaulted += 1;
                }
            }
            return (slopes, customIdx, styled, defaulted);
        }

        /// <summary>
        /// The preset for the custom-slope window: the slope remembered from
        /// an earlier build for each custom line, by the line's UniqueId.
        /// <paramref name="prevCustom"/> is the record's "custom_slopes".
        /// </summary>
        public static Dictionary<int, double> CustomPreset(IList<int> customIdx, Func<int, string> uidOf,
                                                           JObj prevCustom)
        {
            var preset = new Dictionary<int, double>();
            foreach (int i in customIdx)
            {
                string uid = uidOf(i);
                if (prevCustom != null && prevCustom.ContainsKey(uid))
                    preset[i] = Py.Float(prevCustom[uid]);
            }
            // a fresh IronPython dict filled in insertion order: the window copies it in that order
            return LinesToPipes.IpyOrdered(preset);
        }

        /// <summary>d.get(key, {}) or {} for a record entry that should be an object (anything else counts as empty).</summary>
        public static JObj RecordObj(JObj record, string key)
        {
            return record.GetObj(key) ?? new JObj();
        }

        /// <summary>d.get(key, []) or [] for a record entry that should be a list (anything else counts as empty).</summary>
        public static JArr RecordArr(JObj record, string key)
        {
            return record.GetArr(key) ?? new JArr();
        }

        /// <summary>
        /// Lines to Pipes' line_pipes: the earlier record's map, with every
        /// line that got pipes this run set to them (lines that got none keep
        /// their earlier entry).
        /// </summary>
        public static JObj MergeLinePipes(JObj prevLinePipes, IList<(string line, List<string> pieces)> built)
        {
            var linePipes = new JObj();
            foreach (var kv in prevLinePipes)
                linePipes[kv.Key] = kv.Value;
            foreach (var (line, pieces) in built)
            {
                if (pieces.Count > 0)
                    linePipes[line] = new JArr(pieces.Cast<object>());
            }
            return linePipes;
        }

        /// <summary>
        /// fitting_lines: the earlier map with each fitting placed this run
        /// set to the sorted distinct UniqueIds of the lines it joins.
        /// </summary>
        public static JObj MergeFittingLines(JObj prevFittingLines, IList<(string fitting, List<string> lineUids)> fittings)
        {
            var rec = new JObj();
            foreach (var kv in prevFittingLines)
                rec[kv.Key] = kv.Value;
            foreach (var (fitting, lineUids) in fittings)
                rec[fitting] = new JArr(Py.Sorted(lineUids.Distinct()).Cast<object>());
            return rec;
        }

        /// <summary>sorted(set(u for lst in line_pipes.values() for u in lst)).</summary>
        public static List<string> RecordUids(JObj linePipes)
        {
            var all = new HashSet<string>();
            foreach (var kv in linePipes)
            {
                if (kv.Value is JArr lst)
                    foreach (object u in lst)
                        if (u is string s) all.Add(s);
            }
            return Py.Sorted(all);
        }

        /// <summary>The build record both buttons save (lines_network.json).</summary>
        public static JObj MakeRecord(JObj linePipes, JObj fittingLines, string style, string workset, double diaMm,
                                      double invertM, double slopeDefault, string pipeType, bool autoType,
                                      string sysType, string segment, P2 pickMm, string prefix, bool useMarkers,
                                      JObj customSlopes, IList<string> uids, string when)
        {
            var rec = new JObj();
            rec["line_pipes"] = linePipes;
            rec["fitting_lines"] = fittingLines;
            rec["fitting_uids"] = new JArr(Py.Sorted(fittingLines.Keys).Cast<object>());
            rec["style"] = style;
            rec["workset"] = workset;
            rec["dia_mm"] = diaMm;
            rec["invert_m"] = invertM;
            rec["slope_default"] = slopeDefault;
            rec["pipe_type"] = pipeType;
            rec["auto_type"] = autoType;
            rec["sys_type"] = sysType;
            rec["segment"] = segment;
            rec["pick_mm"] = new JArr { pickMm.x, pickMm.y };
            rec["prefix"] = prefix;
            rec["use_markers"] = useMarkers;
            rec["custom_slopes"] = customSlopes;
            rec["element_uids"] = new JArr(uids.Cast<object>());
            rec["when"] = when;
            return rec;
        }
    }
}
