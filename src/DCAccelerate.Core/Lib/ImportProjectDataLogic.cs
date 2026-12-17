using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pure part of Project Data Transfer > Import Project Data
    /// (06_ProjectDataTransfer.panel/ImportProjectData.pushbutton/script.py):
    /// the dialog sections built from the file, the pre-flight report, which
    /// filters come in, the name-mapping rows and the messages.
    ///
    /// Names read from the file are taken as text (a damaged file's
    /// non-text name becomes its str(); a missing one stays null).
    /// </summary>
    public static class ImportProjectDataLogic
    {
        /// <summary>The reason a file with nothing but whitespace is refused.</summary>
        // pyMEP said "re-export with pyMEP v1.145.0 or newer": on screen that
        // would read as a DCAccelerate version that never existed.
        public const string EMPTY_FILE =
            "the file is EMPTY - its export failed before writing (re-export it with pyMEP)";

        /// <summary>A file name as text: null stays null, text stays itself, anything else is str()'d.</summary>
        public static string NameOf(object v)
        {
            if (v == null) return null;
            return v as string ?? Py.Str(v);
        }

        private static string OrQ(object v)
        {
            return Py.Truthy(v) ? NameOf(v) : "?";
        }

        /// <summary>"File: **path** (exported from Revit .. on .., pyMEP ..)".</summary>
        public static string FileLine(string path, JObj data)
        {
            return Py.Fmt("File: **{}** (exported from Revit {} on {}, pyMEP {})",
                          path, OrQ(data.Get("revit_version")), OrQ(data.Get("exported")),
                          OrQ(data.Get("pymep_version")));
        }

        /// <summary>data.get(key) or [] as the list of entries it holds (each must be a dict, as .get() needed).</summary>
        public static List<JObj> Entries(object value)
        {
            return VtSchema.Iter(VtSchema.OrEmpty(value)).Select(VtSchema.AsDict).ToList();
        }

        /// <summary>The dialog's info line.</summary>
        public static string DialogInfo(int templates, int filters, int levels, int fills, int lines, int styles)
        {
            return Py.Fmt("In the file: {} template(s), {} filter(s), {} level(s), {} " +
                          "fill pattern(s), {} line pattern(s), {} line style(s) - " +
                          "everything starts selected; refine with the Select " +
                          "buttons.", templates, filters, levels, fills, lines, styles);
        }

        /// <summary>The six dialog sections, built from the file's entries.</summary>
        public static List<ProjectDataUi.SectionDef> Sections(
            IList<JObj> templates, IList<JObj> filters, IList<JObj> levels,
            IList<JObj> fills, IList<JObj> lines, IList<JObj> styles)
        {
            return new List<ProjectDataUi.SectionDef>
            {
                new ProjectDataUi.SectionDef
                {
                    Key = "templates", Header = "View templates",
                    Items = templates.Select(t => (VtSchema.FamilyLabel(t.Get("view_family")),
                                                   OrQ(t.Get("name")), (object)t)).ToList(),
                    Hint = "The picker filters by view family.",
                    PickTitle = "Select view templates - the dropdown filters by view family",
                },
                new ProjectDataUi.SectionDef
                {
                    Key = "filters", Header = "Filters",
                    Items = filters.Select(f => ((string)null, OrQ(f.Get("name")), (object)f)).ToList(),
                    Hint = "Filters used by the picked templates come in with them automatically.",
                },
                new ProjectDataUi.SectionDef
                {
                    Key = "levels", Header = "Levels",
                    Items = levels.Select(l => ((string)null,
                                                ExportProjectDataLogic.LevelLabel(
                                                    OrQ(l.Get("name")),
                                                    Py.Float(Py.Truthy(l.Get("elevation_ft")) ? l.Get("elevation_ft") : 0.0)),
                                                (object)l)).ToList(),
                    Hint = "With update chosen, an existing level MOVES to the " +
                           "file's elevation - everything hosted on it moves too.",
                },
                new ProjectDataUi.SectionDef
                {
                    Key = "fill_patterns", Header = "Fill patterns",
                    Items = fills.Select(f => (Py.Truthy(f.Get("target")) ? NameOf(f.Get("target")) : "Drafting",
                                               Py.Fmt("{} ({})", OrQ(f.Get("name")), OrQ(f.Get("target"))),
                                               (object)f)).ToList(),
                    Hint = null,
                },
                new ProjectDataUi.SectionDef
                {
                    Key = "line_patterns", Header = "Line patterns",
                    Items = lines.Select(l => ((string)null, OrQ(l.Get("name")), (object)l)).ToList(),
                    Hint = null,
                },
                new ProjectDataUi.SectionDef
                {
                    Key = "line_styles", Header = "Line styles",
                    Items = styles.Select(s => ((string)null, OrQ(s.Get("name")), (object)s)).ToList(),
                    Hint = "Lines subcategories: projection weight, color and line pattern by name.",
                },
            };
        }

        // =================================================================
        // pre-flight report
        // =================================================================

        /// <summary>The "What this transfer still needs" table and the "Also flagged" list, as log lines.</summary>
        public static List<string> PreflightLines(IList<JObj> needs, IList<(string kind, string item, string reason)> issues)
        {
            var lines = new List<string>();
            if (needs.Count > 0)
            {
                lines.Add(Py.Fmt("#### What this transfer still needs ({})", needs.Count));
                lines.Add("| needed | kind | needed by | how to get it |");
                lines.Add("|---|---|---|---|");
                foreach (JObj n in needs)
                {
                    var deps = ((IEnumerable<object>)n["needed_by"]).Select(Py.Str).ToList();
                    string shown = string.Join(", ", Py.Slice(deps, null, 6));
                    if (deps.Count > 6)
                        shown += Py.Fmt(" ... +{} more", deps.Count - 6);
                    lines.Add(Py.Fmt("| **{}** | {} | {} | {} |", n["name"], n["kind"], shown, n["get"]));
                }
            }
            if (issues.Count > 0)
            {
                lines.Add("#### Also flagged");
                foreach (var (kind, item, reason) in issues)
                    lines.Add(Py.Fmt("- {} '{}': {}", kind, item, reason));
            }
            return lines;
        }

        /// <summary>The dialog's notices: one per need, then one per issue.</summary>
        public static List<string> Notices(IList<JObj> needs, IList<(string kind, string item, string reason)> issues)
        {
            var notices = needs.Select(n => Py.Fmt("{} '{}' - {} item(s) need it",
                                                   n["kind"], n["name"], ((IEnumerable<object>)n["needed_by"]).Count()))
                               .ToList();
            notices.AddRange(issues.Select(i => Py.Fmt("{} '{}': {}", i.kind, i.item, i.reason)));
            return notices;
        }

        // =================================================================
        // which filters come in
        // =================================================================

        /// <summary>
        /// A dict keyed by file names (None included), in insertion order -
        /// the script's want_filters.
        /// </summary>
        public sealed class NameTable
        {
            private readonly List<KeyValuePair<string, JObj>> _items = new List<KeyValuePair<string, JObj>>();

            private int IndexOf(string name)
            {
                for (int i = 0; i < _items.Count; i++)
                    if (string.Equals(_items[i].Key, name, StringComparison.Ordinal)) return i;
                return -1;
            }

            public bool Contains(string name) { return IndexOf(name) >= 0; }

            public JObj this[string name]
            {
                get
                {
                    int i = IndexOf(name);
                    if (i < 0) throw new KeyNotFoundException(Py.Repr(name));
                    return _items[i].Value;
                }
                set
                {
                    int i = IndexOf(name);
                    if (i < 0) _items.Add(new KeyValuePair<string, JObj>(name, value));
                    else _items[i] = new KeyValuePair<string, JObj>(name, value);
                }
            }

            public void Remove(string name)
            {
                int i = IndexOf(name);
                if (i >= 0) _items.RemoveAt(i);
            }

            public int Count { get { return _items.Count; } }

            /// <summary>sorted(table): the names, None first, then ordinal.</summary>
            public List<string> SortedNames()
            {
                return Py.Sorted(_items.Select(kv => kv.Key));
            }
        }

        /// <summary>
        /// The picked filters, plus every filter a picked template references
        /// that the file holds (they must exist before the template attaches
        /// them).
        /// </summary>
        public static NameTable WantFilters(IEnumerable<JObj> fileFilters, IEnumerable<object> pickedFilters,
                                            IEnumerable<object> pickedTemplates)
        {
            var byName = new NameTable();
            foreach (JObj f in fileFilters)
                byName[NameOf(f.Get("name"))] = f;
            var want = new NameTable();
            foreach (object fo in pickedFilters)
            {
                JObj f = (JObj)fo;
                want[NameOf(f.Get("name"))] = f;
            }
            foreach (object to in pickedTemplates)
            {
                foreach (object fn in VtSchema.FiltersUsedBy((JObj)to))
                {
                    string fname = NameOf(fn);
                    if (byName.Contains(fname) && !want.Contains(fname))
                        want[fname] = byName[fname];
                }
            }
            return want;
        }

        // =================================================================
        // name mapping
        // =================================================================

        /// <summary>
        /// Every picked file name WITHOUT an exact match in this model gets a
        /// row (kind, header, file name, sorted model names): levels,
        /// filters, fill patterns, line patterns, then the templates' phase
        /// filters (each once).
        /// </summary>
        public static List<(string kind, string header, string name, List<string> candidates)> MapRows(
            IEnumerable<object> pickedLevels, NameTable wantFilters, IEnumerable<object> pickedFills,
            IEnumerable<object> pickedLinePatterns, IEnumerable<object> pickedTemplates,
            ICollection<string> modelLevels, ICollection<string> modelFilters, ICollection<string> modelPhase,
            ICollection<string> modelLinePats, ICollection<string> modelFills)
        {
            var rows = new List<(string kind, string header, string name, List<string> candidates)>();
            foreach (object o in pickedLevels)
            {
                object nm = ((JObj)o).Get("name");
                if (Py.Truthy(nm) && !modelLevels.Contains(NameOf(nm)))
                    rows.Add(("levels", "Levels", NameOf(nm), Py.Sorted(modelLevels)));
            }
            foreach (string fname in wantFilters.SortedNames())
            {
                if (fname == null || !modelFilters.Contains(fname))
                    rows.Add(("filters", "Filters", fname, Py.Sorted(modelFilters)));
            }
            foreach (object o in pickedFills)
            {
                object nm = ((JObj)o).Get("name");
                if (Py.Truthy(nm) && !modelFills.Contains(NameOf(nm)))
                    rows.Add(("fill_patterns", "Fill patterns", NameOf(nm), Py.Sorted(modelFills)));
            }
            foreach (object o in pickedLinePatterns)
            {
                object nm = ((JObj)o).Get("name");
                if (Py.Truthy(nm) && !modelLinePats.Contains(NameOf(nm)))
                    rows.Add(("line_patterns", "Line patterns", NameOf(nm), Py.Sorted(modelLinePats)));
            }
            var pfSeen = new HashSet<string>(StringComparer.Ordinal);
            foreach (object o in pickedTemplates)
            {
                object nm = ((JObj)o).Get("phase_filter");
                if (!Py.Truthy(nm)) continue;
                string s = NameOf(nm);
                if (!modelPhase.Contains(s) && !pfSeen.Contains(s))
                {
                    pfSeen.Add(s);
                    rows.Add(("phase_filters", "Phase filters", s, Py.Sorted(modelPhase)));
                }
            }
            return rows;
        }

        /// <summary>"- map kind 'src' -> 'dst'" for every redirected name, kinds and names sorted.</summary>
        public static List<string> MappingLines(JObj mapping)
        {
            var lines = new List<string>();
            foreach (string kind in Py.Sorted(mapping.Keys))
            {
                var inner = mapping[kind] as IDictionary<string, object>;
                if (inner == null) continue;
                foreach (var kv in Py.Sorted(inner, kv => Tuple.Create(kv.Key, Py.Str(kv.Value))))
                    lines.Add(Py.Fmt("- map {} '{}' -> '{}'", kind, kv.Key, kv.Value));
            }
            return lines;
        }

        /// <summary>
        /// Filters mapped onto model filters are NOT imported - references
        /// redirect instead: their "mapped" result rows, each taken out of
        /// wantFilters.
        /// </summary>
        public static List<JObj> TakeMappedFilters(NameTable wantFilters, IDictionary<string, object> mapping)
        {
            var results = new List<JObj>();
            foreach (string fname in wantFilters.SortedNames())
            {
                string to = VtDeserialize.MapName(mapping, "filters", fname);
                if (to != fname)
                {
                    results.Add(new JObj
                    {
                        { "item", fname }, { "kind", "filter" }, { "status", "mapped" },
                        { "reason", Py.Fmt("references redirect to '{}'", VtDeserialize.MapName(mapping, "filters", fname)) },
                    });
                    wantFilters.Remove(fname);
                }
            }
            return results;
        }

        /// <summary>The closing message.</summary>
        public static string FinishMessage(IEnumerable<JObj> results)
        {
            return "Import finished:\n" +
                   string.Join("\n", ExportProjectDataLogic.Counts(results)
                                         .Select(kv => Py.Fmt("  {}: {}", kv.status, kv.count))) +
                   "\n\nDetails are in the pyMEP report.";
        }
    }
}
