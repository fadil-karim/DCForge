using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Chamber Sheet Setup helpers (port of lib/pymep_sheet_setup.py) - PURE
    /// (no Revit or WPF) so the test suite covers them: which views belong to
    /// which chamber Mark, the scale field parser, the remembered settings
    /// and the row layout that puts a chamber's plan and sections in a line
    /// on the sheet.
    ///
    /// Naming contract: a chamber is known by its whole Mark ("LV1/Z1" - LV
    /// numbers repeat across zones, so the zone part is identity). A view
    /// belongs to the chamber whose Mark its name carries as a whole token:
    /// "LV1/Z1", "LV1/Z1 SIDE A" and "Plan LV1/Z1" are LV1/Z1's, while
    /// "LV1/Z10" is not. When more than one Mark fits a name the longest
    /// wins, so a bare "LV1" never swallows "LV1/Z1". On the sheet the plan
    /// view(s) go first, then the sections by their SIDE letter.
    /// </summary>
    public static class SheetSetup
    {
        public const string SETTINGS_SHEET_SCALE = "sheet_setup_scale";
        public const string SETTINGS_SHEET_GAP = "sheet_setup_gap_mm";
        public const string SETTINGS_SHEET_LEFT = "sheet_setup_left_mm";
        public const string SETTINGS_SHEET_TOP = "sheet_setup_top_mm";
        public const string SETTINGS_SHEET_LABEL = "sheet_setup_label_mm";
        public const string SETTINGS_SHEET_PLAN_TEMPLATE = "sheet_setup_plan_template";
        public const string SETTINGS_SHEET_SECTION_TEMPLATE = "sheet_setup_section_template";
        public const string SETTINGS_SHEET_VIEWPORT_TYPE = "sheet_setup_viewport_type";

        public const string LEAVE_TEMPLATE = "(leave as is)";
        public const string DEFAULT_VIEWPORT = "(Revit default)";

        public const int DEFAULT_SCALE = 20;
        public const double DEFAULT_GAP_MM = 15.0;
        public const double DEFAULT_LEFT_MM = 20.0;
        public const double DEFAULT_TOP_MM = 20.0;
        public const double DEFAULT_LABEL_MM = 12.0;
        public static readonly int[] SCALE_CHOICES = { 10, 20, 25, 50, 100, 200 };

        public static readonly Regex SIDE_RE = new Regex(@"SIDE\s*(?<letter>[A-Z])(?:_\d+)?\s*$");

        /// <summary>
        /// One chamber's views, as <see cref="GroupChamberViews"/> hands them
        /// out: the Python dict {"plans": [plan names...], "sections":
        /// [(letter, name)...]}.
        /// </summary>
        public sealed class ViewGroup
        {
            public List<string> Plans { get; set; }
            public List<(string letter, string name)> Sections { get; set; }

            public ViewGroup()
            {
                Plans = new List<string>();
                Sections = new List<(string letter, string name)>();
            }
        }

        /// <summary>
        /// 'A' for a section name ending in 'SIDE A' (a '_2' clash suffix is
        /// tolerated), else null.
        /// </summary>
        public static string SideLetter(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            Match m = SIDE_RE.Match(Py.Strip(name));
            return m.Success ? m.Groups["letter"].Value : null;
        }

        /// <summary>
        /// The chamber key a 'SIDE' section name carries: 'LV1/Z1 SIDE A'
        /// gives 'LV1/Z1', 'LV1/SIDE A' gives 'LV1'. null when the name has no
        /// SIDE letter (or nothing before it).
        /// </summary>
        public static string KeyFromSectionName(string name)
        {
            if (string.IsNullOrEmpty(name) || SideLetter(name) == null) return null;
            string stem = Py.Strip(Py.RStrip(SIDE_RE.Replace(Py.Strip(name), ""), " /_-"));
            string key = ChamberSections.ChamberKey(stem);
            return key.Length > 0 ? key : null;
        }

        private static bool IsWordChar(char ch)
        {
            return char.IsLetterOrDigit(ch);
        }

        /// <summary>
        /// True when <paramref name="key"/> appears in <paramref name="name"/>
        /// as a whole token: the characters either side (if any) are not
        /// letters or digits. Case-insensitive.
        /// </summary>
        public static bool HasKey(string name, string key)
        {
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(key)) return false;
            string hay = name.ToLowerInvariant();
            string needle = key.ToLowerInvariant();
            int start = 0;
            while (true)
            {
                int i = Py.Find(hay, needle, start);
                if (i < 0) return false;
                bool beforeOk = i == 0 || !IsWordChar(hay[i - 1]);
                int j = i + needle.Length;
                bool afterOk = j >= hay.Length || !IsWordChar(hay[j]);
                if (beforeOk && afterOk) return true;
                start = i + 1;
            }
        }

        /// <summary>
        /// The key (chamber Mark) a view name belongs to: the LONGEST key that
        /// appears in the name as a whole token, or null.
        /// </summary>
        public static string BestKey(string name, IEnumerable<string> keys)
        {
            string best = null;
            foreach (string key in keys)
                if (HasKey(name, key) && (best == null || key.Length > best.Length)) best = key;
            return best;
        }

        /// <summary>
        /// views: (name, kind) pairs with kind 'plan' or 'section'. Chamber
        /// keys are the model's chamber Marks plus the stem of every 'SIDE'
        /// section name. Returns
        ///     {key: {"plans": [plan names...], "sections": [(letter, name)...]}}
        /// for the keys that own at least one view. Each view goes to the
        /// longest key its name carries as a whole token, so plain project
        /// plans ('Level 1') stay out and 'LV1' never takes 'LV1/Z1' views.
        /// </summary>
        public static Dictionary<string, ViewGroup> GroupChamberViews(
            IEnumerable<(string name, string kind)> views, IEnumerable<string> knownMarks = null)
        {
            // the Python keeps the keys in a set; here they stay in the order they
            // were found (it only matters for two keys of the same length in one name)
            var keys = new List<string>();
            var keySet = new HashSet<string>(StringComparer.Ordinal);
            if (knownMarks != null)
            {
                foreach (string m in knownMarks)
                {
                    string k = ChamberSections.ChamberKey(m);
                    if (k.Length > 0 && keySet.Add(k)) keys.Add(k);
                }
            }
            var names = new List<(string name, string kind)>();
            foreach (var view in views)
            {
                if (string.IsNullOrEmpty(view.name)) continue;
                string name = Py.Strip(view.name);
                names.Add((name, view.kind));
                if (view.kind == "section")
                {
                    string k = KeyFromSectionName(name);
                    if (!string.IsNullOrEmpty(k) && keySet.Add(k)) keys.Add(k);
                }
            }
            var groups = new Dictionary<string, ViewGroup>(StringComparer.Ordinal);
            foreach (var view in names)
            {
                if (view.kind == "section" && SideLetter(view.name) == null) continue;
                string key = BestKey(view.name, keys);
                if (key == null) continue;
                ViewGroup g;
                if (!groups.TryGetValue(key, out g))
                {
                    g = new ViewGroup();
                    groups[key] = g;
                }
                if (view.kind == "plan") g.Plans.Add(view.name);
                else g.Sections.Add((SideLetter(view.name), view.name));
            }
            foreach (ViewGroup g in groups.Values)
            {
                Py.Sort(g.Plans, n => n.ToLowerInvariant());
                Py.Sort(g.Sections, t => (t.letter, t.name.ToLowerInvariant()));
            }
            return groups;
        }

        /// <summary>The names in sheet order: plan(s) first, then the sections by letter.</summary>
        public static List<string> OrderedViews(ViewGroup group)
        {
            var res = new List<string>(group.Plans ?? new List<string>());
            if (group.Sections != null)
                foreach (var section in group.Sections) res.Add(section.name);
            return res;
        }

        /// <summary>'LV1   (plan LV1/Z1 + 3 sections)' for the tick list.</summary>
        public static string GroupLabel(string key, ViewGroup group)
        {
            List<string> plans = group.Plans ?? new List<string>();
            int n = group.Sections == null ? 0 : group.Sections.Count;
            string head;
            if (plans.Count == 1) head = Py.Fmt("plan {0}", plans[0]);
            else if (plans.Count > 0) head = Py.Fmt("{0} plans", plans.Count);
            else head = "no plan";
            return Py.Fmt("{0}   ({1} + {2} section{3})", key, head, n, n == 1 ? "" : "s");
        }

        /// <summary>
        /// '1:20', '1 : 20', '1/20' or '20' -> 20. null unless a positive whole
        /// number comes out of it.
        /// </summary>
        public static long? ParseScale(string text)
        {
            if (text == null) return null;
            string s = Py.Strip(text).Replace(" ", "");
            if (s.Length == 0) return null;
            foreach (string sep in new[] { ":", "/" })
            {
                if (Py.In(sep, s))
                {
                    string[] parts = Py.Partition(s, sep);
                    if (parts[0] != "1" && parts[0] != "") return null;
                    s = parts[2];
                    break;
                }
            }
            if (!Py.IsDigit(s)) return null;
            long n;
            // a number too long for 64 bits is refused (Python has no such limit)
            if (!Py.TryInt(s, out n)) return null;
            if (n <= 0) return null;
            return n;
        }

        /// <summary>20 -> '1:20'.</summary>
        public static string ScaleText(object n)
        {
            return Py.Fmt("1:{0}", ChamberSections.PyInt(n));
        }

        // _num(value, default): None-safe float; nan, inf and negative give the default (0 is fine)
        private static double Num(object value, double dflt)
        {
            if (value == null) return dflt;
            double v;
            if (!Py.TryFloat(value, out v)) return dflt;
            if (double.IsNaN(v) || double.IsInfinity(v) || v < 0) return dflt;
            return v;
        }

        /// <summary>
        /// The dialog's remembered values: scale (long), gap / left / top /
        /// label (mm doubles), plan_template / section_template /
        /// viewport_type (names, "" for none). Missing or broken entries fall
        /// back to defaults.
        /// </summary>
        public static JObj SheetSettings(JObj settings)
        {
            settings = settings ?? new JObj();
            object rawScale = settings.Get(SETTINGS_SHEET_SCALE);
            long? scale = ParseScale(Py.Fmt("{0}", Py.Truthy(rawScale) ? rawScale : ""));
            object plan = settings.Get(SETTINGS_SHEET_PLAN_TEMPLATE);
            object section = settings.Get(SETTINGS_SHEET_SECTION_TEMPLATE);
            object viewport = settings.Get(SETTINGS_SHEET_VIEWPORT_TYPE);
            return new JObj
            {
                { "scale", scale ?? (long)DEFAULT_SCALE },
                { "gap", Num(settings.Get(SETTINGS_SHEET_GAP), DEFAULT_GAP_MM) },
                { "left", Num(settings.Get(SETTINGS_SHEET_LEFT), DEFAULT_LEFT_MM) },
                { "top", Num(settings.Get(SETTINGS_SHEET_TOP), DEFAULT_TOP_MM) },
                { "label", Num(settings.Get(SETTINGS_SHEET_LABEL), DEFAULT_LABEL_MM) },
                { "plan_template", Py.Truthy(plan) ? plan : "" },
                { "section_template", Py.Truthy(section) ? section : "" },
                { "viewport_type", Py.Truthy(viewport) ? viewport : "" },
            };
        }

        /// <summary>
        /// The template name a dropdown selection means: '' for the
        /// '(leave as is)' / '(Revit default)' entry or nothing selected.
        /// </summary>
        public static string TemplateChoice(object text)
        {
            if (!Py.Truthy(text)) return "";
            string t = Py.Strip(Py.Fmt("{0}", text));
            if (t.Length == 0 || t == LEAVE_TEMPLATE || t == DEFAULT_VIEWPORT) return "";
            return t;
        }

        /// <summary>
        /// Where each viewport's CENTRE goes.
        ///
        /// rows: one list per chamber, each a list of (width, height) viewport
        /// box sizes, all in the same units as the sheet size. The sheet
        /// origin is its bottom-left corner with y up. The first view's
        /// top-left corner sits at (left, sheetH - top); a row runs left to
        /// right; a view that would pass the right edge wraps to a new line
        /// inside its row (unless it is the first on the line); each chamber's
        /// next row starts below the tallest view of the row plus the title
        /// allowance and the gap.
        ///
        /// Returns (centres, below): centres mirrors rows with (cx, cy)
        /// tuples, below counts views whose bottom (with title) falls under
        /// the sheet.
        /// </summary>
        public static (List<List<(double cx, double cy)>> centres, int below) Layout(
            IEnumerable<IEnumerable<(double w, double h)>> rows, double sheetW, double sheetH,
            double left, double top, double gapX, double gapY, double labelH)
        {
            double yTop = sheetH - top;
            var centres = new List<List<(double cx, double cy)>>();
            int below = 0;
            foreach (var row in rows)
            {
                double x = left;
                double lineH = 0.0;
                var outRow = new List<(double cx, double cy)>();
                foreach (var size in row)
                {
                    double w = size.w, h = size.h;
                    if (x > left && x + w > sheetW)
                    {
                        yTop -= lineH + labelH + gapY;
                        x = left;
                        lineH = 0.0;
                    }
                    outRow.Add((x + w * 0.5, yTop - h * 0.5));
                    if (yTop - h - labelH < 0) below += 1;
                    x += w + gapX;
                    if (h > lineH) lineH = h;
                }
                centres.Add(outRow);
                yTop -= lineH + labelH + gapY;
            }
            return (centres, below);
        }

        private static readonly Regex DIGITS_RE = new Regex(@"(\d+)");

        // int(text) of a run of digits of any length
        private static BigInteger DigitsValue(string digits)
        {
            BigInteger v = BigInteger.Zero;
            foreach (char c in digits) v = v * 10 + CharUnicodeInfo.GetDecimalDigitValue(c);
            return v;
        }

        /// <summary>
        /// Sort key that orders LV1, LV2, LV10 the way people read them: the
        /// Python list of (1, number, "") / (2, 0, lower-case text) tuples.
        /// Use it as the key of Py.Sorted / Py.Sort.
        /// </summary>
        public static (int kind, BigInteger number, string text)[] NaturalKey(object text)
        {
            string[] parts = DIGITS_RE.Split(Py.Fmt("{0}", Py.Truthy(text) ? text : ""));
            var key = new List<(int kind, BigInteger number, string text)>();
            foreach (string part in parts)
            {
                if (Py.IsDigit(part)) key.Add((1, DigitsValue(part), ""));
                else if (part.Length > 0) key.Add((2, BigInteger.Zero, part.ToLowerInvariant()));
            }
            return key.ToArray();
        }

        /// <summary>
        /// Indexes of the labels matching a search box: every whitespace-
        /// separated word of the query must appear (case-insensitive). An
        /// empty query keeps everything.
        /// </summary>
        public static List<int> FilterLabels(IEnumerable<string> labels, string query)
        {
            List<string> words = Py.Split((query ?? "").ToLowerInvariant());
            var keep = new List<int>();
            int i = 0;
            foreach (string label in labels)
            {
                string low = (label ?? "").ToLowerInvariant();
                bool ok = true;
                foreach (string w in words)
                {
                    if (!Py.In(w, low))
                    {
                        ok = false;
                        break;
                    }
                }
                if (ok) keep.Add(i);
                i++;
            }
            return keep;
        }
    }
}
