using Autodesk.Revit.Attributes;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Path > Angled Kerb - lay kerb units along a picked line, TILTED onto the terrain
    /// (port of 04_Path.panel/00_AngledKerb.pushbutton/script.py - the work is
    /// KerbRun.Run, shared with the other kerb button).
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class AngledKerbCommand : DcaCommand
    {
        protected override void Run()
        {
            KerbRun.Run(KerbRun.ANGLED);
        }
    }
}
