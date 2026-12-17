using Autodesk.Revit.Attributes;
using DCAutomate.Framework;
using DCAutomate.Lib;

namespace DCAutomate.Commands
{
    /// <summary>
    /// Civil 3D Conversion > Place Structures (port of
    /// 01_PlaceStructures.pushbutton/script.py): place every BOX and
    /// CYLINDRICAL chamber from an OttomanLabs utilities-dashboard export in
    /// one run. The whole flow is Dashboard.RunPlace.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class PlaceStructuresCommand : DcaCommand
    {
        protected override void Run()
        {
            Dashboard.RunPlace();
        }
    }
}
