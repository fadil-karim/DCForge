using Autodesk.Revit.Attributes;
using DCForge.Framework;
using DCForge.Lib;

namespace DCForge.Commands
{
    /// <summary>
    /// Civil 3D Conversion > Place Structures (port of
    /// 01_PlaceStructures.pushbutton/script.py): place every BOX and
    /// CYLINDRICAL chamber from an OttomanLabs utilities-dashboard export in
    /// one run. The whole flow is Dashboard.RunPlace.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class PlaceStructuresCommand : DcfCommand
    {
        protected override void Run()
        {
            Dashboard.RunPlace();
        }
    }
}
