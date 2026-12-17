using Autodesk.Revit.Attributes;
using DCAutomate.Framework;
using DCAutomate.UI;

namespace DCAutomate.Commands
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
