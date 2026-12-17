using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pure parts of 04_Chambers.panel/00_SheetsPipeline.pushbutton/script.py
    /// (Sheets Full Pipeline): the dialog's field parsers and its Go-button
    /// checks (on_go), the write-through of every choice to the settings, the
    /// hand-off dictionary bookkeeping of _run_step, sheet numbering and every
    /// text the run prints. The command (SheetsPipelineCommand) and its window
    /// (SheetsPipelineWindow) call these.
    /// </summary>
    public static class SheetsPipelineLogic
    {
        public const string NO_TITLEBLOCK = "(no title block)";
        public static readonly string[] SIDE_LETTERS = { "A", "B", "C", "D" };

        /// <summary>The option keys of the four steps; only the running step's key is in the hand-off dictionary.</summary>
        public static readonly string[] STEP_KEYS = { "plans", "sections", "sheet", "dims" };

        public const string STOPPED_EARLY = "stopped early - see its message above";
        public const string DIMS_SKIPPED = "skipped - no new sections to dimension";
        public static readonly string[] TABLE_COLUMNS = { "Sheet number", "Sheet name", "Chambers", "Result" };

        // -----------------------------------------------------------------
        // Field parsers
        // -----------------------------------------------------------------

        /// <summary>_int_field(text, low): a whole number of at least <paramref name="low"/>, else null.</summary>
        public static long? IntField(string text, long low)
        {
            long v;
            // int() of a number too long for 64 bits is refused here (Python has no such limit)
            if (!Py.TryInt(Py.Strip(text ?? ""), out v)) return null;
            return v >= low ? (long?)v : null;
        }

        /// <summary>_mm0(text): a non-negative mm field (trailing 'mm', decimal comma allowed), or null.</summary>
        public static double? Mm0(string text)
        {
            if (text == null) return null;
            string t = Py.Strip(text).ToLowerInvariant().Replace(",", ".");
            if (Py.EndsWith(t, "mm")) t = Py.Strip(Py.Slice(t, 0, -2));
            if (t.Length == 0) return null;
            double v;
            if (!Py.TryFloat(t, out v)) return null;
            if (double.IsNaN(v) || double.IsInfinity(v) || v < 0) return null;   // v != v or v - v != 0 or v < 0
            return v;
        }

        // -----------------------------------------------------------------
        // Dialog texts
        // -----------------------------------------------------------------

        /// <summary>A family type's tick-box label: "Family : Type   (N placed)".</summary>
        public static string TypeOptionLabel(string typeLabel, int placed)
        {
            return Py.Fmt("{0}   ({1} placed)", typeLabel, placed);
        }

        /// <summary>A chamber's tick-box label: "Mark   (Family : Type)" (the type label without its count).</summary>
        public static string ChamberRowLabel(string mark, string typeOptionLabel)
        {
            string shortLabel = Py.Split(typeOptionLabel, "   (")[0];
            return Py.Fmt("{0}   ({1})", mark ?? "", shortLabel);
        }

        /// <summary>The count line under the chamber list (_sync).</summary>
        public static string CountText(int ticked, int shown, string perSheetText)
        {
            long per = IntField(perSheetText, 1) ?? 0;
            long sheets = per != 0 ? Py.FloorDiv(ticked + per - 1, per) : 0;
            return Py.Fmt("{0} chamber(s) ticked of {1} shown - {2} sheet(s) at {3} per sheet.",
                          ticked, shown, sheets, per);
        }

        // -----------------------------------------------------------------
        // The Go button: the dialog's raw values -> the options, or the
        // first complaint (in on_go's order)
        // -----------------------------------------------------------------

        /// <summary>What on_go reads off the dialog (selected items are null when nothing is selected).</summary>
        public sealed class Form
        {
            public bool HaveChambers;          // self._chambers() is not empty
            public bool SourceFound;           // the selected source plan is a plan view
            public bool ExtScope;              // RbExtScope.IsChecked
            public bool CropParams;            // RbCropParams.IsChecked
            public string TxtW, TxtD;
            public bool HaveSeedNames;         // the project has scope boxes
            public string Seed;                // CmbSeed.SelectedItem
            public string Workset;             // CmbWorkset.SelectedItem
            public List<string> WorksetNames = new List<string>();
            public string PlanTemplate;        // CmbPlanTemplate.SelectedItem
            public bool SizeParams;            // RbSizeParams.IsChecked
            public string TxtParamX, TxtParamY, TxtParamH, TxtClear;
            public string TxtOffset, TxtHeight, TxtDepth;
            public bool Same;                  // ChkSameType.IsChecked
            public string TypeAll;             // CmbTypeAll.SelectedItem
            public string[] SideTypes = new string[4];   // CmbTypeA..D SelectedItem
            public bool CutOnly;
            public string Titleblock;          // CmbTitleBlock.SelectedItem
            public string TxtNumber, TxtName, TxtStart, TxtPerSheet;
            public string ScaleText;           // CmbScale.Text
            public string TxtGap, TxtLeft, TxtTop, TxtLabel;
            public string SheetPlanTemplate, SheetSectionTemplate, ViewportType;   // SelectedItem
            public bool Dims;
            public string DimType;             // CmbDimType.SelectedItem
            public bool HaveDimNames;          // the project has linear dimension types
            public List<JObj> Rules = new List<JObj>();
            // remembered values used where a field is not in play
            public JObj RemPlans, RemSize, RemSec;
        }

        /// <summary>The dialog's result (the Python dict o, without its chambers and source plan).</summary>
        public sealed class Options
        {
            public string Extents, CropMode;
            public double CropW, CropD;
            public string Seed, Workset, PlanTemplate;
            public string SizeMode, ParamX, ParamY, ParamH;
            public double Clear, Offset, Height, Depth;
            public bool Same;
            public JObj Types;                 // letter -> section type label, A..D
            public bool CutOnly;
            public string Titleblock, Number, Name;
            public long Start, Per, Scale;
            public double Gap, Left, Top, Label;
            public string SheetPlanTemplate, SheetSectionTemplate, ViewportType;
            public bool Dims;
            public string DimType;
            public List<JObj> Rules;
        }

        private static double Num(JObj rem, string key)
        {
            return Convert.ToDouble(rem[key], Py.Inv);
        }

        /// <summary>on_go: the options, or null with <paramref name="error"/> set to the status-line text.</summary>
        public static Options Validate(Form f, out string error)
        {
            error = null;
            var o = new Options();
            // 1 chambers
            if (!f.HaveChambers) { error = "Chambers tab: tick at least one chamber."; return null; }
            // 2 plans
            if (!f.SourceFound) { error = "Plans tab: pick the source plan."; return null; }
            o.Extents = f.ExtScope ? ChamberSections.EXTENTS_SCOPE : ChamberSections.EXTENTS_CROP;
            o.CropMode = f.CropParams ? ChamberSections.SIZE_PARAMS : ChamberSections.SIZE_FIXED;
            if (o.Extents == ChamberSections.EXTENTS_CROP && o.CropMode == ChamberSections.SIZE_FIXED)
            {
                double? w = ChamberSections.ParseMm(f.TxtW);
                double? d = ChamberSections.ParseMm(f.TxtD);
                if (w == null || d == null)
                {
                    error = "Plans tab: crop size along X and Y must be positive mm.";
                    return null;
                }
                o.CropW = w.Value;
                o.CropD = d.Value;
            }
            else
            {
                o.CropW = Num(f.RemPlans, "width");
                o.CropD = Num(f.RemPlans, "depth");
            }
            o.Seed = f.HaveSeedNames ? f.Seed : null;
            if (o.Extents == ChamberSections.EXTENTS_SCOPE && !Py.Truthy(o.Seed))
            {
                error = "Plans tab: pick the seed scope box.";
                return null;
            }
            o.Workset = f.Workset != null && f.WorksetNames.Contains(f.Workset) ? f.Workset : "";
            o.PlanTemplate = Py.Truthy(f.PlanTemplate) ? f.PlanTemplate : ChamberSections.PLANS_TEMPLATE_ACTIVE;
            // 3 sections
            o.SizeMode = f.SizeParams ? ChamberSections.SIZE_PARAMS : ChamberSections.SIZE_FIXED;
            bool needParams = o.SizeMode == ChamberSections.SIZE_PARAMS ||
                              (o.Extents == ChamberSections.EXTENTS_CROP && o.CropMode == ChamberSections.SIZE_PARAMS);
            o.ParamX = Py.Strip(f.TxtParamX ?? "");
            o.ParamY = Py.Strip(f.TxtParamY ?? "");
            o.ParamH = Py.Strip(f.TxtParamH ?? "");
            double? clear = Mm0(f.TxtClear);
            if (needParams)
            {
                if (o.ParamX.Length == 0 || o.ParamY.Length == 0 || o.ParamH.Length == 0)
                {
                    error = "Sections tab: give the chamber's parameter names along X, along Y and for the height.";
                    return null;
                }
                if (clear == null)
                {
                    error = "Sections tab: clearance must be a number of mm (0 or more).";
                    return null;
                }
            }
            o.Clear = clear ?? Num(f.RemSize, "clear");
            if (o.SizeMode == ChamberSections.SIZE_FIXED)
            {
                var fields = new (string text, string label)[]
                {
                    (f.TxtOffset, "Offset"), (f.TxtHeight, "Height"), (f.TxtDepth, "Depth"),
                };
                var vals = new double[3];
                for (int i = 0; i < 3; i++)
                {
                    double? v = ChamberSections.ParseMm(fields[i].text);
                    if (v == null)
                    {
                        error = Py.Fmt("Sections tab: {0} must be a positive number of mm.", fields[i].label);
                        return null;
                    }
                    vals[i] = v.Value;
                }
                o.Offset = vals[0];
                o.Height = vals[1];
                o.Depth = vals[2];
            }
            else
            {
                o.Offset = Num(f.RemSec, "offset");
                o.Height = Num(f.RemSec, "height");
                o.Depth = Num(f.RemSec, "depth");
            }
            o.Same = f.Same;
            var types = new JObj();
            if (o.Same)
            {
                string lb = f.TypeAll;
                if (!Py.Truthy(lb)) { error = "Sections tab: pick a section type."; return null; }
                foreach (string letter in SIDE_LETTERS) types[letter] = lb;
            }
            else
            {
                for (int i = 0; i < SIDE_LETTERS.Length; i++)
                {
                    string lb = f.SideTypes[i];
                    if (!Py.Truthy(lb))
                    {
                        error = Py.Fmt("Sections tab: pick a section type for SIDE {0}.", SIDE_LETTERS[i]);
                        return null;
                    }
                    types[SIDE_LETTERS[i]] = lb;
                }
            }
            o.Types = types;
            o.CutOnly = f.CutOnly;
            // 4 sheets
            o.Titleblock = Py.Truthy(f.Titleblock) ? f.Titleblock : NO_TITLEBLOCK;
            o.Number = Py.Strip(f.TxtNumber ?? "");
            o.Name = Py.Strip(f.TxtName ?? "");
            if (o.Number.Length == 0) { error = "Sheets tab: give a sheet number pattern (with {n})."; return null; }
            long? start = IntField(f.TxtStart, 0);
            if (start == null) { error = "Sheets tab: first number must be a whole number."; return null; }
            o.Start = start.Value;
            long? per = IntField(f.TxtPerSheet, 1);
            if (per == null) { error = "Sheets tab: chambers per sheet must be 1 or more."; return null; }
            o.Per = per.Value;
            long? scale = SheetSetup.ParseScale(f.ScaleText);
            if (scale == null) { error = "Sheets tab: scale must look like 1:20 (or just 20)."; return null; }
            o.Scale = scale.Value;
            var mm = new (string text, string label)[]
            {
                (f.TxtGap, "Gap"), (f.TxtLeft, "Left margin"), (f.TxtTop, "Top margin"), (f.TxtLabel, "Title room"),
            };
            var mmVals = new double[4];
            for (int i = 0; i < 4; i++)
            {
                double? v = Mm0(mm[i].text);
                if (v == null)
                {
                    error = Py.Fmt("Sheets tab: {0} must be a number of mm (0 or more).", mm[i].label);
                    return null;
                }
                mmVals[i] = v.Value;
            }
            o.Gap = mmVals[0];
            o.Left = mmVals[1];
            o.Top = mmVals[2];
            o.Label = mmVals[3];
            o.SheetPlanTemplate = SheetSetup.TemplateChoice(f.SheetPlanTemplate);
            o.SheetSectionTemplate = SheetSetup.TemplateChoice(f.SheetSectionTemplate);
            o.ViewportType = SheetSetup.TemplateChoice(f.ViewportType);
            // 5 dimensions
            o.Dims = f.Dims;
            o.DimType = f.DimType;
            o.Rules = new List<JObj>(f.Rules ?? new List<JObj>());
            if (o.Dims && o.Rules.Count == 0)
            {
                error = "Dimensions tab: use + to put a string in the list (or untick dimensions).";
                return null;
            }
            if (o.Dims && f.HaveDimNames && !Py.Truthy(o.DimType))
            {
                error = "Dimensions tab: pick a dimension type.";
                return null;
            }
            return o;
        }

        /// <summary>
        /// Write every choice through to the settings each step's button
        /// reads (the caller saves the file). Existing keys keep their place.
        /// </summary>
        public static void StoreSettings(JObj s, Options o)
        {
            s[ChamberSections.SETTINGS_PLANS_EXTENTS] = o.Extents;
            s[ChamberSections.SETTINGS_PLANS_WIDTH] = o.CropW;
            s[ChamberSections.SETTINGS_PLANS_DEPTH] = o.CropD;
            if (Py.Truthy(o.Seed))
                s[ChamberSections.SETTINGS_PLANS_SEED] = o.Seed;
            s[ChamberSections.SETTINGS_PLANS_WORKSET] = o.Workset;
            s[ChamberSections.SETTINGS_PLANS_TEMPLATE] = o.PlanTemplate;
            s[ChamberSections.SETTINGS_SIZE_MODE] = o.SizeMode;
            s[ChamberSections.SETTINGS_SIZE_PARAM_X] = o.ParamX.Length > 0 ? o.ParamX : ChamberSections.DEFAULT_SIZE_PARAM_X;
            s[ChamberSections.SETTINGS_SIZE_PARAM_Y] = o.ParamY.Length > 0 ? o.ParamY : ChamberSections.DEFAULT_SIZE_PARAM_Y;
            s[ChamberSections.SETTINGS_SIZE_PARAM_H] = o.ParamH.Length > 0 ? o.ParamH : ChamberSections.DEFAULT_SIZE_PARAM_H;
            s[ChamberSections.SETTINGS_SIZE_CLEAR] = o.Clear;
            s[ChamberSections.SETTINGS_SECTION_OFFSET] = o.Offset;
            s[ChamberSections.SETTINGS_SECTION_HEIGHT] = o.Height;
            s[ChamberSections.SETTINGS_SECTION_DEPTH] = o.Depth;
            s[ChamberSections.SETTINGS_SECTION_SAME_TYPE] = o.Same;
            s[ChamberSections.SETTINGS_SECTION_SIDE_TYPES] = new JObj(o.Types);
            s[ChamberSections.SETTINGS_SECTION_TYPE] = o.Types["A"];
            s[ChamberSections.SETTINGS_SECTION_CUT_ONLY] = o.CutOnly;
            s[SheetSetup.SETTINGS_SHEET_SCALE] = o.Scale;
            s[SheetSetup.SETTINGS_SHEET_GAP] = o.Gap;
            s[SheetSetup.SETTINGS_SHEET_LEFT] = o.Left;
            s[SheetSetup.SETTINGS_SHEET_TOP] = o.Top;
            s[SheetSetup.SETTINGS_SHEET_LABEL] = o.Label;
            s[SheetSetup.SETTINGS_SHEET_PLAN_TEMPLATE] = o.SheetPlanTemplate;
            s[SheetSetup.SETTINGS_SHEET_SECTION_TEMPLATE] = o.SheetSectionTemplate;
            s[SheetSetup.SETTINGS_SHEET_VIEWPORT_TYPE] = o.ViewportType;
            s[ChamberSections.SETTINGS_PIPE_NUMBER] = o.Number;
            s[ChamberSections.SETTINGS_PIPE_NAME] = o.Name;
            s[ChamberSections.SETTINGS_PIPE_START] = o.Start;
            s[ChamberSections.SETTINGS_PIPE_PER_SHEET] = o.Per;
            s[ChamberSections.SETTINGS_PIPE_TITLEBLOCK] = o.Titleblock;
            s[ChamberSections.SETTINGS_PIPE_DIMS] = o.Dims;
            if (Py.Truthy(o.DimType))
                s[ChamberSections.SETTINGS_DIM_TYPE] = o.DimType;
            var rules = new JArr();
            foreach (JObj r in o.Rules) rules.Add(new JObj(r));
            s[ChamberSections.SETTINGS_DIM_RULES] = rules;
        }

        // -----------------------------------------------------------------
        // The run
        // -----------------------------------------------------------------

        /// <summary>The chamber keys of the ticked chambers' Marks, first-seen order, blanks and repeats dropped.</summary>
        public static List<string> ChamberMarks(IEnumerable<string> marks)
        {
            var res = new List<string>();
            foreach (string m in marks)
            {
                string mk = ChamberSections.ChamberKey(m);
                if (mk.Length > 0 && !res.Contains(mk)) res.Add(mk);
            }
            return res;
        }

        /// <summary>
        /// _run_step, before the step: only this step's options stay visible
        /// and its previous summary goes.
        /// </summary>
        public static void PrepareStep(Dictionary<string, object> pipe, string key, object options)
        {
            foreach (string k in STEP_KEYS) pipe.Remove(k);
            pipe[key] = options;
            pipe.Remove("out_" + key);
        }

        /// <summary>
        /// _run_step, after the step: its options go; returns its summary
        /// (pipe.get("out_" + key) or {}).
        /// </summary>
        public static IDictionary<string, object> FinishStep(Dictionary<string, object> pipe, string key)
        {
            pipe.Remove(key);
            object res = Py.Get(pipe, "out_" + key, null);
            var dict = res as IDictionary<string, object>;
            if (!Py.Truthy(res) || dict == null) return new Dictionary<string, object>();
            return dict;
        }

        /// <summary>2 steps + one tick per sheet + one for the dimensions.</summary>
        public static int TotalTicks(int nSheets, bool dims)
        {
            return 2 + nSheets + (dims ? 1 : 0);
        }

        /// <summary>The first number from <paramref name="n"/> on whose sheet number is not taken yet.</summary>
        public static long FreeNumber(string pattern, long n, ICollection<string> existing)
        {
            while (existing.Contains(ChamberSections.SheetText(pattern, n))) n += 1;
            return n;
        }

        public static string Header(int chambers, long per)
        {
            return Py.Fmt("# Sheets Full Pipeline - {0} chamber(s), {1} per sheet", chambers, per);
        }

        public static string GroupName(int chambers)
        {
            return Py.Fmt("pyMEP: Sheets Full Pipeline ({0} chamber(s))", chambers);
        }

        public const string PROGRESS_TITLE = "Sheets Full Pipeline - {value} of {max_value}";

        public static string ProgressTitle(string label)
        {
            return Py.Fmt("Sheets Full Pipeline - {0}", label);
        }

        public static string SheetProgressLabel(int idx, int nSheets)
        {
            return Py.Fmt("Step 3 of 4: sheet {0} of {1}", idx + 1, nSheets);
        }

        public static string SheetTransactionName(string number)
        {
            return Py.Fmt("pyMEP: Sheet {0}", number);
        }

        public static string SheetStepLabel(string number, IEnumerable<string> chunk)
        {
            return Py.Fmt("Step 3 - Sheet {0} ({1})", number, string.Join(", ", chunk));
        }

        public static string SheetNotCreated(string why)
        {
            return Py.Fmt("sheet NOT created: {0}", why);
        }

        private static object Get(IDictionary<string, object> res, string key)
        {
            return Py.Get(res, key, (object)0);
        }

        public static string PlansNote(bool ok, string why, IDictionary<string, object> res)
        {
            if (!ok) return "FAILED - " + why;
            return Py.Fmt("{0} created, {1} already there, {2} failed",
                          Get(res, "created"), Get(res, "existing"), Get(res, "failed"));
        }

        public static string SectionsNote(bool ok, string why, IDictionary<string, object> res)
        {
            if (!ok) return "FAILED - " + why;
            return Py.Fmt("{0} of {1} planned created, {2} failed",
                          Get(res, "created"), Get(res, "planned"), Get(res, "failed"));
        }

        /// <summary>The Result cell of a sheet's row.</summary>
        public static string SheetNote(bool ok, string why, IDictionary<string, object> res)
        {
            if (!ok) return "placement FAILED - " + why;
            string note = Py.Fmt("{0} view(s) placed", Get(res, "placed"));
            object skipped = Py.Get(res, "skipped", null);
            if (Py.Truthy(skipped)) note += Py.Fmt(", {0} skipped", skipped);
            object below = Py.Get(res, "below", null);
            if (Py.Truthy(below)) note += Py.Fmt(", {0} below the sheet edge", below);
            object missing = Py.Get(res, "missing", null);
            if (Py.Truthy(missing))
                note += Py.Fmt(", no views for {0}",
                               string.Join(", ", ((System.Collections.IEnumerable)missing).Cast<object>().Select(x => Py.Str(x))));
            return note;
        }

        public static string SheetsNote(int rows)
        {
            return Py.Fmt("{0} sheet(s)", rows);
        }

        public static string DimsNote(bool ok, string why, IDictionary<string, object> res)
        {
            if (!ok) return "FAILED - " + why;
            return Py.Fmt("{0} string(s) in {1} section(s)", Get(res, "strings"), Get(res, "sections"));
        }

        /// <summary>The "Pipeline summary" block, line by line (the sheet table follows it).</summary>
        public static List<string> SummaryLines(bool cancelled, string undoNote, IEnumerable<string> marks,
                                                string sourceName, string titleblock, long scale,
                                                IEnumerable<(string label, string note)> summary)
        {
            var lines = new List<string> { "# Pipeline summary" };
            if (cancelled)
                lines.Add("**Cancelled by you** - the run stopped at the next checkpoint and nothing was kept.");
            if (Py.Truthy(undoNote))
                lines.Add(Py.Fmt("**Undo:** {0}.", undoNote));
            lines.Add(Py.Fmt("**Chambers:** {0}  |  **Source plan:** {1}  |  **Title block:** {2}  |  **Scale:** {3}",
                             string.Join(", ", marks), sourceName, titleblock, SheetSetup.ScaleText(scale)));
            foreach (var (label, note) in summary)
                lines.Add(Py.Fmt("- **{0}:** {1}", label, note));
            return lines;
        }
    }
}
