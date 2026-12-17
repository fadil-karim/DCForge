using System;
using System.Collections.Generic;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Pipe Dia+Slope - populate the project parameter
    /// 'MEP_pipe_dia_slope_label' on every pipe with a static text like
    /// '160mm @ 1:100' or '160mm @ level' (port of
    /// 06_Annotate.panel/03_PipeDiaSlopeLabel.pushbutton/script.py).
    ///
    /// Selection logic:
    ///   - If any pipes are pre-selected, only those are processed (workset
    ///     prompt is skipped - pre-selection is the more specific filter).
    ///   - Otherwise, on a workshared document, a checkbox dialog opens
    ///     listing every workset that contains pipes (with the per-workset
    ///     pipe count next to the name). Tick the worksets to update;
    ///     cancelling aborts cleanly. Empty worksets and worksets without
    ///     pipes are hidden.
    ///   - On a non-workshared document the prompt is skipped and every
    ///     pipe in the model is processed.
    ///
    /// The written value is static - re-run after diameters or slopes change
    /// to refresh the labels.
    ///
    /// Source values:
    ///   - Diameter: BuiltInParameter.RBS_PIPE_DIAMETER_PARAM (nominal /
    ///     trade size). Read as feet internally, converted to mm via *304.8.
    ///   - Slope:    BuiltInParameter.RBS_PIPE_SLOPE (rise/run decimal).
    ///     Inverted and rounded to int for the '1:X' form; magnitudes below
    ///     1e-9 are written as 'level'.
    ///
    /// Pipes that don't have the 'MEP_pipe_dia_slope_label' project parameter
    /// (or that have it read-only) are skipped and counted in the summary
    /// alert.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class PipeDiaSlopeLabelCommand : DcaCommand
    {
        // ---------------------------------------------------------------------------
        // Helpers
        // ---------------------------------------------------------------------------

        /// <summary>
        /// Wrapper for the workset checklist - exposes a Name for the
        /// checkbox label and keeps the workset id reachable after the
        /// dialog returns the selected items.
        /// </summary>
        private sealed class WsChoice
        {
            public readonly string Name;
            public readonly long WsIdInt;

            public WsChoice(string wsName, long wsIdInt, int pipeCount)
            {
                Name = Py.Fmt("{}  ({} pipes)", wsName, pipeCount);
                WsIdInt = wsIdInt;
            }
        }

        /// <summary>Build the label string for a single pipe.</summary>
        private static string MakeLabel(Element pipe)
        {
            // Diameter: Revit internal feet (the pure half turns it into mm)
            Parameter diaP = pipe.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM);
            double? diaFt = diaP != null ? diaP.AsDouble() : (double?)null;

            // Slope: rise/run decimal (e.g. 0.01 == 1:100)
            Parameter slopeP = pipe.get_Parameter(BuiltInParameter.RBS_PIPE_SLOPE);
            double? slope = slopeP != null ? slopeP.AsDouble() : (double?)null;

            return PipeDiaSlopeLabelLogic.LabelText(diaFt, slope);
        }

        // ---------------------------------------------------------------------------
        // Main
        // ---------------------------------------------------------------------------
        protected override void Run()
        {
            Document doc = Doc;
            UIDocument uidoc = UiDoc;

            List<Element> pipes = null;

            // Pre-selection wins: if the user has pipes selected before clicking,
            // process those directly and skip the workset prompt entirely.
            var selIds = new List<ElementId>(uidoc.Selection.GetElementIds());
            if (selIds.Count > 0)
            {
                var selPipes = new List<Element>();
                foreach (ElementId i in selIds)
                {
                    Element e = doc.GetElement(i);
                    if (e is Pipe)
                        selPipes.Add(e);
                }
                if (selPipes.Count > 0)
                    pipes = selPipes;
            }

            if (pipes == null)
            {
                // No pre-selection - collect every pipe in the model.
                var allPipes = new List<Element>(
                    new FilteredElementCollector(doc)
                        .OfClass(typeof(Pipe))
                        .WhereElementIsNotElementType()
                        .ToElements());
                if (allPipes.Count == 0)
                {
                    Forms.Alert("No pipes in the model.", exitscript: true);
                    throw Script.Exit();
                }

                // (the Python's HAVE_WORKSET_API is always true: the workset classes exist in every Revit)
                if (doc.IsWorkshared)
                {
                    // Group pipes by their workset id.
                    var wsOrder = new List<long>();
                    var pipesByWs = new Dictionary<long, List<Element>>();
                    foreach (Element p in allPipes)
                    {
                        long wsInt;
                        try
                        {
                            wsInt = RevitUtil.IdValue(p.WorksetId);
                        }
                        catch (Exception)
                        {
                            wsInt = -1;
                        }
                        List<Element> ps;
                        if (!pipesByWs.TryGetValue(wsInt, out ps))
                        {
                            ps = new List<Element>();
                            pipesByWs[wsInt] = ps;
                            wsOrder.Add(wsInt);
                        }
                        ps.Add(p);
                    }

                    // Map workset id -> name across all user worksets (the workset
                    // collector may legitimately miss system worksets; pipes on
                    // those get a fallback display name).
                    var wsNameById = new Dictionary<long, string>();
                    try
                    {
                        foreach (Workset ws in new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset))
                            wsNameById[RevitUtil.IdValue(ws.Id)] = ws.Name;
                    }
                    catch (Exception)
                    {
                    }

                    // Build choices: only worksets that actually contain pipes,
                    // sorted alphabetically by display name.
                    var choices = new List<WsChoice>();
                    foreach (long wsInt in wsOrder)
                    {
                        string name;
                        if (!wsNameById.TryGetValue(wsInt, out name))
                            name = Py.Fmt("(non-user workset #{})", wsInt);
                        choices.Add(new WsChoice(name, wsInt, pipesByWs[wsInt].Count));
                    }
                    Py.Sort(choices, c => c.Name.ToLowerInvariant());

                    if (choices.Count == 0)
                    {
                        Forms.Alert("No worksets contain pipes.", exitscript: true);
                        throw Script.Exit();
                    }

                    List<WsChoice> pickedChoices = Forms.SelectManyFromList(
                        choices,
                        title: "Pipe Dia+Slope - pick worksets to update",
                        buttonName: "Update",
                        name: c => c.Name);
                    if (pickedChoices == null || pickedChoices.Count == 0)
                        throw Script.Exit();    // cancelled

                    var pickedIds = new HashSet<long>();
                    foreach (WsChoice c in pickedChoices)
                        pickedIds.Add(c.WsIdInt);

                    pipes = new List<Element>();
                    foreach (Element p in allPipes)
                    {
                        // read without the guard used above, as the Python does
                        if (pickedIds.Contains(RevitUtil.IdValue(p.WorksetId)))
                            pipes.Add(p);
                    }
                }
                else
                {
                    // Non-workshared - process all pipes.
                    pipes = allPipes;
                }
            }

            if (pipes.Count == 0)
            {
                Forms.Alert("No pipes to process after filtering.", exitscript: true);
                throw Script.Exit();
            }

            int written = 0;
            int skippedMissing = 0;    // no MEP_pipe_dia_slope_label parameter on the pipe
            int skippedRo = 0;         // parameter exists but is read-only
            int skippedError = 0;      // Set() threw (wrong type, value rejected, etc.)
            string lastErrorMsg = "";

            using (var t = new Transaction(doc, Brand.Text("pyMEP: Write pipe dia/slope label")))
            {
                RevitUtil.Quiet(t);
                t.Start();
                try
                {
                    foreach (Element p in pipes)
                    {
                        Parameter tgt = p.LookupParameter(PipeDiaSlopeLabelLogic.PARAM);
                        if (tgt == null)
                        {
                            skippedMissing += 1;
                            continue;
                        }
                        if (tgt.IsReadOnly)
                        {
                            skippedRo += 1;
                            continue;
                        }
                        try
                        {
                            // counted as written whatever Set() returns, as in the Python
                            tgt.Set(MakeLabel(p));
                            written += 1;
                        }
                        catch (Exception ex)
                        {
                            skippedError += 1;
                            lastErrorMsg = Py.Fmt("{}: {}", Py.ExcName(ex), ex.Message);
                        }
                    }
                    t.Commit();
                }
                catch (Exception ex)
                {
                    t.RollBack();
                    Forms.Alert(Py.Fmt("Rolled back (placed {} of {} before the error):\n\n" +
                                       "{}: {}", written, pipes.Count,
                                       Py.ExcName(ex), ex.Message),
                                exitscript: true);
                    throw Script.Exit();
                }
            }

            // ---------------------------------------------------------------------------
            // Summary
            // ---------------------------------------------------------------------------
            Forms.Alert(PipeDiaSlopeLabelLogic.Summary(pipes.Count, written, skippedMissing, skippedRo,
                                                       skippedError, lastErrorMsg));

            // Close the output window if anything opened it.
            try
            {
                Script.GetOutput().Close();
            }
            catch (Exception)
            {
            }
        }
    }
}
