using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Align to Topo - drop family instances onto a surface
    /// (port of 03_Topography.panel/00_AlignToTopo.pushbutton/script.py).
    ///
    /// Flow:
    ///   1. Pick the family types to adjust (searchable checkbox list of
    ///      every placed 'Family : Type', with instance counts).
    ///   2. The surfaces: a pre-selection of Toposolids / Topography /
    ///      Floors is used when you have one; otherwise pick them in the
    ///      model (multi-select, Finish when done).
    ///   3. Every instance of the chosen types is projected straight down
    ///      onto the TOP of the chosen surfaces at its own X,Y, and its
    ///      'Elevation from Level' / 'Offset from Host' is set so the
    ///      instance sits exactly on the surface there.
    ///
    /// Instances whose X,Y is not above any chosen surface are reported and
    /// left untouched, as are instances already on the surface (within
    /// 0.5 mm).
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class AlignToTopoCommand : DcaCommand
    {
        private sealed class TypeOption
        {
            public readonly ElementId SymId;
            public readonly string Name;

            public TypeOption(string label, ElementId symId, int count)
            {
                SymId = symId;
                Name = AlignToTopoLogic.OptionName(label, count);
            }
        }

        private sealed class SurfaceFilter : ISelectionFilter
        {
            public bool AllowElement(Element el)
            {
                return TopoAlign.IsSurfaceElement(el);
            }

            public bool AllowReference(Reference reference, XYZ pt)
            {
                return true;
            }
        }

        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "AlignToTopo");
            Document doc = Doc;
            UIDocument uidoc = UiDoc;

            log.Log("### Align to Topo");

            // ---------------------------------------------------------------
            // 1. Which family types (searchable, checkboxes)
            // ---------------------------------------------------------------
            List<(string label, ElementId symbolId, int count)> types = TopoAlign.ListLeveledFamilyTypes(doc);
            if (types.Count == 0)
            {
                Forms.Alert("No point-placed family instances in this model.",
                            exitscript: true);
                throw Script.Exit();
            }

            List<TypeOption> opts = types.Select(t => new TypeOption(t.label, t.symbolId, t.count)).ToList();
            List<TypeOption> picked = Forms.SelectManyFromList(
                opts,
                title: "Align to Topo - pick the family types to adjust",
                buttonName: "Pick surfaces ->",
                name: o => o.Name);
            if (picked == null || picked.Count == 0)
            {
                Forms.Alert("Nothing picked.", exitscript: true);
                throw Script.Exit();
            }
            List<ElementId> symbolIds = picked.Select(o => o.SymId).ToList();
            log.Log(Py.Fmt("Types picked: **{}**", symbolIds.Count));
            foreach (TypeOption o in picked) log.Log(Py.Fmt("  - {}", o.Name));

            // ---------------------------------------------------------------
            // 2. Which surfaces: pre-selection first, else pick in the model
            // ---------------------------------------------------------------
            var surfaceIds = new List<ElementId>();
            try
            {
                foreach (ElementId eid in uidoc.Selection.GetElementIds())
                {
                    if (TopoAlign.IsSurfaceElement(doc.GetElement(eid))) surfaceIds.Add(eid);
                }
            }
            catch (Exception) { }

            if (surfaceIds.Count > 0)
            {
                log.Log(Py.Fmt("Using the current selection: **{}** surface(s).",
                               surfaceIds.Count));
            }
            else
            {
                Forms.Alert(
                    "Now pick the surface(s) to align to - Toposolids, Topography " +
                    "or Floors - then press Finish.",
                    title: "Pick surfaces");
                IList<Reference> refs;
                try
                {
                    refs = uidoc.Selection.PickObjects(
                        ObjectType.Element, new SurfaceFilter(),
                        "Pick Toposolids / Topography / Floors, then Finish");
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    Forms.Alert("Cancelled - nothing was changed.", exitscript: true);
                    throw Script.Exit();
                }
                surfaceIds = refs.Select(r => r.ElementId).ToList();
                if (surfaceIds.Count == 0)
                {
                    Forms.Alert("No surfaces picked - nothing was changed.",
                                exitscript: true);
                    throw Script.Exit();
                }
                log.Log(Py.Fmt("Surfaces picked: **{}**.", surfaceIds.Count));
            }

            // ---------------------------------------------------------------
            // 3. Confirm + run
            // ---------------------------------------------------------------
            if (Forms.Alert(
                    Py.Fmt("Set 'Elevation from Level' on every instance of {} type(s) so " +
                           "each sits on the TOP of the {} chosen surface(s) at its own " +
                           "X,Y?\n\nInstances not above any chosen surface are left " +
                           "untouched and reported.", symbolIds.Count, surfaceIds.Count),
                    new[] { "Align", "Cancel" },
                    title: "Align to Topo") != "Align")
            {
                Forms.Alert("Cancelled.", exitscript: true);
                throw Script.Exit();
            }

            try
            {
                (int adjusted, int missed, int skipped, int unchanged) = TopoAlign.AlignInstancesToSurfaces(
                    doc, symbolIds, surfaceIds, log: log.Log);
                Forms.Alert(
                    Py.Fmt("Done.\n\nAdjusted: {}\nAlready on surface: {}\n" +
                           "No surface under X,Y: {}\nSkipped (no level / offset param / " +
                           "location point): {}", adjusted, unchanged, missed, skipped),
                    title: "Align to Topo");
            }
            catch (Exception ex)
            {
                log.Log(Py.Fmt("Error: {}", ex.Message));
                log.Log(Py.FormatExc(ex));
                // type(ex).__name__: the error's Python name, as the script showed it
                Forms.Alert(Py.Fmt("{}:\n\n{}", AlignToTopoLogic.ExcTypeName(ex), ex.Message));
            }
            finally
            {
                log.Close();
            }
        }
    }
}
