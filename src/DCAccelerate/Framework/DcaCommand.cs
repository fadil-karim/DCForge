using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DCAccelerate.Core;

namespace DCAccelerate.Framework
{
    /// <summary>
    /// Base class of every ribbon command. A command is the port of one
    /// pyRevit script: its body goes into <see cref="Run"/> and reads top to
    /// bottom exactly like the script did.
    ///
    ///   [Transaction(TransactionMode.Manual)]
    ///   public sealed class MergePipesCommand : DcaCommand
    ///   {
    ///       protected override void Run() { ... }
    ///   }
    ///
    /// The result Revit sees matches what pyRevit reported for a script:
    /// a body that runs to its end succeeds; <c>throw Script.Exit();</c>
    /// (script.exit(), or an alert with exitscript) and any unhandled error
    /// both come back as cancelled - and an unhandled error is written to the
    /// output window first.
    ///
    /// The [Transaction] attribute has to sit on every concrete command
    /// class: Revit reads it from the class it instantiates.
    /// </summary>
    public abstract class DcaCommand : IExternalCommand
    {
        /// <summary>__revit__ - the Revit application.</summary>
        protected UIApplication UiApp { get; private set; }

        /// <summary>revit.uidoc - the active UI document (null when no document is open).</summary>
        protected UIDocument UiDoc { get; private set; }

        /// <summary>revit.doc - the active document (null when no document is open).</summary>
        protected Document Doc { get; private set; }

        /// <summary>What Revit handed the command.</summary>
        protected ExternalCommandData CommandData { get; private set; }

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Session.EnsureInitialized();
            CommandData = commandData;
            UiApp = commandData.Application;
            UiDoc = UiApp.ActiveUIDocument;
            Doc = UiDoc != null ? UiDoc.Document : null;
            Session.Begin(GetType(), UiApp);
            try
            {
                Run();
                return Result.Succeeded;
            }
            catch (ScriptExit)
            {
                return Result.Cancelled;
            }
            catch (Exception ex)
            {
                // an exit raised inside a dialog's event handler arrives wrapped
                if (Unwrap(ex) is ScriptExit) return Result.Cancelled;
                try { Script.GetOutput().ReportError(Unwrap(ex)); }
                catch (Exception) { }
                return Result.Cancelled;
            }
            finally
            {
                Wpf.CloseStrays();
                Session.End();
            }
        }

        private static Exception Unwrap(Exception ex)
        {
            while (ex is System.Reflection.TargetInvocationException && ex.InnerException != null)
                ex = ex.InnerException;
            return ex;
        }

        /// <summary>The command's body - the port of the script.</summary>
        protected abstract void Run();

        /// <summary>
        /// Run another command's body inside this one - what pyMEP does when
        /// Sheets Full Pipeline compiles and exec()s the script of the button
        /// that owns a step. The step sees the same Revit context and the same
        /// output window. Like exec(), nothing is caught here: a
        /// <see cref="ScriptExit"/> (the step stopped itself) or any other
        /// exception reaches the caller, which decides what it means.
        /// </summary>
        protected void RunStep(DcaCommand step)
        {
            if (step == null) throw new ArgumentNullException("step");
            step.CommandData = CommandData;
            step.UiApp = UiApp;
            step.UiDoc = UiDoc;
            step.Doc = Doc;
            step.Run();
        }
    }

    /// <summary>revit.get_selection(): the current selection as elements, and a way to replace it.</summary>
    public sealed class RevitSelection
    {
        private readonly UIDocument _uidoc;

        public RevitSelection(UIDocument uidoc)
        {
            _uidoc = uidoc;
        }

        /// <summary>.element_ids</summary>
        public List<ElementId> ElementIds
        {
            get { return _uidoc.Selection.GetElementIds().ToList(); }
        }

        /// <summary>.elements - the selected elements (ids that no longer resolve are skipped).</summary>
        public List<Element> Elements
        {
            get
            {
                Document doc = _uidoc.Document;
                return _uidoc.Selection.GetElementIds().Select(id => doc.GetElement(id)).Where(e => e != null).ToList();
            }
        }

        public bool IsEmpty { get { return _uidoc.Selection.GetElementIds().Count == 0; } }

        /// <summary>.set_to(ids) - replace the selection.</summary>
        public void SetTo(IEnumerable<ElementId> ids)
        {
            _uidoc.Selection.SetElementIds(ids.ToList());
        }

        public void SetTo(IEnumerable<Element> elements)
        {
            _uidoc.Selection.SetElementIds(elements.Select(e => e.Id).ToList());
        }

        /// <summary>revit.get_selection() for the active document.</summary>
        public static RevitSelection Get()
        {
            return new RevitSelection(Session.UiDoc);
        }
    }
}
