using Autodesk.Revit.Attributes;
using DCAccelerate.Framework;
using DCAccelerate.UI;

namespace DCAccelerate.Commands
{
    /// <summary>Settings - one window for every setting (see SettingsWindow).</summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class SettingsCommand : DcaCommand
    {
        protected override void Run()
        {
            new SettingsWindow(UiApp, Doc).ShowDialog();
        }
    }
}
