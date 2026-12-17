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
using CS = DCAccelerate.Lib.ChamberSections;
using SS = DCAccelerate.Lib.SheetSetup;
using SPL = DCAccelerate.Lib.SheetsPipelineLogic;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Chamber Drawing Setup > Sheets Full Pipeline (port of
    /// 04_Chambers.panel/00_SheetsPipeline.pushbutton/script.py): the whole
    /// chamber drawing set from one dialog.
    ///
    /// Steps, in order, each run by the button that owns it (headless):
    ///   1. Chamber Plans    - a plan view per chamber.
    ///   2. Create Sections  - the sections that cut pipework.
    ///   3. Sheets           - numbered sheets from a title block, N chambers
    ///                         per sheet, each chamber's plan then sections in
    ///                         a row.
    ///   4. Dimension        - optional: the centreline strings in every new
    ///                         section.
    ///
    /// The dialog has a tab per step carrying every setting that step's own
    /// button asks for. Everything is written through to the settings each
    /// button remembers, so the buttons and the pipeline always agree, and
    /// then the steps run.
    ///
    /// ONE UNDO: the whole run sits inside a TransactionGroup that is
    /// assimilated at the end, so every step's transactions collapse into a
    /// single entry on Revit's undo list.
    ///
    /// CANCEL: a progress window with a Cancel button stays up while the run
    /// goes. Cancel is honoured between steps and between sheets (a step in
    /// flight finishes first); the run then stops and the whole group is
    /// rolled back, so a cancelled run leaves nothing behind.
    ///
    /// The hand-off: each step's options are left in PipelineHandoff.Pipe
    /// (sys._pymep_pipeline) and the step's command is run in this command's
    /// context (RunStep - pyMEP exec'd the button's script); it finds the
    /// options, skips its own dialog, runs, and writes a summary back to the
    /// same place. A step that stops early (an alert with exitscript) throws
    /// ScriptExit, which is caught and reported here; later steps still run.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class SheetsPipelineCommand : DcaCommand
    {
        private static readonly ViewType[] PLAN_TYPES =
        {
            ViewType.FloorPlan, ViewType.CeilingPlan, ViewType.EngineeringPlan, ViewType.AreaPlan,
        };

        /// <summary>KeyboardInterrupt: the user pressed Cancel on the progress window.</summary>
        private sealed class CancelledByUser : Exception
        {
        }

        private Output _out;
        private Forms.ProgressBar _pbar;
        private int _tick;
        private int _totalTicks;

        // _name(el): the element's name, '?' when it has none or cannot be read.
        // (pyMEP tried el.Name, then Element.Name.GetValue(el): one getter in C#.)
        private static string ElemName(Element el)
        {
            try
            {
                string n = el.Name;
                if (!string.IsNullOrEmpty(n)) return n;
            }
            catch (Exception)
            {
            }
            return "?";
        }

        // _get_mark(inst): the trimmed Mark (as a string, else as a value string), or null.
        private static string GetMark(Element inst)
        {
            Parameter p;
            try
            {
                p = inst.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
            }
            catch (Exception)
            {
                p = null;
            }
            if (p == null)
            {
                try
                {
                    p = inst.LookupParameter("Mark");
                }
                catch (Exception)
                {
                    p = null;
                }
            }
            if (p == null) return null;
            for (int i = 0; i < 2; i++)
            {
                string v;
                try
                {
                    v = i == 0 ? p.AsString() : p.AsValueString();
                }
                catch (Exception)
                {
                    v = null;
                }
                if (!string.IsNullOrEmpty(v) && Py.Strip(v).Length > 0) return Py.Strip(v);
            }
            return null;
        }

        // _type_label(sym): "Family : Type".
        private static string TypeLabel(Element sym)
        {
            string fam;
            try
            {
                fam = ((FamilySymbol)sym).Family.Name;
            }
            catch (Exception)
            {
                fam = "?";
            }
            return Py.Fmt("{0} : {1}", fam, ElemName(sym));
        }

        private static List<string> SortedNames<T>(Dictionary<string, T> d)
        {
            return Py.Sorted(d.Keys, s => s.ToLowerInvariant());
        }

        protected override void Run()
        {
            _out = Script.GetOutput();

            // -----------------------------------------------------------------
            // 1. What the dialog offers
            // -----------------------------------------------------------------
            var instByTypeid = new Dictionary<long, List<FamilyInstance>>();
            var symByTypeid = new Dictionary<long, Element>();
            foreach (Element e in new FilteredElementCollector(Doc).OfClass(typeof(FamilyInstance))
                         .WhereElementIsNotElementType().ToElements())
            {
                var fi = (FamilyInstance)e;
                if (!(fi.Location is LocationPoint)) continue;
                if (!Py.Truthy(GetMark(fi))) continue;           // the whole set hangs off the Mark
                ElementId tid = fi.GetTypeId();
                if (tid == null || tid == ElementId.InvalidElementId) continue;
                long key = RevitUtil.IdValue(tid);
                Py.SetDefault(instByTypeid, key, new List<FamilyInstance>()).Add(fi);
                if (!symByTypeid.ContainsKey(key))
                    symByTypeid[key] = Doc.GetElement(tid);
            }

            if (instByTypeid.Count == 0)
            {
                Forms.Alert("No placed point-based family instances with a Mark found.\n\n" +
                            "Chamber plans, sections and sheets are all named from the " +
                            "chamber's Mark - populate it first.", exitscript: true);
                throw Script.Exit();
            }

            // pyMEP walked a dict keyed by type id (hash order) before the
            // stable sort; here it is first-found order - only ties differ.
            var typeOptions = new List<SheetsPipelineWindow.TypeOption>();
            foreach (var kv in instByTypeid)
            {
                Element sym = Py.Get(symByTypeid, kv.Key, null);
                if (sym == null) continue;
                typeOptions.Add(new SheetsPipelineWindow.TypeOption
                {
                    Label = SPL.TypeOptionLabel(TypeLabel(sym), kv.Value.Count),
                    TypeId = kv.Key,
                    Insts = kv.Value,
                });
            }
            typeOptions = Py.Sorted(typeOptions, d => d.Label.ToLowerInvariant());

            View active = Doc.ActiveView;

            // Views: plans (source), plan / section templates.
            var planByName = new Dictionary<string, View>(StringComparer.Ordinal);
            var planTemplates = new Dictionary<string, View>(StringComparer.Ordinal);
            var sectionTemplates = new Dictionary<string, View>(StringComparer.Ordinal);
            foreach (View v in new FilteredElementCollector(Doc).OfClass(typeof(View)))
            {
                ViewType vt;
                bool isTmpl;
                try
                {
                    vt = v.ViewType;
                    isTmpl = v.IsTemplate;
                }
                catch (Exception)
                {
                    continue;
                }
                string nm = ElemName(v);
                if (string.IsNullOrEmpty(nm) || nm == "?") continue;
                if (PLAN_TYPES.Contains(vt))
                {
                    if (isTmpl) Py.SetDefault(planTemplates, nm, v);
                    else Py.SetDefault(planByName, nm, v);
                }
                else if (vt == ViewType.Section && isTmpl)
                {
                    Py.SetDefault(sectionTemplates, nm, v);
                }
            }
            if (planByName.Count == 0)
            {
                Forms.Alert("No plan views in this project - the chamber plans need one " +
                            "to duplicate or to take a level from.", exitscript: true);
                throw Script.Exit();
            }
            List<string> planNames = SortedNames(planByName);
            List<string> planTemplateNames = SortedNames(planTemplates);
            List<string> sectionTemplateNames = SortedNames(sectionTemplates);

            // Scope boxes (seeds for the scope-box route).
            var sbByName = new Dictionary<string, Element>(StringComparer.Ordinal);
            foreach (Element el in new FilteredElementCollector(Doc)
                         .OfCategory(BuiltInCategory.OST_VolumeOfInterest)
                         .WhereElementIsNotElementType())
                Py.SetDefault(sbByName, ElemName(el), el);
            List<string> seedNames = SortedNames(sbByName);

            // User worksets for the scope boxes (workshared models only).
            var worksetNames = new List<string>();
            try
            {
                if (Doc.IsWorkshared)
                {
                    var seen = new List<string>();
                    foreach (Workset ws in new FilteredWorksetCollector(Doc).OfKind(WorksetKind.UserWorkset))
                        if (!seen.Contains(ws.Name)) seen.Add(ws.Name);
                    worksetNames = Py.Sorted(seen, s => s.ToLowerInvariant());
                }
            }
            catch (Exception)
            {
                worksetNames = new List<string>();
            }

            // Section view family types.
            var vftByLabel = new Dictionary<string, ViewFamilyType>(StringComparer.Ordinal);
            foreach (ViewFamilyType vft in new FilteredElementCollector(Doc).OfClass(typeof(ViewFamilyType)))
            {
                try
                {
                    if (vft.ViewFamily == ViewFamily.Section)
                        Py.SetDefault(vftByLabel, ElemName(vft), vft);
                }
                catch (Exception)
                {
                }
            }
            List<string> vftLabels = SortedNames(vftByLabel);
            if (vftLabels.Count == 0)
            {
                Forms.Alert("No Section view type found in this project.", exitscript: true);
                throw Script.Exit();
            }

            // Title blocks, viewport types, dimension types.
            var titleblocks = new Dictionary<string, Element>(StringComparer.Ordinal);
            try
            {
                foreach (Element tb in new FilteredElementCollector(Doc)
                             .OfCategory(BuiltInCategory.OST_TitleBlocks)
                             .WhereElementIsElementType().ToElements())
                    Py.SetDefault(titleblocks, TypeLabel(tb), tb);
            }
            catch (Exception)
            {
            }
            List<string> tbNames = SortedNames(titleblocks);

            var viewportTypes = new Dictionary<string, Element>(StringComparer.Ordinal);
            try
            {
                foreach (Element vpt in new FilteredElementCollector(Doc)
                             .OfCategory(BuiltInCategory.OST_Viewports)
                             .WhereElementIsElementType().ToElements())
                {
                    string nm;
                    try
                    {
                        nm = vpt.Name;              // Element.Name.GetValue(vpt)
                    }
                    catch (Exception)
                    {
                        nm = ElemName(vpt);
                    }
                    if (!string.IsNullOrEmpty(nm) && nm != "?")
                        Py.SetDefault(viewportTypes, nm, vpt);
                }
            }
            catch (Exception)
            {
            }
            List<string> viewportNames = SortedNames(viewportTypes);

            var dimTypes = new Dictionary<string, DimensionType>(StringComparer.Ordinal);
            foreach (DimensionType dt in new FilteredElementCollector(Doc).OfClass(typeof(DimensionType)))
            {
                try
                {
                    if (dt.StyleType != DimensionStyleType.Linear) continue;
                }
                catch (Exception)
                {
                    continue;
                }
                string nm = ElemName(dt);
                if (!string.IsNullOrEmpty(nm) && nm != "?")
                    Py.SetDefault(dimTypes, nm, dt);
            }
            List<string> dimNames = SortedNames(dimTypes);

            var existingNumbers = new HashSet<string>(StringComparer.Ordinal);
            foreach (ViewSheet sh in new FilteredElementCollector(Doc).OfClass(typeof(ViewSheet)))
            {
                try
                {
                    existingNumbers.Add(Py.Strip(sh.SheetNumber ?? ""));
                }
                catch (Exception)
                {
                }
            }

            JObj settings = Config.LoadSettings();
            JObj rem = CS.PipelineSettings(settings);
            JObj remPlans = CS.PlansSettings(settings);
            JObj remSize = CS.SizeSettings(settings);
            JObj remSec = CS.SectionSettings(settings);
            JObj remSheet = SS.SheetSettings(settings);
            JObj remDim = CS.DimSettings(settings);

            // -----------------------------------------------------------------
            // 2. The dialog - one tab per step
            // -----------------------------------------------------------------
            string wantPlan = null;
            if (active != null && PLAN_TYPES.Contains(active.ViewType) && planByName.ContainsKey(ElemName(active)))
                wantPlan = ElemName(active);
            var win = new SheetsPipelineWindow(new SheetsPipelineWindow.Data
            {
                TypeOptions = typeOptions,
                GetMark = GetMark,
                WantPlan = wantPlan,
                PlanByName = planByName,
                PlanNames = planNames,
                PlanTemplateNames = planTemplateNames,
                SectionTemplateNames = sectionTemplateNames,
                SeedNames = seedNames,
                WorksetNames = worksetNames,
                VftLabels = vftLabels,
                TbNames = tbNames,
                ViewportNames = viewportNames,
                DimNames = dimNames,
                Settings = settings,
                Rem = rem,
                RemPlans = remPlans,
                RemSize = remSize,
                RemSec = remSec,
                RemSheet = remSheet,
                RemDim = remDim,
            });
            win.ShowDialog();
            if (win.Result == null) throw Script.Exit();
            SPL.Options opt = win.Result.Opt;
            List<FamilyInstance> chambers = win.Result.Chambers;
            View source = win.Result.Source;

            // Write every choice through to the settings each step's button
            // reads, so the buttons remember the same values and the headless
            // runs pick them up.
            try
            {
                SPL.StoreSettings(settings, opt);
                Config.SaveSettings(settings);
            }
            catch (Exception ex)
            {
                _out.PrintMd(Py.Fmt("- Could not save the settings: {0}", ex.Message));
            }

            // -----------------------------------------------------------------
            // 3. The run
            // -----------------------------------------------------------------
            var summary = new List<(string label, string note)>();
            List<string> marks = SPL.ChamberMarks(chambers.Select(GetMark));

            _out.PrintMd(SPL.Header(chambers.Count, opt.Per));

            // Every step's transactions are gathered into one undo entry.
            var group = new TransactionGroup(Doc, Brand.Text(SPL.GroupName(chambers.Count)));
            group.Start();
            var sheetRows = new List<object[]>();
            bool cancelled = false;
            List<List<string>> chunks = CS.Chunks(marks, opt.Per);
            int nSheets = chunks.Count;
            _totalTicks = SPL.TotalTicks(nSheets, opt.Dims);
            _tick = 0;
            string undoNote = "";

            // A progress window with a Cancel button. Its click is noticed
            // each time the bar is advanced, i.e. between steps and between
            // sheets.
            try
            {
                _pbar = new Forms.ProgressBar(SPL.PROGRESS_TITLE, cancellable: true, step: 1);
            }
            catch (Exception)
            {
                _pbar = null;
            }

            try
            {
                // --- 1. plans ---
                if (Advance("Step 1 of 4: Chamber Plans")) throw new CancelledByUser();
                var step = RunPipelineStep("Step 1 - Chamber Plans", new ChamberPlansCommand(), "plans",
                    new Dictionary<string, object>
                    {
                        { "view", source }, { "chambers", chambers },
                        { "extents", opt.Extents },
                        { "size_mode", opt.CropMode },
                        { "seed", opt.Seed },
                        { "workset", opt.Workset },
                        { "template", opt.PlanTemplate },
                    });
                summary.Add(("Chamber Plans", SPL.PlansNote(step.ok, step.why, step.res)));

                // --- 2. sections ---
                if (Advance("Step 2 of 4: Create Sections")) throw new CancelledByUser();
                step = RunPipelineStep("Step 2 - Create Sections", new CreateSectionsCommand(), "sections",
                    new Dictionary<string, object> { { "chambers", chambers }, { "size_mode", opt.SizeMode } });
                var sectionIds = new List<object>();
                object rawIds = Py.Get(step.res, "view_ids", null);
                if (Py.Truthy(rawIds)) sectionIds.AddRange(((IEnumerable)rawIds).Cast<object>());
                summary.Add(("Create Sections", SPL.SectionsNote(step.ok, step.why, step.res)));

                // --- 3. sheets ---
                Element tb = Py.Get(titleblocks, opt.Titleblock, null);
                ElementId tbId = tb != null ? tb.Id : ElementId.InvalidElementId;
                long n = opt.Start;
                for (int idx = 0; idx < chunks.Count; idx++)
                {
                    List<string> chunk = chunks[idx];
                    if (Advance(SPL.SheetProgressLabel(idx, nSheets))) throw new CancelledByUser();
                    n = SPL.FreeNumber(opt.Number, n, existingNumbers);
                    string number = CS.SheetText(opt.Number, n);
                    string name = Py.Truthy(opt.Name) ? CS.SheetText(opt.Name, n) : number;
                    ViewSheet sheet = null;
                    using (var t = new Transaction(Doc, Brand.Text(SPL.SheetTransactionName(number))))
                    {
                        RevitUtil.Quiet(t);
                        t.Start();
                        try
                        {
                            sheet = ViewSheet.Create(Doc, tbId);
                            sheet.SheetNumber = number;
                            try
                            {
                                sheet.Name = name;
                            }
                            catch (Exception)
                            {
                            }
                            t.Commit();
                            existingNumbers.Add(number);
                        }
                        catch (Exception ex)
                        {
                            t.RollBack();
                            sheetRows.Add(new object[] { number, name, string.Join(", ", chunk),
                                                         SPL.SheetNotCreated(ex.Message) });
                            n += 1;
                            continue;
                        }
                    }
                    step = RunPipelineStep(SPL.SheetStepLabel(number, chunk), new SheetSetupCommand(), "sheet",
                        new Dictionary<string, object> { { "sheet", sheet }, { "keys", chunk }, { "scale", opt.Scale } });
                    sheetRows.Add(new object[] { number, name, string.Join(", ", chunk),
                                                 SPL.SheetNote(step.ok, step.why, step.res) });
                    n += 1;
                }
                summary.Add(("Sheets", SPL.SheetsNote(sheetRows.Count)));

                // --- 4. dimensions ---
                if (opt.Dims)
                {
                    var views = new List<View>();
                    foreach (object vid in sectionIds)
                    {
                        View v;
                        try
                        {
                            v = Doc.GetElement(RevitUtil.MakeId(Convert.ToInt64(vid, Py.Inv))) as View;
                        }
                        catch (Exception)
                        {
                            v = null;
                        }
                        if (v != null) views.Add(v);
                    }
                    if (views.Count > 0)
                    {
                        if (Advance("Step 4 of 4: Dimension Section")) throw new CancelledByUser();
                        step = RunPipelineStep("Step 4 - Dimension Section", new DimensionSectionCommand(), "dims",
                            new Dictionary<string, object>
                            {
                                { "views", views }, { "dim_type", opt.DimType }, { "rules", opt.Rules },
                            });
                        summary.Add(("Dimension Section", SPL.DimsNote(step.ok, step.why, step.res)));
                    }
                    else
                    {
                        summary.Add(("Dimension Section", SPL.DIMS_SKIPPED));
                    }
                }
            }
            catch (CancelledByUser)
            {
                cancelled = true;
            }
            finally
            {
                PipelineHandoff.Pipe = null;          // del sys._pymep_pipeline
                if (_pbar != null)
                {
                    try
                    {
                        _pbar.Dispose();
                    }
                    catch (Exception)
                    {
                    }
                }
                // Cancelled: take the whole run back. Otherwise collapse
                // everything into ONE undo step; if the group cannot be
                // assimilated (a step left something open), roll it back so
                // nothing is left half-done.
                try
                {
                    if (group.HasStarted() && !group.HasEnded())
                    {
                        if (cancelled)
                        {
                            group.RollBack();
                            undoNote = "CANCELLED - everything rolled back";
                        }
                        else
                        {
                            group.Assimilate();
                            undoNote = "one undo step";
                        }
                    }
                }
                catch (Exception ex)
                {
                    try
                    {
                        group.RollBack();
                        undoNote = Py.Fmt("ROLLED BACK - {0}", ex.Message);
                    }
                    catch (Exception)
                    {
                        undoNote = Py.Fmt("could not close the undo group: {0}", ex.Message);
                    }
                }
                group.Dispose();
            }

            // -----------------------------------------------------------------
            // 4. Summary
            // -----------------------------------------------------------------
            foreach (string line in SPL.SummaryLines(cancelled, undoNote, marks, ElemName(source), opt.Titleblock,
                                                     opt.Scale, summary))
                _out.PrintMd(line);
            if (sheetRows.Count > 0)
                _out.PrintTable(sheetRows, SPL.TABLE_COLUMNS);

            // Keep the output window open.
        }

        // _advance(label): move the bar on; true when the user has pressed Cancel.
        private bool Advance(string label)
        {
            _tick += 1;
            if (_pbar == null) return false;
            try
            {
                _pbar.Title = SPL.ProgressTitle(label);
                _pbar.UpdateProgress(Math.Min(_tick, _totalTicks), _totalTicks);
                return _pbar.Cancelled;
            }
            catch (Exception)
            {
                return false;
            }
        }

        // _run_step(label, folder, key, options): the owning button's command, headless.
        private (bool ok, string why, IDictionary<string, object> res) RunPipelineStep(
            string label, DcaCommand command, string key, Dictionary<string, object> options)
        {
            Dictionary<string, object> pipe = PipelineHandoff.Pipe;
            if (pipe == null)
            {
                pipe = new Dictionary<string, object>();
                PipelineHandoff.Pipe = pipe;
            }
            // Only this step's options are visible while it runs.
            SPL.PrepareStep(pipe, key, options);
            _out.PrintMd(Py.Fmt("## {0}", label));
            bool ok;
            string why;
            try
            {
                RunStep(command);
                ok = true;
                why = "";
            }
            catch (ScriptExit)
            {
                ok = false;
                why = SPL.STOPPED_EARLY;
            }
            catch (Exception ex)
            {
                ok = false;
                why = Py.Fmt("{0}", ex.Message);
            }
            return (ok, why, SPL.FinishStep(pipe, key));
        }
    }
}
