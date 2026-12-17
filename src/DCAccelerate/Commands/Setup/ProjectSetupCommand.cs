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
    /// Setup > Project Setup (port of 00_Setup.panel/ProjectSetup.pushbutton/script.py):
    /// set up an MEP model from a JSON config, in one run:
    ///
    ///   1. Worksets
    ///   2. Piping system types (donor-duplicated per classification)
    ///   3. View filters
    ///   4. View templates (filters + overrides + workset visibility)
    ///
    /// Everything project-specific lives in the config (content/ProjectSetup/
    /// configs/default.json, or browse to a per-project one). This file is UI +
    /// orchestration only - all stage logic is in Lib.ProjectSetupLib.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ProjectSetupCommand : DcaCommand
    {
        protected override void Run()
        {
            Output output = Script.GetOutput();
            Document doc = Doc;

            string DEFAULT_CONFIG = Script.ContentFile("ProjectSetup", "configs", "default.json");

            // 1. config selection -------------------------------------------------------
            string choice = Forms.Alert(
                "Set up this model from what?\n\n" +
                "- A dashboard MODEL export: one piping system per layer (named " +
                "exactly like the layer), the worksets from its workset map, and " +
                "one isolation view template per workset (named after the workset, " +
                "only that workset visible).\n" +
                "- A JSON config (the bundled example default.json, or browse to a " +
                "per-project file).",
                new[]
                {
                    "Build from a dashboard MODEL export...",
                    "Use the bundled default.json (example values)",
                    "Browse for a project config...", "Cancel",
                },
                title: "Project Setup");
            if (string.IsNullOrEmpty(choice) || choice == "Cancel")
                throw Script.Exit();

            string cfgPath;
            JObj config = null;
            if (Py.StartsWith(choice, "Build"))
            {
                cfgPath = Forms.PickFile(fileExt: "json", title: "Pick a dashboard MODEL export (.json)");
                if (string.IsNullOrEmpty(cfgPath))
                {
                    Forms.Alert("No export picked.", exitscript: true);
                    throw Script.Exit();
                }
                JObj fallbackMap = null;
                try
                {
                    fallbackMap = Config.GetDashboardLayerWorksetMap();
                }
                catch (Exception)
                {
                    fallbackMap = null;
                }
                List<string> layers = null;
                List<string> worksets = null;
                JObj layerColors = null;
                try
                {
                    (layers, worksets, layerColors) = ProjectSetupLib.ReadModelExport(
                        cfgPath, fallbackWorksetMap: fallbackMap);
                }
                catch (ValueError ex)
                {
                    Forms.Alert(Py.Fmt("{}", ex.Message), exitscript: true);
                    throw Script.Exit();
                }

                // one grid window: classifications pre-filled automatically from the
                // layer names, overridable per row before OK
                var cwin = new AssignGridWindow(layers);
                cwin.ShowDialog();
                if (cwin.Result == null || cwin.Result.Count == 0)
                    throw Script.Exit();
                List<(string layer, string cls)> pairs = cwin.Result;
                output.PrintMd("#### Layer classifications");
                foreach (var (lay, cls) in pairs)
                    output.PrintMd(Py.Fmt("- {}  ->  **{}**", lay, cls));
                config = ProjectSetupLib.ConfigFromLayers(pairs, worksets, layerColors: layerColors);
                if (!Py.Truthy(config.Get("worksets")))
                {
                    Forms.Alert(
                        "This export carries no workset map, and no saved layer -> " +
                        "workset map was found on this machine either - so NO " +
                        "worksets and NO per-workset view templates will be " +
                        "created (the layer systems still will).\n\nSet up the " +
                        "dashboard's Workset settings (Worksets button), Export " +
                        "model again, and re-run for the templates.",
                        title: "Project Setup - no worksets in export");
                }
            }
            else
            {
                if (Py.StartsWith(choice, "Browse"))
                {
                    cfgPath = Forms.PickFile(fileExt: "json", title: "Pick the project setup config (.json)");
                    if (string.IsNullOrEmpty(cfgPath))
                    {
                        Forms.Alert("No config picked.", exitscript: true);
                        throw Script.Exit();
                    }
                }
                else
                    cfgPath = DEFAULT_CONFIG;
                try
                {
                    config = ProjectSetupLib.LoadConfig(cfgPath);
                }
                catch (ValueError ex)
                {
                    Forms.Alert(Py.Fmt("{}", ex.Message), exitscript: true);
                    throw Script.Exit();
                }
            }

            // 2. stage selection (all pre-selected) -------------------------------------
            List<string> stageNames = ProjectSetupLib.STAGES.Select(st => st.name).ToList();
            List<string> pickedList = Forms.SelectManyFromList(
                stageNames,
                title: "Project Setup - run which stages?",
                buttonName: "Run selected stages",
                isChecked: nm => true);
            if (pickedList == null || pickedList.Count == 0)
            {
                Forms.Alert("No stages selected.", exitscript: true);
                throw Script.Exit();
            }
            var picked = new HashSet<string>(pickedList);

            // 3. run in the fixed order (filters may reference systems; templates
            //    reference filters and worksets) ----------------------------------------
            var results = new List<ProjectSetupLib.ResultRow>();
            using (var tg = new TransactionGroup(doc, Brand.Text("Project Setup")))
            {
                tg.Start();
                try
                {
                    foreach (var (nm, fn) in ProjectSetupLib.STAGES)
                    {
                        if (picked.Contains(nm))
                            fn(doc, config, results);
                    }
                    tg.Assimilate();
                }
                catch (Exception ex) when (!(ex is ScriptExit))
                {
                    try
                    {
                        tg.RollBack();
                    }
                    catch (Exception) { }
                    output.PrintMd(Py.Fmt("```\n{}\n```", Py.FormatExc(ex)));
                    Forms.Alert(Py.Fmt("Project Setup stopped and rolled back:\n\n{}\n\nThe " +
                                       "full traceback is in the output window.", ex.Message),
                                exitscript: true);
                    throw Script.Exit();
                }
            }

            // 4. report -----------------------------------------------------------------
            output.PrintMd(Py.Fmt("### Project Setup - {}", Path.GetFileName(cfgPath)));
            if (results.Count > 0)
            {
                output.PrintTable(
                    results.Select(r => new object[] { r.Stage, r.Item, r.Status, r.Detail }).ToList(),
                    new[] { "Stage", "Item", "Status", "Detail" });
            }
            var counts = new Dictionary<string, int>();
            foreach (var r in results)
                counts[r.Status] = Py.Get(counts, r.Status, 0) + 1;
            string summary = string.Join("   ", Py.Sorted(counts.Keys.ToList())
                                                     .Select(k => Py.Fmt("{}: {}", k, counts[k])));
            output.PrintMd(Py.Fmt("**{}**", summary.Length > 0 ? summary : "nothing to do"));

            int nFailed = Py.Get(counts, ProjectSetupLib.FAILED, 0);
            Forms.Alert(Py.Fmt("Project Setup finished.\n\n{}\n\nThe full report is in the " +
                               "output window.", summary.Length > 0 ? summary : "Nothing to do."),
                        title: "Project Setup",
                        warnIcon: nFailed > 0);
        }
    }
}
