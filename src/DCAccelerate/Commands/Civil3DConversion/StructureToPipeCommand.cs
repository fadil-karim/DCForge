using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using CylinderInfo = DCAccelerate.Lib.ReplaceStructure.CylinderInfo;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Civil 3D Conversion > Structure to Pipe (port of
    /// 01_Civil3DConversion.panel/04_PipeTools.stack/02_StructureToPipe.pushbutton/script.py)
    /// - replace a cylinder structure (a Generic Cylinder Plumbing Fixture
    /// carrying DIA + H) with a real vertical Revit pipe of the same diameter
    /// and length, in the same place and system, and delete the original.
    ///
    /// Select one or more such cylinders and run it. Each becomes a pipe of
    /// its DIA bore, H long, standing on the cylinder's base at its exact XY,
    /// taking the cylinder's System Type (and Mark / Comments). A one-off
    /// conversion tool for models where vertical risers were placed as
    /// placeholder cylinders.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class StructureToPipeCommand : DcaCommand
    {
        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "StructureToPipe");
            Document doc = Doc;

            log.Log("### Structure to Pipe");

            // ---------------------------------------------------------------
            // 1. Gather selected family instances that carry DIA + H
            // ---------------------------------------------------------------
            var candidates = new List<(Element el, CylinderInfo info, string name)>();
            var skipped = new List<string>();
            foreach (ElementId eid in UiDoc.Selection.GetElementIds())
            {
                Element el = doc.GetElement(eid);
                if (!(el is FamilyInstance))
                    continue;
                var (info, reason) = ReplaceStructure.ReadCylinder(el);
                if (info != null)
                    // capture the name now - it is deleted during the replace
                    candidates.Add((el, info, RevitUtil.SafeName(el)));
                else
                    skipped.Add(reason);
            }

            if (candidates.Count == 0)
            {
                Forms.Alert(Py.Fmt(
                    "Select one or more cylinder structures (family instances with " +
                    "DIA and H parameters) first.\n\n{}",
                    skipped.Count != 0 ? string.Join("\n", skipped.Take(5)) : ""),
                    exitscript: true);
                throw Script.Exit();
            }

            log.Log(Py.Fmt("**{}** cylinder(s) to convert; {} selected element(s) skipped.",
                           candidates.Count, skipped.Count));

            // ---------------------------------------------------------------
            // 2. Resolve a pipe type to build with (Settings default, else first)
            // ---------------------------------------------------------------
            string pref;
            try
            {
                pref = Config.GetPipeTypeName();
            }
            catch (Exception)
            {
                pref = null;
            }
            PipeType pipeType = ReplaceStructure.ResolvePipeType(doc, pref);
            if (pipeType == null)
            {
                Forms.Alert("This model has no pipe types to build with. Load or " +
                            "create a pipe type first.", exitscript: true);
                throw Script.Exit();
            }
            log.Log(Py.Fmt("Pipe type: **{}**", RevitUtil.SafeName(pipeType)));

            // ---------------------------------------------------------------
            // 3. Confirm
            // ---------------------------------------------------------------
            string msg = Py.Fmt("Replace {} cylinder(s) with pipes?\n\n", candidates.Count);
            foreach (var (el, info, name) in candidates.Take(8))
                msg += Py.Fmt("  {}: {:.0f} mm dia x {:.0f} mm long\n",
                              name, RevitUtil.Ft2Mm(info.DiaFt), RevitUtil.Ft2Mm(info.HeightFt));
            if (candidates.Count > 8)
                msg += Py.Fmt("  ... and {} more\n", candidates.Count - 8);
            msg += "\nEach original cylinder is deleted.";
            if (Forms.Alert(msg, new[] { "Replace", "Cancel" }, title: "Structure to Pipe") != "Replace")
            {
                Forms.Alert("Cancelled - nothing changed.", exitscript: true);
                throw Script.Exit();
            }

            // ---------------------------------------------------------------
            // 4. Replace them ALL in one transaction - one undo step, and
            //    Revit's warning dialogs are dismissed as they arrive, so a
            //    big selection never stops to ask
            // ---------------------------------------------------------------
            ReplaceStructure.ReplaceAllResult res;
            try
            {
                res = ReplaceStructure.ReplaceAllWithPipes(doc, candidates.Select(c => c.el).ToList(),
                                                           pipeType, log: log.Log);
            }
            catch (Exception ex) when (!(ex is ScriptExit))
            {
                log.Log(Py.FormatExc(ex));
                Forms.Alert(Py.Fmt("Nothing was replaced - the model is unchanged.\n\n" +
                                   "{}", ex.Message), title: "Structure to Pipe", exitscript: true);
                throw Script.Exit();
            }

            int done = res.Done, failed = res.Failed;

            log.Log("#### Summary");
            log.Log(Py.Fmt("- Cylinders replaced with pipes: **{}**", done));
            if (failed != 0)
                log.Log(Py.Fmt("- Failed (left untouched): **{}**", failed));

            Forms.Alert(
                Py.Fmt("Replaced {} cylinder(s) with pipes.{}",
                       done,
                       failed != 0 ? Py.Fmt("\n{} failed - see the report.", failed) : ""),
                title: "Structure to Pipe");
            log.Close();
        }
    }
}
