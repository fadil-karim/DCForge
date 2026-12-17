using System;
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
    /// Project Data Transfer > Import Project Data (port of
    /// 06_ProjectDataTransfer.panel/ImportProjectData.pushbutton/script.py) -
    /// pick a JSON written by Export Project Data; one sectioned dialog
    /// chooses what comes in.
    ///
    /// Import order fixes the degrade causes: patterns first, then line
    /// styles, levels, filters, then templates - so overrides and view
    /// ranges resolve against what was just brought in. Same-name items are
    /// UPDATED IN PLACE (views keep their template assignment) or skipped,
    /// your choice; every anomaly lands in the summary table with a reason;
    /// importing the same file twice is idempotent.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ImportProjectDataCommand : DcaCommand
    {
        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "ImportProjectData");
            Document doc = Doc;

            log.Log("### Import Project Data");

            string path = Forms.PickFile("json");
            if (string.IsNullOrEmpty(path))
            {
                log.Log("No file picked - nothing changed.");
                log.Close();
                throw Script.Exit();
            }

            object loaded = null;
            try
            {
                string text = PyFile.Read(path);
                if (Py.Strip(text).Length == 0)
                    throw new ValueError(ImportProjectDataLogic.EMPTY_FILE);
                loaded = VtSchema.Loads(text);
            }
            catch (Exception ex) when (!(ex is ScriptExit))
            {
                log.Log(Py.Fmt("! could not read the file: {}", ex.Message));
                log.Close();
                Forms.Alert(Py.Fmt("Could not read that file as JSON:\n\n{}", ex.Message), exitscript: true);
                throw Script.Exit();
            }

            // data.get(..) on JSON that is not an object raised AttributeError here
            JObj data = VtSchema.AsDict(loaded);
            List<string> problems = VtSchema.ValidateDocument(data);
            foreach (string p in problems)
                log.Log(Py.Fmt("! {}", p));
            object fileTemplatesV = VtSchema.OrEmpty(data.Get("view_templates"));
            object fileFiltersV = VtSchema.OrEmpty(data.Get("filters"));
            object fileLevelsV = VtSchema.OrEmpty(data.Get("levels"));
            object fileFillsV = VtSchema.OrEmpty(data.Get("fill_patterns"));
            object fileLinesV = VtSchema.OrEmpty(data.Get("line_patterns"));
            object fileStylesV = VtSchema.OrEmpty(data.Get("line_styles"));
            bool haveAny = Py.Truthy(fileTemplatesV) || Py.Truthy(fileFiltersV) || Py.Truthy(fileLevelsV) ||
                           Py.Truthy(fileFillsV) || Py.Truthy(fileLinesV) || Py.Truthy(fileStylesV);
            if (problems.Count > 0 && !haveAny)
            {
                log.Close();
                Forms.Alert(Py.Fmt("That file is not a project-data export:\n\n{}", string.Join("\n", problems)),
                            exitscript: true);
                throw Script.Exit();
            }
            if (!haveAny)
            {
                log.Log("The file holds nothing to import.");
                log.Close();
                Forms.Alert("Nothing to import in that file.", exitscript: true);
                throw Script.Exit();
            }
            log.Log(ImportProjectDataLogic.FileLine(path, data));

            List<JObj> fileTemplates = ImportProjectDataLogic.Entries(fileTemplatesV);
            List<JObj> fileFilters = ImportProjectDataLogic.Entries(fileFiltersV);
            List<JObj> fileLevels = ImportProjectDataLogic.Entries(fileLevelsV);
            List<JObj> fileFills = ImportProjectDataLogic.Entries(fileFillsV);
            List<JObj> fileLines = ImportProjectDataLogic.Entries(fileLinesV);
            List<JObj> fileStyles = ImportProjectDataLogic.Entries(fileStylesV);
            List<ProjectDataUi.SectionDef> sections = ImportProjectDataLogic.Sections(
                fileTemplates, fileFilters, fileLevels, fileFills, fileLines, fileStyles);

            // DRY pre-flight: the SHOPPING LIST - each missing thing ONCE, who
            // needs it and how to get it - plus everything else that cannot
            // import cleanly. Shown in the dialog and in full in the report;
            // cancel the dialog and this stays a read-only look at the file.
            var needs = new List<JObj>();
            var issues = new List<(string kind, string item, string reason)>();
            try
            {
                (needs, issues) = VtDeserialize.Preflight(doc, data);
            }
            catch (Exception ex)
            {
                log.Log(Py.Fmt("(pre-flight check failed: {})", ex.Message));
            }
            foreach (string line in ImportProjectDataLogic.PreflightLines(needs, issues))
                log.Log(line);
            List<string> notices = ImportProjectDataLogic.Notices(needs, issues);

            log.Log("Opening the dialog - if it is not in front, ALT-TAB or check the other monitor.");
            ProjectDataWindow win = null;
            try
            {
                win = new ProjectDataWindow(
                    "Import Project Data",
                    ImportProjectDataLogic.DialogInfo(fileTemplates.Count, fileFilters.Count, fileLevels.Count,
                                                      fileFills.Count, fileLines.Count, fileStyles.Count),
                    "Import", sections, "Sections to import", showClash: true,
                    notices: notices,
                    noticesHeader: "Missing for a clean import");
                win.ShowDialog();
            }
            catch (Exception ex) when (!(ex is ScriptExit))
            {
                log.Log(Py.FormatExc(ex));
                log.Close();
                Forms.Alert(Py.Fmt("The Import Project Data dialog FAILED to open:\n\n" +
                                   "{}\n\nThe full traceback is in the pyMEP report.", ex.Message),
                            exitscript: true);
                throw Script.Exit();
            }
            log.Log("Dialog closed.");
            if (win.Result == null)
            {
                log.Log("Cancelled - nothing changed.");
                log.Close();
                throw Script.Exit();
            }
            ProjectDataUi.DialogResult opt = win.Result;
            bool updateExisting = opt.Clash == "update";
            log.Log(Py.Fmt("Existing same-name items: **{}**.", updateExisting ? "update in place" : "skip"));

            // filters: the picked ones, plus every filter a picked template
            // references (they must exist before the template attaches them)
            ImportProjectDataLogic.NameTable wantFilters = ImportProjectDataLogic.WantFilters(
                fileFilters, opt.Picked("filters"), opt.Picked("templates"));

            // -----------------------------------------------------------------
            // name MAPPING: every picked file name WITHOUT an exact match in
            // this model gets a row - map it onto a model name (references
            // redirect, the file's copy is not imported) or leave it
            // '(import as is)'
            // -----------------------------------------------------------------
            HashSet<string> modelLevels = ModelNames(doc, typeof(Level));
            HashSet<string> modelFilters = ModelNames(doc, typeof(ParameterFilterElement));
            HashSet<string> modelPhase = ModelNames(doc, typeof(PhaseFilter));
            HashSet<string> modelLinePats = ModelNames(doc, typeof(LinePatternElement));
            var modelFills = new HashSet<string>();
            foreach (Element e in new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)))
            {
                try
                {
                    modelFills.Add(((FillPatternElement)e).GetFillPattern().Name);
                }
                catch (Exception)
                {
                    continue;
                }
            }

            var mapRows = ImportProjectDataLogic.MapRows(
                opt.Picked("levels"), wantFilters, opt.Picked("fill_patterns"), opt.Picked("line_patterns"),
                opt.Picked("templates"), modelLevels, modelFilters, modelPhase, modelLinePats, modelFills);

            var mapping = new JObj();
            if (mapRows.Count > 0)
            {
                log.Log(Py.Fmt("Mapping: **{}** file name(s) have no exact match here - " +
                               "opening the mapping window.", mapRows.Count));
                var mwin = new MapListWindow(mapRows);
                mwin.ShowDialog();
                if (mwin.Result == null)
                {
                    log.Log("Cancelled at the mapping window - nothing changed.");
                    log.Close();
                    throw Script.Exit();
                }
                mapping = mwin.Result;
                foreach (string line in ImportProjectDataLogic.MappingLines(mapping))
                    log.Log(line);
            }
            else
            {
                log.Log("Mapping: every picked name matches this model exactly.");
            }

            // filters mapped onto model filters are NOT imported - references
            // redirect instead
            List<JObj> results = ImportProjectDataLogic.TakeMappedFilters(wantFilters, mapping);
            using (var tg = new TransactionGroup(doc, Brand.Text("Import Project Data")))
            {
                tg.Start();
                try
                {
                    List<JObj> fillsIn = opt.Picked("fill_patterns").Cast<JObj>().ToList();
                    List<JObj> linesIn = opt.Picked("line_patterns").Cast<JObj>().ToList();
                    if (fillsIn.Count > 0 || linesIn.Count > 0)
                    {
                        using (var t = new Transaction(doc, Brand.Text("Import patterns")))
                        {
                            t.Start();
                            foreach (JObj d in fillsIn)
                                results.Add(VtDeserialize.ImportFillPattern(doc, d, updateExisting, mapping));
                            foreach (JObj d in linesIn)
                                results.Add(VtDeserialize.ImportLinePattern(doc, d, updateExisting, mapping));
                            t.Commit();
                        }
                    }
                    List<JObj> stylesIn = opt.Picked("line_styles").Cast<JObj>().ToList();
                    if (stylesIn.Count > 0)
                    {
                        using (var t = new Transaction(doc, Brand.Text("Import line styles")))
                        {
                            t.Start();
                            foreach (JObj d in stylesIn)
                                results.Add(VtDeserialize.ImportLineStyle(doc, d, updateExisting, mapping));
                            t.Commit();
                        }
                    }
                    List<JObj> levelsIn = opt.Picked("levels").Cast<JObj>().ToList();
                    if (levelsIn.Count > 0)
                    {
                        using (var t = new Transaction(doc, Brand.Text("Import levels")))
                        {
                            t.Start();
                            foreach (JObj d in levelsIn)
                                results.Add(VtDeserialize.ImportLevel(doc, d, updateExisting, mapping));
                            t.Commit();
                        }
                    }
                    if (wantFilters.Count > 0)
                    {
                        using (var t = new Transaction(doc, Brand.Text("Import filters")))
                        {
                            t.Start();
                            foreach (string fname in wantFilters.SortedNames())
                                results.Add(VtDeserialize.ImportFilter(doc, wantFilters[fname], updateExisting));
                            t.Commit();
                        }
                    }
                    List<JObj> templatesIn = opt.Picked("templates").Cast<JObj>().ToList();
                    if (templatesIn.Count > 0)
                    {
                        Dictionary<string, ElementId> lookup = VtDeserialize.FilterIdsByName(doc);
                        using (var t = new Transaction(doc, Brand.Text("Import view templates")))
                        {
                            t.Start();
                            foreach (JObj tdict in templatesIn)
                                results.Add(VtDeserialize.ImportTemplate(doc, tdict, lookup, updateExisting, mapping));
                            t.Commit();
                        }
                    }
                    tg.Assimilate();
                }
                catch (Exception)
                {
                    // (a transaction still open when this happens is rolled
                    // back by its using block first, so the group can roll back)
                    try
                    {
                        tg.RollBack();
                    }
                    catch (Exception) { }
                    throw;
                }
            }

            foreach (string line in ExportProjectDataLogic.SummaryLines(results))
                log.Log(line);
            log.Log(ExportProjectDataLogic.CountsLine(results));
            log.Close();
            Forms.Alert(ImportProjectDataLogic.FinishMessage(results), title: "Project data imported");
        }

        /// <summary>_model_names(cls): the names of every element of a class.</summary>
        private static HashSet<string> ModelNames(Document doc, Type cls)
        {
            var res = new HashSet<string>();
            foreach (Element el in new FilteredElementCollector(doc).OfClass(cls))
            {
                try
                {
                    res.Add(el.Name);
                }
                catch (Exception)
                {
                    continue;
                }
            }
            return res;
        }
    }
}
