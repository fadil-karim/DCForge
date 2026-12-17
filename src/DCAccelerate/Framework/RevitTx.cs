using System;
using Autodesk.Revit.DB;
using DCAccelerate.Core;

namespace DCAccelerate.Framework
{
    /// <summary>
    /// pyRevit's transaction context manager, for the scripts written as
    ///
    ///     with revit.Transaction("Drape floors to topo"):
    ///         ...
    ///
    /// which becomes
    ///
    ///     RevitTx.Run(Doc, "Drape floors to topo", () => { ... });
    ///
    /// Same behaviour as the original: the body runs inside one transaction
    /// (a sub-transaction when one is already open); an error in the body
    /// rolls everything back, is noted in the output window and travels on
    /// to the caller; an error while committing rolls back and is noted,
    /// but does NOT travel on.
    ///
    /// Scripts that drive Revit's own Transaction class
    /// (`with Transaction(doc, name) as t: t.Start() ... t.Commit()`) are
    /// ported with a plain C# using block instead.
    /// </summary>
    public static class RevitTx
    {
        /// <summary>The name pyRevit gave a transaction that was not given one.</summary>
        public const string DefaultName = "pyRevit Transaction";

        public static void Run(Document doc, string name, Action body)
        {
            if (doc == null) doc = Session.Doc;
            if (doc.IsModifiable)
            {
                using (var sub = new SubTransaction(doc))
                {
                    sub.Start();
                    try { body(); }
                    catch (Exception ex)
                    {
                        sub.RollBack();
                        NoteBodyError(ex);
                        throw;
                    }
                    try { sub.Commit(); }
                    catch (Exception ex)
                    {
                        sub.RollBack();
                        NoteCommitError(ex);
                    }
                }
                return;
            }

            using (var t = new Transaction(doc, Brand.Text(string.IsNullOrEmpty(name) ? DefaultName : name)))
            {
                FailureHandlingOptions opts = t.GetFailureHandlingOptions();
                opts = opts.SetClearAfterRollback(false);
                opts = opts.SetForcedModalHandling(false);
                t.SetFailureHandlingOptions(opts);
                t.Start();
                try { body(); }
                catch (Exception ex)
                {
                    t.RollBack();
                    NoteBodyError(ex);
                    throw;
                }
                try { t.Commit(); }
                catch (Exception ex)
                {
                    t.RollBack();
                    NoteCommitError(ex);
                }
            }
        }

        private static void NoteBodyError(Exception ex)
        {
            if (ex is ScriptExit) return;
            Note(Py.Fmt("Error in Transaction Context. Rolling back changes. | {}:{}", ex.GetType().Name, ex.Message));
        }

        private static void NoteCommitError(Exception ex)
        {
            Note(Py.Fmt("Error in Transaction Commit. Rolling back changes. | {}", ex.Message));
        }

        private static void Note(string text)
        {
            try { Script.GetOutput().PrintMd("**ERROR** " + text); }
            catch (Exception) { }
        }
    }
}
