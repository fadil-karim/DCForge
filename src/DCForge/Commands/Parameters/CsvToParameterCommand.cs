using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using DCForge.Core;
using DCForge.Framework;
using DCForge.Lib;
using DCForge.UI;

namespace DCForge.Commands
{
    /// <summary>
    /// Parameters > CSV to Parameter (port of
    /// 05_Parameters.panel/CsvToParameter.pushbutton/script.py) - set one
    /// instance parameter on the elements of a category from a CSV file,
    /// matching rows to elements on a key.
    ///
    /// The dialog (CsvParamsWindow) asks for:
    ///   1. the category (and whether to keep to the current selection),
    ///   2. the CSV file,
    ///   3. the element parameter and the CSV column that identify an element
    ///      - Mark against the CSV's Mark column, say,
    ///   4. the element parameter to set and the CSV column with its values -
    ///      Peak Load from a "Peak Load" column.
    ///
    /// It counts the matches as the choices change, "Preview in browser" opens
    /// a page with every element's current and new value plus the CSV rows no
    /// element claimed, and Apply writes the values in one transaction.
    ///
    /// Values: text parameters take the cell as it is; whole-number parameters
    /// need a whole number; Yes/No takes yes/no/true/false/1/0; measured
    /// parameters read the cell in the project's display units for that
    /// parameter (1250 into a kN parameter is 1250 kN) and accept a unit
    /// suffix Revit understands.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class CsvToParameterCommand : DcfCommand
    {
        public const string DEFAULT_CATEGORY = "Structural Foundations";
        public const string ELEMENT_ID = "Element Id";

        public const string S_CATEGORY = "csv_params_category";
        public const string S_MATCH = "csv_params_match";
        public const string S_SET = "csv_params_set";
        public const string S_CSV = "csv_params_csv";
        public const string S_KEYCOL = "csv_params_key_col";
        public const string S_VALCOL = "csv_params_value_col";
        public const string S_IGNORECASE = "csv_params_ignore_case";
        public const string S_SKIPBLANK = "csv_params_skip_blank";
        public const string S_SHOW = "csv_params_show_unchanged";

        // -----------------------------------------------------------------
        // 2. Parameters - the helpers live in ParamRw
        // -----------------------------------------------------------------

        internal static string ReadParam(Document doc, Element el, string name)
        {
            if (name == ELEMENT_ID)
                return Py.Str(RevitUtil.IdValue(el.Id));
            Parameter p;
            try
            {
                p = el.LookupParameter(name);
            }
            catch (Exception)
            {
                p = null;
            }
            return p != null ? ParamRw.AsText(p, doc) : "";
        }

        internal static string ElementLabel(Element el)
        {
            try
            {
                // getattr(el, "Symbol", None): family instances (and their kin) have one
                FamilySymbol sym = el is FamilyInstance ? ((FamilyInstance)el).Symbol : null;
                if (sym != null)
                    return Py.Fmt("{0} : {1}", sym.FamilyName, el.Name);
            }
            catch (Exception) { }
            try
            {
                // el.Name raised AttributeError under IronPython on rooms, spaces, areas and HVAC zones
                // (a setter-only Name), so they are labelled "element" - kept as pyMEP behaved.
                return Py.Fmt("{0}", RevitUtil.IpyName(el));
            }
            catch (Exception)
            {
                return "element";
            }
        }

        private static string Stamp()
        {
            return DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        }

        internal static string WritePreview(Document doc, CsvParams.Plan plan, CsvParams.Lookup lookup,
                                            IEnumerable<(string, string)> meta, string matchLabel, string setLabel,
                                            bool showUnchanged, string stem = "preview")
        {
            string folder = Config.GetExportFolder(doc.Title);
            if (!Directory.Exists(folder))
                Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, Py.Fmt("csv_to_parameter_{0}_{1}.html", stem, Stamp()));
            string html = CsvParams.PreviewHtml(Py.Fmt("CSV to Parameter - {0}", doc.Title), meta, plan,
                                                lookup, showUnchanged: showUnchanged,
                                                matchLabel: matchLabel, setLabel: setLabel);
            // io.open(path, "w", encoding="utf-8", newline="\n"): no BOM, LF kept
            File.WriteAllText(path, html, new UTF8Encoding(false));
            return path;
        }

