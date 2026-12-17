using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using DCAccelerate.UI;
using SS = DCAccelerate.Lib.SheetSetup;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Chamber Drawing Setup > Sheet Setup (port of
    /// 04_Chambers.panel/03_SheetSetup.pushbutton/script.py): lay chamber
    /// plans and sections out on the open sheet.
    ///
    /// Run it on a SHEET. One dialog asks which chambers (a tick list of
    /// chamber Marks with a search box), the view templates for plans and
    /// sections, the viewport type, the scale and the spacing. Then, per
    /// ticked chamber, one row: the plan view(s) first, then the sections in
    /// SIDE letter order, left to right from the sheet's top-left; a row that
    /// would pass the right edge wraps; the next chamber starts below the
    /// tallest view of the row plus the title room. Views already on a sheet
    /// are skipped and reported. Values are remembered in Settings.
    ///
    /// Sheets Full Pipeline runs it headless: the options come from
    /// PipelineHandoff.Pipe["sheet"] (sheet, keys, scale), the summary goes
    /// back to PipelineHandoff.Pipe["out_sheet"] (placed, skipped, below,
    /// missing).
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class SheetSetupCommand : DcaCommand
    {
        private const double MM_PER_FOOT = 304.8;

        private static readonly ViewType[] PLAN_TYPES =
        {
            ViewType.FloorPlan, ViewType.CeilingPlan, ViewType.EngineeringPlan, ViewType.AreaPlan,
        };

        private static string Name(Element el)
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

        private static string SheetLabel(ViewSheet sh)
        {
            string num;
            try
            {
                num = sh.SheetNumber ?? "";
            }
            catch (Exception)
            {
                num = "";
            }
            return SheetSetupLogic.SheetLabel(num, Name(sh));
        }

        // The sheet number a view already sits on ("" when unplaced).
        private static string SheetOf(View v)
        {
            try
            {
                Parameter p = v.get_Parameter(BuiltInParameter.VIEWPORT_SHEET_NUMBER);
                if (p != null && p.HasValue) return Py.Strip(p.AsString() ?? "");
            }
            catch (Exception)
            {
            }
            return "";
        }

        protected override void Run()
        {
            Output output = Script.GetOutput();

            // ---------------------------------------------------------------
            // Pre-flight: a sheet must be open
            // ---------------------------------------------------------------
            // Sheets Full Pipeline drives this command headless: options arrive
            // in the hand-off dictionary, the outcome goes back the same way.
            Dictionary<string, object> pipe = PipelineHandoff.PipeOrEmpty;
            object headlessObj = Py.Get(pipe, "sheet", null);
            IDictionary<string, object> headless = Py.Truthy(headlessObj)
                ? (IDictionary<string, object>)headlessObj : null;

            object sheetObj;
            if (headless != null)
            {
                if (!headless.TryGetValue("sheet", out sheetObj)) throw new KeyError("'sheet'");
            }
            else
            {
                sheetObj = Doc.ActiveView;
            }
            var sheet = sheetObj as ViewSheet;
            if (sheet == null)
            {
                Forms.Alert("Open the SHEET first.\n\n" +
                            "Sheet Setup places chamber plans and sections on the " +
                            "sheet you are looking at.", exitscript: true);
                throw Script.Exit();
            }

            // ---------------------------------------------------------------
            // 1. Chamber views in the project, grouped by chamber key
            // ---------------------------------------------------------------
            var viewByName = new Dictionary<string, View>(StringComparer.Ordinal);
            var viewList = new List<(string name, string kind)>();
            var planTemplates = new Dictionary<string, View>(StringComparer.Ordinal);
            var sectionTemplates = new Dictionary<string, View>(StringComparer.Ordinal);
            foreach (Element el in new FilteredElementCollector(Doc).OfClass(typeof(View)))
            {
                var v = (View)el;
                ViewType vt;
                try
                {
                    vt = v.ViewType;
                }
                catch (Exception)
                {
                    continue;
                }
                string kind;
                if (PLAN_TYPES.Contains(vt)) kind = "plan";
                else if (vt == ViewType.Section) kind = "section";
                else continue;
                string nm = Name(v);
                if (string.IsNullOrEmpty(nm) || nm == "?") continue;
                bool isTemplate;
                try
                {
                    isTemplate = v.IsTemplate;
                }
                catch (Exception)
                {
                    isTemplate = false;
                }
                if (isTemplate)
                {
                    Py.SetDefault(kind == "plan" ? planTemplates : sectionTemplates, nm, v);
                    continue;
                }
                Py.SetDefault(viewByName, nm, v);
                viewList.Add((nm, kind));
            }

            // Viewport types (the title style under each view).
            var viewportTypes = new Dictionary<string, Element>(StringComparer.Ordinal);
            IList<Element> vpts;
            try
            {
                vpts = new FilteredElementCollector(Doc)
                    .OfCategory(BuiltInCategory.OST_Viewports)
                    .WhereElementIsElementType().ToElements();
            }
            catch (Exception)
            {
                vpts = new List<Element>();
            }
            foreach (Element vpt in vpts)
            {
                string tnm;
                try
                {
                    tnm = vpt.Name;   // Element.Name.GetValue(_vt)
                }
                catch (Exception)
                {
                    tnm = Name(vpt);
                }
                if (!string.IsNullOrEmpty(tnm) && tnm != "?")
                    Py.SetDefault(viewportTypes, tnm, vpt);
            }

            var knownMarks = new List<string>();
            var knownSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (Element fi in new FilteredElementCollector(Doc).OfClass(typeof(FamilyInstance))
                         .WhereElementIsNotElementType().ToElements())
            {
                string mk;
                try
                {
                    if (!(fi.Location is LocationPoint)) continue;
                    Parameter p = fi.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                    mk = p != null ? p.AsString() : null;
                }
                catch (Exception)
                {
                    mk = null;
                }
                if (!string.IsNullOrEmpty(mk) && Py.Strip(mk).Length > 0)
                {
                    if (knownSet.Add(Py.Strip(mk))) knownMarks.Add(Py.Strip(mk));
                }
            }

            Dictionary<string, SS.ViewGroup> groups = SS.GroupChamberViews(viewList, knownMarks);
            if (groups.Count == 0)
            {
                Forms.Alert("No chamber views found.\n\n" +
                            "Sheet Setup looks for plan views and '... SIDE A' sections " +
                            "whose names carry a chamber Mark. Run Chamber Plans / " +
                            "Create Sections first.",
                            exitscript: true);
                throw Script.Exit();
            }

            // Rows for the dialog: label, key, and whether anything is left to place.
            var rows = new List<SheetSetupLogic.Row>();
            foreach (string key in Py.Sorted(groups.Keys, k => SS.NaturalKey(k)))
                rows.Add(SheetSetupLogic.BuildRow(key, groups[key], n => SheetOf(viewByName[n])));

            // ---------------------------------------------------------------
            // 2. The dialog (or the pipeline's options)
            // ---------------------------------------------------------------
            JObj settings = Config.LoadSettings();
            SheetSetupLogic.Options opt;
            List<string> missing;
            if (headless != null)
            {
                JObj rem = SS.SheetSettings(settings);
                object keysObj;
                if (!headless.TryGetValue("keys", out keysObj)) throw new KeyError("'keys'");
                var askedKeys = ((IEnumerable<string>)keysObj).ToList();
                var res = SheetSetupLogic.HeadlessOptions(rem, askedKeys, Py.Get(headless, "scale", null),
                                                          groups.Keys);
                opt = res.opt;
                missing = res.missing;
                if (opt.Keys.Count == 0)
                {
                    Forms.Alert(SheetSetupLogic.NothingToPlaceMessage(SheetLabel(sheet), askedKeys),
                                exitscript: true);
                    throw Script.Exit();
                }
            }
            else
            {
                missing = new List<string>();
                var win = new SheetSetupWindow(
                    rows, SS.SheetSettings(settings),
                    Py.Fmt("Sheet {0}. One row per chamber: plan first, then its sections A, B, C...",
                           SheetLabel(sheet)),
                    Py.Sorted(planTemplates.Keys), Py.Sorted(sectionTemplates.Keys),
                    Py.Sorted(viewportTypes.Keys));
                win.ShowDialog();
                if (win.Result == null) throw Script.Exit();
                opt = win.Result;
            }
            try
            {
                SheetSetupLogic.StoreOptions(settings, opt);
                Config.SaveSettings(settings);
            }
            catch (Exception)
            {
            }

            // ---------------------------------------------------------------
            // 3. Place: scale the views, drop the viewports, then lay them out in rows
            // ---------------------------------------------------------------
            var results = new List<(string key, string name, string note)>();
            var scaleNotes = new List<(string name, string why)>();
            var templateNotes = new List<(string name, string why)>();
            int templated = 0;
            View planTmpl = Py.Truthy(opt.PlanTemplate) ? Py.Get(planTemplates, opt.PlanTemplate, null) : null;
            View sectionTmpl = Py.Truthy(opt.SectionTemplate)
                ? Py.Get(sectionTemplates, opt.SectionTemplate, null) : null;
            Element vpType = Py.Truthy(opt.ViewportType) ? Py.Get(viewportTypes, opt.ViewportType, null) : null;
            var vpTypeNotes = new List<(string name, string why)>();
            int placedTotal = 0;
            int skippedTotal = 0;
            int below = 0;

            BoundingBoxUV outline = sheet.Outline;
            double sheetW = outline.Max.U - outline.Min.U;
            double sheetH = outline.Max.V - outline.Min.V;
            double ox = outline.Min.U, oy = outline.Min.V;

            using (var t = new Transaction(Doc, Brand.Text(Py.Fmt("pyMEP: Sheet setup ({0} chamber(s))",
                                                                   opt.Keys.Count))))
            {
                RevitUtil.Quiet(t);
                t.Start();
                try
                {
                    // (a) which views go where, and their scale
                    var plan = new List<(string key, List<(string name, View view)> todo)>();
                    foreach (string key in opt.Keys)
                    {
                        var todo = new List<(string name, View view)>();
                        foreach (string nm in SS.OrderedViews(groups[key]))
                        {
                            View v = Py.Get(viewByName, nm, null);
                            if (v == null)
                            {
                                results.Add((key, nm, "view not found"));
                                skippedTotal += 1;
                                continue;
                            }
                            string on = SheetOf(v);
                            if (Py.Truthy(on))
                            {
                                results.Add((key, nm, Py.Fmt("skipped - already on sheet {0}", on)));
                                skippedTotal += 1;
                                continue;
                            }
                            bool can;
                            try
                            {
                                can = Viewport.CanAddViewToSheet(Doc, sheet.Id, v.Id);
                            }
                            catch (Exception)
                            {
                                can = true;
                            }
                            if (!can)
                            {
                                results.Add((key, nm, "skipped - Revit will not place this view on this sheet"));
                                skippedTotal += 1;
                                continue;
                            }
                            View tmpl = v.ViewType == ViewType.Section ? sectionTmpl : planTmpl;
                            if (tmpl != null)
                            {
                                try
                                {
                                    if (v.ViewTemplateId != tmpl.Id)
                                        v.ViewTemplateId = tmpl.Id;
                                    templated += 1;
                                }
                                catch (Exception ex)
                                {
                                    templateNotes.Add((nm, Py.Fmt("{0}", ex.Message)));
                                }
                            }
                            try
                            {
                                if (v.Scale != opt.Scale)
                                    v.Scale = checked((int)opt.Scale);
                            }
                            catch (Exception ex)
                            {
                                scaleNotes.Add((nm, Py.Fmt("{0}", ex.Message)));
                            }
                            todo.Add((nm, v));
                        }
                        if (todo.Count > 0)
                            plan.Add((key, todo));
                    }
                    try
                    {
                        Doc.Regenerate();
                    }
                    catch (Exception)
                    {
                    }

                    // (b) create the viewports at the origin, then measure them
                    var vpRows = new List<List<(string key, string name, Viewport vp)>>();
                    var sizeRows = new List<List<(double w, double h)>>();
                    foreach (var entry in plan)
                    {
                        string key = entry.key;
                        var vps = new List<(string key, string name, Viewport vp)>();
                        foreach (var item in entry.todo)
                        {
                            string nm = item.name;
                            Viewport vp;
                            try
                            {
                                vp = Viewport.Create(Doc, sheet.Id, item.view.Id, new XYZ(0, 0, 0));
                            }
                            catch (Exception ex)
                            {
                                results.Add((key, nm, Py.Fmt("place failed: {0}", ex.Message)));
                                skippedTotal += 1;
                                continue;
                            }
                            if (vp == null)
                            {
                                results.Add((key, nm, "place failed: no viewport"));
                                skippedTotal += 1;
                                continue;
                            }
                            if (vpType != null)
                            {
                                try
                                {
                                    if (vp.GetTypeId() != vpType.Id)
                                        vp.ChangeTypeId(vpType.Id);
                                }
                                catch (Exception ex)
                                {
                                    vpTypeNotes.Add((nm, Py.Fmt("{0}", ex.Message)));
                                }
                            }
                            vps.Add((key, nm, vp));
                        }
                        if (vps.Count > 0)
                            vpRows.Add(vps);
                    }
                    try
                    {
                        Doc.Regenerate();
                    }
                    catch (Exception)
                    {
                    }
                    foreach (var vps in vpRows)
                    {
                        var sizes = new List<(double w, double h)>();
                        foreach (var item in vps)
                        {
                            double w, h;
                            try
                            {
                                Outline ol = item.vp.GetBoxOutline();
                                w = ol.MaximumPoint.X - ol.MinimumPoint.X;
                                h = ol.MaximumPoint.Y - ol.MinimumPoint.Y;
                            }
                            catch (Exception)
                            {
                                w = 0.0;
                                h = 0.0;
                            }
                            sizes.Add((w, h));
                        }
                        sizeRows.Add(sizes);
                    }

                    // (c) lay them out and move each viewport onto its spot
                    var laid = SS.Layout(
                        sizeRows.Select(r => (IEnumerable<(double w, double h)>)r), sheetW, sheetH,
                        opt.Left / MM_PER_FOOT, opt.Top / MM_PER_FOOT,
                        opt.Gap / MM_PER_FOOT, opt.Gap / MM_PER_FOOT,
                        opt.Label / MM_PER_FOOT);
                    below = laid.below;
                    for (int r = 0; r < Math.Min(vpRows.Count, laid.centres.Count); r++)
                    {
                        var vps = vpRows[r];
                        var cs = laid.centres[r];
                        for (int i = 0; i < Math.Min(vps.Count, cs.Count); i++)
                        {
                            string key = vps[i].key, nm = vps[i].name;
                            double cx = cs[i].cx, cy = cs[i].cy;
                            try
                            {
                                vps[i].vp.SetBoxCenter(new XYZ(ox + cx, oy + cy, 0.0));
                                results.Add((key, nm, SheetSetupLogic.PlacedNote(cx, cy)));
                                placedTotal += 1;
                            }
                            catch (Exception ex)
                            {
                                results.Add((key, nm, Py.Fmt("placed but could not be moved: {0}", ex.Message)));
                                placedTotal += 1;
                            }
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

            // ---------------------------------------------------------------
            // 4. Report
            // ---------------------------------------------------------------
            output.PrintMd("### Chamber sheet setup");
            foreach (string line in SheetSetupLogic.ReportHeader(SheetLabel(sheet), opt, placedTotal, skippedTotal,
                                                                 templated, sheetW, sheetH))
                output.PrintMd(line);
            if (vpTypeNotes.Count > 0)
            {
                output.PrintMd(Py.Fmt("**{0} viewport(s) kept their type:**", vpTypeNotes.Count));
                foreach (var n in vpTypeNotes)
                    output.PrintMd(Py.Fmt("- {0}: {1}", n.name, n.why));
            }
            if (templateNotes.Count > 0)
            {
                output.PrintMd(Py.Fmt("**{0} view(s) did not take the template:**", templateNotes.Count));
                foreach (var n in templateNotes)
                    output.PrintMd(Py.Fmt("- {0}: {1}", n.name, n.why));
            }
            if (below != 0)
            {
                output.PrintMd(Py.Fmt("**{0} view(s) fall below the bottom edge of the sheet** - " +
                                      "the rows did not fit. Move them, use a larger sheet, or " +
                                      "place fewer chambers per sheet.", below));
            }
            if (scaleNotes.Count > 0)
            {
                output.PrintMd(Py.Fmt("**{0} view(s) kept their own scale** (a view template " +
                                      "locks it or Revit refused):", scaleNotes.Count));
                foreach (var n in scaleNotes)
                    output.PrintMd(Py.Fmt("- {0}: {1}", n.name, n.why));
            }
            output.PrintTable(results.Select(r => new object[] { r.key, r.name, r.note }).ToList(),
                              new[] { "Chamber", "View", "Result" });

            if (missing.Count > 0)
                output.PrintMd(Py.Fmt("- No plan or section view found for: {0}", string.Join(", ", missing)));
            if (headless != null)
            {
                pipe["out_sheet"] = new Dictionary<string, object>
                {
                    { "placed", placedTotal },
                    { "skipped", skippedTotal },
                    { "below", below },
                    { "missing", missing },
                };
            }

            // Keep the output window open.
        }
    }
}
