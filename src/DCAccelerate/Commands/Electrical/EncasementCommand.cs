using System;
using System.Collections.Generic;
using System.IO;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Electrical > Encasement (port of
    /// 08_Electrical.panel/00_Encasement.pushbutton/script.py) - the full
    /// pipework encasement pipeline in one button. Behaviour depends on the
    /// current Revit selection:
    ///
    /// WITH a selection (pipes/conduits + fittings):
    ///   1. Export  - reads the selection and writes pipes_&lt;TS&gt;.csv and
    ///      fittings_&lt;TS&gt;.csv into the active export folder (Export).
    ///   2. Compute - runs the encasement analysis on that folder
    ///      (ConduitAnalysis, in-process where pyMEP started run_analysis.py
    ///      in an external Python), which writes duct_centrelines_&lt;TS&gt;.csv,
    ///      plan_bend_outlines_&lt;TS&gt;.csv (plus straight_outlines /
    ///      sloped_straights / chain_order CSVs) and opens the runs_3d.html /
    ///      runs_plan.html visualizations.
    ///   3. Confirm - after a successful compute you are asked whether to
    ///      build now. 'Build' places the ducts and elbows immediately, 'Not
    ///      now' stops to review the 3D/plan views first. Re-clicking the
    ///      button later with NOTHING selected rebuilds from the latest
    ///      analysis CSVs.
    ///
    /// With NO selection: offers to rebuild from the newest analysis CSVs
    /// already on disk.
    ///
    /// Build stage (both modes): one rectangular duct per centreline row
    /// (Build), Mark = C{col}-O{order}; elbows between consecutive ducts per
    /// collection (Connect), Mark = C{col}-O{n}@{n+1}; one combined summary.
    /// The output window closes itself only when everything succeeded with
    /// zero failures.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class EncasementCommand : DcaCommand
    {
        private Output _output;
        private Logger _log;
        private Document _doc;
        private string _folder;

        private void Log(string msg)
        {
            _log.Log(msg);
        }

        protected override void Run()
        {
            // ---------------------------------------------------------------------------
            // Setup
            // ---------------------------------------------------------------------------
            _output = Script.GetOutput();
            _log = new Logger(_output, "Encasement");
            _doc = Doc;

            _folder = Config.GetExportFolder(_doc.Title);
            // pyMEP also read the conduit_analysis folder and the Python
            // executable from Settings here; the analysis runs in-process now.

            Log("### Encasement");
            Log(Py.Fmt("Export folder: **{}**", _folder));

            // ---------------------------------------------------------------------------
            // Mode switch: selection -> full chain, no selection -> rebuild only
            // ---------------------------------------------------------------------------
            ICollection<ElementId> selIds = UiDoc.Selection.GetElementIds();
            bool hasSelection = selIds != null && selIds.Count > 0;

            if (!hasSelection)
            {
                // ------------------------------------------------------------------
                // Rebuild-only mode
                // ------------------------------------------------------------------
                Log("No selection - rebuild-only mode.");
                if (!Forms.Alert("No selection. Rebuild ducts + connections from the latest "
                                 + "analysis CSVs?",
                                 title: "Encasement", yes: true, no: true))
                {
                    Log("Cancelled.");
                    _log.Close();
                    throw Script.Exit();
                }

                FinishBuild(RunBuildStage());
            }

            // ---------------------------------------------------------------------------
            // Full chain: Export -> Compute -> (confirm) -> Build
            // ---------------------------------------------------------------------------
            // Ask for the encasement cover (offset) up front.
            // Cover is added to the outside of the pipe envelope in every direction:
            //   width  = pipe spread + OD + 2*cover
            //   height = pipe Z-spread + OD + 2*cover
            // So the duct cross-section grows by 2*cover in both X and Z for each
            // collection. Passed through to the analysis as its cover.
            string coverStr = Forms.AskForString(
                prompt: "Encasement cover (offset) in mm.\n\n"
                        + "Added on every side of the pipe envelope - duct width and\n"
                        + "height grow by 2 * cover compared to the bare pipe bundle.",
                @default: "100",
                title: "Encasement - cover");
            if (coverStr == null)
            {
                Log("Cancelled.");
                _log.Close();
                throw Script.Exit();
            }
            double coverMm;
            try
            {
                coverMm = EncasementLogic.ParseCover(coverStr);
            }
            catch (Exception ex)
            {
                Forms.Alert(Py.Fmt("Invalid cover value: '{}'\n\n{}", coverStr, ex.Message),
                            exitscript: true);
                throw Script.Exit();
            }

            Log(Py.Fmt("Cover: **{:.1f} mm**", coverMm));

            // ---------------------------------------------------------------------------
            // Step 1 - Export
            // ---------------------------------------------------------------------------
            Log("---");
            Log("### Step 1 / 2 - Export");

            Export.ExportResult r;
            try
            {
                r = Export.ExportPipework(_doc, UiDoc, _folder, Log);
                Log(Py.Fmt("Export complete - {} pipe(s), {} fitting(s) written.",
                           r.PipeCount, r.FitCount));
            }
            // IronPython's "except ValueError" also caught .NET ArgumentExceptions
            // (all but ArgumentNullException, which it called TypeError)
            catch (Exception ex) when (ex is ValueError || (ex is ArgumentException && !(ex is ArgumentNullException)))
            {
                // Selection / input problems - clean cancel, no Compute attempted
                Forms.Alert(ex.Message, exitscript: false);
                Log(Py.Fmt("Cancelled: {}", ex.Message));
                _log.Close();
                throw Script.Exit();
            }
            catch (Exception ex)
            {
                Log("### Export FAILED");
                Log(Py.Fmt("```\n{}\n```", ex.Message));
                Forms.Alert(Py.Fmt("Export failed:\n\n{}\n\nCompute skipped.", ex.Message));
                _log.Close();
                throw Script.Exit();
            }

            // The analysis needs BOTH sets: pipes/conduits give the runs, fittings give
            // the bends. ExportPipework only writes fittings_<TS>.csv when fittings
            // exist, and the analysis dies on an unpaired export - stop here with a
            // readable message instead.
            if (r.PipeCount == 0 || r.FitCount == 0)
            {
                Forms.Alert(Py.Fmt("Selection needs both pipes/conduits AND fittings for the "
                                   + "analysis.\n\nExported: {} pipe(s)/conduit(s), {} fitting(s).",
                                   r.PipeCount, r.FitCount));
                Log(Py.Fmt("Selection incomplete ({} pipe(s), {} fitting(s)) - Compute skipped.",
                           r.PipeCount, r.FitCount));
                _log.Close();
                throw Script.Exit();
            }

            // ---------------------------------------------------------------------------
            // Step 2 - Compute
            // ---------------------------------------------------------------------------
            Log("---");
            Log("### Step 2 / 2 - Compute");

            // pyMEP checked the conduit_analysis folder and run_analysis.py here
            // and logged the Python executable and the script path; the
            // analysis is part of the add-in now, so none of that can fail.
            Log(Py.Fmt("Export folder:  `{}`", _folder));
            Log("Running... (this may take a moment)");

            // Run synchronously, capturing what it prints - the arguments are the
            // ones the script put on run_analysis.py's command line.
            EncasementLogic.AnalysisResult run = EncasementLogic.RunAnalysis(
                EncasementLogic.AnalysisOptions(_folder, coverMm, r.Timestamp));
            string stdout = run.Stdout;
            string stderr = run.Stderr;
            int exitCode = run.ExitCode;

            Log("---");
            if (stdout.Length > 0)
            {
                Log("### Script output");
                Log(Py.Fmt("```\n{}\n```", stdout));
            }
            if (stderr.Length > 0)
            {
                Log("### stderr");
                Log(Py.Fmt("```\n{}\n```", stderr));
            }

            if (exitCode != 0)
            {
                Log(Py.Fmt("### Compute failed (exit {})", exitCode));
                Log("Build skipped - fix the compute error and re-run.");
                _log.Close();
                throw Script.Exit();
            }

            Log("### Compute done (exit 0)");
            Log(Py.Fmt("Outputs written to:\n\n`{}`", _folder));

            // ---------------------------------------------------------------------------
            // Step 3 - Confirm, then Build
            // ---------------------------------------------------------------------------
            string choice = Forms.Alert(
                "Analysis complete - review the 3D/plan views.\n\n"
                + "Build ducts + connections now?",
                new[] { "Build", "Not now" },
                title: "Encasement");

            if (choice != "Build")
            {
                Log("Build skipped by user.");
                Log("**Note:** re-click the Encasement button with NOTHING selected to "
                    + "rebuild from the latest analysis CSVs.");
                _log.Close();
                throw Script.Exit();
            }

            FinishBuild(RunBuildStage(r.Timestamp));
        }

        // ---------------------------------------------------------------------------
        // Helpers
        // ---------------------------------------------------------------------------

        /// <summary>newest_csv(pattern) in the export folder.</summary>
        private string NewestCsv(string pattern)
        {
            return EncasementLogic.NewestCsv(_folder, pattern);
        }

        private static string ElementMark(Element el)
        {
            Parameter p = el.get_Parameter(BuiltInParameter.ALL_MODEL_MARK) ?? el.LookupParameter("Mark");
            return p != null ? p.AsString() : null;
        }

        /// <summary>
        /// Ducts and duct fittings left behind by a previous Encasement build
        /// (Mark matches C#-O# or C#-O#@#). BuildConnections collects ducts by
        /// Mark across the WHOLE document, so leftovers would silently
        /// cross-connect old runs with new ones.
        /// </summary>
        private List<Element> FindPreviousBuildElements()
        {
            var old = new List<Element>();
            foreach (Element el in new FilteredElementCollector(_doc).OfClass(typeof(Duct)))
            {
                if (EncasementLogic.IsBuildMark(ElementMark(el))) old.Add(el);
            }
            var fittings = new FilteredElementCollector(_doc)
                .OfCategory(BuiltInCategory.OST_DuctFitting)
                .WhereElementIsNotElementType();
            foreach (Element el in fittings)
            {
                if (EncasementLogic.IsBuildMark(ElementMark(el))) old.Add(el);
            }
            return old;
        }

        /// <summary>
        /// If a previous build left marked ducts/fittings in the document, ask
        /// what to do with them. Returns true to continue building, false to
        /// cancel the build.
        /// </summary>
        private bool ConfirmPreviousBuild()
        {
            List<Element> oldElems = FindPreviousBuildElements();
            if (oldElems.Count == 0) return true;
            string choice = Forms.Alert(
                Py.Fmt("Found {} duct(s)/fitting(s) from a previous Encasement build "
                       + "(Mark 'C#-O#...').\n\n"
                       + "Building again on top of them would cross-connect the old runs "
                       + "with the new ones.", oldElems.Count),
                new[] { "Delete old & rebuild", "Keep & continue", "Cancel" },
                title: "Encasement");
            if (choice == "Delete old & rebuild")
            {
                int deleted = 0;
                using (var t = new Transaction(_doc, Brand.Text("Encasement - clear previous build")))
                {
                    t.Start();
                    foreach (Element el in oldElems)
                    {
                        try
                        {
                            _doc.Delete(el.Id);
                            deleted += 1;
                        }
                        catch (Exception)
                        {
                            // Already gone (cascade delete of a joined fitting).
                        }
                    }
                    t.Commit();
                }
                Log(Py.Fmt("Deleted **{}** element(s) from the previous build.", deleted));
                return true;
            }
            if (choice == "Keep & continue")
            {
                Log("**Warning:** keeping previous build elements - old and new "
                    + "runs may end up cross-connected.");
                return true;
            }
            Log("Cancelled - previous build left untouched.");
            return false;
        }

        /// <summary>
        /// Build ducts then connections from analysis CSVs.
        ///
        /// <paramref name="ts"/> (selection mode) is the export timestamp of
        /// this run: the exact duct_centrelines_&lt;ts&gt;.csv /
        /// plan_bend_outlines_&lt;ts&gt;.csv are preferred, falling back to the
        /// newest files with a logged warning. If the centrelines lookup falls
        /// back, the bends CSV MUST share the timestamp of the centrelines CSV
        /// actually used. With no ts (rebuild mode) the newest centrelines CSV
        /// is used and the bends CSV MUST share its timestamp. The centrelines
        /// CSV is resolved (and its absence aborts the stage) BEFORE
        /// ConfirmPreviousBuild() may delete anything.
        ///
        /// Returns (ducts_created, ducts_failed, elbows_created, elbows_failed)
        /// on a full run, or null if the stage aborted before both builders ran
        /// (missing CSV or a hard error). Callers decide what to do with the
        /// output window - this never closes it.
        /// </summary>
        private (int, int, int, int)? RunBuildStage(string ts = null)
        {
            // Resolve the centrelines CSV BEFORE ConfirmPreviousBuild(): that
            // dialog can DELETE the previous build in a committed transaction, so
            // it must never fire and then leave us with nothing to build.
            string clCsv = null;
            bool clFellBack = false;
            if (!string.IsNullOrEmpty(ts))
            {
                string exact = Path.Combine(_folder, Py.Fmt("duct_centrelines_{}.csv", ts));
                if (File.Exists(exact))
                {
                    clCsv = exact;
                }
                else
                {
                    Log(Py.Fmt("**Warning:** duct_centrelines_{}.csv not found - falling "
                               + "back to the newest centrelines CSV.", ts));
                    clFellBack = true;
                }
            }
            if (clCsv == null)
                clCsv = NewestCsv("duct_centrelines_*.csv");
            if (clCsv == null)
            {
                Forms.Alert(Py.Fmt("No duct_centrelines_<TS>.csv found in:\n\n{}\n\n"
                                   + "Run Encasement with pipework selected first.", _folder));
                Log("No duct_centrelines CSV found - build aborted.");
                return null;
            }

            if (!ConfirmPreviousBuild()) return null;

            // --- Ducts --------------------------------------------------------------
            Log("---");
            Log("### Build 1 / 2 - Ducts");
            Log(Py.Fmt("CSV: `{}`", Path.GetFileName(clCsv)));

            int ductsCreated, ductsFailed;
            try
            {
                (ductsCreated, ductsFailed) = Build.BuildDuctsFromCentrelines(
                    _doc, clCsv,
                    ductTypeName: Config.GetDuctTypeName(),
                    systemTypeName: Config.GetDuctSystemTypeName(),
                    log: Log);
            }
            catch (Exception ex)
            {
                Forms.Alert(Py.Fmt("Build Ducts failed:\n\n{}", ex.Message));
                Log(Py.Fmt("Build Ducts error: {}", ex.Message));
                return null;
            }

            // --- Connections ----------------------------------------------------
            Log("---");
            Log("### Build 2 / 2 - Connections");

            string bendCsv = null;
            if (!string.IsNullOrEmpty(ts) && !clFellBack)
            {
                string exact = Path.Combine(_folder, Py.Fmt("plan_bend_outlines_{}.csv", ts));
                if (File.Exists(exact))
                {
                    bendCsv = exact;
                }
                else
                {
                    Log(Py.Fmt("**Warning:** plan_bend_outlines_{}.csv not found - falling "
                               + "back to the newest bends CSV.", ts));
                    bendCsv = NewestCsv("plan_bend_outlines_*.csv");
                }
            }
            else
            {
                // Rebuild mode, or the centrelines lookup fell back to a different
                // analysis run: the bends CSV must come from the SAME analysis run
                // as the centrelines CSV actually used, or the elbows get radii
                // from a different run.
                string clTs = EncasementLogic.CsvTimestamp(clCsv);
                string want = clTs != null
                    ? Path.Combine(_folder, Py.Fmt("plan_bend_outlines_{}.csv", clTs))
                    : null;
                if (want != null && File.Exists(want))
                {
                    bendCsv = want;
                }
                else
                {
                    Forms.Alert(Py.Fmt("plan_bend_outlines_{}.csv (same analysis run as the "
                                       + "centrelines CSV) was not found in:\n\n{}\n\n"
                                       + "Connections skipped - re-run the analysis to get a "
                                       + "matching pair.", clTs, _folder));
                    Log(Py.Fmt("Ducts:  created **{}**, failed **{}**", ductsCreated, ductsFailed));
                    Log(Py.Fmt("No plan_bend_outlines CSV with timestamp {} - connections "
                               + "aborted.", clTs));
                    return null;
                }
            }
            if (bendCsv == null)
            {
                Forms.Alert(Py.Fmt("No plan_bend_outlines_<TS>.csv found in:\n\n{}\n\n"
                                   + "Run Encasement with pipework selected first.", _folder));
                Log("No plan_bend_outlines CSV found - build aborted after ducts.");
                return null;
            }
            Log(Py.Fmt("Bends CSV: `{}`", Path.GetFileName(bendCsv)));

            int elbowsCreated, elbowsFailed;
            try
            {
                (elbowsCreated, elbowsFailed) = Connect.BuildConnections(_doc, bendCsv, log: Log);
            }
            catch (Exception ex)
            {
                Forms.Alert(Py.Fmt("Build Connections failed:\n\n{}", ex.Message));
                Log(Py.Fmt("Build Connections error: {}", ex.Message));
                return null;
            }

            return (ductsCreated, ductsFailed, elbowsCreated, elbowsFailed);
        }

        /// <summary>
        /// Print the combined summary and close. Self-destructs the output
        /// window ONLY when everything succeeded with zero failures; on any
        /// failure (or an aborted stage) the window stays open so the report
        /// can be read. Always ends the command.
        /// </summary>
        private void FinishBuild((int, int, int, int)? result)
        {
            if (result == null)
            {
                Log("---");
                Log("### Build did not complete - see messages above.");
                _log.Close();
                throw Script.Exit();
            }

            var (ductsCreated, ductsFailed, elbowsCreated, elbowsFailed) = result.Value;
            Log("---");
            Log("### Encasement build summary");
            Log(Py.Fmt("Ducts:  created **{}**, failed **{}**", ductsCreated, ductsFailed));
            Log(Py.Fmt("Elbows: created **{}**, failed **{}**", elbowsCreated, elbowsFailed));

            if (ductsFailed == 0 && elbowsFailed == 0)
            {
                Log("All done - no failures.");
                _log.Close();
                _output.SelfDestruct(5);
            }
            else
            {
                Log("**Some rows failed - review the messages above.** "
                    + "(Window left open.)");
                _log.Close();
            }
            throw Script.Exit();
        }
    }
}
