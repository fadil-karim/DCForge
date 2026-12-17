using Autodesk.Revit.Attributes;
using DCAutomate.Framework;
using DCAutomate.Lib;

namespace DCAutomate.Commands
{
    /// <summary>
    /// Path > Flat Kerb - lay kerb units along a picked line, laid LEVEL on the terrain
    /// (port of 04_Path.panel/01_FlatKerb.pushbutton/script.py - the work is
    /// KerbRun.Run, shared with the other kerb button).
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class FlatKerbCommand : DcaCommand
    {
        protected override void Run()
        {
            KerbRun.Run(KerbRun.FLAT);
        }
    }
}