        /// <summary>A cell of the results CSV, quoted when it needs to be.</summary>
        private static string C(object s)
        {
            string t = Py.Fmt("{0}", s != null ? s : "");
            bool quote = t.IndexOf(',') >= 0 || t.IndexOf('"') >= 0 || t.IndexOf('\r') >= 0 || t.IndexOf('\n') >= 0;
            return quote ? Py.Fmt("\"{0}\"", t.Replace("\"", "\"\"")) : t;
        }

        protected override void Run()
        {
            Output output = Script.GetOutput();
            Document doc = Doc;

            // -------------------------------------------------------------
            // 1. Model elements by category, and what is selected
            // -------------------------------------------------------------
            var byCategory = new Dictionary<string, List<Element>>();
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
                Py.SetDefault(byCategory, name, new List<Element>()).Add(el);
            }

            if (byCategory.Count == 0)
            {
                Forms.Alert("No model elements in this document.", exitscript: true);
                throw Script.Exit();
            }

            List<string> categoryNames = Py.Sorted(byCategory.Keys,
                n => (-byCategory[n].Count, n.ToLowerInvariant()));
            HashSet<long> selectedIds;
            try
            {
                selectedIds = new HashSet<long>(UiDoc.Selection.GetElementIds().Select(i => RevitUtil.IdValue(i)));
            }
            catch (Exception)
            {
                selectedIds = new HashSet<long>();
            }
            JObj settings = Config.LoadSettings();

            // -------------------------------------------------------------
            // 3. The dialog
            // -------------------------------------------------------------
            var win = new CsvParamsWindow(doc, byCategory, categoryNames, selectedIds, settings);
            win.ShowDialog();
            if (win.Result == null)
                throw Script.Exit();
            CsvParamsWindow.ApplyResult res = win.Result;
            CsvParams.Plan plan = res.Plan;
            try
            {
                settings[S_CATEGORY] = res.Category;
                settings[S_MATCH] = res.Match;
                settings[S_SET] = res.Set;
                settings[S_CSV] = res.Csv;
                settings[S_KEYCOL] = res.KeyCol;
                settings[S_VALCOL] = res.ValueCol;
                settings[S_IGNORECASE] = res.IgnoreCase;
                settings[S_SKIPBLANK] = res.SkipBlank;
                settings[S_SHOW] = res.Show;
                Config.SaveSettings(settings);
            }
            catch (Exception) { }

