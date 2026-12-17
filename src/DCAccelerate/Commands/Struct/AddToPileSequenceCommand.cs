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
    /// Struct > Add to Pile Sequence (port of 12_Struct.panel/01_AddToPileSequence.pushbutton/script.py) -
    /// close missing numbers in a mark sequence by moving the piles above
    /// them down, with a browser preview first.
    ///
    /// WHAT it reads: every model element of the chosen category that has a
    /// Mark with a number in it, grouped by letter prefix (P1604 -> prefix P,
    /// number 1604). The order is the number alone; the letters and any zero
    /// padding are kept when a mark is rewritten. A mark with a suffix such
    /// as P1604-1, or without a number, is ignored and listed.
    ///
    /// SETS: each set of foundations starts at a new leading digit - P1001..
    /// is set 1 (1000-1999), P2001.. set 2, P6001.. set 6. One set is worked
    /// on at a time: the numbers typed must lie in it, only its piles move,
    /// and a move that would carry a pile past the set's last number is
    /// refused instead of spilling into the next set.
    ///
    /// WHAT it does: the numbers typed - 1605, 1606 or P1605-P1608 - are the
    /// MISSING ones. Every pile above a typed number moves down by one for
    /// each typed number below it, so the holes close and the order is kept:
    /// with 1605 and 1606 missing, P1607 becomes P1605, P1608 becomes P1606,
    /// P1609 becomes P1607 and so on, and the old top numbers come free for
    /// new piles. A typed number that is in use, or above the last pile, is
    /// refused. 'Fill every gap in the set' types them all for you.
    ///
    /// DUPLICATES move together and are flagged red. With the suffix box
    /// ticked every pile sharing a number gets -1, -2, ... in element id order,
    /// the first one included, at the number it ends up on; a suffix an
    /// ignored mark already carries there is skipped. That can run on its own
    /// with no numbers typed.
    ///
    /// PREVIEW IN BROWSER writes a self-contained page to the model's pyMEP
    /// folder and opens it. The Table tab is the full sequence in number
    /// order, renames in yellow, freed numbers in green, duplicate marks in
    /// red, remaining gaps in grey, ignored marks below. The Plan tab draws
    /// every pile where it stands (north up, internal metres), coloured by
    /// what happens to it, with the old and new mark and the change on hover,
    /// wheel zoom, drag pan and optional labels. APPLY renames in one transaction,
    /// highest number first so no two piles share a mark part-way through,
    /// (as the Python's docstring says; the code writes the LOWEST new number first, see apply_order)
    /// and writes a CSV of what changed.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class AddToPileSequenceCommand : DcaCommand
    {
        private const double FT_TO_M = 0.3048;

        // the script's module globals the dialog and write_preview read
        private Document _doc;
        private Dictionary<long, (double x, double y)> _points;

        // -----------------------------------------------------------------
        // 1. Every numbered mark in the model, by category
        // -----------------------------------------------------------------
        private static string MarkOf(Element el)
        {
            try
            {
                Parameter p = el.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                if (p == null || !p.HasValue)
                    return "";
                string s = p.AsString();
                return Py.Strip(Py.Fmt("{0}", !string.IsNullOrEmpty(s) ? s : ""));
            }
            catch (Exception)
            {
                return "";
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

            var byCategory = new Dictionary<string, List<(long id, string mark)>>();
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
                string mark = MarkOf(el);
                if (mark.Length == 0 || PS.ParseMark(mark) == null)
                    continue;
                long eid = RevitUtil.IdValue(el.Id);
                List<(long id, string mark)> list;
                if (!byCategory.TryGetValue(name, out list))
                {
                    list = new List<(long id, string mark)>();
                    byCategory[name] = list;
                }
                list.Add((eid, mark));
                (double x, double y)? xy = PlanXy(el);
                if (xy != null)
                    _points[eid] = xy.Value;
            }

            if (byCategory.Count == 0)
            {
                Forms.Alert("No model element in this document has a Mark with a " +
                            "number in it.", exitscript: true);
                throw Script.Exit();
            }

            List<string> categoryNames = Py.Sorted(byCategory.Keys,
                                                   n => (-byCategory[n].Count, n.ToLowerInvariant()));
            JObj settings = Config.LoadSettings();

            // ---------------------------------------------------------------
            // 2. The dialog
            // ---------------------------------------------------------------
            var win = new PileSequenceWindow(categoryNames, byCategory, settings,
                                             (p, ig, c, pre, b, show) => WritePreview(p, ig, c, pre, b, show));
            win.ShowDialog();
            if (win.Result == null)
                throw Script.Exit();
            PileSequenceWindow.SequenceResult res = win.Result;
            PS.Plan plan = res.Plan;
            try
            {
                settings[PileSequenceWindow.SETTINGS_CATEGORY] = res.Category;
                settings[PileSequenceWindow.SETTINGS_ALLGAPS] = res.AllGaps;
                settings[PileSequenceWindow.SETTINGS_SHOW] = res.Show;
                settings[PileSequenceWindow.SETTINGS_SUFFIX] = res.Suffix;
                Config.SaveSettings(settings);
            }
            catch (Exception)
            {
            }

            List<PS.Row> renames = PS.ApplyOrder(plan.Rows);
            if (renames.Count == 0)
            {
                Forms.Alert("Nothing to rename - no pile sits above the typed numbers and " +
                            "there are no duplicates to suffix.", title: "Add to Pile Sequence");
                throw Script.Exit();
            }

            // ---------------------------------------------------------------
            // 3. Rename - one transaction, lowest new number first
            // ---------------------------------------------------------------
            var done = new List<PS.Row>();
            var failed = new List<(PS.Row row, string why)>();
            using (var t = new Transaction(doc, Brand.Text(Py.Fmt("pyMEP: Add to pile sequence ({0} rename(s))",
                                                                  renames.Count))))   // lowest new number first - see apply_order
            {
                RevitUtil.Quiet(t);
                t.Start();
                try
                {
                    foreach (PS.Row r in renames)
                    {
                        try
                        {
                            Element el = doc.GetElement(RevitUtil.MakeId(r.Id.Value));
                            Parameter p = el != null ? el.get_Parameter(BuiltInParameter.ALL_MODEL_MARK) : null;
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
                    Forms.Alert(Py.Fmt("Failed, no marks changed:\n\n{0}", ex.Message), exitscript: true);
                    throw Script.Exit();
                }
            }

            // ---------------------------------------------------------------
            // 4. Report
            // ---------------------------------------------------------------
            string folder = Config.GetExportFolder(doc.Title);
            string csvPath = null;
            try
            {
                csvPath = Path.Combine(folder, Py.Fmt("pile_sequence_renames_{0}.csv", Stamp()));
                var sb = new StringBuilder();
                sb.Append("Id,Old mark,New mark,Result\r\n");
                foreach (PS.Row r in done)
                    sb.Append(Py.Fmt("{0},{1},{2},renamed\r\n", r.Id, r.Old, r.New));
                foreach ((PS.Row r, string why) in failed)
                    sb.Append(Py.Fmt("{0},{1},{2},FAILED: {3}\r\n", r.Id, r.Old, r.New, why.Replace(",", ";")));
                PyFile.Write(csvPath, sb.ToString(), "");
            }
            catch (Exception)
            {
                csvPath = null;
            }
            string record = null;
            try
            {
                record = WritePreview(plan, win.Ignored, res.Category, res.Prefix, res.Set, true, stem: "applied");
            }
            catch (Exception)
            {
                record = null;
            }

            string filledText = string.Join(", ", plan.Filled.Select(n => Py.Fmt("{0}", n)));
            string freedText = string.Join(", ", plan.Freed.Select(n => Py.Fmt("{0}", n)));
            int renamedCount = done.Count(r => r.Kind == "renamed");
            int suffixedCount = done.Count(r => r.Kind == "suffixed");
            output.PrintMd("### Add to Pile Sequence");
            output.PrintMd(Py.Fmt("**Category:** {0}  |  **Prefix:** {1}  |  **Set:** {6}  |  " +
                                  "**Filled:** {2}  |  **Freed at the top:** {8}  |  **Renamed:** " +
                                  "{3}  |  **Suffixed:** {7}  |  **Failed:** {4}  |  **Duplicate " +
                                  "numbers left:** {5}",
                                  res.Category, !string.IsNullOrEmpty(res.Prefix) ? res.Prefix : "(none)",
                                  filledText.Length > 0 ? filledText : "nothing",
                                  renamedCount,
                                  failed.Count, plan.DuplicatesAfter.Count,
                                  res.Set != null ? Py.Fmt("{0}-{1}", res.Set.Value.low, res.Set.Value.high) : "-",
                                  suffixedCount,
                                  freedText.Length > 0 ? freedText : "none"));
            var rows = new List<object[]>();
            foreach (PS.Row r in Py.Sorted(done, r => (r.NumberNew, r.New)))
                rows.Add(new object[]
                {
                    output.Linkify(RevitUtil.MakeId(r.Id.Value)), r.Old, r.New,
                    r.Kind == "suffixed" ? "suffixed (duplicate)" : "renamed"
                });
            foreach ((PS.Row r, string why) in failed)
                rows.Add(new object[]
                {
                    output.Linkify(RevitUtil.MakeId(r.Id.Value)), r.Old, r.New, Py.Fmt("FAILED: {0}", why)
                });
            output.PrintTable(rows, new[] { "Id", "Old mark", "New mark", "Result" });
            if (plan.DuplicatesAfter.Count > 0)
                output.PrintMd(Py.Fmt("- Duplicate numbers remain: {0}. They moved together; " +
                                      "sort them out by hand.",
                                      string.Join(", ", Py.Sorted(plan.DuplicatesAfter, kv => kv.Key)
                                                          .Select(kv => Py.Fmt("{0} (x{1})", kv.Key, kv.Value)))));
            foreach (string p in new[] { csvPath, record })
                if (!string.IsNullOrEmpty(p))
                    output.PrintMd(Py.Fmt("Report: `{0}`", p));

            Forms.Alert(Py.Fmt("Add to Pile Sequence\n\nFilled {0}; {5} now free at the top.\n" +
                               "{1} pile(s) renamed, {4} duplicate(s) suffixed, {2} failed.{3}",
                               filledText.Length > 0 ? filledText : "nothing",
                               renamedCount, failed.Count,
                               plan.DuplicatesAfter.Count > 0
                                   ? Py.Fmt("\n\n{0} duplicate number(s) remain - see the output window.",
                                            plan.DuplicatesAfter.Count)
                                   : "",
                               suffixedCount,
                               freedText.Length > 0 ? freedText : "nothing"),
                        title: "Add to Pile Sequence");
        }

        private string WritePreview(PS.Plan plan, List<PS.IgnoredMark> ignored, string category, string prefix,
                                    (long low, long high)? bounds, bool showUnchanged, string stem = "preview")
        {
            string folder = Config.GetExportFolder(_doc.Title);
            if (!Directory.Exists(folder))
                Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, Py.Fmt("pile_sequence_{0}_{1}.html", stem, Stamp()));
            var points = new Dictionary<long, (double x, double y)>();
            foreach (PS.Row r in plan.Rows)
                if (r.Id != null && _points.ContainsKey(r.Id.Value))
                    points[r.Id.Value] = _points[r.Id.Value];
            string html = PS.PreviewHtml(
                Py.Fmt("Pile sequence - {0}", _doc.Title),
                new List<(string key, string value)>
                {
                    ("Category", category), ("Prefix", !string.IsNullOrEmpty(prefix) ? prefix : "(none)"),
                    ("Set", bounds != null ? Py.Fmt("{0}-{1}", bounds.Value.low, bounds.Value.high) : "-"),
                    ("Written", DateTime.Now.ToString("yyyy-MM-dd HH:mm", Py.Inv))
                },
                plan, ignored: ignored, showUnchanged: showUnchanged,
                points: points);
            PyFile.Write(path, html, "\n");
            return path;
        }
    }
}
