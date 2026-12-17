using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using DCAccelerate.UI;
using PS = DCAccelerate.Lib.PileSequence;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Struct > Number Unmarked Piles (port of 12_Struct.panel/02_NumberUnmarkedPiles.pushbutton/script.py) -
    /// give every pile with an empty Mark a number in a set of the pile
    /// sequence, with a browser preview first.
    ///
    /// WHAT it reads: every model element of the chosen category (Structural
    /// Foundations by default) whose Mark is empty, and the numbered marks of
    /// the same category - grouped by letter prefix (P1604 -> prefix P) and by
    /// set, one leading digit each: P1001.. is set 1 (1000-1999), P2001.. set 2.
    /// Marks with a suffix such as P1608-1 hold their number.
    ///
    /// WHAT it does: the unmarked piles - all of them, or only the ones
    /// selected in the model - take numbers in the chosen set, with the set's
    /// prefix and zero padding. By default the numbers go ABOVE the highest
    /// number in the set (a set nobody is numbered in yet starts at x001). The
    /// other option uses the GAPS in the sequence first - the unused numbers
    /// between the set's lowest and highest pile, lowest first - and then goes
    /// above the highest. A set that runs out of numbers is refused, never
    /// spilled into the next one. The piles take their numbers in the order
    /// they were placed (element id), west to east, or north to south.
    ///
    /// PREVIEW IN BROWSER writes the same page as Add to Pile Sequence - the
    /// table in number order and a plan of the piles - with the newly numbered
    /// piles in blue. APPLY writes the marks in one transaction, selects the
    /// piles and writes a CSV of what was done.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class NumberUnmarkedPilesCommand : DcaCommand
    {
        private const double FT_TO_M = 0.3048;

        // the script's module globals write_preview reads
        private Document _doc;
        private Dictionary<long, (double x, double y)> _points;

        // -----------------------------------------------------------------
        // 1. The piles: empty marks to number, numbered marks to number around
        // -----------------------------------------------------------------
        private static Parameter MarkParam(Element el)
        {
            try
            {
                return el.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// (x, y) in metres of where the pile stands: its location point,
        /// else the centre of its bounding box; None when neither reads.
        /// </summary>
        private static (double x, double y)? PlanXy(Element el)
        {
            try
            {
                // getattr(el.Location, "Point", None): only a point location has one
                var lp = el.Location as LocationPoint;
                XYZ pt = lp != null ? lp.Point : null;
                if (pt != null)
                    return (pt.X * FT_TO_M, pt.Y * FT_TO_M);
            }
            catch (Exception)
            {
            }
            try
            {
                BoundingBoxXYZ bb = el.get_BoundingBox(null);
                if (bb != null)
                    return ((bb.Min.X + bb.Max.X) * 0.5 * FT_TO_M,
                            (bb.Min.Y + bb.Max.Y) * 0.5 * FT_TO_M);
            }
            catch (Exception)
            {
            }
            return null;
        }

        private static string Stamp()
        {
            return DateTime.Now.ToString("yyyyMMdd_HHmmss", Py.Inv);
        }

        protected override void Run()
        {
            Output output = Script.GetOutput();
            Document doc = Doc;
            _doc = doc;

            var numbered = new Dictionary<string, List<(long id, string mark)>>();   // category -> [(id, mark)] with a number in the mark
            var unmarked = new Dictionary<string, List<long>>();                    // category -> [id] with an empty, writable mark
            _points = new Dictionary<long, (double x, double y)>();
            foreach (Element el in new FilteredElementCollector(doc).WhereElementIsNotElementType())
            {
                string name;
                try
                {
                    Category cat = el.Category;
                    if (cat == null || cat.CategoryType != CategoryType.Model)
                        continue;
                    name = Py.Fmt("{0}", cat.Name);
                }
                catch (Exception)
                {
                    continue;
                }
                Parameter p = MarkParam(el);
                if (p == null)
                    continue;
                string mark;
                try
                {
                    string s = p.HasValue ? p.AsString() : null;
                    mark = p.HasValue ? Py.Strip(Py.Fmt("{0}", !string.IsNullOrEmpty(s) ? s : "")) : "";
                }
                catch (Exception)
                {
                    continue;
                }
                long eid = RevitUtil.IdValue(el.Id);
                if (mark.Length == 0)
                {
                    if (p.IsReadOnly)
                        continue;
                    List<long> ids;
                    if (!unmarked.TryGetValue(name, out ids))
                    {
                        ids = new List<long>();
                        unmarked[name] = ids;
                    }
                    ids.Add(eid);
                }
                else if (PS.ParseMark(mark) != null)
                {
                    List<(long id, string mark)> marks;
                    if (!numbered.TryGetValue(name, out marks))
                    {
                        marks = new List<(long id, string mark)>();
                        numbered[name] = marks;
                    }
                    marks.Add((eid, mark));
                }
                else
                {
                    continue;
                }
                (double x, double y)? xy = PlanXy(el);
                if (xy != null)
                    _points[eid] = xy.Value;
            }

            if (unmarked.Count == 0)
            {
                Forms.Alert("No model element in this document has an empty Mark - " +
                            "there is nothing to number.", exitscript: true);
                throw Script.Exit();
            }

            HashSet<long> selected;
            try
            {
                selected = new HashSet<long>(UiDoc.Selection.GetElementIds().Select(RevitUtil.IdValue));
            }
            catch (Exception)
            {
                selected = new HashSet<long>();
            }

            List<string> categoryNames = Py.Sorted(unmarked.Keys,
                                                   n => (n != PileNumberWindow.DEFAULT_CATEGORY, n.ToLowerInvariant()));
            JObj settings = Config.LoadSettings();

            // ---------------------------------------------------------------
            // 2. The dialog
            // ---------------------------------------------------------------
            var win = new PileNumberWindow(categoryNames, numbered, unmarked, _points, selected, settings,
                                           (p, ig, c) => WritePreview(p, ig, c));
            win.ShowDialog();
            if (win.Result == null)
                throw Script.Exit();
            PileNumberWindow.NumberResult res = win.Result;
            PS.Plan plan = res.Plan;
            try
            {
                settings[PileNumberWindow.SETTINGS_CATEGORY] = res.Category;
                settings[PileNumberWindow.SETTINGS_MODE] = res.Mode;
                settings[PileNumberWindow.SETTINGS_ORDER] = res.Order;
                Config.SaveSettings(settings);
            }
            catch (Exception)
            {
            }

            // ---------------------------------------------------------------
            // 3. Write the marks - one transaction
            // ---------------------------------------------------------------
            List<PS.Row> todo = Py.Sorted(plan.Rows.Where(r => r.Kind == "numbered"), r => r.NumberNew);
            var done = new List<PS.Row>();
            var failed = new List<(PS.Row row, string why)>();
            using (var t = new Transaction(doc, Brand.Text(Py.Fmt("pyMEP: Number unmarked piles ({0})", todo.Count))))
            {
                RevitUtil.Quiet(t);
                t.Start();
                try
                {
                    foreach (PS.Row r in todo)
                    {
                        try
                        {
                            Element el = doc.GetElement(RevitUtil.MakeId(r.Id.Value));
                            Parameter p = el != null ? MarkParam(el) : null;
                            if (p == null)
                            {
                                failed.Add((r, "element or Mark not found"));
                                continue;
                            }
                            if (p.IsReadOnly)
                            {
                                failed.Add((r, "Mark is read-only"));
                                continue;
                            }
                            if (p.Set(r.New))
                                done.Add(r);
                            else
                                failed.Add((r, "Set refused"));
                        }
                        catch (Exception ex)
                        {
                            failed.Add((r, Py.Fmt("{0}", ex.Message)));
                        }
                    }
                    t.Commit();
                }
                catch (Exception ex)
                {
                    t.RollBack();
                    Forms.Alert(Py.Fmt("Failed, no marks written:\n\n{0}", ex.Message), exitscript: true);
                    throw Script.Exit();
                }
            }

            try
            {
                var ids = new List<ElementId>();
                foreach (PS.Row r in done)
                    ids.Add(RevitUtil.MakeId(r.Id.Value));
                UiDoc.Selection.SetElementIds(ids);
            }
            catch (Exception)
            {
            }

            // ---------------------------------------------------------------
            // 4. Report
            // ---------------------------------------------------------------
            string folder = Config.GetExportFolder(doc.Title);
            string csvPath = null;
            try
            {
                if (!Directory.Exists(folder))
                    Directory.CreateDirectory(folder);
                csvPath = Path.Combine(folder, Py.Fmt("pile_numbering_{0}.csv", Stamp()));
                var sb = new StringBuilder();
                sb.Append("Id,New mark,Result\r\n");
                foreach (PS.Row r in done)
                    sb.Append(Py.Fmt("{0},{1},numbered\r\n", r.Id, r.New));
                foreach ((PS.Row r, string why) in failed)
                    sb.Append(Py.Fmt("{0},{1},FAILED: {2}\r\n", r.Id, r.New, why.Replace(",", ";")));
                PyFile.Write(csvPath, sb.ToString(), "");
            }
            catch (Exception)
            {
                csvPath = null;
            }
            string record = null;
            try
            {
                record = WritePreview(plan, res.Ignored, res.Category, stem: "applied");
            }
            catch (Exception)
            {
                record = null;
            }

            (long low, long high) b = plan.Bounds.Value;
            output.PrintMd("### Number Unmarked Piles");
            output.PrintMd(Py.Fmt("**Category:** {0}  |  **Set:** {1}-{2}  |  **Numbers:** {3}  |  " +
                                  "**Numbered:** {4}  |  **Failed:** {5}",
                                  res.Category, b.low, b.high,
                                  res.Mode == "gaps" ? "gaps first, then above the highest" : "above the highest",
                                  done.Count, failed.Count));
            output.PrintMd(PS.NumberingText(plan, plan.Prefix, plan.Width));
            var rows = new List<object[]>();
            foreach (PS.Row r in done)
                rows.Add(new object[] { output.Linkify(RevitUtil.MakeId(r.Id.Value)), r.New, "numbered" });
            foreach ((PS.Row r, string why) in failed)
                rows.Add(new object[] { output.Linkify(RevitUtil.MakeId(r.Id.Value)), r.New, Py.Fmt("FAILED: {0}", why) });
            output.PrintTable(rows, new[] { "Id", "New mark", "Result" });
            foreach (string path in new[] { csvPath, record })
                if (!string.IsNullOrEmpty(path))
                    output.PrintMd(Py.Fmt("Report: `{0}`", path));
            Forms.Alert(Py.Fmt("Number Unmarked Piles\n\n{0} pile(s) numbered{1}.\n\n{2}\n\nThe piles are " +
                               "selected; one undo step reverses it.",
                               done.Count, failed.Count > 0 ? Py.Fmt(", {0} failed - see the output window", failed.Count) : "",
                               PS.NumberingText(plan, plan.Prefix, plan.Width)),
                        title: "Number Unmarked Piles");
        }

        private string WritePreview(PS.Plan plan, List<PS.IgnoredMark> ignored, string category, string stem = "preview")
        {
            string folder = Config.GetExportFolder(_doc.Title);
            if (!Directory.Exists(folder))
                Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, Py.Fmt("pile_numbering_{0}_{1}.html", stem, Stamp()));
            (long low, long high) b = plan.Bounds.Value;
            var points = new Dictionary<long, (double x, double y)>();
            foreach (PS.Row r in plan.Rows)
                if (r.Id != null && _points.ContainsKey(r.Id.Value))
                    points[r.Id.Value] = _points[r.Id.Value];
            string html = PS.PreviewHtml(
                Py.Fmt("Number unmarked piles - {0}", _doc.Title),
                new List<(string key, string value)>
                {
                    ("Category", category), ("Prefix", !string.IsNullOrEmpty(plan.Prefix) ? plan.Prefix : "(none)"),
                    ("Set", Py.Fmt("{0}-{1}", b.low, b.high)),
                    ("Written", DateTime.Now.ToString("yyyy-MM-dd HH:mm", Py.Inv))
                },
                plan, ignored: ignored, showUnchanged: true,
                points: points);
            PyFile.Write(path, html, "\n");
            return path;
        }
    }
}