            // -------------------------------------------------------------
            // 4. Write - one transaction
            // -------------------------------------------------------------
            List<CsvParams.PlanRow> todo = plan.Rows.Where(r => r.Kind == "set").ToList();
            var done = new List<CsvParams.PlanRow>();
            var failed = new List<(CsvParams.PlanRow r, string why)>();
            using (var t = new Transaction(doc, Brand.Text(Py.Fmt("pyMEP: {0} from CSV ({1} element(s))", res.Set, todo.Count))))
            {
                RevitUtil.Quiet(t);
                t.Start();
                try
                {
                    foreach (CsvParams.PlanRow r in todo)
                    {
                        try
                        {
                            Element el = doc.GetElement(RevitUtil.MakeId(System.Convert.ToInt64(r.Id, CultureInfo.InvariantCulture)));
                            Parameter p = el != null ? el.LookupParameter(res.Set) : null;
                            if (p == null)
                            {
                                failed.Add((r, "element or parameter not found"));
                                continue;
                            }
                            if (p.IsReadOnly)
                            {
                                failed.Add((r, "parameter is read-only here"));
                                continue;
                            }
                            var w = ParamRw.WriteParam(p, res.Info, r.New);
                            if (w.ok)
                                done.Add(r);
                            else
                                failed.Add((r, w.why));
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
                    Forms.Alert(Py.Fmt("Failed, nothing changed:\n\n{0}", ex.Message), exitscript: true);
                    throw Script.Exit();
                }
            }

            // -------------------------------------------------------------
            // 5. Report
            // -------------------------------------------------------------
            string folder = Config.GetExportFolder(doc.Title);
            string csvPath = null;
            try
            {
                csvPath = Path.Combine(folder, Py.Fmt("csv_to_parameter_results_{0}.csv", Stamp()));
                // io.open(path, "w", encoding="utf-8", newline=""): no BOM, the CRLFs as written
                using (var f = new StreamWriter(csvPath, false, new UTF8Encoding(false)))
                {
                    f.Write(Py.Fmt("Id,Element,{0},{1} before,{1} from CSV,Result\r\n", res.Match, res.Set));
                    foreach (CsvParams.PlanRow r in done)
                    {
                        f.Write(Py.Fmt("{0},{1},{2},{3},{4},set\r\n",
                            r.Id, C(r.Label), C(r.Key), C(r.Old), C(r.New)));
                    }
                    foreach (var fr in failed)
                    {
                        CsvParams.PlanRow r = fr.r;
                        f.Write(Py.Fmt("{0},{1},{2},{3},{4},{5}\r\n",
                            r.Id, C(r.Label), C(r.Key), C(r.Old), C(r.New),
                            C(Py.Fmt("FAILED: {0}", fr.why))));
                    }
                }
            }
            catch (Exception)
            {
                csvPath = null;
            }
            string record = null;
            try
            {
                record = WritePreview(doc, plan, res.Lookup, res.Meta, res.Match, res.Set, true, stem: "applied");
            }
            catch (Exception)
            {
                record = null;
            }

            output.PrintMd("### CSV to Parameter");
            output.PrintMd(Py.Fmt("**Elements:** {0}  |  **Match:** '{1}' = column '{2}'  |  **Set:** '{3}' " +
                                  "from column '{4}'  |  **CSV:** {5}",
                res.Category, res.Match, res.KeyCol, res.Set, res.ValueCol, Path.GetFileName(res.Csv)));
            output.PrintMd(Py.Fmt("**Set:** {0}  |  **Failed:** {1}  |  **Already equal:** {2}  |  " +
                                  "**Blank in CSV:** {3}  |  **No CSV row:** {4}  |  **Nothing to match on:** " +
                                  "{5}  |  **CSV rows unused:** {6}",
                done.Count, failed.Count, plan.Count("same"), plan.Count("blank"),
                plan.Count("nomatch"), plan.Count("nokey"), plan.Unused.Count));
            if (done.Count > 0)
            {
                output.PrintTable(
                    Py.Slice(done, 0, 300).Select(r => new object[]
                    {
                        output.Linkify(RevitUtil.MakeId(System.Convert.ToInt64(r.Id, CultureInfo.InvariantCulture))),
                        r.Label, r.Key, r.Old, r.New,
                    }).ToList(),
                    new[] { "Element", "Type", res.Match, "Before", "Now" },
                    title: Py.Fmt("Set ({0}{1})", done.Count, done.Count > 300 ? ", first 300 shown" : ""));
            }
            if (failed.Count > 0)
            {
                output.PrintTable(
                    failed.Select(fr => new object[]
                    {
                        output.Linkify(RevitUtil.MakeId(System.Convert.ToInt64(fr.r.Id, CultureInfo.InvariantCulture))),
                        fr.r.Label, fr.r.Key, fr.r.New, fr.why,
                    }).ToList(),
                    new[] { "Element", "Type", res.Match, "Value", "Why" },
                    title: Py.Fmt("Failed ({0})", failed.Count));
            }
            if (plan.Unused.Count > 0)
            {
                output.PrintMd(Py.Fmt("**CSV rows without an element ({0}):** {1}{2}",
                    plan.Unused.Count, string.Join(", ", Py.Slice(plan.Unused, 0, 40)),
                    plan.Unused.Count > 40 ? " ..." : ""));
            }
            if (csvPath != null)
                output.PrintMd(Py.Fmt("Results CSV: `{0}`", csvPath));
            if (record != null)
                output.PrintMd(Py.Fmt("As-applied page: `{0}`", record));

            Forms.Alert(Py.Fmt("{0} value(s) written to '{1}'{2}.\n\n{3} already equal, {4} without a " +
                               "CSV row, {5} CSV row(s) unused.\n\nOne undo step reverts it.",
                    done.Count, res.Set,
                    failed.Count > 0 ? Py.Fmt(", {0} FAILED (see the output window)", failed.Count) : "",
                    plan.Count("same"), plan.Count("nomatch"), plan.Unused.Count),
                title: "CSV to Parameter");
        }
    }
}
