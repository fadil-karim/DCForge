using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using DCForge.Core;
using DCForge.Framework;
using DCForge.Lib;

namespace DCForge.Commands
{
    /// <summary>
    /// Civil 3D Conversion > Create Pipe Sizes (port of
    /// 01_Civil3DConversion.panel/04_PipeTools.stack/01_CreatePipeSizes.pushbutton/script.py)
    /// - read a dashboard PIPES export, extract every distinct circular pipe
    /// diameter, and add the missing ones as selectable sizes on a Revit
    /// pipe Segment.
    ///
    /// Workflow:
    ///   1. Pick the pipes export (.json) - the dashboard's Export pipes button.
    ///   2. Show the distinct circular sizes found (mm, with usage counts).
    ///   3. Resolve the target Revit pipe Segment: when Settings &gt; Pipes
    ///      names a segment that exists in this model it is used
    ///      automatically - otherwise a picker appears.
    ///   4. Add the sizes not already on that segment, inside one transaction.
    ///
    /// Sizes live on the Segment, not the PipeType - any PipeType that routes
    /// through the segment immediately sees the new sizes in its dropdown.
    /// Rectangular duct-bank rows are ignored (round pipe sizes only).
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class CreatePipeSizesCommand : DcfCommand
    {
        /// <summary>One picker line per size (the script's SizeOption).</summary>
        private sealed class SizeOption
        {
            public readonly JObj S;
            public readonly string Name;

            public SizeOption(JObj s)
            {
                S = s;
                Name = Py.Fmt("{:>5.0f} mm   x{:<4d}", s["nominal_mm"], s["count"]);
            }
        }

        /// <summary>One picker line per segment (the script's SegOption).</summary>
        private sealed class SegOption
        {
            public readonly string NameRaw;
            public readonly PipeSegment Seg;
            public readonly string Name;

            public SegOption(string name, PipeSegment seg)
            {
                NameRaw = name;
                Seg = seg;
                int nExisting;
                try
                {
                    nExisting = PipeSizes.ExistingSegmentSizesMm(seg).Count;
                }
                catch (Exception)
                {
                    nExisting = -1;
                }
                Name = Py.Fmt("{}   ({} existing size{})",
                              name, nExisting >= 0 ? (object)nExisting : "?",
                              nExisting == 1 ? "" : "s");
            }
        }

        private static string Nominals(IEnumerable<JObj> sizes)
        {
            return string.Join(", ", sizes.Select(c => Py.Fmt("{:.0f}", c["nominal_mm"])));
        }

        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "DashboardCreatePipeSizes");
            Document doc = Doc;

            log.Log("### Create Pipe Sizes from dashboard export");

            // ---------------------------------------------------------------
            // 1. Pick export + read
            // ---------------------------------------------------------------
            string jsonPath = Forms.PickFile(fileExt: "json",
                                             title: "Pick a dashboard PIPES export (.json)");
            if (string.IsNullOrEmpty(jsonPath))
            {
                Forms.Alert("No export selected.", exitscript: true);
                throw Script.Exit();
            }
            log.Log(Py.Fmt("Export: **{}**", Path.GetFileName(jsonPath)));

            JObj meta;
            List<JObj> rows;
            List<string> notes;
            try
            {
                (meta, rows, notes) = DashboardPipes.ReadPipesExport(jsonPath);
            }
            catch (Exception ex) when (!(ex is ScriptExit))
            {
                log.Log(Py.FormatExc(ex));
                log.Close();
                Forms.Alert(Py.Fmt("Could not read the export:\n\n{}", ex.Message),
                            exitscript: true);
                throw Script.Exit();
            }
            foreach (string n in notes)
                log.Log(n);

            List<JObj> sizes = DashboardPipes.DistinctCircularSizes(rows);
            if (sizes.Count == 0)
            {
                Forms.Alert("No circular pipe sizes in this export.\n\n" +
                            "(All pipes may be rectangular duct banks, which this " +
                            "button does not create sizes for.)", exitscript: true);
                throw Script.Exit();
            }

            // ---------------------------------------------------------------
            // 2. Show what was found, ask which to create
            // ---------------------------------------------------------------
            List<SizeOption> opts = sizes.Select(s => new SizeOption(s)).ToList();
            log.Log(Py.Fmt("Found {} distinct circular size(s) across {} pipe row(s).",
                           sizes.Count, rows.Count));
            log.Log("All are pre-selected in the picker. Deselect any you don't want.");
            // (the Python passed plain options - pyRevit showed them unticked,
            // whatever the log line above says; kept as it was)
            List<SizeOption> picked = Forms.SelectManyFromList(
                opts,
                title: "Dashboard pipe sizes - pick which to create",
                buttonName: "Create these sizes",
                name: o => o.Name);
            if (picked == null || picked.Count == 0)
            {
                Forms.Alert("No sizes picked - nothing to do.", exitscript: true);
                throw Script.Exit();
            }

