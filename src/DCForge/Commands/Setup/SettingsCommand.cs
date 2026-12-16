using Autodesk.Revit.Attributes;
using DCForge.Framework;
using DCForge.UI;

namespace DCForge.Commands
{
    /// <summary>Settings - one window for every setting (see SettingsWindow).</summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class SettingsCommand : DcfCommand
    {
        protected override void Run()
        {
            new SettingsWindow(UiApp, Doc).ShowDialog();
        }
    }
}
