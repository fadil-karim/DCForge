using Autodesk.Revit.Attributes;
using DCForge.Framework;
using DCForge.Lib;

namespace DCForge.Commands
{
    /// <summary>
    /// Path > Flat Kerb - lay kerb units along a picked line, laid LEVEL on the terrain
    /// (port of 04_Path.panel/01_FlatKerb.pushbutton/script.py - the work is
    /// KerbRun.Run, shared with the other kerb button).
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class FlatKerbCommand : DcfCommand
    {
        protected override void Run()
        {
            KerbRun.Run(KerbRun.FLAT);
        }
    }
}