            List<JObj> chosen = picked.Select(o => o.S).ToList();
            log.Log(Py.Fmt("Picked **{}** size(s): {}", chosen.Count, Nominals(chosen)));

            // ---------------------------------------------------------------
            // 3. Resolve target segment - Settings preset automatically when
            //    it exists in this model; otherwise the picker.
            // ---------------------------------------------------------------
            List<(string name, PipeSegment seg)> segs = PipeSizes.ListPipeSegments(doc);
            if (segs.Count == 0)
            {
                Forms.Alert("This project has no pipe Segments defined.\n\n" +
                            "Create or load a pipe Segment (Manage > MEP Settings > " +
                            "Mechanical Settings > Pipe Settings > Segments) first.",
                            exitscript: true);
                throw Script.Exit();
            }

            string preset = Config.GetLandXmlSegmentName();

            PipeSegment targetSeg = null;
            string targetName = null;
            if (!string.IsNullOrEmpty(preset))
            {
                foreach ((string nm, PipeSegment sg) in segs)
                {
                    if (nm == preset)
                    {
                        targetSeg = sg;
                        targetName = nm;
                        break;
                    }
                }
                if (targetSeg != null)
                    log.Log(Py.Fmt("Using configured segment from Settings > Pipes: **{}** " +
                                   "(picker skipped - the confirm dialog below still lets you " +
                                   "cancel).", targetName));
                else
                    log.Log(Py.Fmt("Configured segment '{}' (Settings > Pipes) not found in " +
                                   "this model - pick one.", preset));
            }

            if (targetSeg == null)
            {
                List<SegOption> segOpts = segs.Select(t => new SegOption(t.name, t.seg)).ToList();

                log.Log("Sizes are added to the SEGMENT; every pipe type routing through " +
                        "it will see them.");
                if (string.IsNullOrEmpty(preset))
                    log.Log("Tip: set a default segment in Settings > Pipes to skip " +
                            "this step next time.");
                SegOption segChoice = Forms.SelectFromList(
                    segOpts,
                    title: "Pick the pipe Segment to add sizes to",
                    buttonName: "Use this segment",
                    name: o => o.Name);
                if (segChoice == null)
                {
                    Forms.Alert("No segment picked - aborting.", exitscript: true);
                    throw Script.Exit();
                }

                targetSeg = segChoice.Seg;
                targetName = segChoice.NameRaw;
            }

            log.Log(Py.Fmt("Target segment: **{}**", targetName));

            var existing = new HashSet<double>(PipeSizes.ExistingSegmentSizesMm(targetSeg));
            List<JObj> toAdd = chosen.Where(c => !existing.Contains(Py.Round(Py.Float(c["nominal_mm"]), 2))).ToList();
            List<JObj> already = chosen.Where(c => existing.Contains(Py.Round(Py.Float(c["nominal_mm"]), 2))).ToList();

            string toAddText = Nominals(toAdd);
            string alreadyText = Nominals(already);
            string confirm = Forms.Alert(
                Py.Fmt("Add pipe sizes to segment:\n  {}\n\n" +
                       "Will ADD ({}):  {}\n" +
                       "Already present ({}):  {}\n\n" +
                       "Proceed?",
                       targetName,
                       toAdd.Count,
                       toAddText.Length != 0 ? toAddText : "(none)",
                       already.Count,
                       alreadyText.Length != 0 ? alreadyText : "(none)"),
                new[] { "Add sizes", "Cancel" },
                title: "Confirm size creation");
            if (confirm != "Add sizes")
            {
                Forms.Alert("Cancelled.", exitscript: true);
                throw Script.Exit();
            }

            // ---------------------------------------------------------------
            // 4. Add
            // ---------------------------------------------------------------
            try
            {
                var (added, skipped, failed) = PipeSizes.AddSizesToSegment(doc, targetSeg, chosen, log: log.Log);
                Forms.Alert(
                    Py.Fmt("Done.\n\n" +
                           "Added:           {}\n" +
                           "Already present: {}\n" +
                           "Failed:          {}\n\n" +
                           "Segment: {}", added, skipped, failed, targetName),
                    title: "Pipe sizes created");
                log.Log(Py.Fmt("### Done - added {}, skipped {}, failed {}",
                               added, skipped, failed));
            }
            catch (Exception ex) when (!(ex is ScriptExit))
            {
                log.Log(Py.Fmt("Error: {}", ex.Message));
                log.Log(Py.FormatExc(ex));
                Forms.Alert(Py.Fmt("Error adding sizes:\n\n{}", ex.Message));
            }
            finally
            {
                log.Close();
            }
        }
    }
}
