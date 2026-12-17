using System;
using System.Collections.Generic;
using System.IO;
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
    /// Project Data Transfer > Export Project Data (port of
    /// 06_ProjectDataTransfer.panel/ExportProjectData.pushbutton/script.py) -
    /// one sectioned dialog writes picked project data to a version-agnostic
    /// JSON.
    ///
    /// Sections: VIEW TEMPLATES, FILTERS, LEVELS, FILL PATTERNS, LINE
    /// PATTERNS and LINE STYLES. Each section has a Select... button - the
    /// template picker filters by view family, the fill pattern picker by
    /// Drafting / Model - and a tick deciding whether that section goes to
    /// the file at all. Exporting levels and patterns lets the import rebuild
    /// them first, so view ranges and overrides land without degrading.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ExportProjectDataCommand : DcaCommand
    {
        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "ExportProjectData");
            Document doc = Doc;

            log.Log("### Export Project Data");

            var templates = new List<View>();
            foreach (Element e in new FilteredElementCollector(doc).OfClass(typeof(View)))
            {
                try
                {
                    var v = e as View;
                    if (v != null && v.IsTemplate)
                        templates.Add(v);
                }
                catch (Exception)
                {
                    continue;
                }
            }
            List<ParameterFilterElement> filters = Py.Sorted(
                new FilteredElementCollector(doc).OfClass(typeof(ParameterFilterElement))
                    .Cast<ParameterFilterElement>(), f => f.Name);
            List<Level> levels = Py.Sorted(
                new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>(), l => l.Elevation);
            var fills = new List<(string group, string label, object payload)>();
            foreach (Element e in new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)))
            {
                try
                {
                    var fpe = (FillPatternElement)e;
                    FillPattern pat = fpe.GetFillPattern();
                    if (pat.IsSolidFill)
                        continue;
                    fills.Add((Py.Str(pat.Target), Py.Fmt("{} ({})", pat.Name, pat.Target), fpe));
                }
                catch (Exception)
                {
                    continue;
                }
            }
            var linePats = new List<(string group, string label, object payload)>();
            foreach (Element e in new FilteredElementCollector(doc).OfClass(typeof(LinePatternElement)))
            {
                try
                {
                    linePats.Add((null, e.Name, e));
                }
                catch (Exception)
                {
                    continue;
                }
            }
            var lineStyles = VtSerialize.LineStyleSubcategories(doc)
                .Select(s => ((string)null, s.Name, (object)s)).ToList();

            if (!(templates.Count > 0 || filters.Count > 0 || levels.Count > 0 || fills.Count > 0 ||
                  linePats.Count > 0 || lineStyles.Count > 0))
            {
                log.Log("Nothing exportable in this model.");
                log.Close();
                Forms.Alert("This model has nothing to export.", exitscript: true);
                throw Script.Exit();
            }

            // which filters each template USES - drives the auto-include tick
            var refs = new Dictionary<string, List<string>>();
            foreach (View v in templates)
            {
                var names = new List<string>();
                try
                {
                    foreach (ElementId fid in v.GetFilters())
                    {
                        var fel = doc.GetElement(fid) as ParameterFilterElement;
                        if (fel != null)
                            names.Add(fel.Name);
                    }
                }
                catch (Exception) { }
                refs[v.Name] = names;
            }

            var sections = new List<ProjectDataUi.SectionDef>
            {
                new ProjectDataUi.SectionDef
                {
                    Key = "templates", Header = "View templates",
                    Items = templates.Select(v => (VtSchema.FamilyLabel(Py.Str(v.ViewType)), v.Name, (object)v)).ToList(),
                    Hint = "The picker filters by view family (Floor Plan, 3D, Section, ...).",
                    PickTitle = "Select view templates - the dropdown filters by view family",
                },
                new ProjectDataUi.SectionDef
                {
                    Key = "filters", Header = "Filters",
                    Items = filters.Select(f => ((string)null, f.Name, (object)f)).ToList(),
                    Hint = "Rule-based filters. With the tick on, changing the " +
                           "template selection keeps their filters ticked " +
                           "automatically.",
                },
                new ProjectDataUi.SectionDef
                {
                    Key = "levels", Header = "Levels",
                    Items = levels.Select(l => ((string)null, ExportProjectDataLogic.LevelLabel(l.Name, l.Elevation),
                                                (object)l)).ToList(),
                    Hint = "Names + elevations, so imported view ranges resolve instead of degrading.",
                },
                new ProjectDataUi.SectionDef
                {
                    Key = "fill_patterns", Header = "Fill patterns",
                    Items = fills,
                    Hint = "Drafting and model fill patterns (the built-in solid " +
                           "fill exists everywhere). The picker filters by " +
                           "Drafting / Model.",
                },
                new ProjectDataUi.SectionDef
                {
                    Key = "line_patterns", Header = "Line patterns",
                    Items = linePats,
                    Hint = "Line patterns used by overrides (the built-in Solid exists everywhere).",
                },
                new ProjectDataUi.SectionDef
                {
                    Key = "line_styles", Header = "Line styles",
                    Items = lineStyles,
                    Hint = "Lines subcategories: projection weight, color and line pattern by name.",
                },
            };

            JObj settings = Config.LoadSettings();
            log.Log(ExportProjectDataLogic.ScanLine(templates.Count, filters.Count, levels.Count, fills.Count,
                                                    linePats.Count, lineStyles.Count));
            log.Log("Opening the dialog - if it is not in front, ALT-TAB or check the other monitor.");
            ProjectDataWindow win = null;
            try
            {
                win = new ProjectDataWindow(
                    "Export Project Data",
                    ExportProjectDataLogic.DialogInfo(templates.Count, filters.Count, levels.Count, fills.Count,
                                                      linePats.Count, lineStyles.Count),
                    "Export", sections, "Sections to export",
                    autoLink: new ProjectDataUi.AutoLink
                    {
                        From = "templates", To = "filters", Refs = refs,
                        Text = "Automatically include the filters the selected view templates use",
                    },
                    autoDefault: Py.Truthy(settings.Get("pd_auto_filters", true)));
                win.ShowDialog();
            }
            catch (Exception ex) when (!(ex is ScriptExit))
            {
                log.Log(Py.FormatExc(ex));
                log.Close();
                Forms.Alert(Py.Fmt("The Export Project Data dialog FAILED to open:\n\n" +
                                   "{}\n\nThe full traceback is in the pyMEP report.", ex.Message),
                            exitscript: true);
                throw Script.Exit();
            }
            log.Log("Dialog closed.");
            if (win.Result == null)
            {
                log.Log("Cancelled - nothing exported.");
                log.Close();
                throw Script.Exit();
            }
            ProjectDataUi.DialogResult opt = win.Result;
            settings["pd_auto_filters"] = opt.Auto;
            try
            {
                Config.SaveSettings(settings);
            }
            catch (Exception) { }

            string path = Forms.SaveFile(fileExt: "json", defaultName: "project_data.json");
            if (string.IsNullOrEmpty(path))
            {
                log.Log("No file chosen - nothing exported.");
                log.Close();
                throw Script.Exit();
            }

            List<View> views = opt.Picked("templates").Cast<View>().ToList();
            JObj data = null;
            List<JObj> results = null;
            try
            {
                (data, results) = VtSerialize.ExportDocument(
                    doc, views, opt.Picked("filters").Cast<Element>(),
                    includeReferenced: opt.IsOn("filters") && opt.Auto,
                    levels: opt.Picked("levels").Cast<Level>(),
                    fillPatterns: opt.Picked("fill_patterns").Cast<FillPatternElement>(),
                    linePatterns: opt.Picked("line_patterns").Cast<LinePatternElement>(),
                    lineStyles: opt.Picked("line_styles").Cast<Category>());
                data["exported"] = DateTime.Now.ToString("yyyy-MM-dd'T'HH:mm:ss", Py.Inv);
                // pyMEP put the text of its version.txt here; this is the
                // add-in's own version tag (the key is a data name - it stays).
                // pyMEP left the key out when version.txt could not be read.
                string version = Config.GetLocalVersion();
                if (!string.IsNullOrEmpty(version))
                    data["pymep_version"] = version;
                string text = VtSchema.Dumps(data);
                PyFile.Write(path, text);
            }
            catch (Exception ex) when (!(ex is ScriptExit))
            {
                log.Log(Py.FormatExc(ex));
                log.Close();
                Forms.Alert(Py.Fmt("Export FAILED - the file was not written:\n\n{}" +
                                   "\n\nThe full traceback is in the pyMEP report.", ex.Message),
                            exitscript: true);
                throw Script.Exit();
            }

            long size = 0;
            try
            {
                size = new FileInfo(path).Length;
            }
            catch (Exception) { }
            if (size == 0)
            {
                log.Log("! the written file is EMPTY - export failed");
                log.Close();
                Forms.Alert("The written file came out EMPTY - export failed. See the pyMEP report.",
                            exitscript: true);
                throw Script.Exit();
            }

            log.Log(ExportProjectDataLogic.WrittenLine(path, size));

            // templates referencing filters NOT in this file will degrade on
            // import - say so NOW, at the source, where it can be fixed
            List<string> missingRefs = ExportProjectDataLogic.MissingRefs(data);
            if (missingRefs.Count > 0)
                log.Log(ExportProjectDataLogic.MissingRefsLog(missingRefs));
            foreach (string line in ExportProjectDataLogic.SummaryLines(results))
                log.Log(line);
            log.Log(ExportProjectDataLogic.CountsLine(results));
            log.Close();
            Forms.Alert(ExportProjectDataLogic.DoneMessage(data, size, path, missingRefs.Count),
                        title: "Project data exported");
        }
    }
}
