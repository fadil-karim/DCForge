using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pure parts of the Sheet Setup button script
    /// (04_Chambers.panel/03_SheetSetup.pushbutton/script.py): the mm field
    /// parser, the sheet label, the tick-list rows, the options the Sheets
    /// Full Pipeline hands in and the settings the run remembers. The Revit
    /// half is <c>DCAccelerate.Commands.SheetSetupCommand</c>.
    /// </summary>
    public static class SheetSetupLogic
    {
        public const double MM_PER_FOOT = 304.8;

        /// <summary>
        /// What the dialog (or the pipeline) decides - the script's opt dict:
        /// keys, scale, gap, left, top, label, plan_template,
        /// section_template, viewport_type.
        /// </summary>
        public sealed class Options
        {
            public List<string> Keys { get; set; }
            public long Scale { get; set; }
            public double Gap { get; set; }
            public double Left { get; set; }
            public double Top { get; set; }
            public double Label { get; set; }
            public string PlanTemplate { get; set; }
            public string SectionTemplate { get; set; }
            public string ViewportType { get; set; }

            public Options()
            {
                Keys = new List<string>();
                PlanTemplate = "";
                SectionTemplate = "";
                ViewportType = "";
            }
        }

        /// <summary>One entry of the chamber tick list: its key, its label and how many of its views are free.</summary>
        public sealed class Row
        {
            public string Key { get; set; }
            public string Label { get; set; }
            public int Free { get; set; }
        }

        /// <summary>_mm0(text): a non-negative mm field ('12', '12.5', '12,5', '12 mm'), or null.</summary>
        public static double? Mm0(string text)
        {
            if (text == null) return null;
            string s = Py.Strip(text).ToLowerInvariant().Replace(",", ".");
            if (Py.EndsWith(s, "mm")) s = Py.Strip(Py.Slice(s, null, -2));
            if (s.Length == 0) return null;
            double v;
            if (!Py.TryFloat(s, out v)) return null;
            // v != v (nan), v - v != 0 (inf), negative
            if (double.IsNaN(v) || double.IsInfinity(v) || v < 0) return null;
            return v;
        }

        /// <summary>
        /// _sheet_label(sh): "number - name" with the dashes and spaces
        /// trimmed off both ends; <paramref name="name"/> is the _name(sh)
        /// text ("?" when the sheet has none).
        /// </summary>
        public static string SheetLabel(string number, string name)
        {
            return Py.Strip(Py.Fmt("{0} - {1}", number ?? "", name), " -");
        }

        /// <summary>
        /// The tick-list row of one chamber: its group label, plus "- all on
        /// sheet ..." when every view is placed already or "- n already on a
        /// sheet" when some are. <paramref name="sheetOf"/> gives the sheet
        /// number a view name sits on ("" when unplaced).
        /// </summary>
        public static Row BuildRow(string key, SheetSetup.ViewGroup group, Func<string, string> sheetOf)
        {
            List<string> names = SheetSetup.OrderedViews(group);
            var placed = new List<(string name, string sheet)>();
            foreach (string n in names)
                if (Py.Truthy(sheetOf(n))) placed.Add((n, sheetOf(n)));
            string label = SheetSetup.GroupLabel(key, group);
            int free = names.Count - placed.Count;
            if (placed.Count > 0 && free == 0)
            {
                List<string> sheets = Py.Sorted(placed.Select(p => p.sheet).Distinct());
                label += Py.Fmt("   - all on sheet {0}", string.Join(", ", sheets));
            }
            else if (placed.Count > 0)
            {
                label += Py.Fmt("   - {0} already on a sheet", placed.Count);
            }
            return new Row { Key = key, Label = label, Free = free };
        }

        /// <summary>
        /// The scale a pipeline hands in. pyMEP passes the int that
        /// parse_scale returned; any other whole number is taken as it
        /// stands.
        /// </summary>
        public static long ScaleValue(object scale)
        {
            if (scale is long) return (long)scale;
            if (scale is int) return (int)scale;
            if (scale is short) return (short)scale;
            if (scale is byte) return (byte)scale;
            if (scale is double)
            {
                double d = (double)scale;
                // the Python would hand a float on to View.Scale; only a whole one can be a scale here
                if (d == Math.Floor(d) && d >= long.MinValue && d <= long.MaxValue) return (long)d;
            }
            throw new ValueError(Py.Fmt("scale must be a whole number, not {0}", Py.Repr(scale)));
        }

        /// <summary>
        /// The headless (Sheets Full Pipeline) options: the chambers the
        /// pipeline asked for that have views, the pipeline's scale (or the
        /// remembered one when it gave none) and every other value as
        /// remembered. Also returns the asked-for chambers that have no
        /// view (the script's _missing).
        /// </summary>
        public static (Options opt, List<string> missing) HeadlessOptions(
            JObj remembered, IEnumerable<string> keys, object scale, ICollection<string> groupKeys)
        {
            List<string> asked = (keys ?? Enumerable.Empty<string>()).ToList();
            var opt = new Options
            {
                Keys = asked.Where(k => groupKeys.Contains(k)).ToList(),
                Scale = ScaleValue(Py.Truthy(scale) ? scale : remembered["scale"]),
                Gap = Py.Float(remembered["gap"]),
                Left = Py.Float(remembered["left"]),
                Top = Py.Float(remembered["top"]),
                Label = Py.Float(remembered["label"]),
                PlanTemplate = Py.Str(remembered["plan_template"]),
                SectionTemplate = Py.Str(remembered["section_template"]),
                ViewportType = Py.Str(remembered["viewport_type"]),
            };
            List<string> missing = asked.Where(k => !groupKeys.Contains(k)).ToList();
            return (opt, missing);
        }

        /// <summary>
        /// "Sheet X: none of the chambers A, B has a plan or section view
        /// yet - nothing to place." (headless, nothing found).
        /// </summary>
        public static string NothingToPlaceMessage(string sheetLabel, IEnumerable<string> keys)
        {
            return Py.Fmt("Sheet {0}: none of the chambers {1} has a plan or section view yet - nothing to place.",
                          sheetLabel, string.Join(", ", keys ?? Enumerable.Empty<string>()));
        }

        /// <summary>Remember the run's values in the settings (the eight sheet_setup_* keys).</summary>
        public static void StoreOptions(JObj settings, Options opt)
        {
            settings[SheetSetup.SETTINGS_SHEET_SCALE] = opt.Scale;
            settings[SheetSetup.SETTINGS_SHEET_GAP] = opt.Gap;
            settings[SheetSetup.SETTINGS_SHEET_LEFT] = opt.Left;
            settings[SheetSetup.SETTINGS_SHEET_TOP] = opt.Top;
            settings[SheetSetup.SETTINGS_SHEET_LABEL] = opt.Label;
            settings[SheetSetup.SETTINGS_SHEET_PLAN_TEMPLATE] = opt.PlanTemplate;
            settings[SheetSetup.SETTINGS_SHEET_SECTION_TEMPLATE] = opt.SectionTemplate;
            settings[SheetSetup.SETTINGS_SHEET_VIEWPORT_TYPE] = opt.ViewportType;
        }

        /// <summary>The report's three header lines (after "### Chamber sheet setup").</summary>
        public static List<string> ReportHeader(string sheetLabel, Options opt, int placedTotal, int skippedTotal,
                                                int templated, double sheetW, double sheetH)
        {
            return new List<string>
            {
                Py.Fmt("**Sheet:** {0}  |  **Scale:** {1}  |  **Chambers:** {2}  |  **Views placed:** {3}  |  **Skipped:** {4}",
                       sheetLabel, SheetSetup.ScaleText(opt.Scale), opt.Keys.Count, placedTotal, skippedTotal),
                Py.Fmt("**Gap:** {0:g} mm  |  **Left / top margin:** {1:g} / {2:g} mm  |  **Title room:** {3:g} mm  |  **Sheet:** {4:.0f} x {5:.0f} mm",
                       opt.Gap, opt.Left, opt.Top, opt.Label, sheetW * MM_PER_FOOT, sheetH * MM_PER_FOOT),
                Py.Fmt("**Plan template:** {0}  |  **Section template:** {1}  |  **Templates applied:** {2}  |  **Viewport type:** {3}",
                       Py.Truthy(opt.PlanTemplate) ? opt.PlanTemplate : "(left as is)",
                       Py.Truthy(opt.SectionTemplate) ? opt.SectionTemplate : "(left as is)", templated,
                       Py.Truthy(opt.ViewportType) ? opt.ViewportType : "(Revit default)"),
            };
        }

        /// <summary>The "placed at x, y mm" note of a moved viewport (centre in feet from the sheet's corner).</summary>
        public static string PlacedNote(double cx, double cy)
        {
            return Py.Fmt("placed at {0:.0f}, {1:.0f} mm", cx * MM_PER_FOOT, cy * MM_PER_FOOT);
        }
    }
}
