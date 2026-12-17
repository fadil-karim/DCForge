using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Project Data Transfer - the sectioned dialog both buttons share
    /// (port of lib/pymep_project_data_ui.py), pure half: the data the
    /// dialogs work on and every text / list rule they apply. The windows
    /// themselves are DCAccelerate.UI.ProjectDataWindow, PickListWindow and
    /// MapListWindow; the "keep it in front" helper is in
    /// ProjectDataUi.Revit.cs.
    ///
    /// An item is (group, label, payload): group null = a flat list.
    /// </summary>
    public static partial class ProjectDataUi
    {
        /// <summary>PickListWindow.ALL - the group combo's first entry.</summary>
        public const string ALL = "(all groups)";

        /// <summary>The mapping window's "keep the file's own copy" choice.</summary>
        public const string AS_IS = "(import as is)";

        // =================================================================
        // the data the dialogs take and give back
        // =================================================================

        /// <summary>
        /// One section of the dialog: {"key", "header", "items", "hint",
        /// "pick_title"} in the Python.
        /// </summary>
        public sealed class SectionDef
        {
            public string Key;
            public string Header;
            public List<(string group, string label, object payload)> Items =
                new List<(string group, string label, object payload)>();
            /// <summary>null = no hint line.</summary>
            public string Hint;
            /// <summary>null = "Select &lt;header lower-cased&gt;".</summary>
            public string PickTitle;
        }

        /// <summary>
        /// auto_link: ties the 'to' section's pick to what the picked 'from'
        /// items reference. refs: {from_label: [to_labels]}.
        /// </summary>
        public sealed class AutoLink
        {
            public string From;
            public string To;
            public Dictionary<string, List<string>> Refs = new Dictionary<string, List<string>>();
            /// <summary>null = "Automatically include referenced items".</summary>
            public string Text;
        }

        /// <summary>One section of the dialog's result: {"on": bool, "picked": [payloads]}.</summary>
        public sealed class SectionResult
        {
            public bool On;
            public List<object> Picked = new List<object>();
        }

        /// <summary>
        /// ProjectDataWindow.result: {"sections": {key: {...}}, "auto": bool,
        /// "clash": "update" | "skip"}.
        /// </summary>
        public sealed class DialogResult
        {
            public Dictionary<string, SectionResult> Sections = new Dictionary<string, SectionResult>();
            public bool Auto;
            public string Clash = "update";

            /// <summary>
            /// The scripts' _picked(key): the picked payloads of a section
            /// that is on, else nothing.
            /// </summary>
            public List<object> Picked(string key)
            {
                SectionResult d;
                if (Sections == null || key == null || !Sections.TryGetValue(key, out d) || d == null)
                    return new List<object>();
                // d.get("picked") or [] if d.get("on") else []
                return d.On && d.Picked != null ? d.Picked : new List<object>();
            }

            /// <summary>bool((sec.get(key) or {}).get("on")).</summary>
            public bool IsOn(string key)
            {
                SectionResult d;
                return Sections != null && key != null && Sections.TryGetValue(key, out d) && d != null && d.On;
            }
        }

        // =================================================================
        // PickListWindow
        // =================================================================

        /// <summary>The ticks the picker opens with: checked_labels, or every item when null.</summary>
        public static List<bool> InitialTicks(IList<(string group, string label, object payload)> items,
                                              IEnumerable<string> checkedLabels)
        {
            var checkedSet = new HashSet<string>(StringComparer.Ordinal);
            bool hasNull = false;
            foreach (string l in checkedLabels ?? items.Select(i => i.label))
            {
                if (l == null) hasNull = true;
                else checkedSet.Add(l);
            }
            return items.Select(i => i.label == null ? hasNull : checkedSet.Contains(i.label)).ToList();
        }

        /// <summary>The distinct non-empty groups, sorted.</summary>
        public static List<string> Groups(IList<(string group, string label, object payload)> items)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var groups = new List<string>();
            foreach (var i in items)
                if (!string.IsNullOrEmpty(i.group) && seen.Add(i.group)) groups.Add(i.group);
            return Py.Sorted(groups);
        }

        /// <summary>The group combo's entries: "(all groups) (n)" then "group (n)" per group.</summary>
        public static List<string> GroupEntries(IList<(string group, string label, object payload)> items)
        {
            var entries = new List<string> { Py.Fmt("{} ({})", ALL, items.Count) };
            foreach (string g in Groups(items))
            {
                int n = items.Count(i => i.group == g);
                entries.Add(Py.Fmt("{} ({})", g, n));
            }
            return entries;
        }

        /// <summary>The group a combo entry stands for: label.rsplit(" (", 1)[0].</summary>
        public static string GroupOfEntry(string entry)
        {
            return Py.RSplit(entry, " (", 1)[0];
        }

        /// <summary>
        /// The indexes of the items shown for a group (null = all) and the
        /// search box text (case-insensitive substring of the label).
        /// </summary>
        public static List<int> VisibleIndexes(IList<(string group, string label, object payload)> items,
                                               string group, string searchText)
        {
            string needle = Py.Strip(searchText ?? "").ToLowerInvariant();
            var res = new List<int>();
            for (int i = 0; i < items.Count; i++)
            {
                var (g, label, _) = items[i];
                if (group != null && g != group) continue;
                if (needle.Length > 0 && !Py.In(needle, (label ?? "").ToLowerInvariant())) continue;
                res.Add(i);
            }
            return res;
        }

        /// <summary>"n of m ticked".</summary>
        public static string TickedText(IList<bool> state)
        {
            return Py.Fmt("{} of {} ticked", state.Count(s => s), state.Count);
        }

        // =================================================================
        // MapListWindow (MappingWindow)
        // =================================================================

        /// <summary>"n of m redirected".</summary>
        public static string RedirectedText(int n, int total)
        {
            return Py.Fmt("{} of {} redirected", n, total);
        }

        /// <summary>Whether a mapping row shows for the search text (case-insensitive substring).</summary>
        public static bool MapRowVisible(string name, string searchText)
        {
            string needle = Py.Strip(searchText ?? "").ToLowerInvariant();
            return needle.Length == 0 || Py.In(needle, (name ?? "").ToLowerInvariant());
        }

        // =================================================================
        // ProjectDataWindow
        // =================================================================

        /// <summary>The picker title a section without its own: "Select &lt;header lower-cased&gt;".</summary>
        public static string DefaultPickTitle(string header)
        {
            return Py.Fmt("Select {}", (header ?? "").ToLowerInvariant());
        }

        /// <summary>The order the picker lists a section in: by (group or "", label).</summary>
        public static List<(string group, string label, object payload)> PickOrder(
            IEnumerable<(string group, string label, object payload)> items)
        {
            return Py.Sorted(items, i => Tuple.Create(i.group ?? "", i.label));
        }

        /// <summary>
        /// Auto tick ON: the 'to' section's pick becomes EXACTLY the items
        /// the picked 'from' items reference (0 picked = 0, never 'all').
        /// </summary>
        public static List<(string group, string label, object payload)> AutoPick(
            IEnumerable<(string group, string label, object payload)> srcPicked,
            IDictionary<string, List<string>> refs,
            IEnumerable<(string group, string label, object payload)> dstItems)
        {
            var needed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (_, label, _) in srcPicked ?? Enumerable.Empty<(string, string, object)>())
            {
                List<string> names;
                if (refs == null || label == null || !refs.TryGetValue(label, out names) || names == null) continue;
                foreach (string name in names)
                    if (name != null) needed.Add(name);
            }
            return dstItems.Where(item => item.label != null && needed.Contains(item.label)).ToList();
        }

        /// <summary>The live count next to a section's Select button.</summary>
        public static string CountLabel(int picked, int total, bool isAuto)
        {
            if (isAuto) return Py.Fmt("{} used by the picked templates (auto)", picked);
            if (total == 0) return "none available";
            if (picked == total) return Py.Fmt("all {} selected", total);
            return Py.Fmt("{} of {} selected", picked, total);
        }

        /// <summary>The notices box header: "header (n)".</summary>
        public static string NoticesHeader(string header, int count)
        {
            return Py.Fmt("{} ({})", header, count);
        }

        /// <summary>
        /// The notice lines the box shows (the first 15, bulleted) and the
        /// "... and n more" line (null when everything fits).
        /// </summary>
        public static (List<string> lines, string more) NoticeLines(IList<string> notices)
        {
            var shown = Py.Slice(notices.ToList(), null, 15);
            var lines = shown.Select(l => Py.Fmt("\u2022 {}", l)).ToList();
            string more = null;
            if (notices.Count > shown.Count)
                more = Py.Fmt("... and {} more - the full list is in the pyMEP report.", notices.Count - shown.Count);
            return (lines, more);
        }

        /// <summary>The message under the sections when Go finds nothing ticked.</summary>
        public const string NOTHING_TICKED = "Tick at least one section - nothing is chosen to transfer.";
    }
}
