using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using DCAccelerate.UI;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Chambers > Dimension Section (port of
    /// 04_Chambers.panel/06_DimensionSection.pushbutton/script.py) -
    /// dimension the pipe / conduit / duct CENTRELINES and the chamber's named
    /// reference planes in chamber sections, string by string from a list of
    /// rules.
    ///
    /// From a SECTION view that one view is dimensioned and the dialog only
    /// asks for the dimension type and the rules; from anywhere else the
    /// dialog offers a tick list of sections (the open sheet's, or the whole
    /// project's).
    ///
    /// Sheets Full Pipeline runs it headless: with PipelineHandoff.Pipe["dims"]
    /// set (an IDictionary&lt;string, object&gt; with "views", and optionally
    /// "dim_type" and "rules") no dialog is shown, and the summary goes back
    /// in Pipe["out_dims"] ({"sections": int, "strings": int}).
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed partial class DimensionSectionCommand : DcaCommand
    {
        private const double MM_PER_FOOT = DimensionSectionLogic.MM_PER_FOOT;

        protected override void Run()
        {
            Output output = Script.GetOutput();

            // -------------------------------------------------------------------
            // 3. Which sections, and the dimension types on offer
            // -------------------------------------------------------------------
            // Sheets Full Pipeline drives this script headless: options arrive in
            // the hand-off dictionary, the outcome goes back the same way.
            Dictionary<string, object> pipe = PipelineHandoff.PipeOrEmpty;
            if (pipe.Count == 0) pipe = new Dictionary<string, object>();    // getattr(..) or {}
            object headlessRaw = Py.Get(pipe, "dims");
            bool isHeadless = Py.Truthy(headlessRaw);
            var headless = headlessRaw as IDictionary<string, object>;
            if (isHeadless && headless == null)
                throw new InvalidCastException("Pipe[\"dims\"] must be an IDictionary<string, object>");

            View active = Doc.ActiveView;
            bool activeIsSection = active != null && active.ViewType == ViewType.Section;

            var allSections = new List<View>();
            foreach (View v in new FilteredElementCollector(Doc).OfClass(typeof(View)))
            {
                try
                {
                    if (v.IsTemplate || v.ViewType != ViewType.Section) continue;
                }
                catch (Exception)
                {
                    continue;
                }
                allSections.Add(v);
            }
            allSections = Py.Sorted(allSections, v => ElemName(v).ToLowerInvariant());

            var sheetSections = new List<View>();
            if (active is ViewSheet)
            {
                HashSet<long> placed;
                try
                {
                    placed = new HashSet<long>(((ViewSheet)active).GetAllPlacedViews().Select(RevitUtil.IdValue));
                }
                catch (Exception)
                {
                    placed = new HashSet<long>();
                }
                sheetSections = allSections.Where(v => placed.Contains(RevitUtil.IdValue(v.Id))).ToList();
            }

            if (!isHeadless && !activeIsSection && allSections.Count == 0)
            {
                Forms.Alert("No section views in this project.\n\n" +
                            "Open a section, or make some with Create Sections, then run again.", exitscript: true);
                throw Script.Exit();
            }

            var dimTypes = new Dictionary<string, DimensionType>(StringComparer.Ordinal);
            foreach (Element el in new FilteredElementCollector(Doc).OfClass(typeof(DimensionType)))
            {
                var dt = (DimensionType)el;
                try
                {
                    if (dt.StyleType != DimensionStyleType.Linear) continue;
                }
                catch (Exception)
                {
                    continue;
                }
                string nm = ElemName(dt);
                if (!string.IsNullOrEmpty(nm) && nm != "?" && !dimTypes.ContainsKey(nm)) dimTypes[nm] = dt;
            }
            List<string> dimNames = Py.Sorted(dimTypes.Keys, s => s.ToLowerInvariant());

            // -------------------------------------------------------------------
            // 4. The dialog (or the pipeline's options)
            // -------------------------------------------------------------------
            JObj settings = Config.LoadSettings();
            List<View> targetViews;
            string dimName;
            List<JObj> rules;
            if (isHeadless)
            {
                object rawViews;
                if (!headless.TryGetValue("views", out rawViews)) throw new KeyError("'views'");
                targetViews = ((IEnumerable)rawViews).Cast<View>().ToList();
                dimName = Py.Get(headless, "dim_type") as string;
                if (string.IsNullOrEmpty(dimName))
                    dimName = ChamberSections.PickDimTypeName(dimNames, (string)ChamberSections.DimSettings(settings)["dim_type"]);
                if (dimName == null || !dimTypes.ContainsKey(dimName))
                    dimName = ChamberSections.PickDimTypeName(dimNames, dimName);
                object rawRules = Py.Get(headless, "rules");
                IEnumerable<object> given = rawRules == null
                    ? ChamberSections.DimRules(settings)
                    : ((IEnumerable)rawRules).Cast<object>();
                rules = given.Select(ChamberSections.NormaliseRule).Where(r => r != null).ToList();
            }
            else
            {
                JObj rem = ChamberSections.DimSettings(settings);
                rem["rules"] = ChamberSections.DimRules(settings);
                var win = new DimensionSectionWindow(rem, activeIsSection, active, sheetSections, allSections,
                                                     dimNames, settings);
                win.ShowDialog();
                if (win.Result == null) throw Script.Exit();
                targetViews = win.Result.Views;
                dimName = win.Result.DimType;
                rules = win.Result.Rules;
            }
            DimensionType dimType = null;
            if (!string.IsNullOrEmpty(dimName)) dimTypes.TryGetValue(dimName, out dimType);
            try
            {
                if (!string.IsNullOrEmpty(dimName)) settings[ChamberSections.SETTINGS_DIM_TYPE] = dimName;
                settings[ChamberSections.SETTINGS_DIM_RULES] = new JArr(rules.Select(r => (object)new JObj(r)));
                Config.SaveSettings(settings);
            }
            catch (Exception)
            {
            }

            // -------------------------------------------------------------------
            // 5. Run - one transaction, one result row per section
            // -------------------------------------------------------------------
            var results = new List<ViewResult>();
            using (var t = new Transaction(Doc, Brand.Text(Py.Fmt("pyMEP: Dimension {0} section(s)", targetViews.Count))))
            {
                RevitUtil.Quiet(t);
                t.Start();
                try
                {
                    foreach (View v in targetViews)
                    {
                        try
                        {
                            results.Add(DimensionView(v, dimType, rules));
                        }
                        catch (Exception ex)
                        {
                            var failed = new ViewResult { View = ElemName(v), Made = 0, Chamber = "" };
                            failed.Strings.Add("FAILED");
                            failed.Notes.Add(ex.Message);
                            results.Add(failed);
                        }
                    }
                    t.Commit();
                }
                catch (Exception ex)
                {
                    t.RollBack();
                    Forms.Alert(Py.Fmt("Failed, no changes made:\n\n{0}", ex.Message), exitscript: true);
                    throw Script.Exit();
                }
            }

            // -------------------------------------------------------------------
            // 6. Report
            // -------------------------------------------------------------------
            int made = results.Sum(r => r.Made);
            output.PrintMd("### Dimension section");
            output.PrintMd(DimensionSectionLogic.SummaryLine(results.Count, dimName, made,
                                                             rules.Select(r => ChamberSections.RuleLabel(r))));
            if (!string.IsNullOrEmpty(dimName) && dimType == null)
                output.PrintMd(DimensionSectionLogic.MissingTypeLine(dimName));
            var rows = new List<object[]>();
            foreach (ViewResult r in results)
                rows.Add(DimensionSectionLogic.ReportRow(r.View, r.Chamber, r.Strings, r.Notes));
            output.PrintTable(rows, new[] { "Section", "Chamber", "Strings", "Notes" });

            if (isHeadless)
            {
                pipe["out_dims"] = new Dictionary<string, object>
                {
                    { "sections", results.Count }, { "strings", made },
                };
            }

            // Keep the output window open (matches the other Chambers buttons).
        }
    }
}
